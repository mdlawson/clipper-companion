namespace Clipper.Formats;

/// <summary>One part of a profile: either its contents, or why it can't be read. Other parts are unaffected.</summary>
public sealed record Part<T>(T? Value, string? Problem)
    where T : class;

public sealed record Profile(
    KeyboardModel Model,
    ushort FileId,
    string Name,
    DateTimeOffset? ChangedAt,
    Part<Lighting> Lighting,
    Part<Assignments> Assignments,
    Part<KeySwitches> KeySwitches,
    Part<Distances> Press,
    Part<Distances> SecondPress,
    Part<Distances> Release,
    Part<Distances> SecondRelease,
    Part<RapidTriggers> RapidTrigger,
    Part<ProfileProperties> Properties,
    IReadOnlyList<string> UnknownParts);

/// <summary>A profile the keyboard lists. <see cref="Profile"/> is null when the file as a whole can't be read.</summary>
public sealed record ProfileEntry(ushort FileId, Profile? Profile, string? Problem);

public readonly record struct Rgba(byte R, byte G, byte B, byte Opacity)
{
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";

    /// <param name="colour">Like "#ff8000", perhaps with two more digits for the opacity.</param>
    public static Rgba Parse(string colour) => new(Hex(colour, 1), Hex(colour, 3), Hex(colour, 5), colour.Length == 9 ? Hex(colour, 7) : (byte)255);

    /// <summary>The form used in profile files, without the opacity.</summary>
    public string ToHex() => ToString().ToLowerInvariant();

    private static byte Hex(string text, int at) => Convert.ToByte(text.Substring(at, 2), 16);
}

/// <summary>Lighting layers. A key that is in several shows the first of them.</summary>
public sealed record Lighting(IReadOnlyList<Part<Effect>> Layers);

public sealed record Effect(ushort Type, byte Flags, byte Speed, byte Direction, IReadOnlyList<Rgba> Colours, IReadOnlyList<byte> Keys)
{
    internal static readonly Dictionary<ushort, string> Names = new()
    {
        [0x7e20] = "static", [0x6500] = "horizon", [0x2200] = "watercolour", [0x87ab] = "spiral rainbow", [0xff7b] = "colour wave",
        [0xc090] = "visor", [0x7ea0] = "rain", [0xa209] = "type ripple", [0xf9b1] = "type gradient", [0x4cb9] = "rainbow wave",
        [0xfaa5] = "colour shift", [0x4fad] = "colour pulse", [0x8700] = "solid", [0xf4eb] = "gradient", [0xae0a] = "ripple",
        [0xea1f] = "wave", [0x2800] = "type", [0x02a4] = "rainbow",
    };

    public string? KnownName => Names.GetValueOrDefault(Type);

    public string Name => KnownName ?? $"unknown effect ({Type:x4})";

    /// <summary>The colour of every key in the layer, or null when it moves or has several.</summary>
    public Rgba? SingleColour => KnownName is "static" or "solid" && Colours.Count == 1 ? Colours[0] : null;

    public string? SpeedName => Speed switch
    {
        0 => null,
        3 => "slow",
        4 => "medium",
        5 => "fast",
        _ => $"unknown ({Speed})",
    };

    public string? DirectionName => Direction switch
    {
        0 => null,
        1 => "down",
        2 => "up",
        4 => "right",
        5 => "left",
        6 => "clockwise",
        7 => "anticlockwise",
        _ => $"unknown ({Direction})",
    };
}

public sealed record Distance(bool IsOn, double Millimetres);

public sealed record Distances(IReadOnlyDictionary<byte, Distance> Keys);

/// <param name="Start">How far down Rapid Trigger begins, in millimetres.</param>
public sealed record RapidTrigger(bool IsOn, bool IsContinuous, double Start, double Press, double Release);

public sealed record RapidTriggers(IReadOnlyDictionary<byte, RapidTrigger> Keys);

public sealed record FlashTap(bool IsOn, byte Mode, Rgba Colour, byte FirstKey, byte SecondKey)
{
    public string ModeName => Mode switch
    {
        0 => "neutral",
        1 => "last key wins",
        2 => "first key wins",
        _ => $"unknown ({Mode})",
    };
}

public sealed record ProfileProperties(IReadOnlyDictionary<ushort, byte[]> Values)
{
    internal static readonly (string Name, ushort Id)[] IndicatorIds =
        [("Win lock", 93), ("Caps Lock", 158), ("Scroll Lock", 159), ("Rapid Trigger", 279), ("Fn keys", 207)];

    /// <summary>Null when the profile has no FlashTap settings.</summary>
    public FlashTap? FlashTap =>
        Values.TryGetValue(0xfb, out byte[]? on) && Values.TryGetValue(0xfc, out byte[]? mode) && Values.TryGetValue(0xfd, out byte[]? colour)
        && Values.TryGetValue(0xfe, out byte[]? first) && Values.TryGetValue(0xff, out byte[]? second)
            ? new FlashTap(on[0] == 1, mode[0], Colour(colour), first[0], second[0])
            : null;

    public IReadOnlyList<(string Name, Rgba Colour)> Indicators =>
        [.. IndicatorIds.Where(i => Values.ContainsKey(i.Id)).Select(i => (i.Name, Colour(Values[i.Id])))];

    private static Rgba Colour(byte[] value) => new(value[2], value[1], value[0], 255);
}

/// <summary>Which keys work at all, on their own (bit 0) and with Fn (bit 1).</summary>
public sealed record KeySwitches(IReadOnlyDictionary<byte, byte> Keys);

public sealed record Assignments(IReadOnlyDictionary<byte, KeyBindings> Keys);

/// <param name="Own">What the key does by itself, or null for its normal job.</param>
/// <param name="WithFn">What it does with Fn held, or null for its normal job.</param>
public sealed record KeyBindings(Binding? Own, Binding? WithFn);

public abstract record Binding;

public sealed record RemapBinding(string Sends) : Binding;

public sealed record TapHoldBinding(string Tap, string Hold, int HoldMs, bool IsHeldByOtherKey) : Binding;

public sealed record TapLockBinding : Binding;

public sealed record MacroBinding(IReadOnlyList<string> Steps, bool IsWhileHeld) : Binding;

public sealed record TextBinding(string Text) : Binding;

public sealed record MultiActionBinding(double? DeepPress, IReadOnlyList<(string Sends, string When)> Actions) : Binding;

public sealed record OffBinding : Binding;

/// <param name="Codes">The raw codes, for a bug report. Never includes what a macro types.</param>
public sealed record UnknownBinding(IReadOnlyList<string> Codes) : Binding;
