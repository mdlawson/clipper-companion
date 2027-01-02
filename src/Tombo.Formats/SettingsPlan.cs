namespace Tombo.Formats;

/// <param name="Value">Four bytes.</param>
public sealed record PropertyChange(ushort Id, byte[] Value);

/// <summary>
/// Exactly what has to be written to change settings, in the order of writing. It only has what the person changed.
/// </summary>
/// <param name="Properties">Written while a program controls the keyboard.</param>
/// <param name="GameFile">The new contents of file 72, or null.</param>
/// <param name="GameRate">Written in normal mode, and only while Game Mode is off.</param>
/// <param name="BoardRate">The keyboard may restart when it gets this, so it comes last.</param>
/// <param name="Controller">Whether it is a controller. It becomes another USB device then, so this comes last as well, and never together with <paramref name="BoardRate"/>.</param>
public sealed record SettingsPlan(IReadOnlyList<PropertyChange> Properties, byte[]? GameFile, IReadOnlyList<PropertyChange> GameRate, PropertyChange? BoardRate, PropertyChange? Controller = null)
{
    /// <summary>Where file 72 has the depth at which Rapid Trigger starts. The app keeps it the same as the press distance.</summary>
    internal const int RapidStart = 11;

    /// <summary>The kinds of setting it changes, in words.</summary>
    public IReadOnlyList<string> Kinds =>
    [
        .. Properties.Any(change => StoredSettings.BoardProperties.Contains(change.Id)) ? [NewKinds.Board] : (string[])[],
        .. GameFile is not null || Properties.Any(change => StoredSettings.GameProperties.Contains(change.Id)) ? [NewKinds.GameMode] : (string[])[],
        .. GameRate.Count > 0 ? [NewKinds.GamePollingRate] : (string[])[],
        .. BoardRate is not null ? [NewKinds.PollingRate] : (string[])[],
        .. Controller is not null ? [NewKinds.ControllerSwitch] : (string[])[],
    ];

    public bool IsEmpty => Properties.Count == 0 && GameFile is null && GameRate.Count == 0 && BoardRate is null && Controller is null;

    /// <param name="gameFile">File 72 from a backup, to put back exactly. It may differ from what the app writes only in where Rapid Trigger starts.</param>
    /// <exception cref="InvalidDataException">A setting is outside what the keyboard accepts.</exception>
    public static SettingsPlan Make(StoredSettings stored, BoardSettings? board, GameMode? game, byte[]? gameFile = null)
    {
        var sets = new List<PropertyChange>();
        PropertyChange? boardRate = null, controller = null;
        if (board is not null && !SettingsJson.AreSame(stored.Board, board))
        {
            BoardSettings old = stored.Board ?? throw new InvalidDataException("This keyboard did not give all of its settings, so they can't be changed.");
            boardRate = AddBoard(sets, old, board);
            if (board.Controller is { } mode && mode != old.Controller)
            {
                controller = old.Controller is null ? throw new InvalidDataException("This app can't change whether this keyboard is a controller.") : Small(BoardProperty.Controller, mode.ToNumber());
            }

            if (boardRate is not null && controller is not null)
            {
                throw new InvalidDataException("The keyboard restarts for a new polling rate, and for becoming a controller. Save one of them first, then change the other.");
            }
        }

        var rate = new List<PropertyChange>();
        byte[]? file = null;
        if (game is not null && !SettingsJson.AreSame(stored.Game, game))
        {
            GameMode old = stored.Game ?? throw new InvalidDataException("This keyboard did not give all of its Game Mode settings, so they can't be changed.");
            file = AddGame(sets, rate, stored, old, game);
        }

        if (gameFile is not null)
        {
            file = ExactFile(stored.GameFile, (game ?? stored.Game)?.PressDistance, gameFile);
        }

        bool IsNew(PropertyChange change) => !stored.Values[change.Id].SequenceEqual(change.Value);
        rate.RemoveAll(change => !IsNew(change));
        if (rate.Count > 0 && stored.IsGameModeOn)
        {
            throw new InvalidDataException($"Turn Game Mode off with {stored.Layout.Model.GameModeKeys} before changing its polling rate, then refresh.");
        }

        return new SettingsPlan([.. sets.Where(IsNew)], file, rate, boardRate, controller);
    }

    private static PropertyChange? AddBoard(List<PropertyChange> sets, BoardSettings old, BoardSettings wanted)
    {
        if (wanted.Brightness is { } brightness && brightness != old.Brightness)
        {
            if (brightness is < 0 or > 100 || brightness % 10 != 0)
            {
                throw new InvalidDataException("Brightness must be 0 to 100 % in steps of 10.");
            }

            sets.Add(Small(BoardProperty.Brightness, brightness * 10));
        }

        AddFlag(sets, BoardProperty.WinLock, old.WinLock, wanted.WinLock);
        IndicatorLights was = old.Lights!, lights = wanted.Lights ?? was;
        (ushort Id, bool? Old, bool? New)[] switches =
        [
            (BoardProperty.WinLockLight, was.WinLock, lights.WinLock), (BoardProperty.CapsLockLight, was.CapsLock, lights.CapsLock),
            (BoardProperty.ScrollLockLight, was.ScrollLock, lights.ScrollLock), (BoardProperty.RapidTriggerLight, was.RapidTrigger, lights.RapidTrigger),
        ];
        foreach ((ushort id, bool? before, bool? after) in switches)
        {
            if (after is { } isOn && isOn != before)
            {
                sets.Add(before is null ? throw new InvalidDataException("This keyboard can't switch that indicator light on or off.") : Small(id, isOn ? 2 : 0));
            }
        }

        return wanted.PollingRate is { } hertz && hertz != old.PollingRate ? Small(BoardProperty.PollingRate, RateNumber(hertz)) : null;
    }

    private static byte[]? AddGame(List<PropertyChange> sets, List<PropertyChange> rate, StoredSettings stored, GameMode old, GameMode wanted)
    {
        if (wanted.Light is { } light && old.Light is { } oldLight)
        {
            if (light.IsOn && !oldLight.IsOn)
            {
                AddFlag(sets, 227, false, true);
            }

            if (IsOtherColour(light.Colour, oldLight.Colour))
            {
                sets.Add(new PropertyChange(228, Colour(light.Colour)));
            }

            if (light.Brightness != oldLight.Brightness)
            {
                if (light.Brightness is not (>= 0 and <= 100))
                {
                    throw new InvalidDataException("Brightness must be 0 to 100 %.");
                }

                sets.Add(Small(234, (int)Math.Floor(light.Brightness + 0.5) * 10));
            }
        }

        AddFlag(sets, 235, old.WinLock, wanted.WinLock);
        AddFlag(sets, 238, old.SwitchAnimation, wanted.SwitchAnimation);
        AddFlashTap(sets, stored.Layout, old.FlashTap, wanted.FlashTap);
        byte[]? file = AddPress(sets, stored.GameFile, old.PressDistance, wanted.PressDistance);
        if (wanted.PollingRate is { } newRate)
        {
            GameRate oldRate = old.PollingRate ?? throw new InvalidDataException("The keyboard's polling rate in Game Mode is one this app does not know, so it can't be changed.");
            AddFlag(rate, 239, oldRate.IsOn, newRate.IsOn);
            if (newRate.Hertz != oldRate.Hertz)
            {
                rate.Add(Small(229, RateNumber(newRate.Hertz)));
            }
        }

        if (wanted.Light is { IsOn: false } && old.Light is { IsOn: true })
        {
            AddFlag(sets, 227, true, false); // the page turns the light off last
        }

        return file;
    }

    private static void AddFlashTap(List<PropertyChange> sets, KeyLayout layout, GameFlashTap? old, GameFlashTap? wanted)
    {
        if (wanted is null)
        {
            return;
        }

        if (old is null)
        {
            throw new InvalidDataException("The keyboard's FlashTap settings in Game Mode are ones this app does not know, so they can't be changed.");
        }

        int mode = Array.IndexOf(StoredSettings.FlashTapModes, wanted.Mode);
        if (mode < 0 || wanted.Keys.Count != 2)
        {
            throw new InvalidDataException("FlashTap in Game Mode needs two keys and a known mode.");
        }

        byte[] keys = [.. wanted.Keys.Select(key => layout.CodeOf(key) ?? throw new InvalidDataException($"\"{key}\" is not a key on this keyboard."))];
        if (keys[0] == keys[1] || keys.Any(layout.Model.KeysWithoutFlashTap.Contains))
        {
            throw new InvalidDataException(FlashTapProblem(layout.Model));
        }

        AddFlag(sets, 256, old.IsOn, wanted.IsOn);
        if (wanted.Mode != old.Mode)
        {
            sets.Add(Small(257, mode));
        }

        if (IsOtherColour(wanted.Colour, old.Colour))
        {
            sets.Add(new PropertyChange(258, Colour(wanted.Colour)));
        }

        for (int i = 0; i < 2; i++)
        {
            if (keys[i] != layout.CodeOf(old.Keys[i]))
            {
                sets.Add(Small((ushort)(259 + i), keys[i]));
            }
        }
    }

    private static byte[]? AddPress(List<PropertyChange> sets, byte[]? stored, GamePress? old, GamePress? wanted)
    {
        if (wanted is null || wanted == old)
        {
            return null;
        }

        if (old is null || stored is null)
        {
            throw new InvalidDataException("This keyboard has no Game Mode press distance to change.");
        }

        byte[] file = PressFile(stored, wanted);
        AddFlag(sets, 250, old.IsOn, wanted.IsOn);
        sets.Add(Small(236, wanted.RapidTrigger.IsOn ? 1 : 0)); // the file has it as well, so it can differ although the setting is the same
        return file.SequenceEqual(stored) ? null : file;
    }

    private static byte[]? ExactFile(byte[]? stored, GamePress? wanted, byte[] exact)
    {
        if (stored is not null && exact.SequenceEqual(stored))
        {
            return null;
        }

        if (stored is not null && wanted is not null && exact.Length == stored.Length && exact[RapidStart] is >= 2 and <= 38)
        {
            byte[] own = PressFile(stored, wanted);
            own[RapidStart] = exact[RapidStart];
            if (own.SequenceEqual(exact))
            {
                return own;
            }
        }

        throw new InvalidDataException("The press distances of Game Mode can't be put back exactly.");
    }

    private static byte[] PressFile(byte[] stored, GamePress wanted)
    {
        GameRapidTrigger rapid = wanted.RapidTrigger;
        byte distance = Tenths(wanted.Millimetres, 2, "The press distance");
        byte[] file = [.. stored];
        ((byte[])[1, distance, 1, (byte)(distance - 1)]).CopyTo(file, 2);
        ((byte[])[(byte)(!rapid.IsOn ? 0 : rapid.IsContinuous ? 3 : 1), distance, Tenths(rapid.Press, 1, "The Rapid Trigger press"), Tenths(rapid.Release, 1, "The Rapid Trigger release")]).CopyTo(file, 10);
        return file;
    }

    private static byte Tenths(double millimetres, int least, string what)
    {
        double tenths = Math.Round(millimetres * 10);
        return tenths >= least && tenths <= 38 && Math.Abs((millimetres * 10) - tenths) <= 1e-6
            ? (byte)tenths
            : throw new InvalidDataException($"{what} must be {(least / 10.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)} to 3.8 mm in steps of 0.1.");
    }

    private static int RateNumber(int hertz) => Array.IndexOf(StoredSettings.Rates, hertz) is >= 0 and var index
        ? index + 1
        : throw new InvalidDataException($"The polling rate must be one of {string.Join(", ", StoredSettings.Rates)} Hz.");

    private static void AddFlag(List<PropertyChange> sets, ushort id, bool? old, bool? wanted)
    {
        if (wanted is { } isOn && isOn != old)
        {
            sets.Add(Small(id, isOn ? 1 : 0));
        }
    }

    internal static string FlashTapProblem(KeyboardModel model) => $"FlashTap needs two different keys, not {string.Join(" or ", model.KeysWithoutFlashTap.Order().Select(Keys.Label))}.";

    private static bool IsOtherColour(string wanted, string old) => !string.Equals(wanted, old, StringComparison.OrdinalIgnoreCase);

    private static byte[] Colour(string text) => text.Length == 7 && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit)
        ? Rgba.Parse(text) is var colour ? [colour.B, colour.G, colour.R, 0] : []
        : throw new InvalidDataException($"\"{text}\" is not a colour like #ff2800.");

    private static PropertyChange Small(ushort id, int value) => new(id, [(byte)value, (byte)(value >> 8), 0, 0]);
}
