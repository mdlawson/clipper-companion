namespace Clipper.Formats;

/// <summary>Turns keys as they are pressed into the steps of a macro, with the waits between them.</summary>
public sealed class MacroRecorder
{
    private const int MaxWait = 60000;
    private const int LargestStep = 2; // a key and the wait before it

    private static readonly Dictionary<int, byte> ScanCodes = BuildScanCodes();
    private static readonly Dictionary<int, byte> ExtendedScanCodes = new()
    {
        [0x1c] = 88, [0x1d] = 228, [0x35] = 84, [0x37] = 70, [0x38] = 230, [0x45] = 83, [0x46] = 72, [0x47] = 74, [0x48] = 82, [0x49] = 75,
        [0x4b] = 80, [0x4d] = 79, [0x4f] = 77, [0x50] = 81, [0x51] = 78, [0x52] = 73, [0x53] = 76, [0x5b] = 227, [0x5d] = 101,
    };

    private readonly List<string> _steps = [];
    private readonly List<byte> _down = [];
    private TimeSpan? _last;

    /// <summary>The steps so far. Keys that are still down are released at the end, so this is always a complete macro, or empty.</summary>
    public IReadOnlyList<string> Steps => [.. _steps, .. _down.Select(usage => $"{Keys.UsageName(usage)} up")];

    /// <summary>True when there is no room for another key.</summary>
    public bool IsFull => _steps.Count + (LargestStep * (_down.Count + 2)) > ActionWriter.MaxSteps;

    /// <param name="scanCode">Where the key is, as Windows reports it, so that it doesn't depend on the language.</param>
    /// <returns>False when nothing was recorded: the key is unknown or repeating, or there is no room.</returns>
    public bool Add(int scanCode, bool isExtended, bool isDown, bool isIso, TimeSpan time)
    {
        if (!(isExtended ? ExtendedScanCodes : ScanCodes).TryGetValue(scanCode, out byte usage))
        {
            return false;
        }

        usage = usage == 49 && isIso ? (byte)50 : usage;
        if (isDown == _down.Contains(usage) || (isDown && IsFull))
        {
            return false;
        }

        if (_last is { } last && (int)Math.Min(MaxWait, Math.Round((time - last).TotalMilliseconds)) is > 0 and var wait)
        {
            _steps.Add($"{wait} ms");
        }

        _last = time;
        _steps.Add($"{Keys.UsageName(usage)} {(isDown ? "down" : "up")}");
        if (isDown)
        {
            _down.Add(usage);
        }
        else
        {
            _down.Remove(usage);
        }

        return true;
    }

    private static Dictionary<int, byte> BuildScanCodes()
    {
        var codes = new Dictionary<int, byte>
        {
            [0x01] = 41, [0x0c] = 45, [0x0d] = 46, [0x0e] = 42, [0x0f] = 43, [0x1a] = 47, [0x1b] = 48, [0x1c] = 40, [0x1d] = 224,
            [0x27] = 51, [0x28] = 52, [0x29] = 53, [0x2a] = 225, [0x2b] = 49, [0x33] = 54, [0x34] = 55, [0x35] = 56, [0x36] = 229,
            [0x37] = 85, [0x38] = 226, [0x39] = 44, [0x3a] = 57, [0x45] = 72, [0x46] = 71, [0x4a] = 86, [0x4e] = 87, [0x54] = 70,
            [0x56] = 100, [0x57] = 68, [0x58] = 69, [0x52] = 98, [0x53] = 99,
        };
        AddRow(0x02, [30, 31, 32, 33, 34, 35, 36, 37, 38, 39]);
        AddRow(0x10, [.. "QWERTYUIOP".Select(Letter)]);
        AddRow(0x1e, [.. "ASDFGHJKL".Select(Letter)]);
        AddRow(0x2c, [.. "ZXCVBNM".Select(Letter)]);
        AddRow(0x3b, [58, 59, 60, 61, 62, 63, 64, 65, 66, 67]); // F1 to F10
        AddRow(0x47, [95, 96, 97]); // the number pad: 7 to 9, 4 to 6, 1 to 3
        AddRow(0x4b, [92, 93, 94]);
        AddRow(0x4f, [89, 90, 91]);
        return codes;

        void AddRow(int first, byte[] usages)
        {
            for (int i = 0; i < usages.Length; i++)
            {
                codes[first + i] = usages[i];
            }
        }

        static byte Letter(char letter) => (byte)(letter - 'A' + 4);
    }
}
