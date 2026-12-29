namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    /// <summary>For creating and deleting profiles. Empty: both worked on 29 December 2026.</summary>
    public static IReadOnlyList<string> ForList { get; } = [];
}
