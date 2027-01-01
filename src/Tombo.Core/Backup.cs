using System.Buffers;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text;
using Tombo.Formats;

namespace Tombo.Core;

/// <summary>A backup: everything that was read from a keyboard, in a JSON file.</summary>
public sealed record Backup(
    DateTimeOffset CreatedAt,
    string DeviceName,
    IReadOnlyList<string> Problems,
    IReadOnlyDictionary<ushort, byte[]> Properties,
    IReadOnlyDictionary<ushort, byte[]> Files)
{
    public KeyboardModel Model { get; init; } = KeyboardModel.Clipper;

    /// <summary>The firmware the keyboard had, if the backup says.</summary>
    public string? FirmwareVersion => KeyboardInfo.Firmware(Properties.GetValueOrDefault(KeyboardInfo.FirmwareProperty));

    public const string FileFormat = FileFormats.Backup;

    public string ToJson()
    {
        using var stream = new MemoryStream();
        var options = new JsonWriterOptions
        {
            Indented = true,
            IndentSize = 1,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // a file on disk, never HTML
        };
        using (var json = new Utf8JsonWriter(stream, options))
        {
            json.WriteStartObject();
            json.WriteString("format", FileFormat);
            json.WriteNumber("version", 1);
            json.WriteString("createdAt", CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            json.WriteStartObject("device");
            json.WriteString("name", DeviceName);
            json.WriteString("usb", Model.UsbId);
            json.WriteEndObject();
            json.WriteStartArray("problems");
            foreach (string problem in Problems)
            {
                json.WriteStringValue(problem);
            }

            json.WriteEndArray();
            json.WriteStartObject("properties");
            foreach ((ushort id, byte[] value) in Properties.OrderBy(p => p.Key))
            {
                json.WriteString($"0x{id:x4}", Convert.ToHexStringLower(value));
            }

            json.WriteEndObject();
            json.WriteStartObject("files");
            foreach ((ushort id, byte[] contents) in Files.OrderBy(f => f.Key))
            {
                json.WriteString(id.ToString(CultureInfo.InvariantCulture), Convert.ToHexStringLower(contents));
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Reads a backup file.</summary>
    /// <exception cref="InvalidDataException">The text is not a backup this app can read.</exception>
    public static Backup Parse(string text)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(text);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("format", out JsonElement format) || FileFormats.Current(format.GetString()) != FileFormat)
            {
                throw new InvalidDataException("This file is not a Tombo backup.");
            }

            if (root.GetProperty("version").GetInt32() != 1)
            {
                throw new InvalidDataException("This backup was made by a newer version.");
            }

            string? usb = root.GetProperty("device").TryGetProperty("usb", out JsonElement id) ? id.GetString() : KeyboardModel.Clipper.UsbId;
            return new Backup(
                root.GetProperty("createdAt").GetDateTimeOffset(),
                root.GetProperty("device").GetProperty("name").GetString() ?? "",
                [.. root.GetProperty("problems").EnumerateArray().Select(problem => problem.GetString() ?? "")],
                root.GetProperty("properties").EnumerateObject().ToDictionary(p => ParsePropertyId(p.Name), p => Convert.FromHexString(p.Value.GetString() ?? "")),
                root.GetProperty("files").EnumerateObject().ToDictionary(f => ushort.Parse(f.Name, NumberStyles.None, CultureInfo.InvariantCulture), f => Convert.FromHexString(f.Value.GetString() ?? "")))
            {
                Model = KeyboardModel.WithUsbId(usb) ?? throw new InvalidDataException("This backup is from a keyboard that this app does not know."),
            };
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or FormatException or OverflowException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidDataException("This backup file is damaged.", e);
        }
    }

    /// <summary>Saves under a new name, never over an existing file, and returns the path.</summary>
    /// <param name="prefix">The start of the file's name, which <see cref="BackupStore"/> reads.</param>
    public string Save(string folder, string prefix = BackupStore.ManualPrefix)
    {
        Directory.CreateDirectory(folder);
        string stem = Path.Combine(folder, prefix + CreatedAt.LocalDateTime.ToString("yyyy-MM-dd-HH-mm", CultureInfo.InvariantCulture));
        byte[] json = Encoding.UTF8.GetBytes(ToJson());
        string partial = Path.Combine(folder, $".tombo-backup-{Guid.NewGuid():n}.tmp");
        try
        {
            File.WriteAllBytes(partial, json);
            for (int attempt = 1; ; attempt++)
            {
                string path = attempt == 1 ? $"{stem}.json" : $"{stem}-{attempt}.json";
                try
                {
                    File.Move(partial, path, overwrite: false);
                    return path;
                }
                catch (IOException) when (File.Exists(path) && attempt < 1000)
                {
                    // Taken: try the next name.
                }
            }
        }
        finally
        {
            File.Delete(partial);
        }
    }

    private static ushort ParsePropertyId(string name) => name.StartsWith("0x", StringComparison.Ordinal)
        ? ushort.Parse(name.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
        : throw new FormatException();
}
