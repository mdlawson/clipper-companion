using System.Text.Json;

namespace Clipper.Core;

/// <summary>A save that was cut off, so the profile on the keyboard may be the old or the new one.</summary>
/// <param name="BackupPath">The checked backup from before that save.</param>
public sealed record UnfinishedSave(ushort ProfileId, string BackupPath, DateTimeOffset StartedAt);

/// <summary>
/// Remembers on disk that a save is under way, one small file per profile. After an interruption, what the keyboard holds is
/// not taken for the original: the backup named here is.
/// </summary>
public sealed class UnfinishedSaves(string folder)
{
    public UnfinishedSave? Find(ushort profileId)
    {
        try
        {
            return JsonSerializer.Deserialize<UnfinishedSave>(File.ReadAllText(PathOf(profileId)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>The full paths of the backups that saves that were cut off still need, or null when a record can't be read.</summary>
    public IReadOnlySet<string>? NeededBackups()
    {
        try
        {
            string[] records = Directory.Exists(folder) ? Directory.GetFiles(folder, "unfinished-save-*.json") : [];
            return records.Select(record => Path.GetFullPath(JsonSerializer.Deserialize<UnfinishedSave>(File.ReadAllText(record))?.BackupPath ?? throw new JsonException()))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public void Clear(ushort profileId)
    {
        if (Directory.Exists(folder))
        {
            File.Delete(PathOf(profileId));
        }
    }

    /// <summary>Has to succeed before anything is written. An earlier mark stays, because its backup is the older original.</summary>
    internal void Mark(UnfinishedSave save)
    {
        if (Find(save.ProfileId) is not null)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        using var file = new FileStream(PathOf(save.ProfileId), FileMode.Create, FileAccess.Write);
        JsonSerializer.Serialize(file, save);
        file.Flush(flushToDisk: true);
    }

    private string PathOf(ushort profileId) => Path.Combine(folder, $"unfinished-save-{profileId}.json");
}
