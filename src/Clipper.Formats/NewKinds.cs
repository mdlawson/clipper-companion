namespace Clipper.Formats;

/// <summary>
/// The kinds of change that only the simulated keyboard may get, until the owner has agreed to try them on a real one. This is stricter
/// than <see cref="UntriedChanges"/>, which only warns. Remove a kind here only after the owner's yes to exactly that kind.
/// </summary>
public static class NewKinds
{
    /// <summary>Why no profile can be created or deleted on a real keyboard yet.</summary>
    public const string ListProblem = "Profiles can't be created or deleted on a real keyboard yet.";

    /// <summary>Why this change can't be saved to a real keyboard yet, or null.</summary>
    public static string? ProblemOf(ProfileDocument before, ProfileDocument after)
    {
        string[] kinds =
        [
            .. before.HasSame("macros", after) ? (string[])[] : ["macros and typed text"],
            .. before.HasSame("multiAction", after) ? (string[])[] : ["several actions on one key"],
        ];
        return Problem(kinds);
    }

    /// <inheritdoc cref="ProblemOf(ProfileDocument, ProfileDocument)"/>
    public static string? ProblemOf(SettingsPlan plan) => Problem([.. plan.Kinds]);

    private static string? Problem(string[] kinds) =>
        kinds.Length == 0 ? null : $"Changes to {string.Join(" and ", kinds)} can't be saved to a real keyboard yet. Changes can be saved to a file.";
}
