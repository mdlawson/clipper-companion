using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>What the app shows about a connected keyboard.</summary>
/// <param name="Files">Every file the profiles use.</param>
/// <param name="Stored">The settings outside the profiles.</param>
public sealed record KeyboardInfo(
    KeyboardModel Model,
    string DeviceName,
    string? FirmwareVersion,
    IReadOnlyDictionary<ushort, byte[]> Files,
    KeyboardSettings Settings,
    StoredSettings Stored,
    int IgnoredReplies)
{
    /// <summary>The layout that names the keys. ISO when the keyboard doesn't say.</summary>
    public KeyLayout Layout => Settings.LayoutOf(Model);

    internal const ushort FirmwareProperty = 0x0013;

    internal const int TriesWhenPluggedIn = 6;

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
        return new KeyboardInfo(session.Model, session.DeviceName, firmware, files, KeyboardSettings.Read(properties), StoredSettings.Read(properties, files, session.Model), session.IgnoredReplies);
    }

    /// <summary>
    /// For a keyboard that was just plugged in. Windows shows it before it answers, so this tries again for some seconds. One that stopped responding gets nothing more.
    /// </summary>
    public static KeyboardInfo ReadWhenReady(KeyboardConnector keyboard, CancellationToken cancellation = default) =>
        ReadWhenReady(keyboard, null, TimeSpan.FromSeconds(0.5), cancellation);

    internal static KeyboardInfo ReadWhenReady(KeyboardConnector keyboard, TimeSpan? replyTimeout, TimeSpan pause, CancellationToken cancellation = default)
    {
        for (int attempt = 1; ; attempt++)
        {
            bool isLast = attempt == TriesWhenPluggedIn || cancellation.IsCancellationRequested;
            try
            {
                using KeyboardSession session = KeyboardSession.Start(keyboard, replyTimeout);
                KeyboardInfo info = Read(session);
                if (info.IgnoredReplies == 0 || attempt == 1 || isLast)
                {
                    return info;
                }

                // A late answer to an earlier attempt would look like another program.
            }
            catch (Exception e) when (!isLast && e is (KeyboardException or IOException)
                && e is not (KeyboardFrozenException or KeyboardNotFoundException or OtherProgramException or FilesBlockedException))
            {
                // It is still starting.
            }

            cancellation.WaitHandle.WaitOne(pause);
        }
    }

    /// <summary>The position of the profile in use, which changes when the person presses Fn with Q, W, E, R or T. Null when the keyboard doesn't say.</summary>
    public static int? ReadActiveProfile(KeyboardConnector keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return session.GetProperty(KeyboardSettings.ActiveProfileProperty) is [byte position, ..] ? position : null;
    }

    internal static string? Firmware(byte[]? value) =>
        value is { Length: 4 } ? $"{value[0]}.{value[1]}.{BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(2))}" : null;
}
