namespace Tombo.Formats;

/// <summary>Names of the keys, and of what a key can send.</summary>
public static class Keys
{
    public const byte Fn = 122;
    private const byte IsoKey = 100;

    private static readonly string[] NumberPad = ["Lock", "Divide", "Multiply", "Minus", "Plus", "Enter", "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "Point"];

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

    /// <summary>The key that the keyboard names by what it sends, in a message about how far keys are pressed.</summary>
    public static byte CodeOfSent(byte sent) => sent == 0xfc ? Fn : ModifierUsages.FirstOrDefault(key => key.Value == sent) is { Key: not 0 } modifier ? modifier.Key : sent;

    /// <summary>What a key can be made to send, as names. A name can also be two keys joined with " + ".</summary>
    public static IReadOnlyList<string> SendNames { get; } =
        [.. Usages.Where(usage => usage.Key != Fn).OrderBy(usage => usage.Key).Select(usage => usage.Value), .. MouseButtons.Values, .. MediaKeys.Values];

    /// <summary>The opposite of <see cref="CodeOfSent"/>.</summary>
    public static byte SentBy(byte code) => code == Fn ? (byte)0xfc : ModifierUsages.GetValueOrDefault(code, code);

    internal static int? UsageOf(string name) => Usages.OrderBy(usage => usage.Key).Where(usage => IsSame(usage.Value, name)).Select(usage => (int?)usage.Key).FirstOrDefault();

    internal static int? MouseButtonOf(string name) => MouseButtons.Where(button => IsSame(button.Value, name)).Select(button => (int?)button.Key).FirstOrDefault();

    internal static int? MediaKeyOf(string name) => MediaKeys.Where(key => IsSame(key.Value, name)).Select(key => (int?)key.Key).FirstOrDefault();

    internal static bool IsSame(string name, string typed) => string.Equals(name, typed.Trim(), StringComparison.OrdinalIgnoreCase);

    private static Dictionary<int, string> BuildLabels()
    {
        var labels = new Dictionary<int, string>
        {
            [40] = "Enter", [41] = "Esc", [42] = "Bksp", [43] = "Tab", [44] = "Space", [45] = "-", [46] = "=", [47] = "[", [48] = "]",
            [49] = "\\", [50] = "#", [51] = ";", [52] = "'", [53] = "`", [54] = ",", [55] = ".", [56] = "/", [57] = "Caps",
            [IsoKey] = "\\", [101] = "Menu", [105] = "L Ctrl", [106] = "L Shift", [107] = "L Alt", [108] = "Win", [109] = "R Ctrl",
            [110] = "R Shift", [111] = "R Alt", [Fn] = "Fn", [70] = "Print Screen", [76] = "Delete", [79] = "Right", [80] = "Left", [81] = "Down", [82] = "Up",
            [130] = "Game Mode", [136] = "Stream Deck",
        };
        for (int i = 0; i < 12; i++)
        {
            labels[58 + i] = $"F{i + 1}";
        }

        for (int i = 0; i < NumberPad.Length; i++)
        {
            labels[83 + i] = "Num " + NumberPad[i];
        }

        for (int i = 1; i <= 5; i++)
        {
            labels[130 + i] = $"G{i}";
        }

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
        foreach (int code in (int[])[105, 106, 107, 108, 109, 110, 111, 130, 131, 132, 133, 134, 135, 136])
        {
            usages.Remove(code); // the board's own codes, not HID usages
        }

        return usages;
    }
}
