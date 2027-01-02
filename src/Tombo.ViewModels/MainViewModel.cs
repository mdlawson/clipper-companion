using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tombo.Core;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>State and actions for the window and the tray icon. All members are used from the UI thread.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly KeyboardConnector _keyboard;
    private readonly ProfileSaver _saver;
    private readonly SettingsSaver _settingsSaver;
    private readonly ProfileListSaver _listSaver;
    private readonly BackupStore _store;
    private readonly UnplugReminder _unplug = new();
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Held by whatever talks to the keyboard.</summary>
    private readonly SemaphoreSlim _keyboardLock = new(1, 1);

    /// <summary>Null while the keyboard can't be read. Its unsaved changes are then in <see cref="_lastOnKeyboard"/>.</summary>
    private ProfileSource? _onKeyboard;
    private ProfileSource? _lastOnKeyboard;

    /// <summary>The backup on show, or null.</summary>
    private ProfileSource? _opened;
    private IReadOnlyList<ProfileEntry> _entries = [];
    private bool _isShowingSource;
    private bool _isCheckingPresence;
    private bool _mayPresenceDiffer;

    /// <summary>False after a failure, until the next refresh: then nothing is sent without the person.</summary>
    private bool _canFollow;

    public MainViewModel(KeyboardConnector keyboard, ProfileSaver saver, SettingsSaver settingsSaver, ProfileListSaver listSaver, BackupStore store, string oldBackupFolder, GameRulesStore gamesStore, IStartWithWindows startup, Func<IReadOnlyList<string>> runningPrograms, Action<Action> runOnUiThread, Func<IReadOnlyList<string>>? otherPrograms = null)
    {
        _otherPrograms = otherPrograms ?? (() => []);
        Viewer.Live.KeepFollowing = KeepFollowing;
        (GameRules rules, string? gamesProblem) = gamesStore.Load();
        _switcher = new AutoSwitcher(keyboard, listSaver) { Rules = rules };
        Games = new GamesViewModel(rules, gamesProblem, changed => UseGamesAsync(changed, gamesStore), startup, runningPrograms);
        _keyboard = keyboard;
        _saver = saver;
        _settingsSaver = settingsSaver;
        _listSaver = listSaver;
        _store = store;
        Files = new FilesViewModel(Viewer, Settings, Result, () => Current?.FirmwareVersion);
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

    /// <summary>What the last backup, save or change did.</summary>
    public ResultMessage Result { get; } = new();

    public FilesViewModel Files { get; }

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

    /// <summary>True when replies suggest that another program is talking to the keyboard.</summary>
    [ObservableProperty]
    public partial bool HasConflict { get; private set; }

    public bool HasUnsavedChanges => HasUnsavedBackupChanges || (_onKeyboard ?? _lastOnKeyboard)?.HasUnsavedChanges == true;

    /// <summary>True when opening another backup, or closing this one, would lose something.</summary>
    public bool HasUnsavedBackupChanges => _opened?.HasUnsavedChanges == true;

    /// <summary>True when any save may freeze the keyboard. A profile that isn't in use now may have been before.</summary>
    public bool MayFreeze => _unplug.MayHaveLeftover || _onKeyboard?.Entries.Any(entry => LightingLimits.HasTooManyLayers(entry.Profile)) == true;

    /// <summary>What to know before saving to a kind of keyboard that nobody tried this app on, or an empty text.</summary>
    public string UntriedModel => _onKeyboard is { Model: { } model } ? UntriedChanges.OfModel(model) : "";

    private ProfileSource? Current => _opened ?? _onKeyboard;

    private ushort? SelectedId => SelectedIndex >= 0 && SelectedIndex < _entries.Count ? _entries[SelectedIndex].FileId : null;

    private string? FirmwareProblem => State == ConnectionState.Connected && _onKeyboard?.Model is { } model && FirmwareVersion != model.Firmware
        ? $"This app only saves to keyboards with firmware {model.Firmware}. Changes can be saved to a file." : null;

    private bool CanBackUp => State == ConnectionState.Connected && !IsSaving;

    /// <summary>A refresh that waited for a save would reach a keyboard that froze during it, before the person can unplug it.</summary>
    private bool CanRefresh => !IsSaving && !IsBackingUp;

    [RelayCommand]
    private void CloseOpenError() => OpenError = "";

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

    /// <summary>Stops a running backup and waits until its session with the keyboard has ended.</summary>
    public async Task StopAsync()
    {
        BackUpCancelCommand.Execute(null);
        _stopping.Cancel();
        await TakeKeyboardAsync();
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
                return new ProfileSource(backup.Model, backup.Files, KeyboardSettings.Read(backup.Properties), StoredSettings.Read(backup.Properties, backup.Files, backup.Model), backup.FirmwareVersion, saved + problems);
            });
            ShowSource(keepSelection: false);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            OpenError = e.Message;
        }
    }

    [RelayCommand]
    private void KeepCurrent()
    {
        if (!IsSaving && SelectedId is { } id && _onKeyboard is { } source)
        {
            _saver.Unfinished.Clear(id, source.Model);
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
        Viewer.Controller.ShowMode(State == ConnectionState.Connected ? _onKeyboard?.SettingsEdits.Original.Board?.Controller : null);
        int? active = Current?.Settings.ActiveProfile;
        for (int i = 0; i < Profiles.Count && i < _entries.Count; i++)
        {
            ProfileEdits? edits = Current?.EditsOf(_entries[i].FileId);
            Profiles[i].Name = edits?.Preview.Name ?? _entries[i].Profile?.Name ?? $"Profile {i + 1}";
            Profiles[i].Note = _entries[i].Profile is null ? "Can't be read"
                : string.Join(", ", (string[])[.. i == active ? ["Active"] : (string[])[], .. edits?.IsChanged == true ? ["Edited"] : (string[])[],
                    .. _opened is null && _onKeyboard is { } source && _saver.Unfinished.Find(_entries[i].FileId, source.Model) is not null ? ["Save cut off"] : (string[])[]]);
        }

        bool isOnKeyboard = _opened is null && SelectedId is not null && State == ConnectionState.Connected && !IsSaving;
        CanUseProfile = isOnKeyboard && SelectedIndex != active;
        CanMoveUp = isOnKeyboard && SelectedIndex > 0;
        CanMoveDown = isOnKeyboard && SelectedIndex < _entries.Count - 1;
        CanChooseLayout = Current?.HasChanges == false;
        ProfileEdits? shown = Viewer.Edits;
        bool hasSomethingToSave = shown is not null && (shown.IsChanged || shown.Original.HasStandInDistances);
        string? blocked = _opened is not null ? "This profile is from a backup. Changes can be saved to a file."
            : FirmwareProblem ?? shown?.LightingProblem ?? (IsAnotherInUseTooFull() ? LightingLimits.ProfileInUseProblem : null)
                ?? (shown is null ? null : _saver.ProblemOf(shown.Original.Document, shown.Document));
        CanSaveToKeyboard = hasSomethingToSave && blocked is null && State == ConnectionState.Connected && !IsSaving;
        SaveNote = shown is null ? "" : SaveNotes.Unsaved(shown.IsChanged ? Viewer.Changes.Count : null, blocked, isBackup: _opened is not null);
        UnfinishedText = _opened is null && SelectedId is { } id && _onKeyboard is { } keyboard && _saver.Unfinished.Find(id, keyboard.Model) is { } unfinished
            ? SaveNotes.CutOff(unfinished.StartedAt) : "";
        (LayerNoteTitle, LayerNote) = _opened is null ? SaveNotes.Layers(SelectedId is null ? null : _entries[SelectedIndex].Profile, _unplug.MayHaveLeftover) : ("", "");
    }

    private void ShowSettingsNote()
    {
        SettingsEdits? edits = Settings.Edits;
        string? blocked = _opened is not null ? "These settings are from a backup. Changes can be saved to a file." : FirmwareProblem;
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
        SettingsNote = SaveNotes.Unsaved(isChanged ? edits!.Changes().Count : null, blocked, isBackup: _opened is not null);
    }

    /// <summary>The end of every save makes the keyboard load the profile in use.</summary>
    private bool IsAnotherInUseTooFull() => _onKeyboard is { } source
        && source.Entries.Where((entry, i) => entry.FileId != SelectedId && (source.Settings.ActiveProfile ?? i) == i).Any(entry => LightingLimits.HasTooManyLayers(entry.Profile));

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
        await TakeKeyboardAsync();
        try
        {
            State = ConnectionState.Connecting;
            StatusTitle = "Connecting…";
            StatusDetail = "";
            (KeyboardInfo info, ProfileSource source) = await Task.Run(() =>
            {
                KeyboardInfo read = isJustPluggedIn ? KeyboardInfo.ReadWhenReady(_keyboard, _stopping.Token) : ReadOnce();
                return (read, new ProfileSource(read.Model, read.Files, read.Settings, read.Stored, read.FirmwareVersion, ""));
            });

            FirmwareVersion = info.FirmwareVersion ?? "Unknown";
            HasConflict = info.IgnoredReplies > 0;
            StatusTitle = "Connected";
            StatusDetail = info.Model.IsTried ? info.DeviceName : $"{info.DeviceName}\nThis app was never tried on a real {info.Model.Name}.";
            State = ConnectionState.Connected;
            _canFollow = true;
            Viewer.Live.ShowFollowing("");
            _unplug.KeyboardAnswered(Result);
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
            if (isMissing)
            {
                _unplug.KeyboardIsGone();
            }

            StatusTitle = isMissing ? "Not connected" : "Couldn't read the keyboard";
            StatusDetail = isMissing ? $"Plug in a {string.Join(" or ", KeyboardModel.All.Select(model => model.Name))} with its USB cable."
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
        try
        {
            KeyboardInfo info = ReadSession();
            if (info.IgnoredReplies == 0 || !KeyReadings.EndLeftover(_keyboard))
            {
                return info;
            }
        }
        catch (Exception e) when (e is KeyboardTimeoutException or KeyboardFrozenException && KeyReadings.EndLeftover(_keyboard))
        {
            // It answers again now.
        }

        return ReadSession();
    }

    private KeyboardInfo ReadSession()
    {
        using KeyboardSession session = KeyboardSession.Start(_keyboard);
        return KeyboardInfo.Read(session);
    }

    [RelayCommand(CanExecute = nameof(CanBackUp), IncludeCancelCommand = true)]
    private async Task BackUpAsync(CancellationToken cancellation)
    {
        await TakeKeyboardAsync();
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (State != ConnectionState.Connected)
            {
                return; // it changed while this waited
            }

            Result.Close();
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
            string title = problems switch
            {
                0 => "Backup saved",
                1 => "Backup saved with 1 problem",
                _ => $"Backup saved with {problems} problems",
            };
            Result.Say(title, problems == 0 ? SaveMessages.Shorten(path) : $"{SaveMessages.Shorten(path)}\n{backup.Problems[0]}", problems == 0 ? BackupOutcome.Saved : BackupOutcome.SavedWithProblems);
        }
        catch (OperationCanceledException)
        {
            // Only happens when quitting.
        }
        catch (Exception e) when (e is KeyboardException or IOException or UnauthorizedAccessException)
        {
            Result.Say("Backup failed", $"{e.Message} Nothing was saved.", BackupOutcome.Failed);
            if (e is KeyboardFrozenException)
            {
                ShowStuck();
                _unplug.Expect(Result.Detail, true);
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
        if (source is not null && (_onKeyboard ?? _lastOnKeyboard) is { } earlier && earlier.Model == source.Model)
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
