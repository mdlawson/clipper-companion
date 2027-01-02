namespace Tombo.Formats;

/// <summary>
/// The kinds of change that only the simulated keyboard may get, until somebody who has one agreed to try them on it. This is stricter
/// than <see cref="UntriedChanges"/>, which only warns.
/// </summary>
public static class NewKinds
{
    public const string Macros = "macros and typed text";
    public const string SeveralActions = "several actions on one key";
    public const string KeyEffects = "animated effects on chosen keys";
    public const string Board = "brightness, Win lock and indicator lights";
    public const string GameMode = "Game Mode";
    public const string GamePollingRate = "the polling rate of Game Mode";
    public const string PollingRate = "the polling rate";
    public const string Profiles = "creating and deleting profiles";
    public const string Order = "the order of the profiles";
    public const string ActiveProfile = "the profile in use";
    public const string Controller = "controller keys and settings";
    public const string ControllerSwitch = "whether the keyboard is a controller";
    public const string AutomaticSwitching = "switching to the profile of a game";
    public const string Readings = "following how far keys are pressed";

    /// <summary>
    /// What a real keyboard refuses. Each line stands alone: remove one only after such a yes to exactly that kind, together with its
    /// line in NewKindsTests. The savers and the connection both follow this list, and then the guided test offers the kind.
    /// </summary>
    public static IReadOnlyList<string> Refused { get; } = [Readings];

    /// <summary>Why no profile can be created or deleted on a real keyboard yet, or null.</summary>
    public static string? ListProblem => Refused.Contains(Profiles) ? "Profiles can't be created or deleted on a real keyboard yet." : null;

    /// <summary>Why a change of the list with these kinds can't be made on a real keyboard yet, or null.</summary>
    public static string? ListProblemOf(IReadOnlyList<string> kinds) => ListProblem is { } problem && kinds.Contains(Profiles) ? problem
        : kinds.FirstOrDefault(Refused.Contains) is { } refused ? refused == AutomaticSwitching ? "Switching for games isn't possible on a real keyboard yet." : $"Changing {refused} isn't possible on a real keyboard yet." : null;

    /// <summary>Why this change can't be saved to a real keyboard yet, or null.</summary>
    public static string? ProblemOf(ProfileDocument before, ProfileDocument after) => Problem(KindsOf(before, after));

    /// <summary>The kinds in this list that a change of a profile has.</summary>
    public static IReadOnlyList<string> KindsOf(ProfileDocument before, ProfileDocument after) =>
    [
        .. before.HasSame("lighting", after) || !HasKeyEffects(after) ? (string[])[] : [KeyEffects],
        .. before.HasSame("macros", after) ? (string[])[] : [Macros],
        .. before.HasSame("multiAction", after) ? (string[])[] : [SeveralActions],
        .. before.HasSame("controller", after) && ControllerKeys(before).SequenceEqual(ControllerKeys(after)) ? (string[])[] : [Controller],
    ];

    /// <summary>Why this profile can't be created on a real keyboard yet, or null.</summary>
    public static string? ProblemOf(StoredProfile created) => ListProblem ?? ProblemOf(new ProfileDocument { Controller = created.Document.Controller == ControllerSettings.Standard ? ControllerSettings.Standard : null }, created.Document);

    /// <inheritdoc cref="ProblemOf(ProfileDocument, ProfileDocument)"/>
    public static string? ProblemOf(SettingsPlan plan) => Problem(plan.Kinds);

    private static IEnumerable<(string, string)> ControllerKeys(ProfileDocument document) =>
        (document.Remap ?? []).Where(entry => ControllerTargets.IsTarget(entry.Value)).Select(entry => (entry.Key, entry.Value)).Order();

    // One effect on all keys was seen working on a real keyboard.
    private static bool HasKeyEffects(ProfileDocument document) =>
        document.Lighting?.Layers is { } layers && layers.Any(layer => layer.Effect != "static") && layers is not [{ Keys: null }];

    private static string? Problem(IReadOnlyList<string> kinds) => kinds.Where(Refused.Contains).ToArray() is { Length: > 0 } refused
        ? $"Changes to {string.Join(" and ", refused)} can't be saved to a real keyboard yet. Changes can be saved to a file."
        : null;
}
