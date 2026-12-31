namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    // Empty: the last kind, effects on chosen keys, worked on 29 December 2026.
    private static readonly string[] ForProfiles = [];

    /// <summary>What a change of a profile has that was never tried.</summary>
    public static IReadOnlyList<string> Of(ProfileDocument before, ProfileDocument after) => [.. NewKinds.KindsOf(before, after).Intersect(ForProfiles)];

    // The owner agreed on 31 December 2026 to try it. The order of the profiles and the profile in use worked on 30 December 2026.
    private static readonly string[] OfTheList = [NewKinds.AutomaticSwitching];

    /// <summary>What was never tried of a change of the list with these kinds.</summary>
    public static IReadOnlyList<string> ForList(IReadOnlyList<string> kinds) => [.. kinds.Intersect(OfTheList)];
}
