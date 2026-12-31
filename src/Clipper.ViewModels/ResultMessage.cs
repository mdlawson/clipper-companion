using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipperCompanion.ViewModels;

public enum BackupOutcome
{
    None,
    Saved,
    SavedWithProblems,
    Failed,
}

/// <summary>What the last backup, save or change did. The page shows it until it is closed, and the tray icon when the window is hidden.</summary>
public sealed partial class ResultMessage : ObservableObject
{
    [ObservableProperty]
    public partial BackupOutcome Outcome { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string Detail { get; private set; } = "";

    /// <summary>The outcome comes last: who waits for it then finds the texts that belong to it.</summary>
    internal void Say(string title, string detail, BackupOutcome outcome) => (Title, Detail, Outcome) = (title, detail, outcome);

    internal void Say((string Title, string Detail, BackupOutcome Outcome) message) => Say(message.Title, message.Detail, message.Outcome);

    [RelayCommand]
    internal void Close() => Outcome = BackupOutcome.None;
}
