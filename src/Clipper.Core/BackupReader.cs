using Clipper.Formats;

namespace Clipper.Core;

public enum BackupStage
{
    Profiles,
    OtherFiles,
    Properties,
    Checking,
}

/// <param name="Fraction">Progress through the whole backup, from 0 to 1.</param>
public readonly record struct BackupProgress(BackupStage Stage, double Fraction);

/// <summary>Reads everything worth keeping: first the profiles, then what they use, then the rest.</summary>
public sealed class BackupReader
{
    private const ushort SettingsFileId = 72;
    private const ushort LastProperty = 0x0180;

    private static readonly ushort[] ScannedIds =
        [.. Range(28000, 28399), .. Range(29000, 30499), .. Range(30990, 31129)];

    /// <summary>The numbers that firmware 2.0.70 has. Another version is never saved to.</summary>
    private static readonly ushort[] KnownProperties =
        [1, 2, 3, .. Range(17, 20), 61, 62, 64, 65, 69, 74, 98, 99, 110, 120, .. Range(126, 129), 150, 155, 156, 180, 214, 216, .. Range(225, 229), 234, 235, 236, 238, 239, .. Range(250, 261), 273, 278, .. Range(282, 290)];

    private readonly KeyboardSession _session;
    private readonly IProgress<BackupProgress>? _progress;
    private readonly CancellationToken _cancellation;
    private readonly HashSet<ushort> _tried = [];
    private readonly List<ushort> _referenced = [];
    private readonly Dictionary<ushort, byte[]> _files = [];
    private readonly Dictionary<ushort, byte[]> _properties = [];
    private readonly List<string> _problems = [];
    private BackupProgress _lastReported = new(BackupStage.Profiles, -1);

    private BackupReader(KeyboardSession session, IProgress<BackupProgress>? progress, CancellationToken cancellation)
    {
        _session = session;
        _progress = progress;
        _cancellation = cancellation;
    }

    public static Backup Read(KeyboardSession session, IProgress<BackupProgress>? progress = null, CancellationToken cancellation = default) =>
        new BackupReader(session, progress, cancellation).Read();

    /// <summary>Everything the profiles and settings use, each file read twice, without looking for files that nothing refers to.</summary>
    public static Backup ReadInUse(KeyboardSession session, IProgress<BackupProgress>? progress = null)
    {
        DateTimeOffset createdAt = DateTimeOffset.Now;
        var reader = new BackupReader(session, progress, default);
        reader.ReadReferencedFiles();
        reader.ReadProperties(KnownProperties);
        reader.CheckReferencedFiles();
        return new Backup(createdAt, session.DeviceName, reader._problems, reader._properties, reader._files) { Model = session.Model };
    }

    /// <summary>
    /// The same from what was read shortly before, with only what a save is about to change read again: the settings, the list, every
    /// profile's own file and all files of one profile. Null when the list or another profile isn't what it was.
    /// </summary>
    /// <param name="known">Every file that the profiles and settings used then.</param>
    /// <param name="profileId">The profile that the save replaces or deletes, or null.</param>
    public static Backup? ReadChanging(KeyboardSession session, IReadOnlyDictionary<ushort, byte[]> known, ushort? profileId)
    {
        DateTimeOffset createdAt = DateTimeOffset.Now;
        var reader = new BackupReader(session, null, default);
        if (reader.ReadReferenced(FileReferences.ProfileListId) is not { } list || !IsKnown(FileReferences.ProfileListId))
        {
            return null;
        }

        foreach (ushort id in FileReferences.ProfileIds(list))
        {
            if (reader.ReadReferenced(id) is null || (id != profileId && !IsKnown(id)))
            {
                return null;
            }
        }

        reader.ReadReferenced(SettingsFileId);
        if (profileId is { } changing)
        {
            reader.ReadFilesOf(changing);
        }

        reader.ReadProperties(KnownProperties);
        foreach ((ushort id, byte[] contents) in known)
        {
            reader._files.TryAdd(id, contents);
        }

        return new Backup(createdAt, session.DeviceName, reader._problems, reader._properties, reader._files) { Model = session.Model };

        bool IsKnown(ushort id) => known.GetValueOrDefault(id)?.AsSpan().SequenceEqual(reader._files[id]) == true;
    }

    /// <summary>Reads only the files that profiles use.</summary>
    public static IReadOnlyDictionary<ushort, byte[]> ReadProfileFiles(KeyboardSession session, CancellationToken cancellation = default)
    {
        var reader = new BackupReader(session, null, cancellation);
        reader.ReadReferencedFiles();
        return reader._files;
    }

    private static IEnumerable<ushort> Range(int first, int last) =>
        Enumerable.Range(first, last - first + 1).Select(id => (ushort)id);

    private Backup Read()
    {
        DateTimeOffset createdAt = DateTimeOffset.Now;
        ReadReferencedFiles();
        ScanOtherFiles();
        ReadProperties([.. Range(0, LastProperty)]);
        CheckReferencedFiles();
        return new Backup(createdAt, _session.DeviceName, _problems, _properties, _files) { Model = _session.Model };
    }

    private void ReadReferencedFiles()
    {
        Report(BackupStage.Profiles, 0);
        ReadReferenced(SettingsFileId);
        byte[]? list = ReadReferenced(FileReferences.ProfileListId);
        if (list is null)
        {
            _problems.Add("The profile list (file 15) could not be read.");
            return;
        }

        foreach (ushort profileId in FileReferences.ProfileIds(list))
        {
            ReadFilesOf(profileId);
        }
    }

    private void ReadFilesOf(ushort profileId)
    {
        if (ReadReferenced(profileId) is not { } profile)
        {
            _problems.Add($"Profile file {profileId} could not be read.");
            return;
        }

        foreach (ushort id in FileReferences.ProfileReferences(profile))
        {
            ReadReferenced(id);
        }

        if (Contents(FileReferences.LightingListId(profile)) is { } lighting)
        {
            foreach (ushort id in FileReferences.LightingEffectIds(lighting))
            {
                ReadReferenced(id);
            }
        }

        if (Contents(FileReferences.AssignmentMapId(profile)) is { } map)
        {
            foreach (ushort id in FileReferences.ActionFileIds(map))
            {
                ReadReferenced(id);
            }
        }
    }

    private void ScanOtherFiles()
    {
        for (int i = 0; i < ScannedIds.Length; i++)
        {
            if (!_tried.Contains(ScannedIds[i]))
            {
                TryRead(ScannedIds[i]);
            }

            Report(BackupStage.OtherFiles, 0.05 + (0.75 * (i + 1) / ScannedIds.Length));
        }
    }

    private void ReadProperties(ushort[] ids)
    {
        for (int i = 0; i < ids.Length; i++)
        {
            ushort id = ids[i];
            _cancellation.ThrowIfCancellationRequested();
            try
            {
                if (_session.GetProperty(id) is { } value)
                {
                    _properties[id] = value;
                }
            }
            catch (KeyboardReplyException e)
            {
                _problems.Add($"Property 0x{id:x4}: {e.Message}");
            }

            Report(BackupStage.Properties, 0.8 + (0.1 * (i + 1) / ids.Length));
        }
    }

    private void CheckReferencedFiles()
    {
        for (int i = 0; i < _referenced.Count; i++)
        {
            ushort id = _referenced[i];
            byte[]? again = TryReadContents(id);
            if (again is null || !again.AsSpan().SequenceEqual(_files[id]))
            {
                _problems.Add($"File {id} changed while the backup was running.");
            }

            Report(BackupStage.Checking, 0.9 + (0.1 * (i + 1) / _referenced.Count));
        }
    }

    private byte[]? Contents(ushort? id) => id is { } value ? _files.GetValueOrDefault(value) : null;

    private byte[]? ReadReferenced(ushort id)
    {
        if (_tried.Contains(id))
        {
            return _files.GetValueOrDefault(id);
        }

        byte[]? contents = TryRead(id);
        if (contents is not null)
        {
            _referenced.Add(id);
        }

        return contents;
    }

    private byte[]? TryRead(ushort id)
    {
        _tried.Add(id);
        byte[]? contents = TryReadContents(id);
        if (contents is not null)
        {
            _files[id] = contents;
        }

        return contents;
    }

    // One unreadable file is a problem to report. A lost session or no reply ends the backup.
    private byte[]? TryReadContents(ushort id)
    {
        _cancellation.ThrowIfCancellationRequested();
        try
        {
            return _session.ReadFile(id);
        }
        catch (KeyboardReplyException e)
        {
            _problems.Add(e.Message);
            return null;
        }
    }

    // At most one report per percent, so a slow listener is not flooded.
    private void Report(BackupStage stage, double fraction)
    {
        if (stage != _lastReported.Stage || fraction >= _lastReported.Fraction + 0.01 || fraction >= 1)
        {
            _lastReported = new BackupProgress(stage, fraction);
            _progress?.Report(_lastReported);
        }
    }
}
