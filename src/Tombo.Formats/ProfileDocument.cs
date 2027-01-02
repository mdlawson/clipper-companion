using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text;

namespace Tombo.Formats;

/// <summary>Colours are lower case, like "#ff8000", with two more digits when partly transparent.</summary>
/// <param name="Keys">Null for every key.</param>
public sealed record LayerSettings(string Effect, int Flags, int Speed, int Direction, IReadOnlyList<string> Colours, IReadOnlyList<string>? Keys);

/// <summary>Either one colour per key, or layers.</summary>
public sealed record LightingSettings(KeyMap<string>? Keys, IReadOnlyList<LayerSettings>? Layers)
{
    /// <summary>The colour each key shows, or null when something moves or is partly transparent.</summary>
    public KeyMap<string>? VisibleColours(KeyLayout layout)
    {
        if (Layers is null || Layers.Any(layer => layer.Effect is not ("static" or "solid") || layer.Colours is not [{ Length: 7 }]))
        {
            return Keys;
        }

        var colours = new KeyMap<string>();
        foreach (LayerSettings layer in Layers)
        {
            // The first layer of a key is the one that shows.
            foreach (string key in (layer.Keys ?? [.. layout.Keys.Order().Select(Formats.Keys.Label)]).Where(key => !colours.Contains(key)))
            {
                colours[key] = layer.Colours[0];
            }
        }

        return colours;
    }
}

public sealed record PressSettings(double? Default, KeyMap<double> Keys)
{
    public double? Of(string key) => Keys.TryGet(key, out double distance) ? distance : Default;
}

public sealed record RapidTriggerSettings(double Press, double Release, bool IsContinuous);

/// <param name="Mode">"neutral", "last" or "first".</param>
public sealed record FlashTapSettings(bool IsOn, string FirstKey, string SecondKey, string Mode, string Colour);

public sealed record TapHoldSettings(string Tap, string Hold, int HoldMs, bool IsHeldByOtherKey);

/// <summary>Either steps or text.</summary>
public sealed record MacroSettings(IReadOnlyList<string>? Steps, string? Text, bool IsWhileHeld);

public sealed record MultiActionSettings(double DeepAt, IReadOnlyList<(string Key, string When)> Actions);

/// <summary>
/// The editable form of a profile, and the tombo file format, versions 1 to 3. Version 2 adds what only a suggested profile has, and version 3 the controller.
/// A section that is null is left as it is on the keyboard. Names like "Fn+A" mean the key with Fn held.
/// </summary>
public sealed partial class ProfileDocument
{
    public const string Nothing = "Nothing";
    public const int MaxNoteLength = 2000, MaxSources = 20, MaxPrograms = 20;
    private const string Format = FileFormats.Profile;

    public string? Name { get; set; }

    public LightingSettings? Lighting { get; set; }

    public PressSettings? Press { get; set; }

    public KeyMap<RapidTriggerSettings>? RapidTrigger { get; set; }

    public FlashTapSettings? FlashTap { get; set; }

    public KeyMap<string>? Indicators { get; set; }

    public KeyMap<TapHoldSettings>? TapHold { get; set; }

    public KeyMap<string>? Remap { get; set; }

    public KeyMap<MacroSettings>? Macros { get; set; }

    public IReadOnlyList<string>? TapLock { get; set; }

    public KeyMap<MultiActionSettings>? MultiAction { get; set; }

    /// <summary>Null when the profile says nothing about a controller. Then the keyboard uses <see cref="ControllerSettings.Standard"/>.</summary>
    public ControllerSettings? Controller { get; set; }

    /// <summary>Why the profile is as it is, for the person who decides about it. Never stored on the keyboard, like the sources and programs.</summary>
    public string? Note { get; set; }

    /// <summary>Web addresses that the note is based on.</summary>
    public IReadOnlyList<string>? Sources { get; set; }

    /// <summary>Full paths of the programs this profile is for. Only a suggestion: the person decides whether they go on their list.</summary>
    public IReadOnlyList<string>? Programs { get; set; }

    public bool IsSuggestion => Note is not null || Sources is not null || Programs is not null;

    /// <summary>
    /// Whether it has controller settings of its own, or keys that are part of a controller. Profiles can store the usual settings without anybody having
    /// chosen them, and files of those stay as they were.
    /// </summary>
    public bool UsesController => (Controller is not null && Controller != ControllerSettings.Standard) || (Remap ?? []).Any(entry => ControllerTargets.IsTarget(entry.Value));

    /// <summary>False when the profile has key actions this app doesn't know. They are then kept exactly as they are.</summary>
    public bool CanChangeActions => TapHold is not null;

    /// <summary>The suggested name for a file with this profile.</summary>
    public string SuggestedFileName => $"tombo-{(FileNamePattern().Replace(Name ?? "", "-") is { Length: > 0 } name ? name : "profile")}.json";

    /// <summary>The sections by their name in the file. Compared as text.</summary>
    internal IEnumerable<(string Name, Action<Utf8JsonWriter>? Write)> Sections =>
    [
        ("name", Name is null ? null : json => json.WriteStringValue(Name)),
        ("lighting", Lighting is null ? null : json => WriteLighting(json, Lighting)),
        ("pressDistance", Press is null ? null : json => WritePress(json, Press)),
        ("rapidTrigger", RapidTrigger is null ? null : json => WriteMap(json, RapidTrigger, WriteRapidTrigger)),
        ("flashTap", FlashTap is null ? null : json => WriteFlashTap(json, FlashTap)),
        ("indicators", Indicators is null ? null : json => WriteMap(json, Indicators, (j, colour) => j.WriteStringValue(colour))),
        ("tapHold", TapHold is null ? null : json => WriteMap(json, TapHold, WriteTapHold)),
        ("remap", Remap is null ? null : json => WriteMap(json, Remap, (j, to) => j.WriteStringValue(to))),
        ("macros", Macros is null ? null : json => WriteMap(json, Macros, WriteMacro)),
        ("tapLock", TapLock is null ? null : json => WriteStrings(json, TapLock)),
        ("multiAction", MultiAction is null ? null : json => WriteMap(json, MultiAction, WriteMultiAction)),
        ("controller", Controller is null ? null : json => Controller.Write(json)),
    ];

    // Not among the sections, so that they never count as a change of the profile.
    private IEnumerable<(string Name, Action<Utf8JsonWriter>? Write)> SuggestionSections =>
    [
        ("note", Note is null ? null : json => json.WriteStringValue(Note)),
        ("sources", Sources is null ? null : json => WriteStrings(json, Sources)),
        ("programs", Programs is null ? null : json => WriteStrings(json, Programs)),
    ];

    /// <summary>One section as text, or null when it is missing. Equal text means equal settings.</summary>
    public string? SectionText(string name) =>
        Sections.First(section => section.Name == name).Write is { } write ? ToText(write, isIndented: false) : null;

    public bool HasSame(string section, ProfileDocument other) => SectionText(section) == other.SectionText(section);

    public string ToJson() => ToText(
        json =>
        {
            json.WriteStartObject();
            json.WriteString("format", Format);
            json.WriteNumber("version", UsesController ? 3 : IsSuggestion ? 2 : 1); // earlier versions of the app open everything else
            foreach ((string name, Action<Utf8JsonWriter>? write) in Sections.Concat(SuggestionSections))
            {
                if (write is not null)
                {
                    json.WritePropertyName(name);
                    write(json);
                }
            }

            json.WriteEndObject();
        },
        isIndented: true);

    public ProfileDocument Copy() => Parse(ToJson());

    /// <exception cref="InvalidDataException">The text is not a profile file this app can read.</exception>
    public static ProfileDocument Parse(string text)
    {
        try
        {
            using JsonDocument json = JsonDocument.Parse(text);
            JsonElement root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out JsonElement format) || format.ValueKind != JsonValueKind.String
                || FileFormats.Current(format.GetString()) != Format || !root.TryGetProperty("version", out JsonElement version) || version.ValueKind != JsonValueKind.Number || version.GetDouble() < 1)
            {
                throw new InvalidDataException("This is not a Tombo profile file.");
            }

            if (version.GetDouble() is not (1 or 2 or 3))
            {
                throw new InvalidDataException("This profile file is from a newer version of this app.");
            }

            var document = new ProfileDocument();
            foreach (JsonProperty section in root.EnumerateObject())
            {
                if (section.Name is "note" or "sources" or "programs" && version.GetDouble() == 1)
                {
                    throw new InvalidDataException($"A file with \"{section.Name}\" needs \"version\": 2.");
                }

                In(section.Name, () =>
                {
                    document.ReadSection(section.Name, section.Value);
                    return true;
                });
            }

            return document.UsesController && version.GetDouble() < 3 ? throw new InvalidDataException("A file with controller settings or controller keys needs \"version\": 3.") : document;
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("This profile file is damaged.", e);
        }
    }

    private void ReadSection(string name, JsonElement value)
    {
        if (name is not ("format" or "version") && value.ValueKind == JsonValueKind.Null)
        {
            return;
        }

        switch (name)
        {
            case "format" or "version": break;
            case "name": Name = Text(value); break;
            case "lighting": Lighting = ReadLighting(value); break;
            case "pressDistance":
                Press = new PressSettings(
                    Optional(value, "default") is { } usual ? usual.GetDouble() : null,
                    Optional(value, "keys") is { } keys ? Map(keys, v => v.GetDouble()) : []);
                break;
            case "rapidTrigger":
                RapidTrigger = Map(value, v => new RapidTriggerSettings(Need(v, "press").GetDouble(), Need(v, "release").GetDouble(), Flag(v, "continuous")));
                break;
            case "flashTap": FlashTap = ReadFlashTap(value); break;
            case "indicators": Indicators = Map(value, Text); break;
            case "tapHold":
                TapHold = Map(value, v => new TapHoldSettings(
                    Text(Need(v, "tap")), Text(Need(v, "hold")), Optional(v, "holdMs") is { } ms ? Whole(ms) : 200, Flag(v, "holdOnOtherKey")));
                break;
            case "remap": Remap = Map(value, Text); break;
            case "macros":
                Macros = Map(value, v => new MacroSettings(
                    Optional(v, "steps") is { } steps ? Strings(steps) : null, Optional(v, "text") is { } typed ? Text(typed) : null, Flag(v, "whileHeld")));
                break;
            case "tapLock": TapLock = Strings(value); break;
            case "controller":
                Controller = ControllerSettings.Read(value);
                if (Controller.Problem is { } problem)
                {
                    throw new InvalidDataException(problem);
                }

                break;
            case "note":
                Note = Text(value) is { Length: <= MaxNoteLength } note ? note : throw new InvalidDataException($"It can have {MaxNoteLength} characters at most.");
                break;
            case "sources":
                Sources = Strings(value);
                if (Sources.Count > MaxSources || Sources.FirstOrDefault(source => !IsWebAddress(source)) is not null)
                {
                    throw new InvalidDataException($"It takes up to {MaxSources} web addresses that start with https:// or http://.");
                }

                break;
            case "programs":
                Programs = Strings(value);
                if (Programs.Count > MaxPrograms || Programs.FirstOrDefault(program => !IsProgram(program) || program.StartsWith('\\') || program.StartsWith('/')) is not null) // none on a network: looking for one would sign in there
                {
                    throw new InvalidDataException($"It takes up to {MaxPrograms} full paths of programs on a drive of this PC, each ending in .exe.");
                }

                break;
            case "multiAction":
                MultiAction = Map(value, v => new MultiActionSettings(
                    Optional(v, "deepAt") is { } deep ? deep.GetDouble() : 3.2,
                    [.. Need(v, "actions").EnumerateArray().Select(a => (Text(Need(a, "key")), Text(Need(a, "when"))))]));
                break;
            default: throw new InvalidDataException("This app does not know such a section.");
        }
    }

    /// <summary>Whether this is the full path of a program.</summary>
    public static bool IsProgram(string path) =>
        Path.IsPathFullyQualified(path) && Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !path.Any(char.IsControl);

    private static bool IsWebAddress(string text) =>
        text.Length <= 500 && Uri.TryCreate(text, UriKind.Absolute, out Uri? address) && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

    /// <summary>Puts the place in front of what is wrong there.</summary>
    private static T In<T>(string place, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (InvalidDataException e)
        {
            throw new InvalidDataException($"{place}: {e.Message}", e);
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            throw new InvalidDataException($"{place}: a value there is of the wrong kind.", e);
        }
    }

    private static JsonElement Need(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement found) ? found : throw new InvalidDataException($"\"{name}\" is missing.");

    private static LightingSettings ReadLighting(JsonElement value)
    {
        if (Optional(value, "layers") is not { } layers)
        {
            return new LightingSettings(
                Optional(value, "keys") is { } colours ? Map(colours, Text) : throw new InvalidDataException("The lighting needs \"keys\" or \"layers\"."), null);
        }

        return new LightingSettings(null, [.. layers.EnumerateArray().Select(layer =>
        {
            JsonElement keys = Need(layer, "keys");
            return new LayerSettings(
                Text(Need(layer, "effect")), Whole(Need(layer, "flags")), Whole(Need(layer, "speed")), Whole(Need(layer, "direction")),
                Strings(Need(layer, "colours")), keys.ValueKind == JsonValueKind.String && keys.GetString() == "all" ? null : Strings(keys));
        })]);
    }

    private static FlashTapSettings ReadFlashTap(JsonElement value) =>
        Strings(Need(value, "keys")) is [var first, var second]
            ? new FlashTapSettings(Flag(value, "on"), first, second, Text(Need(value, "mode")), Text(Need(value, "colour")))
            : throw new InvalidDataException("FlashTap needs two keys.");

    private static JsonElement? Optional(JsonElement value, string name) =>
        value.TryGetProperty(name, out JsonElement found) && found.ValueKind != JsonValueKind.Null ? found : null;

    private static bool Flag(JsonElement value, string name) => Optional(value, name) is { } flag && flag.GetBoolean();

    private static string Text(JsonElement value) => value.GetString() ?? throw new FormatException();

    private static int Whole(JsonElement value) => value.GetDouble() is var number && number == Math.Floor(number) && Math.Abs(number) < 1e6 ? (int)number : throw new FormatException();

    private static string[] Strings(JsonElement value) => [.. value.EnumerateArray().Select(Text)];

    private static KeyMap<T> Map<T>(JsonElement value, Func<JsonElement, T> read)
    {
        var map = new KeyMap<T>();
        foreach (JsonProperty entry in value.EnumerateObject())
        {
            map[entry.Name] = In(entry.Name, () => read(entry.Value));
        }

        return map;
    }

    private static string ToText(Action<Utf8JsonWriter> write, bool isIndented)
    {
        using var stream = new MemoryStream();
        var options = new JsonWriterOptions { Indented = isIndented, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        using (var json = new Utf8JsonWriter(stream, options))
        {
            write(json);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteMap<T>(Utf8JsonWriter json, KeyMap<T> map, Action<Utf8JsonWriter, T> write)
    {
        json.WriteStartObject();
        foreach ((string name, T value) in map)
        {
            json.WritePropertyName(name);
            write(json, value);
        }

        json.WriteEndObject();
    }

    private static void WriteStrings(Utf8JsonWriter json, IEnumerable<string> values)
    {
        json.WriteStartArray();
        foreach (string value in values)
        {
            json.WriteStringValue(value);
        }

        json.WriteEndArray();
    }

    private static void WriteLighting(Utf8JsonWriter json, LightingSettings lighting)
    {
        json.WriteStartObject();
        if (lighting.Layers is null)
        {
            json.WritePropertyName("keys");
            WriteMap(json, lighting.Keys ?? [], (j, colour) => j.WriteStringValue(colour));
        }
        else
        {
            json.WriteStartArray("layers");
            foreach (LayerSettings layer in lighting.Layers)
            {
                json.WriteStartObject();
                json.WriteString("effect", layer.Effect);
                json.WriteNumber("flags", layer.Flags);
                json.WriteNumber("speed", layer.Speed);
                json.WriteNumber("direction", layer.Direction);
                json.WritePropertyName("colours");
                WriteStrings(json, layer.Colours);
                json.WritePropertyName("keys");
                if (layer.Keys is null)
                {
                    json.WriteStringValue("all");
                }
                else
                {
                    WriteStrings(json, layer.Keys);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
        }

        json.WriteEndObject();
    }

    private static void WritePress(Utf8JsonWriter json, PressSettings press)
    {
        json.WriteStartObject();
        if (press.Default is { } usual)
        {
            json.WriteNumber("default", usual);
        }

        json.WritePropertyName("keys");
        WriteMap(json, press.Keys, (j, distance) => j.WriteNumberValue(distance));
        json.WriteEndObject();
    }

    private static void WriteRapidTrigger(Utf8JsonWriter json, RapidTriggerSettings rapid)
    {
        json.WriteStartObject();
        json.WriteNumber("press", rapid.Press);
        json.WriteNumber("release", rapid.Release);
        WriteIfSet(json, "continuous", rapid.IsContinuous);
        json.WriteEndObject();
    }

    private static void WriteFlashTap(Utf8JsonWriter json, FlashTapSettings tap)
    {
        json.WriteStartObject();
        json.WriteBoolean("on", tap.IsOn);
        json.WritePropertyName("keys");
        WriteStrings(json, [tap.FirstKey, tap.SecondKey]);
        json.WriteString("mode", tap.Mode);
        json.WriteString("colour", tap.Colour);
        json.WriteEndObject();
    }

    private static void WriteTapHold(Utf8JsonWriter json, TapHoldSettings tapHold)
    {
        json.WriteStartObject();
        json.WriteString("tap", tapHold.Tap);
        json.WriteString("hold", tapHold.Hold);
        json.WriteNumber("holdMs", tapHold.HoldMs);
        WriteIfSet(json, "holdOnOtherKey", tapHold.IsHeldByOtherKey);
        json.WriteEndObject();
    }

    private static void WriteMacro(Utf8JsonWriter json, MacroSettings macro)
    {
        json.WriteStartObject();
        if (macro.Text is not null)
        {
            json.WriteString("text", macro.Text);
        }

        if (macro.Steps is not null)
        {
            json.WritePropertyName("steps");
            WriteStrings(json, macro.Steps);
        }

        WriteIfSet(json, "whileHeld", macro.IsWhileHeld);
        json.WriteEndObject();
    }

    private static void WriteMultiAction(Utf8JsonWriter json, MultiActionSettings multi)
    {
        json.WriteStartObject();
        json.WriteNumber("deepAt", multi.DeepAt);
        json.WriteStartArray("actions");
        foreach ((string key, string when) in multi.Actions)
        {
            json.WriteStartObject();
            json.WriteString("key", key);
            json.WriteString("when", when);
            json.WriteEndObject();
        }

        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteIfSet(Utf8JsonWriter json, string name, bool value)
    {
        if (value)
        {
            json.WriteBoolean(name, true);
        }
    }

    [GeneratedRegex("[^A-Za-z0-9_-]+")]
    private static partial Regex FileNamePattern();
}
