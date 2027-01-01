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

/// <summary>Settings of the whole keyboard, and the tombo-keyboard version 1 file format. Null means: leave it as it is.</summary>
/// <param name="Brightness">In percent.</param>
/// <param name="PollingRate">In Hz.</param>
public sealed record BoardSettings(
    [property: JsonPropertyName("brightness")] int? Brightness = null,
    [property: JsonPropertyName("pollingRate")] int? PollingRate = null,
    [property: JsonPropertyName("winLock")] bool? WinLock = null,
    [property: JsonPropertyName("lights")] IndicatorLights? Lights = null)
{
    public const string FileFormat = FileFormats.Keyboard;

    public string ToJson() => SettingsJson.Write(this, FileFormat);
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

    public static string Write<T>(T settings, string format)
        where T : class
    {
        var file = new JsonObject { ["format"] = format, ["version"] = 1 };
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
            if (file["version"]?.GetValue<double>() != 1)
            {
                throw new InvalidDataException("This settings file has a version this app does not know.");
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
