namespace Clipper.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    public const string GamePress = "the press distance of Game Mode";
    public const string GameAnimation = "the animation when Game Mode is switched";

    /// <summary>The other settings were tried on 29 December 2026. Every kind of change to a profile was tried as well.</summary>
    public static IReadOnlyList<string> Find(SettingsPlan plan) =>
    [
        .. plan.GameFile is not null || plan.Properties.Any(change => change.Id is 236 or 250) ? [GamePress] : (string[])[],
        .. plan.Properties.Any(change => change.Id == 238) ? [GameAnimation] : (string[])[],
    ];

    /// <summary>No profile was ever created or deleted on a real keyboard by this app.</summary>
    public static IReadOnlyList<string> ForList { get; } = ["a change to the list of profiles"];
}
