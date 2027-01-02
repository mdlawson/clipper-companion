using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;

namespace Tombo.Formats;

/// <summary>One action of a key: what sets it off, and the file that says what it does.</summary>
internal sealed record KeyAction(ushort Flags, uint Options, ushort Delay, byte[] File);

/// <summary>Turns named actions into the keyboard's bytes, see docs/formats.md. The opposite of <see cref="AssignmentReader"/>.</summary>
internal static partial class ActionWriter
{
    internal const int MaxSteps = 400;

    /// <summary>A key, two keys joined with " + ", a mouse button or a media key.</summary>
    public static byte[] Sends(string name)
    {
        if (Keys.MouseButtonOf(name) is { } button)
        {
            return [0x6e, 7, 2, 0, 0, 0, 0, 0, (byte)button];
        }

        if (Keys.MediaKeyOf(name) is { } media)
        {
            return [0x6e, 7, 3, 0, 0, 0, 0, 0, (byte)media, 0];
        }

        byte[] usages = [.. name.Split(" + ").Select(Usage)];
        return usages.Length <= 2
            ? [0x6e, 7, 1, 0, 0, 0, 0, 0, (byte)usages.Length, .. usages]
            : throw new InvalidDataException($"\"{name}\" has more than two keys.");
    }

    public static KeyAction[] TapHold(string key, TapHoldSettings settings)
    {
        if (settings.HoldMs is < 50 or > 1000)
        {
            throw new InvalidDataException($"The hold time of {key} must be 50 to 1000 ms.");
        }

        uint hold = AssignmentReader.HoldOptions | (settings.IsHeldByOtherKey ? AssignmentReader.OtherKeyOption : 0);
        return
        [
            new KeyAction(AssignmentReader.TapFlags, AssignmentReader.TapOptions, 0, Sends(settings.Tap)),
            new KeyAction(AssignmentReader.HoldFlags, hold, (ushort)settings.HoldMs, Sends(settings.Hold)),
        ];
    }

    public static KeyAction Remap(ushort flags, string to) => ControllerTargets.NumberOf(to) is not { } target
        ? new(flags, AssignmentReader.SendOptions, 0, Sends(to))
        : flags == AssignmentReader.OwnFlags
            ? new(flags, AssignmentReader.SendOptions, 0, [0x6e, 7, 5, 0, 0, 0, 0, 0, (byte)target, 0])
            : throw new InvalidDataException($"\"{to}\" can't be used with Fn.");

    public static KeyAction TapLock(byte key) => new(
        AssignmentReader.OwnFlags, AssignmentReader.TapLockOptions, AssignmentReader.TapLockDelay,
        Sends(Keys.OwnUsageName(key) ?? throw new InvalidDataException($"{Keys.Label(key)} can't use Tap Lock.")));

    public static KeyAction Macro(ushort flags, string key, MacroSettings macro)
    {
        bool hasSteps = macro.Steps is not null, hasText = !string.IsNullOrEmpty(macro.Text);
        if (hasSteps == hasText)
        {
            throw new InvalidDataException($"The macro on {key} needs either steps or text.");
        }

        uint whileHeld = hasSteps && macro.IsWhileHeld ? AssignmentReader.WhileHeldOption : 0;
        return new KeyAction(flags, AssignmentReader.PlayOptions | whileHeld, 0, hasText ? TextFile(macro.Text!) : StepsFile(macro.Steps!, macro.IsWhileHeld));
    }

    public static KeyAction[] MultiAction(string key, MultiActionSettings settings)
    {
        if (settings.Actions.Count == 0)
        {
            throw new InvalidDataException($"The multi-action on {key} needs at least one action.");
        }

        var bySends = new OrderedDictionary<string, (uint Options, SortedDictionary<int, string> Times)>();
        foreach ((string sends, string when) in settings.Actions)
        {
            (int start, uint bits) = Time(when);
            (uint options, SortedDictionary<int, string> times) = bySends.TryGetValue(sends, out var found) ? found : (0, []);
            if (!times.TryAdd(start, when))
            {
                throw new InvalidDataException($"The multi-action on {key} uses {sends} twice at the same point.");
            }

            bySends[sends] = (options | bits, times);
        }

        if (bySends.Count > AssignmentReader.MultiFlags.Length)
        {
            throw new InvalidDataException($"The multi-action on {key} has more than four actions.");
        }

        return [.. bySends.Select((entry, i) =>
            AssignmentReader.ReadTimes(entry.Value.Options) is { } times && times.SequenceEqual(entry.Value.Times.Values)
                ? new KeyAction(AssignmentReader.MultiFlags[i], entry.Value.Options, 0, Sends(entry.Key))
                : throw new InvalidDataException($"The times for {entry.Key} on {key} overlap."))];
    }

    private static byte Usage(string name) =>
        (byte)(Keys.UsageOf(name) ?? throw new InvalidDataException($"\"{name}\" is not a key it can send."));

    private static (int Start, uint Bits) Time(string when)
    {
        int[] points = [.. when.Split(" to ").Select(point => Array.IndexOf(AssignmentReader.Points, point.Trim()))];
        bool isValid = points[0] >= 0 && (points.Length == 1 || points[1] > points[0]);
        return isValid
            ? (points[0], AssignmentReader.StartBits[points[0]] | (points.Length == 1 ? AssignmentReader.OnceBits[points[0]] : AssignmentReader.UntilBits[points[1]]))
            : throw new InvalidDataException($"\"{when}\" is not a time like \"press\", \"deep press\" or \"press to release\".");
    }

    private static byte[] TextFile(string text) =>
        text.Length <= AssignmentReader.MaxTextLength && text.All(c => c is >= ' ' and <= '~')
            ? [0xac, 3, 0, 0, 0, 0, (byte)text.Length, (byte)(text.Length >> 8), .. new byte[8], .. Encoding.ASCII.GetBytes(text)]
            : throw new InvalidDataException("Typed text must be 1 to 200 plain letters, digits or signs.");

    private static byte[] StepsFile(IReadOnlyList<string> steps, bool isRepeated)
    {
        if (steps.Count is 0 or > MaxSteps)
        {
            throw new InvalidDataException("A macro needs 1 to 400 steps.");
        }

        var down = new HashSet<byte>();
        var contents = new List<byte>();
        foreach (string step in steps)
        {
            byte[] bytes = Step(step.Trim(), down);
            if ((contents.Count % 8) + bytes.Length > 8)
            {
                Pad(contents);
            }

            contents.AddRange(bytes);
        }

        if (down.Count > 0)
        {
            throw new InvalidDataException($"The macro never releases {Keys.UsageName(down.First())}.");
        }

        if (isRepeated && contents.Count % 8 == 0)
        {
            contents.Add(0); // the byte that repeats it needs a place after the last step
        }

        Pad(contents);
        int blocks = contents.Count / 8;
        if (isRepeated)
        {
            if (blocks > AssignmentReader.MaxRepeatedBlocks)
            {
                throw new InvalidDataException("A macro that repeats can have about 60 steps at most. With more, the keyboard would send wrong keys.");
            }

            contents[^1] = AssignmentReader.RepeatAtEnd;
        }

        return [0xac, 0x30, (byte)blocks, (byte)(blocks >> 8), .. new byte[12], .. contents];

        static void Pad(List<byte> bytes)
        {
            while (bytes.Count % 8 != 0)
            {
                bytes.Add(0);
            }
        }
    }

    private static byte[] Step(string step, HashSet<byte> down)
    {
        if (WaitPattern().Match(step) is { Success: true } wait)
        {
            return int.TryParse(wait.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int ms) && ms is >= 1 and <= 60000
                ? ms < 256 ? [12, (byte)ms] : [7, (byte)ms, (byte)(ms >> 8)]
                : throw new InvalidDataException($"The wait \"{step}\" must be 1 to 60000 ms.");
        }

        if (KeyPattern().Match(step) is not { Success: true } key)
        {
            throw new InvalidDataException($"\"{step}\" is not a macro step like \"A down\", \"A up\" or \"50 ms\".");
        }

        byte usage = Usage(key.Groups[1].Value);
        bool isDown = key.Groups[2].Value.Equals("down", StringComparison.OrdinalIgnoreCase);
        return (isDown ? down.Add(usage) : down.Remove(usage))
            ? [isDown ? (byte)1 : (byte)2, usage]
            : throw new InvalidDataException($"\"{step}\" does not fit: the key is already {(isDown ? "down" : "up")}.");
    }

    [GeneratedRegex(@"^([0-9]+)\s*ms$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WaitPattern();

    [GeneratedRegex(@"^(.+)\s+(down|up)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();
}
