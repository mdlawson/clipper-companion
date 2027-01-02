namespace Tombo.Formats;

/// <summary>The Corsair Clipper Pro Mini 60.</summary>
internal static class ClipperProMini60
{
    private const byte IsoKey = 100;

    public static readonly KeyboardModel Model = new(Rows)
    {
        Name = "Clipper Pro Mini 60",
        ProductId = 0x2b31,
        ControllerProductId = 0x2b53,
        Firmware = "2.0.70",
        MessageLength = 64,
        StorageSize = 1024 * 1024,
        MaxNameBytes = 14,
        LastActionKey = 145,
        LastLitKey = 123,
        AllLights = [.. Enumerable.Range(4, 54).Select(i => (byte)i), 100, 101, 105, 106, 107, 108, 109, 110, 111, 115, 116, 117, 118, 119, 122],
        IndicatorSwitches = [BoardProperty.WinLockLight, BoardProperty.CapsLockLight, BoardProperty.ScrollLockLight, BoardProperty.RapidTriggerLight],
        KnownProperties =
            [1, 2, 3, .. Ids(17, 20), 61, 62, 64, 65, 69, 74, 98, 99, 110, 120, .. Ids(126, 129), 150, 155, 156, 180, 214, 216, .. Ids(225, 229), 234, 235, 236, 238, 239, .. Ids(250, 261), 273, 278, .. Ids(282, 290)],
        HasController = true,
        HasReadings = true,
        GameModeKeys = "Fn+G",
        ProfileKeys = "QWERT",
        Fn = new FnTable(
            Functions(),
            isFixed: new HashSet<byte> { 10, 29, 107, 108, Keys.Fn }, // G, Z, left Alt, Win and Fn: Game Mode, recording a macro, calibration, and Win lock
            usuallyOff: new HashSet<byte> { 4, 6, 7, 9, 14, 22, 24, 25, 27, 28, 5, 44, 100, 105, 106, 107 }),
    };

    /// <summary>Fn is to the left of the right Alt key.</summary>
    private static IReadOnlyList<IReadOnlyList<BoardKey>> Rows(bool isIso)
    {
        BoardKey[] top = [One(41), .. Range(30, 10), One(45), One(46), new(42, 2)];
        BoardKey[] bottom =
            [new(105, 1.25), new(108, 1.25), new(107, 1.25), new(44, 6.25), new(Keys.Fn, 1.25), new(111, 1.25), new(101, 1.25), new(109, 1.25)];
        BoardKey[] upper = [new(43, 1.5), .. Letters("QWERTYUIOP"), One(47), One(48), new(isIso ? (byte)40 : (byte)49, 1.5)];
        BoardKey[] home = [new(57, 1.75), .. Letters("ASDFGHJKL"), One(51), One(52), .. isIso ? [One(50), new(0, 1.25)] : (BoardKey[])[new(40, 2.25)]];
        BoardKey[] lower =
        [
            .. isIso ? [new(106, 1.25), One(IsoKey)] : (BoardKey[])[new(106, 2.25)],
            .. Letters("ZXCVBNM"), One(54), One(55), One(56), new(110, 2.75),
        ];
        return [top, upper, home, lower, bottom];
    }

    private static IEnumerable<ushort> Ids(int first, int last) => Enumerable.Range(first, last - first + 1).Select(id => (ushort)id);

    private static BoardKey One(byte code) => new(code, 1);

    private static IEnumerable<BoardKey> Range(byte first, int count) => Enumerable.Range(first, count).Select(code => One((byte)code));

    private static IEnumerable<BoardKey> Letters(string letters) => letters.Select(letter => One((byte)(letter - 'A' + 4)));

    private static Dictionary<byte, BuiltInFunction> Functions()
    {
        var functions = new Dictionary<byte, BuiltInFunction>
        {
            [41] = FnTable.Send("`"), [45] = FnTable.Send("F11"), [46] = FnTable.Send("F12"), [42] = FnTable.Send("Delete"), [12] = FnTable.Send("Insert"),
            [18] = FnTable.Send("Scroll Lock"), [19] = FnTable.Send("Print Screen"), [47] = FnTable.Send("Home"), [48] = FnTable.Send("End"),
            [49] = FnTable.Send("Page Up"), [50] = FnTable.Send("Page Up"), [40] = FnTable.Send("Page Down"),
            [110] = FnTable.Send("Up"), [111] = FnTable.Send("Left"), [101] = FnTable.Send("Down"), [109] = FnTable.Send("Right"),
            [43] = new("Rapid Trigger", "turn Rapid Trigger on or off"),
            [57] = new("FlashTap", "turn FlashTap on or off"),
            [10] = new("Game Mode", "turn Game Mode on or off"),
            [11] = new("Press \u2212", "lower the press distance by 0.1 mm, or Rapid Trigger's distance while that is on"),
            [13] = new("Press +", "raise the press distance by 0.1 mm, or Rapid Trigger's distance while that is on"),
            [15] = new("Play / pause", "play or pause"),
            [51] = new("Previous track", "go to the previous track"),
            [52] = new("Next track", "go to the next track"),
            [29] = new("Record macro", "record a macro on the keyboard"),
            [17] = new("Bright \u2212", "lower the brightness by 20%"),
            [16] = new("Bright +", "raise the brightness by 20%"),
            [54] = new("Mute", "mute the sound"),
            [55] = new("Volume down", "turn the volume down"),
            [56] = new("Volume up", "turn the volume up"),
            [108] = new("Win lock", "turn Win lock on or off"),
            [107] = new("Calibrate", "calibrate the keys"),
        };
        for (int i = 0; i < 10; i++)
        {
            functions[(byte)(30 + i)] = FnTable.Send($"F{i + 1}");
        }

        byte[] profiles = [20, 26, 8, 21, 23]; // Q W E R T
        for (int i = 0; i < profiles.Length; i++)
        {
            functions[profiles[i]] = new($"Profile {i + 1}", $"switch to profile {i + 1}");
        }

        return functions;
    }
}
