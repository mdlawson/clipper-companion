namespace Tombo.Formats;

/// <summary>The settings of the whole keyboard and of Game Mode while they are being changed.</summary>
public sealed class SettingsEdits(StoredSettings original)
{
    public StoredSettings Original { get; } = original;

    /// <summary>Null when the keyboard didn't give all of them.</summary>
    public BoardSettings? Board { get; private set; } = original.Board;

    /// <summary>Null when the keyboard didn't give all of them.</summary>
    public GameMode? Game { get; private set; } = original.Game;

    private BoardSettings? _boardInFile;
    private GameMode? _gameInFile;

    public bool IsUnsaved => (!SettingsJson.AreSame(Board, Original.Board) && Board != _boardInFile) || (!SettingsJson.AreSame(Game, Original.Game) && Game != _gameInFile);

    public bool IsChanged => !SettingsJson.AreSame(Board, Original.Board) || !SettingsJson.AreSame(Game, Original.Game);

    /// <summary>What saving would write.</summary>
    public SettingsPlan Plan() => SettingsPlan.Make(Original, Board, Game);

    public IReadOnlyList<Detail> Changes() => SettingsChanges.Describe(Original, Board, Game);

    /// <summary>Changes nothing when the result isn't possible.</summary>
    /// <exception cref="InvalidDataException">The new settings are not possible.</exception>
    public void Change(Func<BoardSettings, BoardSettings> change)
    {
        BoardSettings changed = change(Board ?? throw new InvalidDataException("This keyboard did not give all of its settings, so they can't be changed."));
        SettingsPlan.Make(Original, changed, null);
        Board = changed;
    }

    /// <inheritdoc cref="Change(Func{BoardSettings, BoardSettings})"/>
    public void Change(Func<GameMode, GameMode> change)
    {
        GameMode changed = change(Game ?? throw new InvalidDataException("This keyboard did not give all of its Game Mode settings, so they can't be changed."));

        // Whether Game Mode is on matters only when saving.
        SettingsPlan.Make(Original with { IsGameModeOn = false }, null, changed);
        Game = changed with
        {
            Light = changed.Light is { } light ? light with { Colour = light.Colour.ToLowerInvariant() } : null,
            FlashTap = changed.FlashTap is { } tap ? tap with { Colour = tap.Colour.ToLowerInvariant() } : null,
        };
    }

    public void MarkBoardSavedToFile() => _boardInFile = Board;

    public void MarkGameSavedToFile() => _gameInFile = Game;

    public void Discard() => (Board, Game) = (Original.Board, Original.Game);

    /// <summary>Which kind of this app's files this is, or null.</summary>
    /// <exception cref="InvalidDataException">It is not JSON.</exception>
    public static string? FormatOf(string text) => SettingsJson.FormatOf(text);

    /// <summary>Takes what is in a settings file or a Game Mode file. The rest stays.</summary>
    public void Open(string text)
    {
        switch (SettingsJson.FormatOf(text))
        {
            case BoardSettings.FileFormat: Take(SettingsJson.Read<BoardSettings>(text), null); break;
            case GameMode.FileFormat: Take(null, SettingsJson.Read<GameMode>(text)); break;
            default: throw new InvalidDataException("This is not a Tombo settings file or Game Mode file.");
        }
    }

    /// <summary>Takes settings from elsewhere, such as a backup. Either all of it is possible, or nothing changes.</summary>
    public void Take(BoardSettings? board, GameMode? game)
    {
        (BoardSettings? oldBoard, GameMode? oldGame) = (Board, Game);
        try
        {
            if (board is not null)
            {
                Change((BoardSettings now) => SettingsJson.Merge(null, board, now));
            }

            if (game is not null)
            {
                Change((GameMode now) => SettingsJson.Merge(null, game, now));
            }
        }
        catch
        {
            (Board, Game) = (oldBoard, oldGame);
            throw;
        }
    }

    /// <summary>Carries unsaved changes over to what was read again. What was changed on the keyboard meanwhile and not here stays.</summary>
    public void TakeChangesFrom(SettingsEdits earlier)
    {
        try
        {
            if (Board is not null && earlier.Board is not null)
            {
                Change((BoardSettings now) => SettingsJson.Merge(earlier.Original.Board, earlier.Board, now));
            }

            if (Game is not null && earlier.Game is not null)
            {
                Change((GameMode now) => SettingsJson.Merge(earlier.Original.Game, earlier.Game, now));
            }
        }
        catch (InvalidDataException)
        {
            Discard(); // another layout doesn't have the same keys
        }
    }
}

/// <summary>The words for changed settings. Every line says what a setting will be.</summary>
public static class SettingsChanges
{
    public static IReadOnlyList<Detail> Describe(StoredSettings before, BoardSettings? board, GameMode? game)
    {
        BoardSettings oldBoard = before.Board ?? new BoardSettings(), newBoard = board ?? oldBoard;
        IndicatorLights was = oldBoard.Lights ?? new(), lights = newBoard.Lights ?? was;
        GameMode oldGame = before.Game ?? new GameMode(), newGame = game ?? oldGame;
        var details = new List<Detail>();
        Add("Brightness", oldBoard.Brightness, newBoard.Brightness, value => $"{value} %");
        Add("Win lock", oldBoard.WinLock, newBoard.WinLock, OnOff);
        Add("Win lock light", was.WinLock, lights.WinLock, OnOff);
        Add("Caps Lock light", was.CapsLock, lights.CapsLock, OnOff);
        Add("Scroll Lock light", was.ScrollLock, lights.ScrollLock, OnOff);
        Add("Rapid Trigger light", was.RapidTrigger, lights.RapidTrigger, OnOff);
        Add("Polling rate", oldBoard.PollingRate, newBoard.PollingRate, value => $"{value} Hz");
        Add("Controller", oldBoard.Controller, newBoard.Controller, mode => !mode!.IsOn ? "off"
            : $"{(mode.Type == ControllerMode.Xbox ? "as an Xbox controller" : "as a standard gamepad")}. Its keys {(mode.KeysAlsoType ? "also type" : "don't type")}, and the other keys {(mode.OthersType ? "still type" : "do nothing")}");
        Add("Game Mode light", oldGame.Light?.IsOn, newGame.Light?.IsOn, OnOff);
        if (newGame.Light is { } light && oldGame.Light?.Colour != light.Colour)
        {
            details.Add(new Detail("Game Mode colour", Rgba.Parse(light.Colour).ToString(), Rgba.Parse(light.Colour)));
        }

        Add("Game Mode brightness", oldGame.Light?.Brightness, newGame.Light?.Brightness, value => $"{value} %");
        Add("Game Mode Win lock", oldGame.WinLock, newGame.WinLock, OnOff);
        Add("Game Mode animation", oldGame.SwitchAnimation, newGame.SwitchAnimation, OnOff);
        if (newGame.PressDistance is { } press && press != oldGame.PressDistance)
        {
            details.Add(new Detail("Game Mode press distance", press.IsOn ? $"{press.Millimetres:0.0} mm for every key" : "off"));
            details.Add(new Detail("Game Mode Rapid Trigger", !press.RapidTrigger.IsOn ? "off"
                : $"press {press.RapidTrigger.Press:0.0} mm, release {press.RapidTrigger.Release:0.0} mm{(press.RapidTrigger.IsContinuous ? ", continuous" : "")}"));
        }

        if (newGame.FlashTap is { } tap && !SettingsJson.AreSame(oldGame.FlashTap, tap))
        {
            string mode = tap.Mode switch { "last" => "the last key wins", "first" => "the first key wins", _ => "neither is sent" };
            details.Add(new Detail("Game Mode FlashTap", tap.IsOn ? $"{tap.Keys[0]} and {tap.Keys[1]}, {mode}" : "off", tap.IsOn || tap.Colour != oldGame.FlashTap?.Colour ? Rgba.Parse(tap.Colour) : null));
        }

        Add("Game Mode polling rate", oldGame.PollingRate, newGame.PollingRate, rate => rate!.IsOn ? $"{rate.Hertz} Hz" : "the same as usual");
        return details;

        void Add<T>(string name, T old, T wanted, Func<T, string> words)
        {
            if (wanted is not null && !EqualityComparer<T>.Default.Equals(old, wanted))
            {
                details.Add(new Detail(name, words(wanted)));
            }
        }

        static string OnOff(bool? isOn) => isOn == true ? "on" : "off";
    }
}
