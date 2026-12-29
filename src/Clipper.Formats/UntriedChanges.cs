namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    /// <summary>It was tried on 29 December 2026 and played only once. It is stored in another way since then.</summary>
    public const string RepeatingMacros = "macros that repeat while the key is held";

    public static IReadOnlyList<string> Find(StoredProfile before, StoredProfile after)
    {
        HashSet<string> old = [.. Repeating(before)];
        return Repeating(after).All(old.Contains) ? [] : [RepeatingMacros];
    }

    /// <summary>Each macro that repeats, with its key and steps.</summary>
    private static IEnumerable<string> Repeating(StoredProfile profile) =>
        (profile.Document.Macros ?? []).Where(entry => entry.Value.IsWhileHeld).Select(entry => $"{entry.Key}\n{string.Join("\n", entry.Value.Steps ?? [])}");

    /// <summary>No setting outside the profiles was ever saved on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> Find(SettingsPlan plan) => plan.Kinds;

    /// <summary>No profile was ever created or deleted on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> ForList { get; } = ["a change to the list of profiles"];
}
