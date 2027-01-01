namespace Clipper.Formats;

/// <summary>
/// The Corsair Vanguard Pro 96. Everything here comes from running its firmware in an emulator and from Corsair's web app. Nobody has tried it on a
/// real one yet.
/// </summary>
internal static class VanguardPro96
{
    private const byte GameMode = 130, StreamDeck = 136;

    /// <summary>The column of small keys at the left. They only switch, so they have no distances.</summary>
    private static readonly byte[] WithoutDistance = [GameMode, 131, 132, 133, 134, 135];

    private static readonly byte[] WithFnFunction =
        [16, 19, .. Range(30, 11), 45, 46, 47, 48, 53, 55, 56, .. Range(58, 12), 79, 80, 88, 89, 91, 95, 97, 98, 108, 109, 110, 118, 129, GameMode, StreamDeck];

    public static readonly KeyboardModel Model = new(Rows)
    {
        Name = "Vanguard Pro 96",
        ProductId = 0x2b0e,
        Firmware = "2.8.171",
        IsTried = false,
        MessageLength = 1024,
        StorageSize = 32 * 1024 * 1024,
        UsesBlockForEnd = true,
        MaxNameBytes = 33,
        LastActionKey = 138,
        LastLitKey = StreamDeck,
        AllLights = [.. Range(4, 67), .. Range(73, 29), .. Range(105, 7), .. Range(115, 5), Keys.Fn, 124, .. Range(GameMode, 7)],
        HasDialAndScreen = true,
        IndicatorSwitches = [BoardProperty.WinLockLight],
        KnownProperties =
        [
            1, 2, 3, 4, 9, 10, .. Ids(17, 20), 56, 57, 61, 62, 64, 65, 69, 73, 74, 96, 98, 99, 100, 110, 120, .. Ids(126, 129), 150, 155, 156, 180, 198, 199, 208, 216,
            .. Ids(225, 229), 234, 235, 236, .. Ids(238, 243), .. Ids(250, 261), 277, 280, .. Ids(282, 290),
        ],
        KeysWithoutDistance = WithoutDistance.ToHashSet(),
        KeysWithoutFlashTap = new HashSet<byte>([Keys.Fn, .. WithoutDistance, StreamDeck]),
        KeysWithoutActions = new HashSet<byte> { Keys.Fn, GameMode },
        GameModeKeys = "the Game Mode key",
        ProfileKeys = null,
        Fn = Functions(),
    };

    private static IReadOnlyList<IReadOnlyList<BoardKey>> Rows(bool isIso)
    {
        BoardKey gap = new(0, 0.25);
        return
        [
            [.. Side(GameMode), One(41), .. One(Range(58, 12)), One(70), One(76)],
            [.. Side(131), One(53), .. One(Range(30, 10)), One(45), One(46), new(42, 2), gap, .. One(Range(83, 4))],
            [
                .. Side(132), new(43, 1.5), .. Letters("QWERTYUIOP"), One(47), One(48), new(isIso ? (byte)40 : (byte)49, 1.5),
                gap, One(95), One(96), One(97), new(87, 1, Height: 2),
            ],
            [
                .. Side(133), new(57, 1.75), .. Letters("ASDFGHJKL"), One(51), One(52), .. isIso ? [One(50), new(0, 1.25)] : (BoardKey[])[new(40, 2.25)],
                gap, One(92), One(93), One(94),
            ],
            [
                .. Side(134), .. isIso ? [new(106, 1.25), One(100)] : (BoardKey[])[new(106, 2.25)], .. Letters("ZXCVBNM"), One(54), One(55), One(56), new(110, 1.75),
                One(82), gap, One(89), One(90), One(91), new(88, 1, Height: 2),
            ],
            [
                .. Side(135), new(105, 1.25), new(108, 1.25), new(107, 1.25), new(44, 6.25), One(111), One(Keys.Fn), One(StreamDeck), One(80), One(81), One(79),
                gap, One(98), One(99),
            ],
        ];
    }

    /// <summary>A small key to the left of a row, and the gap after it.</summary>
    private static BoardKey[] Side(byte code) => [new(code, 0.75), new(0, 0.25)];

    private static BoardKey One(byte code) => new(code, 1);

    private static IEnumerable<BoardKey> One(IEnumerable<byte> codes) => codes.Select(One);

    private static IEnumerable<byte> Range(int first, int count) => Enumerable.Range(first, count).Select(code => (byte)code);

    private static IEnumerable<ushort> Ids(int first, int last) => Enumerable.Range(first, last - first + 1).Select(id => (ushort)id);

    private static IEnumerable<BoardKey> Letters(string letters) => letters.Select(letter => One((byte)(letter - 'A' + 4)));

    private static FnTable Functions()
    {
        var unknown = new BuiltInFunction("Built in", "do something built in that this app does not know");
        Dictionary<byte, BuiltInFunction> functions = WithFnFunction.ToDictionary(key => key, _ => unknown);
        foreach ((byte key, string sends) in (ReadOnlySpan<(byte, string)>)
            [(19, "Pause"), (58, "Scroll Lock"), (89, "End"), (91, "Page Down"), (95, "Home"), (97, "Page Up"), (98, "Insert")])
        {
            functions[key] = FnTable.Send(sends);
        }

        functions[60] = new("Bright \u2212", "lower the brightness");
        functions[61] = new("Bright +", "raise the brightness");
        functions[108] = new("Win lock", "turn Win lock on or off");
        functions[110] = new("FlashTap", "turn FlashTap on or off");
        functions[StreamDeck] = new("Copilot", "open Copilot");

        HashSet<byte> isFixed = [Keys.Fn, GameMode, 108, .. functions.Where(entry => entry.Value == unknown).Select(entry => entry.Key)];
        return new FnTable(functions, isFixed, usuallyOff: Range(4, 133).Except(WithFnFunction).ToHashSet());
    }
}
