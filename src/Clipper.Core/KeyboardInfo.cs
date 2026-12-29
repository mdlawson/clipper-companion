using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>What the app shows about a connected keyboard.</summary>
/// <param name="Files">Every file the profiles use.</param>
/// <param name="Stored">The settings outside the profiles.</param>
public sealed record KeyboardInfo(
    string DeviceName,
    string? FirmwareVersion,
    IReadOnlyDictionary<ushort, byte[]> Files,
    KeyboardSettings Settings,
    StoredSettings Stored,
    int IgnoredReplies)
{
    /// <summary>The only version whose rules were examined. Other versions can be read, but not saved to.</summary>
    public const string ExaminedFirmware = "2.0.70";

    internal const ushort FirmwareProperty = 0x0013;

    public static KeyboardInfo Read(KeyboardSession session)
    {
        string? firmware = Firmware(session.GetProperty(FirmwareProperty));

        var properties = new Dictionary<ushort, byte[]>();
        foreach (ushort id in (ushort[])[KeyboardSettings.LayoutProperty, KeyboardSettings.ActiveProfileProperty, .. StoredSettings.BoardProperties, .. StoredSettings.GameProperties])
        {
            if (session.GetProperty(id) is { } setting)
            {
                properties[id] = setting;
            }
        }

        IReadOnlyDictionary<ushort, byte[]> files = BackupReader.ReadProfileFiles(session);
        return new KeyboardInfo(session.DeviceName, firmware, files, KeyboardSettings.Read(properties), StoredSettings.Read(properties, files), session.IgnoredReplies);
    }

    internal static string? Firmware(byte[]? value) =>
        value is { Length: 4 } ? $"{value[0]}.{value[1]}.{BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(2))}" : null;
}
