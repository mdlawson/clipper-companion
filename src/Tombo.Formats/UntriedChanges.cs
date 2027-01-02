namespace Tombo.Formats;

/// <summary>
/// The kinds of change that were never saved on a real keyboard, only on the simulated one. The app says so before it saves one.
/// `docs/formats.md` says what was tried. Remove a kind here once it has worked.
/// </summary>
public static class UntriedChanges
{
    // Empty: the last kind, controller keys, worked on 2 January 2027.
    private static readonly string[] ForProfiles = [];

    /// <summary>What a change of a profile has that was never tried.</summary>
    public static IReadOnlyList<string> Of(ProfileDocument before, ProfileDocument after) => [.. NewKinds.KindsOf(before, after).Intersect(ForProfiles)];

    /// <summary>The note before a save with these kinds, which must not be empty.</summary>
    public static string Note(IReadOnlyList<string> untried) => $"This save includes {string.Join(", ", untried)}. It has only been tested on the simulated keyboard."
        + (untried.Contains(NewKinds.ControllerSwitch)
            ? " On a real one, only an Xbox controller with all keys still typing was tried. If Windows doesn't find the keyboard afterwards, even after unplugging it: unplug it, hold only Esc, plug it in, and hold Esc for 2 seconds more. That should turn the controller off, but it erases all profiles."
            : "");

    /// <summary>The warning before every save to a model that nobody tried, or an empty text.</summary>
    public static string OfModel(KeyboardModel model) => model.IsTried ? ""
        : $"This was only checked by running the {model.Name}'s firmware {model.Firmware} on a PC. That leaves out its real storage, USB and timing, so a fault that freezes the keyboard could have been missed. "
            + "Nobody can promise that a frozen one can be brought back. A complete backup is saved first, but it only helps while the keyboard still answers.";

    /// <summary>
    /// What a change of the settings has that was never tried. Turning the controller off worked on 2 January 2027, and so did an Xbox
    /// controller with all keys still typing. The standard gamepad, and keys that stop typing, were not tried.
    /// </summary>
    public static IReadOnlyList<string> Of(SettingsPlan plan) => plan.Controller is { Value: not ([0, 0, 0, 0] or [13, 0, 0, 0]) } ? [NewKinds.ControllerSwitch] : [];

    // Empty: the last kind, switching for games, worked on 31 December 2026.
    private static readonly string[] OfTheList = [];

    /// <summary>What was never tried of a change of the list with these kinds.</summary>
    public static IReadOnlyList<string> ForList(IReadOnlyList<string> kinds) => [.. kinds.Intersect(OfTheList)];
}
