using Clipper.Core;

namespace ClipperCompanion.ViewModels;

/// <summary>Says plainly what a save did.</summary>
internal static class SaveMessages
{
    public static (string Title, string Detail, BackupOutcome Outcome) For(SaveResult result, string name)
    {
        (string title, string detail) = result.Outcome switch
        {
            SaveOutcome.Saved => ("Profile saved", $"“{name}” was saved to the keyboard and checked.{(result.Problem is null ? "" : $" But then: {result.Problem}")}"),
            SaveOutcome.SavedWithLeftovers => ("Profile saved", $"“{name}” was saved to the keyboard and checked. Some old files could not be deleted. They do no harm."),
            SaveOutcome.NothingWritten => ("Not saved", $"{result.Problem} Nothing was changed on the keyboard. Your changes are still here."),
            SaveOutcome.OldProfileKept => ("Not saved", $"{result.Problem} The keyboard still has the old version. Your changes are still here."),
            _ when result.IsContentWrong => ("The profile is damaged", $"{result.Problem} The keyboard holds something else than was sent. Put the old version back with the button above the keyboard."),
            _ => ("The save was cut off", $"{result.Problem} The keyboard has either the old version or the new one, both complete. Connect it again to see which."),
        };
        bool saysUnplug = result.Problem?.Contains("plug it in again", StringComparison.Ordinal) == true;
        string mode = result.IsModeUncertain && !saysUnplug ? result.IsSaved ? " The keyboard may not use it until you unplug it and plug it in again." : " Unplug the keyboard and plug it in again." : "";
        string backup = result.BackupPath is { } path ? $"\nBackup: {Shorten(path)}" : "";
        return (title, detail + mode + backup, result switch
        {
            { Outcome: SaveOutcome.Saved, IsModeUncertain: false, Problem: null } => BackupOutcome.Saved,
            { IsSaved: true } => BackupOutcome.SavedWithProblems,
            _ => BackupOutcome.Failed,
        });
    }

    public static (string Title, string Detail, BackupOutcome Outcome) For(SettingsResult result)
    {
        (string title, string detail) = result.Outcome switch
        {
            SettingsOutcome.Saved => ("Settings saved", "The settings were saved to the keyboard and checked."),
            SettingsOutcome.NothingWritten => ("Not saved", $"{result.Problem} Nothing was changed on the keyboard. Your changes are still here."),
            _ => ("Not all settings were saved", $"{result.Problem} Some settings may have changed. Your changes are still here."),
        };
        bool saysUnplug = result.Problem?.Contains("plug it in again", StringComparison.Ordinal) == true;
        string mode = result.IsModeUncertain && !saysUnplug ? " Unplug the keyboard and plug it in again." : "";
        string backup = result.BackupPath is { } path ? $"\nBackup: {Shorten(path)}" : "";
        return (title, detail + mode + backup, result is { Outcome: SettingsOutcome.Saved, IsModeUncertain: false } ? BackupOutcome.Saved
            : result.Outcome == SettingsOutcome.Saved ? BackupOutcome.SavedWithProblems : BackupOutcome.Failed);
    }

    /// <param name="name">The profile that the change was about.</param>
    public static (string Title, string Detail, BackupOutcome Outcome) For(ListResult result, string name, ProfileListChange change)
    {
        bool isDeleted = change.DeletedId is not null;
        (string title, string detail) = result.Outcome switch
        {
            ListOutcome.Done when change.UsedId is not null => ("Profile switched", $"The keyboard now uses “{name}”."),
            ListOutcome.Done when change.MovedId is not null => ("Profile moved", $"“{name}” is now in place {change.Place + 1}. The keyboard still uses the same profile."),
            ListOutcome.NotChanged when change.UsedId is not null => ("Not switched", result.Problem ?? ""),
            ListOutcome.NotChanged when change.MovedId is not null => ("Not moved", $"{result.Problem} The profiles are still in the same order."),
            ListOutcome.Done or ListOutcome.DoneWithLeftovers when isDeleted => ("Profile deleted", $"“{name}” was deleted. Profiles below it moved up one place."),
            ListOutcome.Done or ListOutcome.DoneWithLeftovers => ("Profile created", $"“{name}” was saved to the keyboard and checked."),
            ListOutcome.NotChanged => (isDeleted ? "Not deleted" : "Not created", $"{result.Problem} The keyboard still has the same profiles."),
            _ => ("The change was cut off", $"{result.Problem} Connect the keyboard again to see which profiles it has."),
        };
        string leftovers = result.Outcome == ListOutcome.DoneWithLeftovers ? " Some old files could not be deleted. They do no harm." : "";
        string later = result.IsDone && result.Problem is not null ? $" But then: {result.Problem}" : "";
        bool saysUnplug = result.Problem?.Contains("plug it in again", StringComparison.Ordinal) == true;
        string mode = result.IsModeUncertain && !saysUnplug ? " Unplug the keyboard and plug it in again." : "";
        string backup = result.BackupPath is { } path ? $"\nBackup: {Shorten(path)}" : "";
        return (title, detail + leftovers + later + mode + backup,
            !result.IsDone ? BackupOutcome.Failed : result is { Outcome: ListOutcome.Done, IsModeUncertain: false, Problem: null } ? BackupOutcome.Saved : BackupOutcome.SavedWithProblems);
    }

    /// <summary>The last folder and the file name. Whole paths don't fit where messages are shown.</summary>
    public static string Shorten(string path) => Path.Combine(Path.GetFileName(Path.GetDirectoryName(path)) ?? "", Path.GetFileName(path));
}
