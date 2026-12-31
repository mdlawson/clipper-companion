using System.Collections.ObjectModel;
using System.Diagnostics;
using Clipper.Core;
using Clipper.Formats;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ClipperCompanion.ViewModels;

public enum ConnectionState
{
    Connecting,
    Connected,
    NotConnected,
    Failed,
}

public enum BackupOutcome
{
    None,
    Saved,
    SavedWithProblems,
    Failed,
}

/// <summary>A line in the list of profiles.</summary>
public sealed partial class ProfileItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string Name { get; set; } = "";

    /// <summary>"Active", "Edited", or that the profile can't be read.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SpokenName))]
    public partial string Note { get; set; } = "";

    public string SpokenName => Note.Length == 0 ? Name : $"{Name}, {Note}";

    /// <summary>Screen readers use this for the list item.</summary>
    public override string ToString() => SpokenName;
}

/// <summary>A save that the person hasn't agreed to yet. See <see cref="SaveApproval"/> for the parts.</summary>
public sealed record PlannedSave(ushort ProfileId, byte[] Stored, StoredProfile? Before, StoredProfile Wanted);

/// <summary>State and actions for the window and the tray icon. All members are used from the UI thread.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly KeyboardConnector _keyboard;
    private readonly ProfileSaver _saver;
    private readonly SettingsSaver _settingsSaver;
    private readonly ProfileListSaver _listSaver;
    private bool _isShowingSource;
    private readonly BackupStore _store;
    private readonly SemaphoreSlim _keyboardLock = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private bool _isCheckingPresence;
    private bool _mayPresenceDiffer;
    private ProfileSource? _onKeyboard;
    private ProfileSource? _lastOnKeyboard;

    /// <summary>The message on show that asks to unplug the keyboard, or null.</summary>
    private string? _unplugMessage;

    /// <summary>Whether an answer now means that it was unplugged: it was gone, or it had stopped answering.</summary>
    private bool _isUnplugDone;

    /// <summary>True after a save that may have left a lighting layer running, until the keyboard was unplugged.</summary>
    private bool _mayHaveLeftover;
    private bool _canFollow;
    private readonly AutoSwitcher _switcher;
    private bool _isSwitching;

    /// <summary>What was said last about switching for a game, so that it goes away once that works again.</summary>
    private string? _gameMessage;
    private ProfileSource? _opened;
    private IReadOnlyList<ProfileEntry> _entries = [];

    public MainViewModel(KeyboardConnector keyboard, ProfileSaver saver, SettingsSaver settingsSaver, ProfileListSaver listSaver, BackupStore store, string oldBackupFolder, GameRulesStore gamesStore, StartWithWindows startup, Action<Action> runOnUiThread)
    {
        (GameRules rules, string? gamesProblem) = gamesStore.Load();
        _switcher = new AutoSwitcher(keyboard, listSaver) { Rules = rules };
        Games = new GamesViewModel(rules, gamesProblem, changed => UseGamesAsync(changed, gamesStore), startup);
        _keyboard = keyboard;
        _saver = saver;
        _settingsSaver = settingsSaver;
        _listSaver = listSaver;
        _store = store;
        Backups = new BackupsViewModel(store, oldBackupFolder);
        Viewer.Edited += (_, _) => ShowEdits();
        Settings.Edited += (_, _) => ShowEdits();
        Viewer.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ProfileViewModel.LayoutIndex))
            {
                OnLayoutChosen();
            }
        };
        keyboard.DevicesChanged += (_, _) => runOnUiThread(() => _ = RefreshIfPresenceChangedAsync());
    }

    public ProfileViewModel Viewer { get; } = new();

    public SettingsViewModel Settings { get; } = new();

    /// <summary>Whether the settings of the whole keyboard are on show instead of a profile.</summary>
    [ObservableProperty]
    public partial bool IsSettingsShown { get; set; }

    [ObservableProperty]
    public partial bool HasSettings { get; private set; }

    /// <summary>How many settings are unsaved, or why they can't be saved to the keyboard.</summary>
    [ObservableProperty]
    public partial string SettingsNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanSaveSettings { get; private set; }

    public BackupsViewModel Backups { get; }

    /// <summary>The games that get their own profile.</summary>
    public GamesViewModel Games { get; }

    /// <summary>Whether it matters which program is in front.</summary>
    public bool IsWatchingGames => _switcher.IsWatching;

    /// <summary>The profiles of the opened backup, or else of the keyboard.</summary>
    public ObservableCollection<ProfileItem> Profiles { get; } = [];

    [ObservableProperty]
    public partial int SelectedIndex { get; set; } = -1;

    /// <summary>Whether the selected profile could be made the one in use.</summary>
    [ObservableProperty]
    public partial bool CanUseProfile { get; private set; }

    [ObservableProperty]
    public partial bool CanMoveUp { get; private set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; private set; }

    [ObservableProperty]
    public partial string SourceTitle { get; private set; } = "Profiles";

    [ObservableProperty]
    public partial string SourceDetail { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsBackupOpen { get; private set; }

    /// <summary>True when the keyboard or backup doesn't say which layout it has.</summary>
    [ObservableProperty]
    public partial bool IsLayoutUnknown { get; private set; }

    [ObservableProperty]
    public partial bool CanChooseLayout { get; private set; }

    /// <summary>How many changes are unsaved, or why they can't be saved to the keyboard.</summary>
    [ObservableProperty]
    public partial string SaveNote { get; private set; } = "";

    [ObservableProperty]
    public partial bool CanSaveToKeyboard { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackUpCommand), nameof(RefreshCommand))]
    public partial bool IsSaving { get; private set; }

    /// <summary>About a save that was cut off, or an empty text.</summary>
    [ObservableProperty]
    public partial string UnfinishedText { get; private set; } = "";

    /// <summary>About a profile with too many lighting layers, or what to do after replacing one, or an empty text.</summary>
    [ObservableProperty]
    public partial string LayerNote { get; private set; } = "";

    [ObservableProperty]
    public partial string LayerNoteTitle { get; private set; } = "";

    /// <summary>Why a backup couldn't be opened, or an empty text.</summary>
    [ObservableProperty]
    public partial string OpenError { get; private set; } = "";

    /// <summary>Why a profile file couldn't be opened or saved, or an empty text.</summary>
    [ObservableProperty]
    public partial string FileError { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackUpCommand))]
    public partial ConnectionState State { get; private set; }

    [ObservableProperty]
    public partial string StatusTitle { get; private set; } = "Connecting…";

    [ObservableProperty]
    public partial string StatusDetail { get; private set; } = "";

    [ObservableProperty]
    public partial string FirmwareVersion { get; private set; } = "–";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    public partial bool IsBackingUp { get; private set; }

    [ObservableProperty]
    public partial double BackupPercent { get; private set; }

    [ObservableProperty]
    public partial string BackupStep { get; private set; } = "";

    [ObservableProperty]
    public partial BackupOutcome Outcome { get; private set; }

    [ObservableProperty]
    public partial string OutcomeTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string OutcomeDetail { get; private set; } = "";

    /// <summary>True when replies suggest that another program is talking to the keyboard.</summary>
    [ObservableProperty]
    public partial bool HasConflict { get; private set; }

    public bool HasUnsavedChanges => HasUnsavedBackupChanges || (_onKeyboard ?? _lastOnKeyboard)?.HasUnsavedChanges == true;

    /// <summary>True when opening another backup, or closing this one, would lose something.</summary>
    public bool HasUnsavedBackupChanges => _opened?.HasUnsavedChanges == true;

    /// <summary>True when any save may freeze the keyboard. A profile that isn't in use now may have been before.</summary>
    public bool MayFreeze => _mayHaveLeftover || _onKeyboard?.Entries.Any(entry => LightingLimits.HasTooManyLayers(entry.Profile)) == true;

    private ProfileSource? Current => _opened ?? _onKeyboard;

    private ushort? SelectedId => SelectedIndex >= 0 && SelectedIndex < _entries.Count ? _entries[SelectedIndex].FileId : null;

    private bool CanBackUp => State == ConnectionState.Connected && !IsSaving;

    /// <summary>A refresh that waited for a save would reach a keyboard that froze during it, before the person can unplug it.</summary>
    private bool CanRefresh => !IsSaving && !IsBackingUp;

    [RelayCommand]
    private void CloseResult() => Outcome = BackupOutcome.None;

    [RelayCommand]
    private void CloseOpenError() => OpenError = "";

    [RelayCommand]
    private void CloseFileError() => FileError = "";

    /// <summary>Waits for a save to end, so that it is known whether its changes were saved.</summary>
    public async Task WaitForSaveAsync()
    {
        if (IsSaving)
        {
            await _keyboardLock.WaitAsync();
            _keyboardLock.Release();
        }
    }

    /// <summary>
    /// Shows which profile the keyboard uses now, because it can be changed with its own keys. Only one setting is read, and nothing after a
    /// failure until the next refresh.
    /// </summary>
    public async Task FollowActiveProfileAsync()
    {
        if (State != ConnectionState.Connected || !_canFollow || IsSaving || IsBackingUp || _onKeyboard is not { } source || !_keyboardLock.Wait(0))
        {
            return;
        }

        try
        {
            int? active = await Task.Run(() => KeyboardInfo.ReadActiveProfile(_keyboard));
            if (active != source.Settings.ActiveProfile && source == _onKeyboard)
            {
                source.SwitchTo(active);
                ShowEdits();
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            _canFollow = false;
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
            }
        }
        finally
        {
            _keyboardLock.Release();
        }
    }

    /// <summary>
    /// Tells which program is in front, about twice a second while <see cref="IsWatchingGames"/>. When a game on the person's list came or went, the keyboard gets
    /// the profile for it. That waits for a save, and nothing is sent after a failure until the next refresh.
    /// </summary>
    public async Task SwitchForGameAsync(string? program)
    {
        if (_isSwitching || !_switcher.See(program, Stopwatch.GetElapsedTime(0)) || State != ConnectionState.Connected || !_canFollow || MayFreeze || IsSaving || IsBackingUp
            || _onKeyboard is not { } source || source.StoredFileOf(FileReferences.ProfileListId) is not { } list || !_keyboardLock.Wait(0))
        {
            return;
        }

        _isSwitching = true;
        try
        {
            AutoSwitch done = await Task.Run(() => _switcher.Switch(list));
            if (source == _onKeyboard)
            {
                ShowSwitch(done, source, list);
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            _canFollow = false;
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
            }

            SayAboutGame("Not switched for a game", $"{e.Message} Refresh to go on.", BackupOutcome.Failed);
        }
        finally
        {
            _isSwitching = false;
            _keyboardLock.Release();
        }
    }

    private void ShowSwitch(AutoSwitch done, ProfileSource source, byte[] list)
    {
        if (done is { Change.UsedId: { } used, Result: { Outcome: ListOutcome.Done, IsModeUncertain: false, Problem: null } })
        {
            source.SwitchTo(FileReferences.ProfileIds(list).ToList().IndexOf(used)); // nothing else changed
            ShowEdits();
        }

        if (done.Problem is null && done.Result?.IsModeUncertain != true)
        {
            if (_gameMessage is not null && OutcomeDetail == _gameMessage)
            {
                Outcome = BackupOutcome.None;
            }

            _gameMessage = null;
            return;
        }

        if (done.Result is not { } result || done.Change?.UsedId is not { } id)
        {
            SayAboutGame($"Not switched for {done.Game?.Name}", done.Problem!, BackupOutcome.SavedWithProblems);
            return;
        }

        string name = source.Entries.FirstOrDefault(entry => entry.FileId == id)?.Profile?.Name ?? "its profile";
        if (result.IsFrozen)
        {
            ShowStuck();
        }

        _canFollow &= result is { Outcome: ListOutcome.NotChanged, IsModeUncertain: false }; // otherwise it is better to read everything again
        (string title, string detail, BackupOutcome outcome) = SaveMessages.For(result, name, done.Change);
        SayAboutGame(done.Game is { } game && !result.IsDone ? $"{title} for {game.Name}" : title, detail, outcome);
        if (result.IsFrozen || result.IsModeUncertain)
        {
            (_unplugMessage, _isUnplugDone) = (OutcomeDetail, result.IsFrozen);
        }
    }

    private void SayAboutGame(string title, string detail, BackupOutcome outcome)
    {
        Outcome = BackupOutcome.None;
        (OutcomeTitle, OutcomeDetail, Outcome) = (title, detail, outcome);
        _gameMessage = detail;
    }

    /// <summary>Gets the list ready to be shown.</summary>
    public Task LoadGamesAsync()
    {
        IReadOnlyList<ProfileEntry> entries = (_onKeyboard ?? _lastOnKeyboard)?.Entries ?? [];
        string paused = _switcher.Problem ?? (State != ConnectionState.Connected ? "The keyboard is not connected."
            : MayFreeze ? "A profile has more lighting layers than the keyboard can clear. Follow the note about it first."
            : !_canFollow ? "The keyboard did not answer as expected. Refresh to go on." : "");
        return Games.LoadAsync([.. entries.Select((entry, i) => new ProfileChoice(entry.FileId, entry.Profile?.Name ?? $"Profile {i + 1}"))], paused);
    }

    /// <summary>The list counts even when it can't be kept: a line that was removed must not switch any more.</summary>
    private async Task<string> UseGamesAsync(GameRules rules, GameRulesStore store)
    {
        await _keyboardLock.WaitAsync(); // a switch may be under way
        try
        {
            _switcher.Rules = rules;
        }
        finally
        {
            _keyboardLock.Release();
        }

        try
        {
            await Task.Run(() => store.Save(rules));
            return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"The list counts until the app is closed, but could not be saved. {e.Message}";
        }
    }

    /// <summary>Stops a running backup and waits until its session with the keyboard has ended.</summary>
    public async Task StopAsync()
    {
        BackUpCancelCommand.Execute(null);
        _stopping.Cancel();
        await _keyboardLock.WaitAsync();
    }

    /// <summary>Shows a saved backup instead of the keyboard, until it is closed.</summary>
    public async Task OpenBackupAsync(string path)
    {
        OpenError = "";
        try
        {
            _opened = await Task.Run(() =>
            {
                Backup backup = Backup.Parse(File.ReadAllText(path));
                string saved = $"{Path.GetFileName(path)}\nSaved {backup.CreatedAt.ToLocalTime():f}";
                string problems = backup.Problems.Count == 0 ? "" : $"\nProblems while it was saved: {backup.Problems.Count}";
                return new ProfileSource(backup.Files, KeyboardSettings.Read(backup.Properties), StoredSettings.Read(backup.Properties, backup.Files), backup.FirmwareVersion, saved + problems);
            });
            ShowSource(keepSelection: false);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            OpenError = e.Message;
        }
    }

    /// <summary>Puts the settings in a profile file into the selected profile. They still have to be saved.</summary>
    public async Task OpenProfileFileAsync(string path)
    {
        try
        {
            string text = await Task.Run(() => File.ReadAllText(path));
            ProfileDocument? document = CorsairProfile.IsCorsairFile(text) ? null : ProfileDocument.Parse(text);
            Viewer.Change(edits => edits.Open(document ?? CorsairProfile.Read(text, edits.Original)));
            FileError = "";
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            FileError = e.Message;
        }
    }

    public async Task SaveProfileFileAsync(string path)
    {
        if (Viewer.Edits is not { } edits)
        {
            return;
        }

        try
        {
            bool isCorsair = Path.GetExtension(path).Equals(".cprofile", StringComparison.OrdinalIgnoreCase);
            string json = !isCorsair ? edits.ToFile()
                : (_opened ?? _onKeyboard)?.FirmwareVersion is { } firmware ? edits.ToCorsairFile(firmware)
                : throw new InvalidDataException("A Corsair profile file needs the keyboard's firmware version, and that is not known.");
            await Task.Run(() => File.WriteAllText(path, json));
            edits.MarkSavedToFile();
            FileError = "";
            OutcomeTitle = isCorsair ? "Corsair profile file saved" : "Profile file saved";
            OutcomeDetail = SaveMessages.Shorten(path);
            Outcome = BackupOutcome.Saved;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            FileError = e.Message;
        }
    }

    /// <summary>Takes settings from a settings file, a Game Mode file or a backup. They still have to be saved.</summary>
    public async Task OpenSettingsFileAsync(string path)
    {
        try
        {
            string text = await Task.Run(() => File.ReadAllText(path));
            if (SettingsEdits.FormatOf(text) == Backup.FileFormat)
            {
                Backup backup = Backup.Parse(text);
                StoredSettings stored = StoredSettings.Read(backup.Properties, backup.Files);
                BoardSettings? board = stored.Board is { } read ? read with { Brightness = (int)Math.Round(read.Brightness!.Value / 10.0, MidpointRounding.AwayFromZero) * 10 } : null;
                Settings.Apply(edits => edits.Take(board, stored.Game));
            }
            else
            {
                Settings.Apply(edits => edits.Open(text));
            }

            FileError = "";
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            FileError = e.Message;
        }
    }

    public async Task SaveSettingsFileAsync(string path, bool isGameMode)
    {
        if (Settings.Edits is not { } edits || (isGameMode ? edits.Game?.ToJson() : edits.Board?.ToJson()) is not { } json)
        {
            return;
        }

        try
        {
            await Task.Run(() => File.WriteAllText(path, json));
            if (isGameMode)
            {
                edits.MarkGameSavedToFile();
            }
            else
            {
                edits.MarkBoardSavedToFile();
            }

            FileError = "";
            (OutcomeTitle, OutcomeDetail, Outcome) = (isGameMode ? "Game Mode file saved" : "Settings file saved", SaveMessages.Shorten(path), BackupOutcome.Saved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            FileError = e.Message;
        }
    }

    /// <summary>Saves the settings that the person has just agreed to. Only the page calls this, after asking.</summary>
    public async Task SaveSettingsAsync(SettingsApproval approval)
    {
        if (_opened is not null || Settings.Edits?.Original != approval.Before || State != ConnectionState.Connected || IsSaving)
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = ("Not saved", "The keyboard changed meanwhile. Nothing was changed on the keyboard. Try again.", BackupOutcome.Failed);
            return;
        }

        await _keyboardLock.WaitAsync();
        SettingsResult result;
        try
        {
            Outcome = BackupOutcome.None;
            BackupPercent = 0;
            BackupStep = "Saving";
            IsSaving = Viewer.IsBusy = true;
            ShowEdits();
            IReadOnlyDictionary<ushort, byte[]>? known = _onKeyboard?.Files;
            var progress = new Progress<BackupProgress>(p =>
            {
                ShowProgress(p);
                BackupStep = p.Fraction >= 1 ? "Saving the settings" : $"Backup first: {BackupStep.ToLowerInvariant()}";
            });
            result = await Task.Run(() => _settingsSaver.Save(approval, progress, known));
            await PruneBackupsAsync();
            if (result.Outcome == SettingsOutcome.Saved)
            {
                _onKeyboard?.ForgetSettings();
            }
        }
        finally
        {
            IsSaving = Viewer.IsBusy = false;
            _keyboardLock.Release();
        }

        _isUnplugDone = false; // unplugging it earlier doesn't count
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else if (result.MayRestart)
        {
            await RefreshAfterRestartAsync();
        }
        else
        {
            await RefreshCommand.ExecuteAsync(null);
        }

        (OutcomeTitle, OutcomeDetail, Outcome) = SaveMessages.For(result);
        if (result.MayRestart && approval.Board?.PollingRate is { } wanted && (State != ConnectionState.Connected || _onKeyboard?.SettingsEdits.Original.Board?.PollingRate != wanted))
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = State == ConnectionState.Connected
                ? ("The polling rate did not change", $"The other settings were saved.\n{OutcomeDetail}", BackupOutcome.SavedWithProblems)
                : ("Check the polling rate", "The keyboard restarted for its new polling rate and did not come back. Unplug it and plug it in again to see whether it was saved.", BackupOutcome.SavedWithProblems);
        }

        (_unplugMessage, _isUnplugDone) = (result.IsFrozen || result.IsModeUncertain ? OutcomeDetail : null, result.IsFrozen || State == ConnectionState.NotConnected);
    }

    /// <summary>The keyboard can take some seconds to come back.</summary>
    private async Task RefreshAfterRestartAsync()
    {
        const int Tries = 20;
        await Task.Delay(1500);
        for (int i = 0; i < Tries; i++)
        {
            await RefreshCommand.ExecuteAsync(null);
            if (State == ConnectionState.Connected)
            {
                return;
            }

            await Task.Delay(500);
        }
    }

    /// <summary>What saving the selected profile would write, or null when it can't be saved. The page shows it and asks.</summary>
    public PlannedSave? PlanSave()
    {
        if (_opened is not null || SelectedId is not { } id || Viewer.Edits is not { } edits || !CanSaveToKeyboard)
        {
            return null;
        }

        try
        {
            return new PlannedSave(id, edits.Original.Raw, edits.Original, edits.Build());
        }
        catch (InvalidDataException e)
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = ("Not saved", $"{e.Message} Nothing was changed on the keyboard.", BackupOutcome.Failed);
            return null;
        }
    }

    /// <summary>Saves to the keyboard what the person has just agreed to. Only the page calls this, after asking.</summary>
    public async Task SaveToKeyboardAsync(SaveApproval approval)
    {
        ushort id = approval.ProfileId;
        if (_opened is not null || SelectedId != id || State != ConnectionState.Connected || IsSaving)
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = ("Not saved", "The keyboard or the profile on show changed meanwhile. Nothing was changed on the keyboard. Try again.", BackupOutcome.Failed);
            return;
        }

        await _keyboardLock.WaitAsync();
        SaveResult result;
        try
        {
            Outcome = BackupOutcome.None;
            BackupPercent = 0;
            BackupStep = "Saving";
            IsSaving = Viewer.IsBusy = true;
            ShowEdits();
            IReadOnlyDictionary<ushort, byte[]>? known = _onKeyboard?.Files;
            var progress = new Progress<BackupProgress>(p =>
            {
                ShowProgress(p);
                BackupStep = p.Fraction >= 1 ? "Saving the profile" : $"Backup first: {BackupStep.ToLowerInvariant()}";
            });
            result = await Task.Run(() => _saver.Save(approval, progress, known));
            await PruneBackupsAsync();
            if (result.IsSaved)
            {
                _onKeyboard?.Forget(id);
            }
        }
        finally
        {
            IsSaving = Viewer.IsBusy = false;
            _keyboardLock.Release();
        }

        _isUnplugDone = false; // unplugging it earlier doesn't count
        _mayHaveLeftover |= approval.IsFreezeAccepted && result.Outcome != SaveOutcome.NothingWritten;
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = SaveMessages.For(result, approval.Wanted.Name); // it need not wait for the refresh
            await RefreshCommand.ExecuteAsync(null);
        }

        (OutcomeTitle, OutcomeDetail, Outcome) = SaveMessages.For(result, approval.Wanted.Name);
        (_unplugMessage, _isUnplugDone) = (result.IsFrozen || result.IsModeUncertain ? OutcomeDetail : null, result.IsFrozen || State == ConnectionState.NotConnected);
    }

    /// <summary>Plans a new profile, a copy of the one on show, or deleting it.</summary>
    public PlannedListChange PlanListChange(ListChangeKind kind)
    {
        string title = kind switch
        {
            ListChangeKind.New => "Create a new profile?",
            ListChangeKind.Copy => "Copy this profile?",
            ListChangeKind.Use => $"Use “{Selected()}” now?",
            ListChangeKind.MoveUp => $"Move “{Selected()}” up?",
            ListChangeKind.MoveDown => $"Move “{Selected()}” down?",
            _ => $"Delete “{Selected()}” from the keyboard?",
        };
        if (State != ConnectionState.Connected || IsSaving || _onKeyboard is not { } source || source.StoredFileOf(FileReferences.ProfileListId) is not { } list || SelectedId is not { } id)
        {
            return Refused("Connect the keyboard and choose a profile first.");
        }

        if (kind is ListChangeKind.Use or ListChangeKind.MoveUp or ListChangeKind.MoveDown)
        {
            int place = SelectedIndex + (kind == ListChangeKind.MoveUp ? -1 : 1);
            if (_opened is not null)
            {
                return Refused("Only profiles on the keyboard can be used or moved.");
            }

            if (kind != ListChangeKind.Use && (place < 0 || place >= _entries.Count))
            {
                return Refused("There is no other place for this profile.");
            }

            ProfileListChange change = kind == ListChangeKind.Use ? ProfileListChange.Use(list, id) : ProfileListChange.Move(list, id, place);
            return _listSaver.ProblemOf(change) is { } locked ? Refused(locked) : new PlannedListChange(title, null, change, Selected(), kind == ListChangeKind.Use
                ? [new Detail("Now in use", source.Settings.ActiveProfile is { } now && now < _entries.Count ? NameOf(_entries, now) : "Unknown"), new Detail("Afterwards", Selected())]
                : [new Detail(Selected(), $"{KeysFor(SelectedIndex)} → {KeysFor(place)}"), new Detail(NameOf(_entries, place), $"{KeysFor(place)} → {KeysFor(SelectedIndex)}")]);
        }

        if (kind == ListChangeKind.Delete)
        {
            if (_opened is not null || source.StoredFileOf(id) is not { } file)
            {
                return Refused("Only profiles on the keyboard can be deleted.");
            }

            string name = Selected();
            return ProfileListSaver.DeleteProblem(SelectedIndex, _entries.Count, source.Settings.ActiveProfile) is { } reason ? Refused(reason) : _listSaver.ProblemOf(ProfileListChange.Delete(list, id, file)) is { } notNow ? Refused(notNow) : new PlannedListChange(
                title, null, ProfileListChange.Delete(list, id, file), name,
                [new Detail("Deleted", name), new Detail("Afterwards", "Profiles below it move up one place. To bring it back, open the backup and choose “Copy to a new profile”.")]);
        }

        if (source.Entries.Count >= ProfileListSaver.MaxProfiles)
        {
            return Refused($"The keyboard has room for {ProfileListSaver.MaxProfiles} profiles, and has them all. Delete one first.");
        }

        if (Viewer.Edits is not { } edits || !(_opened ?? source).IsEditable(id))
        {
            return Refused("This profile can't be read, so nothing can be made from it. Choose another one.");
        }

        try
        {
            string[] names = [.. Enumerable.Range(0, source.Entries.Count).Select(i => NameOf(source.Entries, i))];
            StoredProfile original = edits.Original;
            bool isCopy = kind == ListChangeKind.Copy;
            string name = NewProfiles.FreeName(isCopy ? original.Name : $"Profile {names.Length + 1}", names);
            StoredProfile created = isCopy ? NewProfiles.Copy(original, name) : NewProfiles.Plain(original, name);
            if (_listSaver.ProblemOf(created) is { } notYet)
            {
                return Refused(notYet);
            }

            return new PlannedListChange(title, null, ProfileListChange.Create(list, created), name,
            [
                new Detail("New profile", $"{name}, in place {names.Length + 1}"),
                new Detail("Contents", !isCopy ? "Standard keys and press distances, with a moving rainbow"
                    : edits.IsChanged ? $"The same as “{original.Name}”, without the changes that aren't saved" : $"The same as “{original.Name}”"),
            ]);
        }
        catch (InvalidDataException e)
        {
            return Refused(e.Message);
        }

        PlannedListChange Refused(string reason) => new(title, reason, null, "", []);

        string Selected() => SelectedId is null ? "" : NameOf(_entries, SelectedIndex);

        static string KeysFor(int index) => $"Fn+{"QWERT"[index]}";

        static string NameOf(IReadOnlyList<ProfileEntry> entries, int index) => entries[index].Profile?.Name ?? $"Profile {index + 1}";
    }

    /// <summary>Creates, deletes, moves or uses the profile that the person has just agreed to. Only the page calls this, after asking.</summary>
    public async Task SaveListAsync(ListApproval approval, string name)
    {
        if (State != ConnectionState.Connected || IsSaving)
        {
            (OutcomeTitle, OutcomeDetail, Outcome) = ("Not changed", "The keyboard changed meanwhile. It still has the same profiles. Try again.", BackupOutcome.Failed);
            return;
        }

        bool isDeleted = approval.Change.DeletedId is not null, isCreated = approval.Change.NewProfile is not null;
        string working = isDeleted ? "Deleting the profile" : isCreated ? "Creating the profile" : approval.Change.UsedId is not null ? "Switching to the profile" : "Moving the profile";
        int place = SelectedIndex;
        await _keyboardLock.WaitAsync();
        ListResult result;
        try
        {
            Outcome = BackupOutcome.None;
            BackupPercent = 0;
            BackupStep = "Saving";
            IsSaving = Viewer.IsBusy = true;
            ShowEdits();
            IReadOnlyDictionary<ushort, byte[]>? known = _onKeyboard?.Files;
            var progress = new Progress<BackupProgress>(p =>
            {
                ShowProgress(p);
                BackupStep = p.Fraction >= 1 ? working : $"Backup first: {BackupStep.ToLowerInvariant()}";
            });
            result = await Task.Run(() => _listSaver.Save(approval, progress, known));
            await PruneBackupsAsync();
        }
        finally
        {
            IsSaving = Viewer.IsBusy = false;
            _keyboardLock.Release();
        }

        _isUnplugDone = false; // unplugging it earlier doesn't count
        if (result.IsFrozen)
        {
            ShowStuck();
        }
        else if (result is { Outcome: ListOutcome.Done, IsModeUncertain: false, Problem: null } && approval.Change.UsedId is { } used && _onKeyboard is { } source)
        {
            source.SwitchTo(FileReferences.ProfileIds(approval.Change.List).ToList().IndexOf(used)); // nothing else changed
            ShowEdits();
        }
        else
        {
            if (result.IsDone && approval.Change.DeletedId is { } deleted)
            {
                await Games.ForgetProfileAsync(deleted); // its number may be given to a new profile
            }

            await RefreshCommand.ExecuteAsync(null);
            if (result.IsDone && (isDeleted || isCreated) && _opened is null && _entries.Count > 0)
            {
                SelectedIndex = isDeleted ? Math.Clamp(place - 1, 0, _entries.Count - 1) : _entries.Count - 1;
            }
        }

        (OutcomeTitle, OutcomeDetail, Outcome) = SaveMessages.For(result, name, approval.Change);
        (_unplugMessage, _isUnplugDone) = (result.IsFrozen || result.IsModeUncertain ? OutcomeDetail : null, result.IsFrozen || State == ConnectionState.NotConnected);
    }

    /// <summary>
    /// Plans to save the version from before a save that was cut off. It goes into the editor first, unless the stored profile is so damaged
    /// that it can only be replaced as a whole. Null when that isn't possible, or when the keyboard already has the old version.
    /// </summary>
    public async Task<PlannedSave?> PlanOldVersionAsync()
    {
        if (_opened is not null || IsSaving || SelectedId is not { } id || _saver.Unfinished.Find(id) is not { } unfinished)
        {
            return null;
        }

        try
        {
            StoredProfile old = await Task.Run(() =>
            {
                Backup backup = Backup.Parse(File.ReadAllText(unfinished.BackupPath));
                return StoredProfile.ReadAll(backup.Files, KeyboardSettings.Read(backup.Properties).IsIso ?? true).FirstOrDefault(p => p.Id == id).Profile
                    ?? throw new InvalidDataException("The backup does not have this profile in a form that can be edited.");
            });
            FileError = "";
            if (SelectedId != id || IsSaving || State != ConnectionState.Connected || _onKeyboard is not { } source)
            {
                return null; // something else happened meanwhile
            }

            if (!source.IsEditable(id))
            {
                return source.StoredFileOf(id) is { } stored ? new PlannedSave(id, stored, null, old) : null;
            }

            ProfileDocument document = old.Document;
            Viewer.Change(edits => edits.Open(document));
            if (Viewer.EditProblem.Length > 0)
            {
                return null; // the page shows why
            }

            if (Viewer.Edits is { IsChanged: false })
            {
                KeepCurrent(); // the old version is what the keyboard has
                return null;
            }

            return PlanSave();
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            FileError = e.Message;
            return null;
        }
    }

    [RelayCommand]
    private void KeepCurrent()
    {
        if (!IsSaving && SelectedId is { } id)
        {
            _saver.Unfinished.Clear(id);
            ShowEdits();
        }
    }

    partial void OnSelectedIndexChanged(int value)
    {
        if (!_isShowingSource && value >= 0)
        {
            IsSettingsShown = false; // the person chose a profile
        }

        ProfileEntry? entry = value >= 0 && value < _entries.Count ? _entries[value] : null;
        Viewer.Show(entry, entry is null ? null : Current?.EditsOf(entry.FileId), entry?.Profile is null ? null : Current?.ProblemOf(entry.FileId));
        ShowEdits();
    }

    private void OnLayoutChosen()
    {
        if (IsLayoutUnknown && Current is { HasChanges: false } source)
        {
            source.ReadEditable(Viewer.LayoutIndex == 0);
            OnSelectedIndexChanged(SelectedIndex);
        }
    }

    /// <summary>Updates everything that depends on unsaved changes.</summary>
    private void ShowEdits()
    {
        ShowSettingsNote();
        int? active = Current?.Settings.ActiveProfile;
        for (int i = 0; i < Profiles.Count && i < _entries.Count; i++)
        {
            ProfileEdits? edits = Current?.EditsOf(_entries[i].FileId);
            Profiles[i].Name = edits?.Preview.Name ?? _entries[i].Profile?.Name ?? $"Profile {i + 1}";
            Profiles[i].Note = _entries[i].Profile is null ? "Can't be read"
                : string.Join(", ", (string[])[.. i == active ? ["Active"] : (string[])[], .. edits?.IsChanged == true ? ["Edited"] : (string[])[],
                    .. _opened is null && _saver.Unfinished.Find(_entries[i].FileId) is not null ? ["Save cut off"] : (string[])[]]);
        }

        bool isOnKeyboard = _opened is null && SelectedId is not null && State == ConnectionState.Connected && !IsSaving;
        CanUseProfile = isOnKeyboard && SelectedIndex != active;
        CanMoveUp = isOnKeyboard && SelectedIndex > 0;
        CanMoveDown = isOnKeyboard && SelectedIndex < _entries.Count - 1;
        CanChooseLayout = Current?.HasChanges == false;
        ProfileEdits? shown = Viewer.Edits;
        bool hasSomethingToSave = shown is not null && (shown.IsChanged || shown.Original.HasStandInDistances);
        string? blocked = _opened is not null ? "This profile is from a backup. Changes can be saved to a file."
            : State == ConnectionState.Connected && FirmwareVersion != KeyboardInfo.ExaminedFirmware
                ? $"This app only saves to keyboards with firmware {KeyboardInfo.ExaminedFirmware}. Changes can be saved to a file."
            : shown?.LightingProblem ?? (IsAnotherInUseTooFull() ? LightingLimits.ProfileInUseProblem : null)
                ?? (shown is null ? null : _saver.ProblemOf(shown.Original.Document, shown.Document));
        CanSaveToKeyboard = hasSomethingToSave && blocked is null && State == ConnectionState.Connected && !IsSaving;
        int changes = Viewer.Changes.Count;
        SaveNote = shown is null ? "" : string.Join(" ", (string[])
        [
            .. !shown.IsChanged ? [] : (string[])[changes == 1 ? "1 change not saved." : $"{changes} changes not saved."],
            .. blocked is null || (!shown.IsChanged && _opened is null) ? [] : (string[])[blocked],
        ]);
        UnfinishedText = _opened is null && SelectedId is { } id && _saver.Unfinished.Find(id) is { } unfinished
            ? $"The save on {unfinished.StartedAt.ToLocalTime():f} was cut off, so the keyboard may have the old version or the new one. The old one is in the backup from before it."
            : "";
        ShowLayerNote();
    }

    private void ShowSettingsNote()
    {
        SettingsEdits? edits = Settings.Edits;
        string? blocked = _opened is not null ? "These settings are from a backup. Changes can be saved to a file."
            : State == ConnectionState.Connected && FirmwareVersion != KeyboardInfo.ExaminedFirmware
                ? $"This app only saves to keyboards with firmware {KeyboardInfo.ExaminedFirmware}. Changes can be saved to a file." : null;
        if (blocked is null && edits is not null)
        {
            try
            {
                blocked = _settingsSaver.ProblemOf(edits.Plan());
            }
            catch (InvalidDataException e)
            {
                blocked = e.Message;
            }
        }

        bool isChanged = edits?.IsChanged == true;
        CanSaveSettings = isChanged && blocked is null && State == ConnectionState.Connected && !IsSaving;
        int changes = isChanged ? edits!.Changes().Count : 0;
        SettingsNote = string.Join(" ", (string[])
        [
            .. !isChanged ? [] : (string[])[changes == 1 ? "1 change not saved." : $"{changes} changes not saved."],
            .. blocked is null || (!isChanged && _opened is null) ? [] : (string[])[blocked],
        ]);
    }

    /// <summary>The end of every save makes the keyboard load the profile in use.</summary>
    private bool IsAnotherInUseTooFull() => _onKeyboard is { } source
        && source.Entries.Where((entry, i) => entry.FileId != SelectedId && (source.Settings.ActiveProfile ?? i) == i).Any(entry => LightingLimits.HasTooManyLayers(entry.Profile));

    private void ShowLayerNote()
    {
        Profile? stored = _opened is null && SelectedId is not null ? _entries[SelectedIndex].Profile : null;
        (LayerNoteTitle, LayerNote) = LightingLimits.HasTooManyLayers(stored)
            ? ($"This profile has {stored!.Lighting.Value!.Layers.Count} lighting layers",
                $"The keyboard can only clear {LightingLimits.MaxLayers}, so it may freeze at the next save or when you change profiles. Save this profile with {LightingLimits.MaxLayers} colours and effects or fewer. Then unplug the keyboard and plug it in again.")
            : _opened is null && _mayHaveLeftover
                ? ("Unplug the keyboard and plug it in again", "This clears a lighting layer that the old version of a profile may have left running. Until then the keyboard may still freeze.")
                : ("", "");
    }

    [RelayCommand]
    private void CloseBackup()
    {
        _opened = null;
        OpenError = "";
        ShowSource(keepSelection: false);
    }

    private void ShowSource(bool keepSelection)
    {
        ProfileSource? source = Current;
        int? active = source?.Settings.ActiveProfile;
        ushort? selected = keepSelection ? SelectedId : null;
        IsBackupOpen = _opened is not null;
        SourceTitle = IsBackupOpen ? "Profiles in a backup" : "Profiles";
        SourceDetail = source?.Detail ?? "";
        HasSettings = source is not null;
        IsSettingsShown &= HasSettings;
        Settings.Show(source?.SettingsEdits);

        _isShowingSource = true;
        SelectedIndex = -1;
        Profiles.Clear();
        _entries = source?.Entries ?? [];
        foreach (ProfileEntry _ in _entries)
        {
            Profiles.Add(new ProfileItem());
        }

        IsLayoutUnknown = source is not null && source.Settings.IsIso is null;
        if (IsLayoutUnknown && !source!.HasChanges)
        {
            source.ReadEditable(Viewer.LayoutIndex == 0);
        }

        ShowEdits();

        if (source?.Settings.IsIso is { } isIso)
        {
            Viewer.LayoutIndex = isIso ? 0 : 1;
        }

        int index = _entries.ToList().FindIndex(entry => entry.FileId == selected);
        SelectedIndex = index >= 0 ? index : _entries.Count == 0 ? -1 : active is { } a && a < _entries.Count ? a : 0;
        _isShowingSource = false;
    }

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync() => ReadKeyboardAsync(isJustPluggedIn: false);

    /// <param name="isJustPluggedIn">Then it may need some seconds before it answers.</param>
    private async Task ReadKeyboardAsync(bool isJustPluggedIn)
    {
        await _keyboardLock.WaitAsync();
        try
        {
            State = ConnectionState.Connecting;
            StatusTitle = "Connecting…";
            StatusDetail = "";
            (KeyboardInfo info, ProfileSource source) = await Task.Run(() =>
            {
                KeyboardInfo read = isJustPluggedIn ? KeyboardInfo.ReadWhenReady(_keyboard, _stopping.Token) : ReadOnce();
                return (read, new ProfileSource(read.Files, read.Settings, read.Stored, read.FirmwareVersion, ""));
            });

            FirmwareVersion = info.FirmwareVersion ?? "Unknown";
            HasConflict = info.IgnoredReplies > 0;
            StatusTitle = "Connected";
            StatusDetail = info.DeviceName;
            State = ConnectionState.Connected;
            _canFollow = true;
            HideUnplugMessage();
            ShowKeyboardProfiles(source);
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            FirmwareVersion = "–";
            HasConflict = false;
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
                return;
            }

            bool isMissing = e is KeyboardNotFoundException;
            _isUnplugDone |= isMissing;
            StatusTitle = isMissing ? "Not connected" : "Couldn't read the keyboard";
            StatusDetail = isMissing ? "Plug in a Clipper Pro Mini 60 with its USB cable."
                : e is KeyboardTimeoutException ? "It did not answer. Refresh, or unplug it and plug it in again." : e.Message;
            State = isMissing ? ConnectionState.NotConnected : ConnectionState.Failed;
            ShowKeyboardProfiles(null);
        }
        finally
        {
            _keyboardLock.Release();
        }
    }

    private KeyboardInfo ReadOnce()
    {
        using KeyboardSession session = KeyboardSession.Start(_keyboard);
        return KeyboardInfo.Read(session);
    }

    [RelayCommand(CanExecute = nameof(CanBackUp), IncludeCancelCommand = true)]
    private async Task BackUpAsync(CancellationToken cancellation)
    {
        await _keyboardLock.WaitAsync();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (State != ConnectionState.Connected)
            {
                return; // it changed while this waited
            }

            Outcome = BackupOutcome.None;
            BackupPercent = 0;
            IsBackingUp = true;
            var progress = new Progress<BackupProgress>(ShowProgress);
            (Backup backup, string path, int ignoredReplies) = await Task.Run(() =>
            {
                using KeyboardSession session = KeyboardSession.Start(_keyboard);
                Backup result = BackupReader.Read(session, progress, cancellation);
                return (result, _store.AddByHand(result), session.IgnoredReplies);
            });

            HasConflict = ignoredReplies > 0;
            int problems = backup.Problems.Count;
            OutcomeTitle = problems switch
            {
                0 => "Backup saved",
                1 => "Backup saved with 1 problem",
                _ => $"Backup saved with {problems} problems",
            };
            OutcomeDetail = problems == 0 ? SaveMessages.Shorten(path) : $"{SaveMessages.Shorten(path)}\n{backup.Problems[0]}";
            Outcome = problems == 0 ? BackupOutcome.Saved : BackupOutcome.SavedWithProblems;
        }
        catch (OperationCanceledException)
        {
            // Only happens when quitting.
        }
        catch (Exception e) when (e is KeyboardException or IOException or UnauthorizedAccessException)
        {
            OutcomeTitle = "Backup failed";
            OutcomeDetail = $"{e.Message} Nothing was saved.";
            Outcome = BackupOutcome.Failed;
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
                (_unplugMessage, _isUnplugDone) = (OutcomeDetail, true);
            }
        }
        finally
        {
            IsBackingUp = false;
            _keyboardLock.Release();
        }

        // The keyboard may have been unplugged during the backup.
        await RefreshIfPresenceChangedAsync();
    }

    private Task PruneBackupsAsync() => Task.Run(() =>
    {
        try
        {
            _store.Prune();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then there are a few more until the next save.
        }
    });

    /// <summary>Called when the keyboard has answered. Another message may have replaced the one about unplugging by now.</summary>
    private void HideUnplugMessage()
    {
        if (!_isUnplugDone)
        {
            return;
        }

        _mayHaveLeftover = false;
        if (_unplugMessage is not null && OutcomeDetail == _unplugMessage)
        {
            Outcome = BackupOutcome.None;
        }

        _unplugMessage = null;
    }

    /// <summary>
    /// Nothing more is sent to a keyboard that stopped responding, until it is plugged in again or the person refreshes. The
    /// changes are kept for then.
    /// </summary>
    private void ShowStuck()
    {
        FirmwareVersion = "–";
        StatusTitle = "The keyboard is stuck";
        StatusDetail = "It stopped responding. Unplug it, plug it in again, then refresh.";
        State = ConnectionState.Failed;
        ShowKeyboardProfiles(null);
    }

    /// <summary>An opened backup stays on show when the keyboard is refreshed or unplugged.</summary>
    private void ShowKeyboardProfiles(ProfileSource? source)
    {
        bool isFirst = _onKeyboard is null;
        if (source is not null && (_onKeyboard ?? _lastOnKeyboard) is { } earlier)
        {
            source.TakeChangesFrom(earlier);
        }

        _lastOnKeyboard = _onKeyboard ?? _lastOnKeyboard;
        _onKeyboard = source;
        if (_opened is null)
        {
            ShowSource(keepSelection: !isFirst);
        }
    }

    private void ShowProgress(BackupProgress progress)
    {
        BackupPercent = progress.Fraction * 100;
        BackupStep = progress.Stage switch
        {
            BackupStage.Profiles => "Reading profiles",
            BackupStage.OtherFiles => "Looking for other files",
            BackupStage.Properties => "Reading settings",
            _ => "Checking that nothing changed",
        };
    }

    private async Task RefreshIfPresenceChangedAsync()
    {
        // Windows tells of each part of the keyboard, so this is called several times in a row. What comes during a look leads to another one.
        _mayPresenceDiffer = true;
        if (_isCheckingPresence)
        {
            return;
        }

        _isCheckingPresence = true;
        try
        {
            while (_mayPresenceDiffer)
            {
                while (State == ConnectionState.Connecting)
                {
                    await Task.Delay(200);
                }

                _mayPresenceDiffer = false;
                bool isPresent = await Task.Run(_keyboard.IsPresent);
                bool isShownAsPresent = State is ConnectionState.Connected or ConnectionState.Failed;
                if (isPresent != isShownAsPresent && State != ConnectionState.Connecting && !IsBackingUp && !IsSaving)
                {
                    await ReadKeyboardAsync(isJustPluggedIn: isPresent);
                }
            }
        }
        finally
        {
            _isCheckingPresence = false;
        }
    }
}
