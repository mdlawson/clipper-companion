using System.Text.Json;
using static Tombo.Formats.ProfileReader;

namespace Tombo.Formats;

/// <summary>How far a stick or trigger goes for how far its key is pressed.</summary>
/// <param name="Name">One of <see cref="Names"/>.</param>
/// <param name="Points">For "custom": the depth and what is sent for it, both in percent. Null for the others.</param>
public sealed record ControllerCurve(string Name, IReadOnlyList<(int Depth, int Output)>? Points = null)
{
    public const string Custom = "custom";
    public const int MinPoints = 2, MaxPoints = 16;

    /// <summary>In the order of the keyboard's numbers, which start at 0.</summary>
    public static IReadOnlyList<string> Names { get; } = [Custom, "slow start", "linear", "s-shaped", "fast start"];

    private static readonly (int Depth, int Output)[][] Shapes =
    [
        [(0, 0), (100, 100)],
        [(0, 0), (25, 6), (50, 25), (75, 56), (100, 100)],
        [(0, 0), (100, 100)],
        [(0, 0), (15, 18), (30, 28), (60, 38), (80, 65), (100, 100)],
        [(0, 0), (25, 44), (50, 71), (75, 87), (100, 100)],
    ];

    public static ControllerCurve Linear { get; } = new("linear");

    internal byte Number => (byte)Names.ToList().IndexOf(Name);

    /// <summary>What the curve goes through, in percent.</summary>
    public IReadOnlyList<(int Depth, int Output)> Shape => Points ?? Shapes[Number];

    /// <summary>What is sent for a depth, both from 0 to 1.</summary>
    public double Of(double depth)
    {
        double percent = Math.Clamp(depth, 0, 1) * 100;
        IReadOnlyList<(int Depth, int Output)> shape = Shape;
        int next = 1;
        while (next < shape.Count - 1 && shape[next].Depth < percent)
        {
            next++;
        }

        ((int fromDepth, int fromOutput), (int toDepth, int toOutput)) = (shape[next - 1], shape[next]);
        return (fromOutput + ((toOutput - fromOutput) * (percent - fromDepth) / (toDepth - fromDepth))) / 100;
    }

    public bool Equals(ControllerCurve? other) =>
        other is not null && Name == other.Name && (Points ?? []).SequenceEqual(other.Points ?? []);

    public override int GetHashCode() => HashCode.Combine(Name, Points?.Count);

    /// <summary>Why the keyboard couldn't store it, or null.</summary>
    internal string? Problem => !Names.Contains(Name) ? $"\"{Name}\" is not a curve. It can be {string.Join(", ", Names)}."
        : Name != Custom ? Points is null ? null : $"Only the curve \"{Custom}\" has points."
        : Points is null || Points.Count is < MinPoints or > MaxPoints ? $"A custom curve needs {MinPoints} to {MaxPoints} points."
        : Points.Any(point => point.Depth is < 0 or > 100 || point.Output is < 0 or > 100) ? "The points of a curve are in percent, from 0 to 100."
        : Points[0].Depth != 0 || Points[^1].Depth != 100 || Points.Zip(Points.Skip(1)).Any(pair => pair.First.Depth >= pair.Second.Depth)
            ? "The depths of a curve must go up from 0 to 100." : null;
}

/// <param name="IsSquare">Both directions of a corner can be at their full value. Otherwise the stick stays in a circle, like a real one.</param>
/// <param name="DeeperWins">With two opposite keys down, the deeper one counts alone. Otherwise one is taken off the other.</param>
/// <param name="Diagonal">The fixed angle of every diagonal, 0 to 90 degrees from level, or null for what the keys give.</param>
public sealed record StickSettings(ControllerCurve Curve, bool IsSquare = false, bool DeeperWins = false, int? Diagonal = null)
{
    public static StickSettings Standard { get; } = new(ControllerCurve.Linear);

    internal string? Problem => Curve.Problem ?? (Diagonal is < 0 or > 90 ? "The diagonal must be 0 to 90 degrees." : null);
}

/// <summary>What a profile says about the controller that the keyboard can be. Which keys belong to it is in the remaps.</summary>
public sealed record ControllerSettings(StickSettings LeftStick, StickSettings RightStick, ControllerCurve LeftTrigger, ControllerCurve RightTrigger)
{
    private const ushort LeftTriggerCurve = 126, RightTriggerCurve = 127, LeftStickCurve = 128, RightStickCurve = 129, LeftStickOptions = 283, RightStickOptions = 287;
    private const byte StandardDiagonal = 45;

    // The numbers of the four in the file with the custom curves.
    private const byte LeftStickNumber = 0, RightStickNumber = 1, LeftTriggerNumber = 2, RightTriggerNumber = 3;

    /// <summary>What the keyboard does when a profile says nothing.</summary>
    public static ControllerSettings Standard { get; } = new(StickSettings.Standard, StickSettings.Standard, ControllerCurve.Linear, ControllerCurve.Linear);

    private IEnumerable<(byte Number, ControllerCurve Curve)> Curves =>
        [(LeftStickNumber, LeftStick.Curve), (RightStickNumber, RightStick.Curve), (LeftTriggerNumber, LeftTrigger), (RightTriggerNumber, RightTrigger)];

    /// <summary>Whether this is a file with custom curves. Its first two bytes say nothing that the firmware checks.</summary>
    internal static bool IsCurveFile(byte[]? file) => file is not null && ReadCurves(file) is not null;

    /// <param name="curveFile">The file with the custom curves, or null.</param>
    /// <returns>Null when the profile says nothing about a controller, or something that this app does not know.</returns>
    internal static ControllerSettings? Read(byte[] options, byte[]? curveFile)
    {
        ushort[] ids = [LeftTriggerCurve, RightTriggerCurve, LeftStickCurve, RightStickCurve, .. Enumerable.Range(LeftStickOptions, 8).Select(id => (ushort)id)];
        if (curveFile is null && ids.All(id => ProfileEditor.FindProperty(options, id) is null))
        {
            return null;
        }

        Dictionary<byte, (int, int)[]> custom = curveFile is null ? [] : ReadCurves(curveFile) ?? [];
        byte Value(int id, byte standard) => ProfileEditor.FindProperty(options, (ushort)id) is { } at ? options[at] : standard;
        ControllerCurve Curve(ushort id, byte number) => Value(id, 2) switch
        {
            0 => custom.TryGetValue(number, out (int, int)[]? points) ? new ControllerCurve(ControllerCurve.Custom, points) : ControllerCurve.Linear,
            5 => ControllerCurve.Linear, // the keyboard has two of these
            var other => new ControllerCurve(other < ControllerCurve.Names.Count ? ControllerCurve.Names[other] : ""),
        };
        StickSettings Stick(ushort curve, byte number, ushort first) =>
            new(Curve(curve, number), Value(first + 2, 0) == 1, Value(first + 3, 0) == 1, Value(first, 0) == 1 ? Value(first + 1, StandardDiagonal) : null);

        var settings = new ControllerSettings(
            Stick(LeftStickCurve, LeftStickNumber, LeftStickOptions), Stick(RightStickCurve, RightStickNumber, RightStickOptions),
            Curve(LeftTriggerCurve, LeftTriggerNumber), Curve(RightTriggerCurve, RightTriggerNumber));
        return settings.Problem is null ? settings : null;
    }

    /// <summary>Why the keyboard couldn't store it, or null.</summary>
    internal string? Problem =>
        LeftStick.Problem is { } left ? $"Left stick: {left}" : RightStick.Problem is { } right ? $"Right stick: {right}"
        : LeftTrigger.Problem is { } first ? $"Left trigger: {first}" : RightTrigger.Problem is { } second ? $"Right trigger: {second}" : null;

    /// <summary>Every option, so that the keyboard never falls back to what an earlier profile had.</summary>
    internal IEnumerable<(ushort Id, byte Value)> Options =>
    [
        (LeftTriggerCurve, LeftTrigger.Number), (RightTriggerCurve, RightTrigger.Number), (LeftStickCurve, LeftStick.Curve.Number), (RightStickCurve, RightStick.Curve.Number),
        .. StickOptions(LeftStickOptions, LeftStick), .. StickOptions(RightStickOptions, RightStick),
    ];

    /// <summary>The file with the custom curves, or null when there are none.</summary>
    internal byte[]? CurveFile()
    {
        (byte Number, ControllerCurve Curve)[] custom = [.. Curves.Where(entry => entry.Curve.Points is not null)];
        return custom.Length == 0 ? null
            : [0, 0, (byte)custom.Length, .. custom.SelectMany(entry => (byte[])[entry.Number, (byte)entry.Curve.Points!.Count, .. entry.Curve.Points.SelectMany(point => (byte[])[(byte)point.Depth, (byte)point.Output])])];
    }

    internal static ControllerSettings Read(JsonElement json)
    {
        return new ControllerSettings(Stick("leftStick"), Stick("rightStick"), Curve(Part("leftTrigger")), Curve(Part("rightTrigger")));

        JsonElement Part(string name) => json.TryGetProperty(name, out JsonElement part) ? part : default;

        static JsonElement? Value(JsonElement part, string name) =>
            part.ValueKind != JsonValueKind.Undefined && part.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value : null;

        StickSettings Stick(string name) => Part(name) is var part
            ? new StickSettings(Curve(part), Value(part, "square")?.GetBoolean() == true, Value(part, "deeperWins")?.GetBoolean() == true, Value(part, "diagonal")?.GetInt32()) : null!;

        static ControllerCurve Curve(JsonElement part) => new(
            Value(part, "curve")?.GetString() ?? ControllerCurve.Linear.Name,
            Value(part, "points") is { } points ? [.. points.EnumerateArray().Select(point => point.GetArrayLength() == 2 ? (point[0].GetInt32(), point[1].GetInt32()) : throw new FormatException())] : null);
    }

    internal void Write(Utf8JsonWriter json)
    {
        json.WriteStartObject();
        foreach ((string name, ControllerCurve curve, StickSettings? stick) in (ReadOnlySpan<(string, ControllerCurve, StickSettings?)>)
            [("leftStick", LeftStick.Curve, LeftStick), ("rightStick", RightStick.Curve, RightStick), ("leftTrigger", LeftTrigger, null), ("rightTrigger", RightTrigger, null)])
        {
            json.WriteStartObject(name);
            json.WriteString("curve", curve.Name);
            if (curve.Points is { } points)
            {
                json.WriteStartArray("points");
                foreach ((int depth, int output) in points)
                {
                    json.WriteStartArray();
                    json.WriteNumberValue(depth);
                    json.WriteNumberValue(output);
                    json.WriteEndArray();
                }

                json.WriteEndArray();
            }

            if (stick is not null)
            {
                json.WriteBoolean("square", stick.IsSquare);
                json.WriteBoolean("deeperWins", stick.DeeperWins);
                if (stick.Diagonal is { } angle)
                {
                    json.WriteNumber("diagonal", angle);
                }
            }

            json.WriteEndObject();
        }

        json.WriteEndObject();
    }

    private static IEnumerable<(ushort, byte)> StickOptions(ushort first, StickSettings stick) =>
    [
        (first, stick.Diagonal is null ? (byte)0 : (byte)1), ((ushort)(first + 1), (byte)(stick.Diagonal ?? StandardDiagonal)),
        ((ushort)(first + 2), stick.IsSquare ? (byte)1 : (byte)0), ((ushort)(first + 3), stick.DeeperWins ? (byte)1 : (byte)0),
    ];

    private static Dictionary<byte, (int, int)[]>? ReadCurves(byte[] file)
    {
        var curves = new Dictionary<byte, (int, int)[]>();
        if (file.Length is < 3 or > 256)
        {
            return null;
        }

        int at = 3;
        for (int i = 0; i < file[2]; i++)
        {
            if (at + 2 > file.Length || file[at] > RightTriggerNumber || file[at + 1] is < ControllerCurve.MinPoints or > ControllerCurve.MaxPoints || at + 2 + (2 * file[at + 1]) > file.Length)
            {
                return null;
            }

            (byte number, int count, int first) = (file[at], file[at + 1], at + 2);
            if (!curves.TryAdd(number, [.. Enumerable.Range(0, count).Select(point => ((int)file[first + (2 * point)], (int)file[first + (2 * point) + 1]))]))
            {
                return null;
            }

            at = first + (2 * count);
        }

        return at == file.Length ? curves : null;
    }
}
