namespace Clipper.Formats;

/// <param name="Code">The keyboard's code for the key, or 0 for a gap.</param>
/// <param name="Width">In units of one letter key.</param>
public readonly record struct BoardKey(byte Code, double Width);

/// <summary>Names and positions of the keys, and names of what a key can send.</summary>
public static class Keys
{
    public const byte Fn = 122;
    private const byte IsoKey = 100, RightAlt = 111;

    private static readonly Dictionary<int, string> Labels = BuildLabels();
    private static readonly Dictionary<int, string> Usages = BuildUsages();

    // Codes of modifier keys on the board, and the HID usage each one sends.
    private static readonly Dictionary<byte, byte> ModifierUsages = new()
    {
        [105] = 224, [106] = 225, [107] = 226, [108] = 227, [109] = 228, [110] = 229, [111] = 230,
    };

    private static readonly Dictionary<string, string> SpokenNames = new()
    {
        ["-"] = "Minus", ["="] = "Equals", ["["] = "Left bracket", ["]"] = "Right bracket", ["\\"] = "Backslash",
        ["#"] = "Hash", [";"] = "Semicolon", ["'"] = "Apostrophe", ["`"] = "Backtick", [","] = "Comma",
        ["."] = "Full stop", ["/"] = "Slash", ["Bksp"] = "Backspace", ["Esc"] = "Escape", ["Caps"] = "Caps Lock",
        ["L Ctrl"] = "Left Ctrl", ["L Shift"] = "Left Shift", ["L Alt"] = "Left Alt",
        ["R Ctrl"] = "Right Ctrl", ["R Shift"] = "Right Shift", ["R Alt"] = "Right Alt", ["Win"] = "Windows",
    };

    private static readonly Dictionary<int, string> MouseButtons = new()
    {
        [1] = "Left click", [2] = "Right click", [3] = "Middle click", [4] = "Back button", [5] = "Forward button",
    };

    private static readonly Dictionary<int, string> MediaKeys = new()
    {
        [205] = "Play / pause", [183] = "Stop", [182] = "Previous track", [181] = "Next track",
        [233] = "Volume up", [234] = "Volume down", [226] = "Mute",
    };

    /// <summary>What is printed on the key.</summary>
    public static string Label(byte code) => Labels.GetValueOrDefault(code, $"Key {code}");

    /// <summary>A name a screen reader can say.</summary>
    public static string SpokenName(byte code) => SpokenNames.GetValueOrDefault(Label(code), Label(code));

    public static string? UsageName(int usage) => Usages.GetValueOrDefault(usage);

    public static string? MouseButtonName(int button) => MouseButtons.GetValueOrDefault(button);

    public static string? MediaKeyName(int code) => MediaKeys.GetValueOrDefault(code);

    /// <summary>What the key sends when nothing is assigned to it.</summary>
    public static string? OwnUsageName(byte code) => UsageName(ModifierUsages.GetValueOrDefault(code, code));

    /// <summary>The key with this label on the layout, or null. Ignores case and outer spaces.</summary>
    public static byte? CodeOf(string label, bool isIso) =>
        OnBoard(isIso).Order().Where(code => IsSame(Label(code), label)).Select(code => (byte?)code).FirstOrDefault();

    /// <summary>What a key can be made to send, as names. A name can also be two keys joined with " + ".</summary>
    public static IReadOnlyList<string> SendNames { get; } =
        [.. Usages.Where(usage => usage.Key != Fn).OrderBy(usage => usage.Key).Select(usage => usage.Value), .. MouseButtons.Values, .. MediaKeys.Values];

    internal static int? UsageOf(string name) => Usages.OrderBy(usage => usage.Key).Where(usage => IsSame(usage.Value, name)).Select(usage => (int?)usage.Key).FirstOrDefault();

    internal static int? MouseButtonOf(string name) => MouseButtons.Where(button => IsSame(button.Value, name)).Select(button => (int?)button.Key).FirstOrDefault();

    internal static int? MediaKeyOf(string name) => MediaKeys.Where(key => IsSame(key.Value, name)).Select(key => (int?)key.Key).FirstOrDefault();

    /// <summary>The keys as they are on the keyboard, for drawing them. Fn is to the left of the right Alt key.</summary>
    public static IReadOnlyList<IReadOnlyList<BoardKey>> Rows(bool isIso)
    {
        BoardKey[] top = [One(41), .. Range(30, 10), One(45), One(46), new(42, 2)];
        BoardKey[] bottom =
            [new(105, 1.25), new(108, 1.25), new(107, 1.25), new(44, 6.25), new(Fn, 1.25), new(111, 1.25), new(101, 1.25), new(109, 1.25)];
        BoardKey[] upper = [new(43, 1.5), .. Letters("QWERTYUIOP"), One(47), One(48), new(isIso ? (byte)40 : (byte)49, 1.5)];
        BoardKey[] home = [new(57, 1.75), .. Letters("ASDFGHJKL"), One(51), One(52), .. isIso ? [One(50), new(0, 1.25)] : (BoardKey[])[new(40, 2.25)]];
        BoardKey[] lower =
        [
            .. isIso ? [new(106, 1.25), One(IsoKey)] : (BoardKey[])[new(106, 2.25)],
            .. Letters("ZXCVBNM"), One(54), One(55), One(56), new(110, 2.75),
        ];
        return [top, upper, home, lower, bottom];
    }

    public static IReadOnlySet<byte> OnBoard(bool isIso) => InFileOrder(isIso).ToHashSet();

    /// <summary>These keys in the order that profile files list them in, wherever they are drawn.</summary>
    public static IEnumerable<byte> SortForFile(IReadOnlyCollection<byte> codes) => InFileOrder(isIso: codes.Contains(IsoKey)).Where(codes.Contains);

    /// <summary>
    /// The order that profile files list keys in, with Fn before the right Alt key as in every earlier version. This
    /// must not follow <see cref="Rows"/>: the same profile has to give the same file.
    /// </summary>
    internal static IReadOnlyList<byte> InFileOrder(bool isIso)
    {
        List<byte> codes = [.. Rows(isIso).SelectMany(row => row).Select(key => key.Code).Where(code => code != 0)];
        int fn = codes.IndexOf(Fn), rightAlt = codes.IndexOf(RightAlt);
        (codes[fn], codes[rightAlt]) = (RightAlt, Fn);
        return codes;
    }

    private static bool IsSame(string name, string typed) => string.Equals(name, typed.Trim(), StringComparison.OrdinalIgnoreCase);

    private static BoardKey One(byte code) => new(code, 1);

    private static IEnumerable<BoardKey> Range(byte first, int count) => Enumerable.Range(first, count).Select(code => One((byte)code));

    private static IEnumerable<BoardKey> Letters(string letters) => letters.Select(letter => One((byte)(letter - 'A' + 4)));

    private static Dictionary<int, string> BuildLabels()
    {
        var labels = new Dictionary<int, string>
        {
            [40] = "Enter", [41] = "Esc", [42] = "Bksp", [43] = "Tab", [44] = "Space", [45] = "-", [46] = "=", [47] = "[", [48] = "]",
            [49] = "\\", [50] = "#", [51] = ";", [52] = "'", [53] = "`", [54] = ",", [55] = ".", [56] = "/", [57] = "Caps",
            [IsoKey] = "\\", [101] = "Menu", [105] = "L Ctrl", [106] = "L Shift", [107] = "L Alt", [108] = "Win", [109] = "R Ctrl",
            [110] = "R Shift", [111] = "R Alt", [Fn] = "Fn",
        };
        for (int i = 0; i < 26; i++)
        {
            labels[4 + i] = ((char)('A' + i)).ToString();
        }

        for (int i = 0; i < 10; i++)
        {
            labels[30 + i] = ((i + 1) % 10).ToString();
        }

        return labels;
    }

    private static Dictionary<int, string> BuildUsages()
    {
        var usages = new Dictionary<int, string>(BuildLabels())
        {
            [49] = "US \\", [70] = "Print Screen", [71] = "Scroll Lock", [72] = "Pause", [73] = "Insert", [74] = "Home", [75] = "Page Up",
            [76] = "Delete", [77] = "End", [78] = "Page Down", [79] = "Right", [80] = "Left", [81] = "Down", [82] = "Up",
            [224] = "L Ctrl", [225] = "L Shift", [226] = "L Alt", [227] = "Win", [228] = "R Ctrl", [229] = "R Shift", [230] = "R Alt",
        };
        for (int code = 105; code <= 111; code++)
        {
            usages.Remove(code); // the board's own codes for modifiers, not HID usages
        }

        for (int i = 0; i < 12; i++)
        {
            usages[58 + i] = $"F{i + 1}";
        }

        string[] numberPad = ["Lock", "Divide", "Multiply", "Minus", "Plus", "Enter", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "Point"];
        for (int i = 0; i < numberPad.Length; i++)
        {
            usages[83 + i] = "Num " + numberPad[i];
        }

        return usages;
    }
}
