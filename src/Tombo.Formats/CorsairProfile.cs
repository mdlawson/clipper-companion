using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text;
using static Tombo.Formats.ProfileReader;

namespace Tombo.Formats;

/// <summary>
/// Corsair's own profile files (.cprofile), see docs/formats.md. They hold the keyboard's files, slightly
/// disguised, under names without a meaning, and a checksum.
/// </summary>
public static class CorsairProfile
{
    private const string Contents = "m8z1", Checksum = "z3x9", Layers = "r8w4", ActionFiles = "b2h6", Position = "t9v3", Bytes = "u2k7";
    private const int ColourProperty = 73;

    /// <summary>Whether this looks like one of Corsair's files, whatever its name.</summary>
    /// <exception cref="InvalidDataException">It is not JSON.</exception>
    public static bool IsCorsairFile(string text) => Guarded(() =>
    {
        using JsonDocument json = JsonDocument.Parse(text);
        return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty(Contents, out _);
    });

    public static string SuggestedFileName(string name, KeyboardModel model) =>
        $"{model.Name.ToUpperInvariant()} - {string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' ? c : '_'))}.cprofile";

    /// <param name="firmware">The keyboard's firmware version, like "2.0.70".</param>
    public static string Write(StoredProfile profile, string firmware)
    {
        if (profile.Document.UsesController)
        {
            throw new InvalidDataException("Corsair's own profile files have no place for a controller. This app's own files do.");
        }

        string text = ToText(null);
        using JsonDocument json = JsonDocument.Parse(text);
        return ToText(ChecksumOf(json.RootElement));

        string ToText(string? checksum)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", 1);
                writer.WriteString("pid", ProductIdOf(profile));
                writer.WriteString("deviceType", "keyboard");
                writer.WriteString("firmwareVersion", firmware);
                writer.WriteString("profileName", profile.Name);
                writer.WriteString("color", ColourOf(profile));
                writer.WriteString("features", "111001110000");
                writer.WriteStartObject(Contents);
                foreach ((string name, int at) in Parts(profile))
                {
                    if (profile.Part(at) is { } part)
                    {
                        writer.WriteString(name, Mask(part.Bytes));
                        if (FilesName(at) is { } files)
                        {
                            WriteFiles(writer, files, part.Files);
                        }

                        // Web Hub leaves it out when every action just sends something.
                        if (at == StoredProfile.Actions && part.Files.Any(file => file.Bytes is not [0x6e, 0x07, ..]))
                        {
                            writer.WriteStartArray("m4p8");
                            writer.WriteEndArray();
                        }
                    }
                }

                writer.WriteEndObject();
                if (checksum is not null)
                {
                    writer.WriteString(Checksum, checksum);
                }

                writer.WriteEndObject();
            }

            return Encoding.UTF8.GetString(stream.ToArray());
        }
    }

    /// <summary>Reads one of Corsair's files into the editable form. Parts that the file leaves out come from <paramref name="open"/>.</summary>
    /// <exception cref="InvalidDataException">The file is damaged, for another keyboard, or has something this app does not know.</exception>
    public static ProfileDocument Read(string text, StoredProfile open) => Guarded(() =>
    {
        using JsonDocument json = JsonDocument.Parse(text);
        JsonElement root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out JsonElement version) || version.GetDouble() != 1
            || !root.TryGetProperty(Contents, out JsonElement contents) || contents.ValueKind != JsonValueKind.Object || !root.TryGetProperty(Checksum, out JsonElement checksum))
        {
            throw new InvalidDataException("This Corsair profile file has an unknown form.");
        }

        if (!root.TryGetProperty("pid", out JsonElement product) || !string.Equals(product.GetString(), ProductIdOf(open), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("This Corsair profile is for a different keyboard.");
        }

        if (checksum.GetString() != ChecksumOf(root))
        {
            throw Damaged();
        }

        var files = new Dictionary<ushort, byte[]>();
        ushort next = 1;
        byte[] raw = [.. open.Raw];
        foreach (StoredPart part in open.Parts)
        {
            Put(part.At, part.Bytes, part.Files);
        }

        foreach ((string name, int at) in Parts(open))
        {
            if (contents.TryGetProperty(name, out JsonElement part))
            {
                Put(at, Unmask(part), FilesName(at) is { } list && contents.TryGetProperty(list, out JsonElement entries) ? [.. entries.EnumerateArray().Select(ReadFile)] : []);
            }
            else if (at == StoredProfile.Actions && root.TryGetProperty("features", out JsonElement features) && features.GetString() is [_, '1', ..])
            {
                StoredProfile.PutU16(raw, at, 0); // the file covers key actions, and there are none
            }
        }

        ProfileDocument document = StoredProfile.Collect(raw, id => files.GetValueOrDefault(id), open.Layout).Document.Copy();
        document.Name = NameOf(root, open.Layout.Model);
        _ = ProfileEditor.Preview(open, document); // refuses what this app couldn't store
        return document;

        void Put(int at, byte[] source, IReadOnlyList<SubFile> parts)
        {
            byte[] bytes = [.. source];
            foreach (SubFile file in parts)
            {
                if (file.At + 1 >= bytes.Length)
                {
                    throw Damaged();
                }

                files[next] = file.Bytes;
                StoredProfile.PutU16(bytes, file.At, next++);
            }

            files[next] = bytes;
            StoredProfile.PutU16(raw, at, next++);
        }
    });

    private static IEnumerable<(string Name, int At)> Parts(StoredProfile profile) =>
    [
        ("x7f2", StoredProfile.Properties), ("p3k9", StoredProfile.LightingList), ("q5j1", StoredProfile.Actions), ("y9c3", StoredProfile.Switches),
        ("d4g8", StoredProfile.Press), ("f1l7", StoredProfile.SecondPress), ("n6m2", profile.End), ("k3a9", profile.End + 2), ("v8t5", profile.End + 4),
    ];

    /// <exception cref="InvalidDataException">The rules of the files are only known for the Clipper.</exception>
    private static string ProductIdOf(StoredProfile profile) => profile.Layout.Model == KeyboardModel.Clipper
        ? $"{profile.Layout.Model.ProductId:x4}"
        : throw new InvalidDataException($"Corsair's own profile files can't be used with a {profile.Layout.Model.Name} yet. This app's own files can.");

    private static string? FilesName(int at) => at switch
    {
        StoredProfile.LightingList => Layers,
        StoredProfile.Actions => ActionFiles,
        _ => null,
    };

    private static void WriteFiles(Utf8JsonWriter writer, string name, IReadOnlyList<SubFile> files)
    {
        writer.WriteStartArray(name);
        foreach (SubFile file in files)
        {
            writer.WriteStartObject();
            writer.WriteString(Position, Mask([(byte)file.At, (byte)(file.At >> 8), 0, 0]));
            writer.WriteString(Bytes, Mask(file.Bytes));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static SubFile ReadFile(JsonElement entry) => Unmask(entry.GetProperty(Position)) is { Length: >= 2 } at ? new SubFile(U16(at, 0), Unmask(entry.GetProperty(Bytes))) : throw Damaged();

    private static string ColourOf(StoredProfile profile) =>
        profile.Part(StoredProfile.Properties) is { } part && ProfileEditor.FindProperty(part.Bytes, ColourProperty) is { } at
            ? $"#{part.Bytes[at + 2]:x2}{part.Bytes[at + 1]:x2}{part.Bytes[at]:x2}" : "#ffffff";

    private static string NameOf(JsonElement root, KeyboardModel model)
    {
        string name = root.TryGetProperty("profileName", out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
        var kept = new StringBuilder();
        int bytes = 0;
        foreach (Rune letter in name.EnumerateRunes())
        {
            bytes += letter.Utf8SequenceLength;
            if (bytes > model.MaxNameBytes)
            {
                break;
            }

            kept.Append(letter);
        }

        return kept.ToString().Trim() is { Length: > 0 } result ? result : "Imported";
    }

    private static string Mask(byte[] bytes) => Convert.ToBase64String([.. bytes.Select(b => (byte)((b + 3) * 3))]);

    private static byte[] Unmask(JsonElement text) => [.. text.GetBytesFromBase64().Select(b => (byte)((b * 171) - 3))];

    /// <summary>SHA-256 of the file as JavaScript would write it without spaces, except for what a person may change.</summary>
    private static string ChecksumOf(JsonElement root)
    {
        var text = new StringBuilder();
        Append(text, root, ["profileName", "color", Checksum]);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    private static void Append(StringBuilder text, JsonElement value, string[] leftOut)
    {
        string separator = "";
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                text.Append('{');
                foreach (JsonProperty entry in value.EnumerateObject().Where(entry => !leftOut.Contains(entry.Name)))
                {
                    text.Append(separator);
                    AppendString(text, entry.Name);
                    text.Append(':');
                    Append(text, entry.Value, []);
                    separator = ",";
                }

                text.Append('}');
                break;
            case JsonValueKind.Array:
                text.Append('[');
                foreach (JsonElement entry in value.EnumerateArray())
                {
                    text.Append(separator);
                    Append(text, entry, []);
                    separator = ",";
                }

                text.Append(']');
                break;
            case JsonValueKind.String:
                AppendString(text, value.GetString()!);
                break;
            default:
                text.Append(value.GetRawText());
                break;
        }
    }

    private static void AppendString(StringBuilder text, string value)
    {
        text.Append('"');
        foreach (char c in value)
        {
            text.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\b' => "\\b",
                '\f' => "\\f",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        text.Append('"');
    }

    private static T Guarded<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or InvalidOperationException or OverflowException)
        {
            throw new InvalidDataException("This profile file is damaged.", e);
        }
    }

    private static InvalidDataException Damaged() => new("This Corsair profile file is damaged.");
}
