using Clipper.Core;
using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <param name="Kind">As <see cref="NewKinds"/> calls it when a real keyboard may still refuse it, or null.</param>
public sealed record PlannedSet(string? Kind, Func<StoredProfile, TrySet> Make);

/// <summary>What each start of the guided test tries.</summary>
public static class Sessions
{
    public static IReadOnlyList<PlannedSet> First { get; } = [new(null, TrySet.Simple), new(null, TrySet.Timing), new(null, TrySet.Macros), new(null, TrySet.SeveralActions)];

    public static IReadOnlyList<PlannedSet> Second { get; } = [new(NewKinds.Macros, TrySet.RepeatingMacro)];

    /// <param name="number">1: what worked already. 2: a macro that repeats, and the settings. 3: creating and deleting a profile. 4: only Game Mode.</param>
    public static GuidedRun Make(int number, Guide guide, ProfileSaver profiles, SettingsSaver settings, ProfileListSaver list, Action<Backup, StoredProfile, string>? rehearse = null)
    {
        var profilePart = new ProfilePart(guide, profiles, number == 2 ? Second : First, offersRepair: number == 1);
        var settingsPart = new SettingsPart(guide, settings, number == 4 ? [NewKinds.GameMode] : SettingsPart.All);
        var listPart = new ListPart(guide, list, rehearse);
        return new GuidedRun(guide, [profilePart, settingsPart, listPart], number switch
        {
            1 => [profilePart],
            2 => [profilePart, settingsPart],
            3 => [listPart],
            4 => [settingsPart],
            _ => throw new ArgumentOutOfRangeException(nameof(number)),
        });
    }
}
