using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml;
using Microsoft.Windows.Storage.Pickers;
using Tombo.Core;
using Tombo.Formats;
using Tombo.ViewModels;
using Windows.System;

namespace Tombo;

public sealed partial class MainPage : Page
{
    private bool _isDialogOpen;
    private string? _suggestedFile;

    public MainPage(MainViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public MainViewModel ViewModel { get; }

    public ProfileViewModel Viewer => ViewModel.Viewer;

    public SettingsViewModel Settings => ViewModel.Settings;

    public ResultMessage Result => ViewModel.Result;

    public FilesViewModel Files => ViewModel.Files;

    public static string StateGlyph(ConnectionState state) => state switch
    {
        ConnectionState.Connected => "\uE765", // keyboard
        ConnectionState.Connecting => "\uE895", // sync
        _ => "\uE7BA", // warning
    };

    public static bool Not(bool value) => !value;

    /// <summary>A toggle button wants a value that can also be null.</summary>
    public static bool? Checked(bool value) => value;

    public static bool HasText(string text) => text.Length > 0;

    public static Visibility TextVisibility(string text) => HasText(text) ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility SelectedVisibility(int index, bool isSettingsShown) => index >= 0 && !isSettingsShown ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility EmptyVisibility(int index, bool isSettingsShown) => index < 0 && !isSettingsShown ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility IsView(ProfileView view, int index) => (int)view == index ? Visibility.Visible : Visibility.Collapsed;

    public static bool IsLive(ProfileView view, bool isSettingsShown) => view == ProfileView.Live && !isSettingsShown;

    /// <summary>The moving key takes the place of the details.</summary>
    public static Visibility DetailsVisibility(ProfileView view, bool canTry) => view == ProfileView.Live && canTry ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility VisibleIf(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static Visibility NotVisibility(bool value) => value ? Visibility.Collapsed : Visibility.Visible;

    public static Visibility EitherVisibility(bool first, bool second) => first || second ? Visibility.Visible : Visibility.Collapsed;

    public static bool IsBusyWithoutPercent(bool isSaving, double percent) => isSaving && (percent <= 0 || percent >= 100);

    public static bool HasOutcome(BackupOutcome outcome) => outcome != BackupOutcome.None;

    public static Visibility OutcomeVisibility(BackupOutcome outcome) =>
        HasOutcome(outcome) ? Visibility.Visible : Visibility.Collapsed;

    public static InfoBarSeverity OutcomeSeverity(BackupOutcome outcome) => outcome switch
    {
        BackupOutcome.Failed => InfoBarSeverity.Error,
        BackupOutcome.SavedWithProblems => InfoBarSeverity.Warning,
        _ => InfoBarSeverity.Success,
    };

    private void OnViewSelected(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is { } item)
        {
            Viewer.View = (ProfileView)sender.Items.IndexOf(item);
        }
    }

    private void OnLayerSelected(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (sender.SelectedItem is { } item)
        {
            Viewer.LayerIndex = sender.Items.IndexOf(item);
        }
    }

    /// <summary>Asks before unsaved changes are lost. True when it is fine to go on.</summary>
    public async Task<bool> ConfirmLosingChangesAsync(string title, string action)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = "Some changes are not saved to the keyboard or to a file.",
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await ShowAsync(dialog) == ContentDialogResult.Primary;
    }

    // Only one dialog can be open at a time. Asking for another counts as Cancel.
    private async Task<ContentDialogResult> ShowAsync(ContentDialog dialog)
    {
        if (_isDialogOpen)
        {
            return ContentDialogResult.None;
        }

        _isDialogOpen = true;
        try
        {
            dialog.XamlRoot = XamlRoot;
            dialog.RequestedTheme = ActualTheme;
            return await dialog.ShowAsync();
        }
        finally
        {
            _isDialogOpen = false;
        }
    }

    private async void OnSaveToKeyboard(object sender, RoutedEventArgs e)
    {
        if (ViewModel.PlanSave() is { } plan)
        {
            await AskAndSaveAsync(plan, Viewer.Changes);
        }
    }

    private async void OnLoadOldVersion(object sender, RoutedEventArgs e)
    {
        if (await ViewModel.PlanOldVersionAsync() is { } plan)
        {
            await AskAndSaveAsync(plan, plan.Before is null ? [new Detail("Whole profile", "The version from before the save that was cut off")] : Viewer.Changes);
        }
    }

    /// <summary>The only place that approves a save: right after the person has seen what will change and pressed the button for it.</summary>
    private async Task AskAndSaveAsync(PlannedSave plan, IReadOnlyList<Detail> changes)
    {
        bool isDamaged = plan.Before is null; // then it isn't known how many lighting layers it has
        bool mayFreeze = ViewModel.MayFreeze || isDamaged;
        IReadOnlyList<string> untried = plan.Before is { } before ? UntriedChanges.Of(before.Document, plan.Wanted.Document) : [];
        if (await ShowAsync(new ChangesDialog($"Save “{plan.Wanted.Name}” to the keyboard?", changes, untried, ViewModel.UntriedModel, mayFreeze, isDamaged)) == ContentDialogResult.Primary)
        {
            await ViewModel.SaveToKeyboardAsync(new SaveApproval(plan.ProfileId, plan.Stored, plan.Before, plan.Wanted, mayFreeze));
        }
    }

    /// <summary>
    /// Shows a suggested profile. The person chooses where it goes. Into a profile they have means into the editor, and a new one is asked about like every other
    /// new profile.
    /// </summary>
    public async Task ShowSuggestionAsync(string path)
    {
        _suggestedFile = path;
        while (_isDialogOpen || ViewModel.IsSaving || ViewModel.IsBackingUp || ViewModel.State == ConnectionState.Connecting)
        {
            await Task.Delay(250);
        }

        if (_suggestedFile != path)
        {
            return; // another one came meanwhile, or this one was shown already
        }

        _suggestedFile = null;
        if (await ViewModel.ReadSuggestionAsync(path) is not { } suggestion || await ShowAsync(new SuggestionDialog(suggestion)) != ContentDialogResult.Primary)
        {
            return;
        }

        if (suggestion.Target?.Id is not null)
        {
            await ViewModel.EditSuggestionAsync(suggestion);
        }
        else if (await AskAndChangeListAsync(ViewModel.PlanSuggestedProfile(suggestion), "Create") is { } created)
        {
            await ViewModel.Games.AddSuggestedAsync(suggestion.ChosenPrograms, created);
        }
    }

    private async void OnNewProfile(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.New), "Create");

    private async void OnCopyProfile(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.Copy), "Copy");

    private async void OnDeleteProfile(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.Delete), "Delete");

    private async void OnUseProfile(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.Use), "Use it");

    private async void OnMoveProfileUp(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.MoveUp), "Move");

    private async void OnMoveProfileDown(object sender, RoutedEventArgs e) => await AskAndChangeListAsync(ViewModel.PlanListChange(ListChangeKind.MoveDown), "Move");

    /// <summary>The only place that approves creating, deleting, moving or using a profile: right after the person has seen what will happen and pressed the button for it.</summary>
    /// <returns>The number of the new profile, if one was created.</returns>
    private async Task<ushort?> AskAndChangeListAsync(PlannedListChange plan, string button)
    {
        if (plan.Change is null)
        {
            await ShowAsync(new ContentDialog { Title = "Not possible now", Content = new TextBlock { Text = plan.Problem, TextWrapping = TextWrapping.Wrap }, CloseButtonText = "OK" });
            return null;
        }

        if (await ShowAsync(new ChangesDialog(plan.Title, plan.Details, UntriedChanges.ForList(plan.Change.Kinds), ViewModel.UntriedModel, mayFreeze: false, isDamaged: false, button, hasBackup: plan.Change.UsedId is null)) == ContentDialogResult.Primary)
        {
            return await ViewModel.SaveListAsync(new ListApproval(plan.Change), plan.Name);
        }

        return null;
    }

    private void OnSettingsChecked(bool? value) => ViewModel.IsSettingsShown = value == true;

    /// <summary>Choosing the profile that is already selected doesn't change the selection, but should leave the settings as well.</summary>
    private void OnProfileTapped(object sender, TappedRoutedEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: ProfileItem })
        {
            ViewModel.IsSettingsShown = false;
        }
    }

    /// <summary>A key that is only pressed to try it must not press a button or move the selection. Tab, text boxes and keys held with Alt stay as they are.</summary>
    private void OnAnyKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (Viewer.View == ProfileView.Live && !ViewModel.IsSettingsShown && Viewer.Live.IsFollowing && e.Key != VirtualKey.Tab && !e.KeyStatus.IsMenuKeyDown
            && FocusManager.GetFocusedElement(XamlRoot) is not TextBox)
        {
            e.Handled = true;
            if (e.Key == VirtualKey.Escape)
            {
                Viewer.Live.Leave();
            }
        }
    }

    private void OnProfileKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter or VirtualKey.Space && e.OriginalSource is ListViewItem { IsSelected: true })
        {
            ViewModel.IsSettingsShown = false;
        }
    }

    private async void OnSaveSettings(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CanSaveSettings && ViewModel.Settings.Edits is { } edits)
        {
            await AskAndSaveSettingsAsync(edits);
        }
    }

    /// <summary>The only place that approves a save of settings: right after the person has seen what will change and pressed the button for it.</summary>
    private async Task AskAndSaveSettingsAsync(SettingsEdits edits)
    {
        (BoardSettings? board, GameMode? game) = (edits.Board, edits.Game);
        if (await ShowAsync(new ChangesDialog("Save the settings to the keyboard?", edits.Changes(), UntriedChanges.Of(SettingsPlan.Make(edits.Original with { IsGameModeOn = false }, board, game)), ViewModel.UntriedModel, mayFreeze: false, isDamaged: false)) == ContentDialogResult.Primary)
        {
            await ViewModel.SaveSettingsAsync(new SettingsApproval(edits.Original, board, game));
        }
    }

    private async void OnOpenSettingsFile(object sender, RoutedEventArgs e)
    {
        if (await PickFileAsync() is { } path)
        {
            await Files.OpenSettingsAsync(path);
        }
    }

    private async void OnSaveSettingsFile(object sender, RoutedEventArgs e) => await SaveSettingsFileAsync("Keyboard settings", "tombo-keyboard.json", isGameMode: false);

    private async void OnSaveGameFile(object sender, RoutedEventArgs e) => await SaveSettingsFileAsync("Game Mode", "tombo-game-mode.json", isGameMode: true);

    private async Task SaveSettingsFileAsync(string kind, string name, bool isGameMode)
    {
        if (await PickNewFileAsync(kind, name) is { } path)
        {
            await Files.SaveSettingsAsync(path, isGameMode);
        }
    }

    private async Task<string?> PickNewFileAsync(string kind, string name, string extension = ".json")
    {
        var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = name,
            DefaultFileExtension = extension,
        };
        picker.FileTypeChoices.Add(kind, [extension]);
        return (await picker.PickSaveFileAsync())?.Path;
    }

    private async void OnOpenProfileFile(object sender, RoutedEventArgs e)
    {
        if (await PickFileAsync(".cprofile") is not { } path)
        {
            return;
        }

        if (!ViewModel.IsBackupOpen && await FilesViewModel.IsSuggestionAsync(path))
        {
            await ShowSuggestionAsync(path); // it has a note or programs, which the editor has no place for
        }
        else
        {
            await Files.OpenProfileAsync(path);
        }
    }

    private async void OnSaveProfileFile(object sender, RoutedEventArgs e)
    {
        if (await PickNewFileAsync("Tombo profile", Viewer.Edits?.Document.SuggestedFileName ?? "") is { } path)
        {
            await Files.SaveProfileAsync(path);
        }
    }

    private async void OnSaveCorsairFile(object sender, RoutedEventArgs e)
    {
        if (await PickNewFileAsync("Corsair profile", CorsairProfile.SuggestedFileName(Viewer.Edits?.Document.Name ?? "", Viewer.Layout.Model), ".cprofile") is { } path)
        {
            await Files.SaveProfileAsync(path);
        }
    }

    private async void OnCloseBackup(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.HasUnsavedBackupChanges || await ConfirmLosingChangesAsync("Close the backup without saving?", "Close it"))
        {
            ViewModel.CloseBackupCommand.Execute(null);
        }
    }

    private void OnRenameOpened(object sender, object e)
    {
        NameBox.Text = Viewer.Title;
        NameBox.SelectAll();
        NameBox.Focus(FocusState.Programmatic);
    }

    private void OnNameKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Rename();
        }
    }

    private void OnUseName(object sender, RoutedEventArgs e) => Rename();

    private void Rename()
    {
        RenameFlyout.Hide();
        string name = NameBox.Text;
        Viewer.Change(edits => edits.SetName(name));
    }

    private async Task<string?> PickFileAsync(params string[] otherTypes)
    {
        var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            FileTypeFilter = { ".json" },
        };
        foreach (string type in otherTypes)
        {
            picker.FileTypeFilter.Add(type);
        }

        return (await picker.PickSingleFileAsync())?.Path;
    }

    private async void OnGames(object sender, RoutedEventArgs e)
    {
        await ViewModel.LoadGamesAsync();
        await ShowAsync(new GamesDialog(ViewModel.Games));
    }

    private async void OnBackups(object sender, RoutedEventArgs e)
    {
        await ViewModel.Backups.LoadAsync();
        var dialog = new BackupsDialog(ViewModel.Backups);
        await ShowAsync(dialog);
        if (dialog.PathToOpen is null && !dialog.WantsFile)
        {
            return;
        }

        if (ViewModel.HasUnsavedBackupChanges && !await ConfirmLosingChangesAsync("Open another backup without saving?", "Open another"))
        {
            return;
        }

        if ((dialog.PathToOpen ?? await PickFileAsync()) is { } path)
        {
            await ViewModel.OpenBackupAsync(path);
        }
    }
}
