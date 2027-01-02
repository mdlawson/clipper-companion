using Tombo.Core;
using Tombo.Formats;

namespace Tombo.GuidedTest;

/// <param name="Kind">As <see cref="NewKinds"/> calls it when a real keyboard may still refuse it, or null.</param>
public sealed record PlannedSet(string? Kind, Func<StoredProfile, TrySet> Make);

/// <summary>What each start of the guided test tries.</summary>
public static class Sessions
{
    public static IReadOnlyList<PlannedSet> First { get; } = [new(null, TrySet.Simple), new(null, TrySet.Timing), new(null, TrySet.Macros), new(null, TrySet.SeveralActions)];

    public static IReadOnlyList<PlannedSet> Second { get; } = [new(NewKinds.Macros, TrySet.RepeatingMacro)];

    public static IReadOnlyList<PlannedSet> Fifth { get; } = [new(NewKinds.KeyEffects, TrySet.KeyEffects)];

    public static IReadOnlyList<PlannedSet> Seventh { get; } = [new(NewKinds.Controller, TrySet.ControllerKeys)];

    /// <param name="number">1: what worked already. 2: a macro that repeats, and the settings. 3: creating and deleting a profile. 4: only Game Mode. 5: effects on chosen keys. 6: being a controller, without any keys for it. 7: the same with keys for it.</param>
    public static GuidedRun Make(int number, Guide guide, ProfileSaver profiles, SettingsSaver settings, ProfileListSaver list, Action<Backup, StoredProfile, string>? rehearse = null)
    {
        var settingsPart = new SettingsPart(guide, settings, number switch { 4 => [NewKinds.GameMode], 6 or 7 => [NewKinds.ControllerSwitch], _ => SettingsPart.All });
        var profilePart = new ProfilePart(guide, profiles, number switch { 2 => Second, 5 => Fifth, 7 => Seventh, _ => First }, offersRepair: number == 1, during: number == 7 ? settingsPart : null);
        var listPart = new ListPart(guide, list, rehearse);

        // What is left of an earlier run is put back in this order: a controller is turned off first.
        return new GuidedRun(guide, [settingsPart, profilePart, listPart], number switch
        {
            1 => [profilePart],
            2 => [profilePart, settingsPart],
            3 => [listPart],
            4 => [settingsPart],
            5 => [profilePart],
            6 => [settingsPart],
            7 => [profilePart],
            _ => throw new ArgumentOutOfRangeException(nameof(number)),
        });
    }
}
