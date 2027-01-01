using Clipper.Formats;

namespace ClipperCompanion.ViewModels;

/// <summary>The profiles of the keyboard or of an opened backup, with the changes made to each.</summary>
internal sealed class ProfileSource
{
    private readonly IReadOnlyDictionary<ushort, byte[]> _files;
    private readonly Dictionary<ushort, ProfileEdits> _edits = [];
    private readonly Dictionary<ushort, string> _problems = [];
    private readonly HashSet<ushort> _editable = [];

    public ProfileSource(KeyboardModel model, IReadOnlyDictionary<ushort, byte[]> files, KeyboardSettings settings, StoredSettings stored, string? firmware, string detail)
    {
        Model = model;
        _files = files;
        Entries = ProfileReader.ReadAll(files, model);
        Settings = settings;
        Detail = detail;
        FirmwareVersion = firmware;
        SettingsEdits = new SettingsEdits(stored);
        ReadEditable(settings.IsIso ?? true);
    }

    public KeyboardModel Model { get; }

    public IReadOnlyList<ProfileEntry> Entries { get; }

    public KeyboardSettings Settings { get; private set; }

    /// <summary>Every file that was read.</summary>
    public IReadOnlyDictionary<ushort, byte[]> Files => _files;

    public string Detail { get; }

    /// <summary>The firmware of the keyboard this was read from, if known.</summary>
    public string? FirmwareVersion { get; }

    /// <summary>The settings outside the profiles, with the changes made to them.</summary>
    public SettingsEdits SettingsEdits { get; private set; }

    public bool HasUnsavedChanges => SettingsEdits.IsUnsaved || _edits.Values.Any(edits => edits.IsUnsaved);

    public bool HasChanges => _edits.Values.Any(edits => edits.IsChanged);

    /// <summary>The person switched to another profile on the keyboard.</summary>
    public void SwitchTo(int? activeProfile) => Settings = Settings with { ActiveProfile = activeProfile };

    public ProfileEdits? EditsOf(ushort id) => _edits.GetValueOrDefault(id);

    /// <summary>False when what is stored can't be edited. There can still be changes from before, which were carried over.</summary>
    public bool IsEditable(ushort id) => _editable.Contains(id);

    /// <summary>The profile file as it was read, even when the profile can't be shown.</summary>
    public byte[]? StoredFileOf(ushort id) => _files.GetValueOrDefault(id);

    public string? ProblemOf(ushort id) => _problems.GetValueOrDefault(id);

    /// <summary>Forgets every change. The names of some keys depend on the layout.</summary>
    public void ReadEditable(bool isIso)
    {
        _edits.Clear();
        _problems.Clear();
        _editable.Clear();
        foreach ((ushort id, StoredProfile? profile, string? problem) in StoredProfile.ReadAll(_files, Model.Layout(isIso)))
        {
            if (profile is not null)
            {
                _edits[id] = new ProfileEdits(profile);
                _editable.Add(id);
            }
            else if (problem is not null)
            {
                _problems[id] = problem;
            }
        }
    }

    /// <summary>Carries unsaved changes over to what was read again.</summary>
    public void TakeChangesFrom(ProfileSource earlier)
    {
        SettingsEdits.TakeChangesFrom(earlier.SettingsEdits);
        foreach ((ushort id, ProfileEdits old) in earlier._edits.Where(entry => entry.Value.IsChanged && Entries.Any(e => e.FileId == entry.Key)))
        {
            if (!_edits.TryGetValue(id, out ProfileEdits? now)
                || (now.Original.Raw.SequenceEqual(old.Original.Raw) && now.Original.DifferencesFrom(old.Original).Count == 0))
            {
                _edits[id] = old;
                continue;
            }

            try
            {
                now.Open(old.Document);
            }
            catch (InvalidDataException)
            {
                _edits[id] = old; // it can still be saved to a file
            }
        }
    }

    public void ForgetSettings() => SettingsEdits = new SettingsEdits(SettingsEdits.Original);

    /// <summary>After saving, the profile is read again without changes.</summary>
    public void Forget(ushort id) => _edits.Remove(id);
}
