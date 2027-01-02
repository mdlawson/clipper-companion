using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tombo.Formats;

namespace Tombo.ViewModels;

/// <summary>The controls for the settings of the whole keyboard and of Game Mode. They read straight from the edited settings.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private static readonly (string Code, string Name)[] Modes = [("last", "The last key wins"), ("first", "The first key wins"), ("neutral", "Neither is sent")];

    private static readonly (string Code, string Name)[] ControllerTypes = [(ControllerMode.Off, "Off"), (ControllerMode.Xbox, "Xbox controller"), (ControllerMode.Standard, "Standard gamepad")];

    private bool _isRefreshing;

    public SettingsViewModel()
    {
        PollingRate = new Choice(name => Change(board => board with { PollingRate = Hertz(name) }));
        ControllerType = new Choice(name => ChangeController(mode => mode with
        {
            Type = ControllerTypes.First(type => type.Name == name).Code,
            OthersType = mode.IsOn ? mode.OthersType : true, // a keyboard that suddenly types nothing would be a surprise
        }));
        GamePollingRate = new Choice(name => ChangeGame(game => game with { PollingRate = game.PollingRate! with { Hertz = Hertz(name) } }));
        FirstKey = new Choice(key => ChangeTap(tap => tap with { Keys = key == tap.Keys[1] ? [key, tap.Keys[0]] : [key, tap.Keys[1]] }));
        SecondKey = new Choice(key => ChangeTap(tap => tap with { Keys = key == tap.Keys[0] ? [tap.Keys[1], key] : [tap.Keys[0], key] }));
        Mode = new Choice(name => ChangeTap(tap => tap with { Mode = Modes.First(mode => mode.Name == name).Code }));
    }

    public event EventHandler? Edited;

    public SettingsEdits? Edits { get; private set; }

    /// <summary>Why the last change was refused, or an empty text.</summary>
    [ObservableProperty]
    public partial string EditProblem { get; private set; } = "";

    public bool HasBoard => Edits?.Board is not null;

    public bool HasGame => Edits?.Game is not null;

    /// <summary>Why something is missing, or an empty text.</summary>
    public string Missing => Edits is null || (HasBoard && HasGame) ? ""
        : !HasBoard && !HasGame ? "Some of these settings could not be read, so they can't be changed."
        : HasBoard ? "Some Game Mode settings could not be read, so they can't be changed."
        : "Some keyboard settings could not be read, so they can't be changed.";

    public Choice PollingRate { get; }

    public Choice ControllerType { get; }

    public bool HasController => Board?.Controller is not null;

    public bool IsControllerOn => Board?.Controller?.IsOn == true;

    public bool ControllerKeysType
    {
        get => Board?.Controller?.KeysAlsoType == true;
        set => ChangeFlag(value, ControllerKeysType, () => ChangeController(mode => mode with { KeysAlsoType = value }));
    }

    public bool OtherKeysType
    {
        get => Board?.Controller?.OthersType == true;
        set => ChangeFlag(value, OtherKeysType, () => ChangeController(mode => mode with { OthersType = value }));
    }

    public Choice GamePollingRate { get; }

    public Choice FirstKey { get; }

    public Choice SecondKey { get; }

    public Choice Mode { get; }

    /// <summary>In percent. The keyboard has steps of 10.</summary>
    public double Brightness
    {
        get => Board?.Brightness ?? double.NaN;
        set => ChangeNumber(value, Brightness, () => Change(board => board with { Brightness = (int)Math.Clamp(Math.Round(value / 10, MidpointRounding.AwayFromZero) * 10, 0, 100) }));
    }

    public bool HasPollingRate => Board?.PollingRate is not null;

    public bool WinLock
    {
        get => Board?.WinLock == true;
        set => ChangeFlag(value, WinLock, () => Change(board => board with { WinLock = value }));
    }

    /// <summary>Some models can't switch these lights.</summary>
    public bool HasCapsLockLight => Lights?.CapsLock is not null;

    public bool HasScrollLockLight => Lights?.ScrollLock is not null;

    public bool HasRapidTriggerLight => Lights?.RapidTrigger is not null;

    public string GameModeHelp => $"Used while Game Mode is on ({Edits?.Original.Layout.Model.GameModeKeys ?? "Fn+G"}), whichever profile is active.";

    public bool WinLockLight
    {
        get => Lights?.WinLock == true;
        set => ChangeFlag(value, WinLockLight, () => Change(board => board with { Lights = board.Lights! with { WinLock = value } }));
    }

    public bool CapsLockLight
    {
        get => Lights?.CapsLock == true;
        set => ChangeFlag(value, CapsLockLight, () => Change(board => board with { Lights = board.Lights! with { CapsLock = value } }));
    }

    public bool ScrollLockLight
    {
        get => Lights?.ScrollLock == true;
        set => ChangeFlag(value, ScrollLockLight, () => Change(board => board with { Lights = board.Lights! with { ScrollLock = value } }));
    }

    public bool RapidTriggerLight
    {
        get => Lights?.RapidTrigger == true;
        set => ChangeFlag(value, RapidTriggerLight, () => Change(board => board with { Lights = board.Lights! with { RapidTrigger = value } }));
    }

    public bool HasGameLight
    {
        get => Game?.Light?.IsOn == true;
        set => ChangeFlag(value, HasGameLight, () => ChangeGame(game => game with { Light = game.Light! with { IsOn = value } }));
    }

    public string GameColour => Game?.Light?.Colour ?? "#000000";

    public double GameBrightness
    {
        get => Game?.Light?.Brightness ?? double.NaN;
        set => ChangeNumber(value, GameBrightness, () => ChangeGame(game => game with { Light = game.Light! with { Brightness = Math.Round(value) } }));
    }

    public bool GameWinLock
    {
        get => Game?.WinLock == true;
        set => ChangeFlag(value, GameWinLock, () => ChangeGame(game => game with { WinLock = value }));
    }

    public bool HasAnimation
    {
        get => Game?.SwitchAnimation == true;
        set => ChangeFlag(value, HasAnimation, () => ChangeGame(game => game with { SwitchAnimation = value }));
    }

    public bool HasPress => Press is not null;

    public bool IsPressOn
    {
        get => Press?.IsOn == true;
        set => ChangeFlag(value, IsPressOn, () => ChangePress(press => press with { IsOn = value }));
    }

    public double Distance
    {
        get => Press?.Millimetres ?? double.NaN;
        set => ChangeNumber(value, Distance, () => ChangePress(press => press with { Millimetres = Rounded(value) }));
    }

    public bool IsRapidTriggerOn
    {
        get => Press?.RapidTrigger.IsOn == true;
        set => ChangeFlag(value, IsRapidTriggerOn, () => ChangePress(press => press with { RapidTrigger = press.RapidTrigger with { IsOn = value } }));
    }

    public double RapidPress
    {
        get => Press?.RapidTrigger.Press ?? double.NaN;
        set => ChangeNumber(value, RapidPress, () => ChangePress(press => press with { RapidTrigger = press.RapidTrigger with { Press = Rounded(value) } }));
    }

    public double RapidRelease
    {
        get => Press?.RapidTrigger.Release ?? double.NaN;
        set => ChangeNumber(value, RapidRelease, () => ChangePress(press => press with { RapidTrigger = press.RapidTrigger with { Release = Rounded(value) } }));
    }

    public bool? IsContinuous
    {
        get => Press?.RapidTrigger.IsContinuous == true;
        set => ChangeFlag(value == true, IsContinuous == true, () => ChangePress(press => press with { RapidTrigger = press.RapidTrigger with { IsContinuous = value == true } }));
    }

    public bool HasFlashTap => Tap is not null;

    public bool IsFlashTapOn
    {
        get => Tap?.IsOn == true;
        set => ChangeFlag(value, IsFlashTapOn, () => ChangeTap(tap => tap with { IsOn = value }));
    }

    public string FlashTapColour => Tap?.Colour ?? "#000000";

    public bool HasGameRate => Game?.PollingRate is not null;

    public bool IsGameRateOn
    {
        get => Game?.PollingRate?.IsOn == true;
        set => ChangeFlag(value, IsGameRateOn, () => ChangeGame(game => game with { PollingRate = game.PollingRate! with { IsOn = value } }));
    }

    private BoardSettings? Board => Edits?.Board;

    private IndicatorLights? Lights => Board?.Lights;

    private GameMode? Game => Edits?.Game;

    private GamePress? Press => Game?.PressDistance;

    private GameFlashTap? Tap => Game?.FlashTap;

    private bool CanDiscard => Edits?.IsChanged == true;

    public void Show(SettingsEdits? edits)
    {
        Edits = edits;
        EditProblem = "";
        Refresh();
    }

    public void SetGameColour(string colour) => ChangeGame(game => game with { Light = game.Light! with { Colour = colour } });

    public void SetFlashTapColour(string colour) => ChangeTap(tap => tap with { Colour = colour });

    /// <summary>Makes a change, or shows why it isn't possible.</summary>
    public void Apply(Action<SettingsEdits> change)
    {
        if (_isRefreshing || Edits is null)
        {
            return;
        }

        try
        {
            change(Edits);
            EditProblem = "";
        }
        catch (InvalidDataException e)
        {
            EditProblem = e.Message;
        }

        // A control ignores a new value while it is still handling the last one, so this waits until it is done.
        Edited?.Invoke(this, EventArgs.Empty);
        SynchronizationContext.Current?.Post(_ => Refresh(), null);
    }

    private static int Hertz(string name) => StoredSettings.PollingRates.First(rate => Text(rate) == name);

    private static string Text(int hertz) => $"{hertz} Hz";

    private static double Rounded(double millimetres) => Math.Round(millimetres, 1);

    [RelayCommand(CanExecute = nameof(CanDiscard))]
    private void Discard() => Apply(edits => edits.Discard());

    private void Refresh()
    {
        _isRefreshing = true;
        string[] rates = [.. StoredSettings.PollingRates.Select(Text)];
        PollingRate.Show(rates, Board?.PollingRate is { } rate ? Text(rate) : null);
        ControllerType.Show([.. ControllerTypes.Select(type => type.Name)], ControllerTypes.FirstOrDefault(type => type.Code == Board?.Controller?.Type).Name);
        GamePollingRate.Show(rates, Game?.PollingRate is { } gameRate ? Text(gameRate.Hertz) : null);
        string[] keys = Edits is null ? [] : [.. Edits.Original.Layout.Keys.Where(key => !Edits.Original.Layout.Model.KeysWithoutFlashTap.Contains(key)).Order().Select(Keys.Label)];
        FirstKey.Show(keys, Tap?.Keys[0]);
        SecondKey.Show(keys, Tap?.Keys[1]);
        Mode.Show([.. Modes.Select(mode => mode.Name)], Modes.FirstOrDefault(mode => mode.Code == Tap?.Mode).Name);
        OnPropertyChanged(string.Empty);
        DiscardCommand.NotifyCanExecuteChanged();
        _isRefreshing = false;
    }

    private void Change(Func<BoardSettings, BoardSettings> change) => Apply(edits => edits.Change(change));

    private void ChangeController(Func<ControllerMode, ControllerMode> change) => Change(board => board with { Controller = change(board.Controller!) });

    private void ChangeGame(Func<GameMode, GameMode> change) => Apply(edits => edits.Change(change));

    private void ChangePress(Func<GamePress, GamePress> change) => ChangeGame(game => game with { PressDistance = change(game.PressDistance!) });

    private void ChangeTap(Func<GameFlashTap, GameFlashTap> change) => ChangeGame(game => game with { FlashTap = change(game.FlashTap!) });

    // Controls write their value back while they are being refreshed. That isn't a change.
    private void ChangeFlag(bool value, bool shown, Action change)
    {
        if (!_isRefreshing && Edits is not null && value != shown)
        {
            change();
        }
    }

    private void ChangeNumber(double value, double shown, Action change)
    {
        if (_isRefreshing || value.Equals(shown))
        {
            return;
        }

        if (double.IsNaN(value))
        {
            SynchronizationContext.Current?.Post(_ => Refresh(), null); // the box was emptied
        }
        else
        {
            change();
        }
    }
}
