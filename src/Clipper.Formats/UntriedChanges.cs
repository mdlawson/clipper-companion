namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    public static IReadOnlyList<string> Find(StoredProfile before, StoredProfile after)
    {
        bool Differs(string section) => !before.Document.HasSame(section, after.Document);
        return
        [
            .. Differs("macros") ? (string[])["macros and typed text"] : [],
            .. Differs("multiAction") ? (string[])["several actions on one key"] : [],
        ];
    }

    /// <summary>No setting outside the profiles was ever saved on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> Find(SettingsPlan plan) => plan.Kinds;

    /// <summary>No profile was ever created or deleted on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> ForList { get; } = ["a change to the list of profiles"];
}
