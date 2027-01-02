using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json;

namespace Tombo.Formats;

/// <summary>Which indicator lights may come on.</summary>
public sealed record IndicatorLights(
    [property: JsonPropertyName("winLock")] bool? WinLock = null,
    [property: JsonPropertyName("capsLock")] bool? CapsLock = null,
    [property: JsonPropertyName("scrollLock")] bool? ScrollLock = null,
    [property: JsonPropertyName("rapidTrigger")] bool? RapidTrigger = null);

/// <summary>Whether the keyboard is also a game controller, and what its keys do meanwhile.</summary>
/// <param name="Type">One of <see cref="Types"/>: off, as an Xbox controller, or as a standard gamepad.</param>
/// <param name="KeysAlsoType">Whether keys that are a part of the controller type as well.</param>
/// <param name="OthersType">Whether all the other keys still type.</param>
public sealed record ControllerMode(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("keysAlsoType")] bool KeysAlsoType,
    [property: JsonPropertyName("othersType")] bool OthersType)
{
    public const string Off = "off", Xbox = "xbox", Standard = "standard";
    private const int TypeBits = 3, KeysAlsoTypeBit = 4, OthersTypeBit = 8;

    /// <summary>In the order of the keyboard's numbers, which start at 0.</summary>
    public static IReadOnlyList<string> Types { get; } = [Off, Xbox, Standard];

    [JsonIgnore]
    public bool IsOn => Type != Off;

    /// <returns>Null for a value that this app does not know.</returns>
    internal static ControllerMode? Of(int value) => value > (TypeBits | KeysAlsoTypeBit | OthersTypeBit) || (value & TypeBits) >= Types.Count ? null
        : new ControllerMode(Types[value & TypeBits], (value & KeysAlsoTypeBit) != 0, (value & OthersTypeBit) != 0);

    internal int ToNumber() => Types.ToList().IndexOf(Type) is >= 0 and var type
        ? type | (KeysAlsoType ? KeysAlsoTypeBit : 0) | (OthersType ? OthersTypeBit : 0)
        : throw new InvalidDataException($"\"{Type}\" is not a kind of controller. It can be {string.Join(", ", Types)}.");
}

/// <summary>Settings of the whole keyboard, and the tombo-keyboard file format, versions 1 and 2. Version 2 adds the controller. Null means: leave it as it is.</summary>
/// <param name="Brightness">In percent.</param>
/// <param name="PollingRate">In Hz.</param>
public sealed record BoardSettings(
    [property: JsonPropertyName("brightness")] int? Brightness = null,
    [property: JsonPropertyName("pollingRate")] int? PollingRate = null,
    [property: JsonPropertyName("winLock")] bool? WinLock = null,
    [property: JsonPropertyName("lights")] IndicatorLights? Lights = null,
    [property: JsonPropertyName("controller")] ControllerMode? Controller = null)
{
    public const string FileFormat = FileFormats.Keyboard;

    /// <summary>A keyboard that is no controller says nothing about it, so that earlier versions of the app open the file.</summary>
    public string ToJson() => Controller is null || Controller.ToNumber() == 0 ? SettingsJson.Write(this with { Controller = null }, FileFormat) : SettingsJson.Write(this, FileFormat, version: 2);
}

/// <param name="Brightness">In percent.</param>
public sealed record GameLight(
    [property: JsonPropertyName("on")] bool IsOn,
    [property: JsonPropertyName("colour")] string Colour,
    [property: JsonPropertyName("brightness")] double Brightness);

/// <param name="Hertz">Used only while <paramref name="IsOn"/>.</param>
public sealed record GameRate([property: JsonPropertyName("on")] bool IsOn, [property: JsonPropertyName("hz")] int Hertz);

public sealed record GameRapidTrigger(
    [property: JsonPropertyName("on")] bool IsOn,
    [property: JsonPropertyName("press")] double Press,
    [property: JsonPropertyName("release")] double Release,
    [property: JsonPropertyName("continuous")] bool IsContinuous = false);

public sealed record GamePress(
    [property: JsonPropertyName("on")] bool IsOn,
    [property: JsonPropertyName("mm")] double Millimetres,
    [property: JsonPropertyName("rapidTrigger")] GameRapidTrigger RapidTrigger);

/// <param name="Keys">Two keys.</param>
/// <param name="Mode">"neutral", "last" or "first".</param>
public sealed record GameFlashTap(
    [property: JsonPropertyName("on")] bool IsOn,
    [property: JsonPropertyName("keys")] IReadOnlyList<string> Keys,
    [property: JsonPropertyName("mode")] string Mode,
    [property: JsonPropertyName("colour")] string Colour);

/// <summary>What changes while Game Mode is on, and the tombo-game-mode version 1 file format. Null means: leave it as it is.</summary>
public sealed record GameMode(
    [property: JsonPropertyName("light")] GameLight? Light = null,
    [property: JsonPropertyName("winLock")] bool? WinLock = null,
    [property: JsonPropertyName("switchAnimation")] bool? SwitchAnimation = null,
    [property: JsonPropertyName("pollingRate")] GameRate? PollingRate = null,
    [property: JsonPropertyName("pressDistance")] GamePress? PressDistance = null,
    [property: JsonPropertyName("flashTap")] GameFlashTap? FlashTap = null)
{
    public const string FileFormat = FileFormats.GameMode;

    public string ToJson() => SettingsJson.Write(this, FileFormat);
}

internal static class SettingsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // a file on disk, never HTML
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, // so that a wrong number is refused by the checks, not here
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static string Write<T>(T settings, string format, int version = 1)
        where T : class
    {
        var file = new JsonObject { ["format"] = format, ["version"] = version };
        foreach ((string name, JsonNode? value) in ToNode(settings).ToArray())
        {
            file[name] = value?.DeepClone();
        }

        return file.ToJsonString(Options);
    }

    /// <summary>The value of "format" with today's name, or null when there is none.</summary>
    public static string? FormatOf(string text)
    {
        try
        {
            return JsonNode.Parse(text) is JsonObject file && file["format"] is JsonValue format && format.TryGetValue(out string? name) ? FileFormats.Current(name) : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw new InvalidDataException("This file is damaged.", e);
        }
    }

    public static T Read<T>(string text)
        where T : class
    {
        try
        {
            JsonObject file = JsonNode.Parse(text)!.AsObject();
            double? version = file["version"]?.GetValue<double>();
            if (version != 1 && !(version == 2 && typeof(T) == typeof(BoardSettings)))
            {
                throw new InvalidDataException("This settings file has a version this app does not know.");
            }

            if (version == 1 && file.ContainsKey("controller"))
            {
                throw new InvalidDataException("A settings file with a controller needs \"version\": 2.");
            }

            file.Remove("format");
            file.Remove("version");
            return file.Deserialize<T>(Options)!;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("This settings file is damaged, or has settings this app does not know.", e);
        }
    }

    /// <summary>Takes every value from <paramref name="changes"/> that differs from <paramref name="before"/>, and the others from <paramref name="onto"/>.</summary>
    public static T Merge<T>(T? before, T changes, T onto)
        where T : class =>
        Merge(before is null ? [] : ToNode(before), ToNode(changes), ToNode(onto)).Deserialize<T>(Options)!;

    public static bool AreSame<T>(T? one, T? other)
        where T : class =>
        ReferenceEquals(one, other) || (one is not null && other is not null && JsonNode.DeepEquals(ToNode(one), ToNode(other)));

    private static JsonObject ToNode<T>(T settings) => JsonSerializer.SerializeToNode(settings, Options)!.AsObject();

    private static JsonObject Merge(JsonObject before, JsonObject changes, JsonObject onto)
    {
        var result = (JsonObject)onto.DeepClone();
        foreach ((string name, JsonNode? value) in changes)
        {
            if (value is null || !onto.ContainsKey(name))
            {
                continue; // not said, or the keyboard doesn't have it
            }

            result[name] = value is JsonObject section
                ? Merge(before[name] as JsonObject ?? [], section, onto[name]!.AsObject())
                : JsonNode.DeepEquals(before[name], value) ? result[name]!.DeepClone() : value.DeepClone();
        }

        return result;
    }
}
