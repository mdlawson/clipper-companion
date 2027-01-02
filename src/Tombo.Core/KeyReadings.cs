using System.Diagnostics;
using Tombo.Formats;

namespace Tombo.Core;

/// <summary>
/// Follows how far the keys are pressed. Nothing is saved on the keyboard. While it runs, the keyboard loses its answers to everything else,
/// so nothing else may use it until this has ended, see docs/firmware.md.
/// </summary>
public static class KeyReadings
{
    private const int FirstKey = 6, MessagesInTurn = 6, Tries = 3;
    private const byte IsReading = 0x20;
    private const ushort ModeProperty = 3;

    private static readonly TimeSpan Look = TimeSpan.FromMilliseconds(100), Silence = TimeSpan.FromSeconds(1);

    /// <summary>Why the keys of this keyboard can't be followed, or null.</summary>
    public static string? ProblemOf(KeyboardConnector keyboard, KeyboardModel model) =>
        !model.HasReadings ? "This app doesn't know a way to read how far this keyboard's keys are pressed."
        : keyboard.RefusedKinds.Contains(NewKinds.Readings) ? "Following the keys themselves isn't possible on a real keyboard yet."
        : null;

    /// <summary>
    /// Follows the keys until <paramref name="stop"/>, and then tells the keyboard to stop, also after a failure. A
    /// <see cref="KeyboardFrozenException"/> means that it may not have stopped, and has to be unplugged.
    /// </summary>
    /// <param name="findOtherPrograms">Names programs that may be using the keyboard. While there are any, nothing is sent to it.</param>
    /// <param name="moved">Gets the code of a key and how far it is pressed in millimetres, many times a second for every key.</param>
    public static void Run(KeyboardConnector keyboard, Func<IReadOnlyList<string>> findOtherPrograms, Action<byte, double> moved, CancellationToken stop)
    {
        if (findOtherPrograms() is { Count: > 0 } others)
        {
            throw new KeyboardException($"Close {string.Join(" and ", others)} first, because it may be using the keyboard.");
        }

        if (keyboard.RefusedKinds.Contains(NewKinds.Readings))
        {
            throw new CommandNotAllowedException("A real keyboard doesn't get this yet.");
        }

        RequireKnownState(keyboard);
        ProtocolChannel channel = Connect(keyboard);
        try
        {
            try
            {
                Follow(channel, moved, stop);
            }
            finally
            {
                Stop(channel);
            }
        }
        finally
        {
            channel.Close();
        }
    }

    /// <summary>
    /// Ends readings that were left on, such as when the app was ended by force. They make the keyboard seem not to answer. This only listens,
    /// and sends nothing unless it hears them.
    /// </summary>
    /// <returns>Whether there were any, and they have ended.</returns>
    public static bool EndLeftover(KeyboardConnector keyboard)
    {
        if (keyboard.RefusedKinds.Contains(NewKinds.Readings))
        {
            return false;
        }

        try
        {
            ProtocolChannel channel = Connect(keyboard);
            try
            {
                long started = Stopwatch.GetTimestamp();
                while (Stopwatch.GetElapsedTime(started) < 3 * Look)
                {
                    if (channel.Listen(Look) is { } message && ItemOf(message) is not null)
                    {
                        Stop(channel);
                        return true;
                    }
                }
            }
            finally
            {
                channel.Close();
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException or CommandNotAllowedException)
        {
            // What was wrong before says more.
        }

        return false;
    }

    private static void RequireKnownState(KeyboardConnector keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        var properties = new Dictionary<ushort, byte[]>();
        foreach (ushort id in (ushort[])[KeyboardInfo.FirmwareProperty, ModeProperty])
        {
            if (session.GetProperty(id) is { } value)
            {
                properties[id] = value;
            }
        }

        SavePrecautions.RequireKnownState(properties, session.Model);
        session.End();
    }

    private static ProtocolChannel Connect(KeyboardConnector keyboard)
    {
        IHidTransport transport = ProtocolChannel.Open(keyboard);
        try
        {
            return ProtocolChannel.ForReadings(transport);
        }
        catch
        {
            transport.Dispose();
            throw;
        }
    }

    private static void Follow(ProtocolChannel channel, Action<byte, double> moved, CancellationToken stop)
    {
        Dictionary<byte, int> rest = ReadOnce(channel, ReadingsGuard.StartRest, ReadingsGuard.Rest);
        Dictionary<byte, int> bottom = ReadOnce(channel, ReadingsGuard.StartBottom, ReadingsGuard.Bottom);
        int tries = 0;
        long heard = 0;
        while (!stop.IsCancellationRequested)
        {
            if (heard == 0 || Stopwatch.GetElapsedTime(heard) > Silence)
            {
                if (++tries > Tries)
                {
                    throw new KeyboardException("The keyboard stopped telling how far its keys are pressed.");
                }

                Start(channel, ReadingsGuard.Start);
                heard = Stopwatch.GetTimestamp();
            }

            if (channel.Listen(Look) is not { } message || ItemOf(message) != ReadingsGuard.Readings)
            {
                continue;
            }

            (heard, tries) = (Stopwatch.GetTimestamp(), 0);
            foreach ((byte key, int value) in Values(message, bytesPerKey: 3))
            {
                // A key without a usable calibration has no depth.
                if (rest.TryGetValue(key, out int top) && bottom.TryGetValue(key, out int end) && end > top)
                {
                    moved(key, KeyTravel.Millimetres((double)(value - top) / (end - top)));
                }
            }
        }
    }

    /// <summary>The keyboard sends these in one turn and then ends by itself.</summary>
    private static Dictionary<byte, int> ReadOnce(ProtocolChannel channel, ReadOnlySpan<byte> request, byte item)
    {
        for (int i = 0; i < Tries; i++)
        {
            Start(channel, request);
            var values = new Dictionary<byte, int>();
            long started = Stopwatch.GetTimestamp();
            for (int messages = 0; Stopwatch.GetElapsedTime(started) < Silence;)
            {
                if (channel.Listen(Look) is not { } message || ItemOf(message) != item)
                {
                    continue;
                }

                foreach ((byte key, int value) in Values(message, bytesPerKey: 4))
                {
                    values[key] = value;
                }

                if (++messages == MessagesInTurn)
                {
                    return values;
                }
            }
        }

        throw new KeyboardException("The keyboard didn't tell where its keys rest and end.");
    }

    // A reading that arrives before the answer shows just as well that it has started.
    private static void Start(ProtocolChannel channel, ReadOnlySpan<byte> request) => channel.Send(0, ReadingsGuard.Command, request, _ => true);

    /// <summary>Stopping again does no harm. After an unplugging there is nothing to stop.</summary>
    private static void Stop(ProtocolChannel channel)
    {
        for (int i = 1; ; i++)
        {
            try
            {
                channel.Send(0, ReadingsGuard.Command, ReadingsGuard.Stop, reply => reply[Frame.StatusOffset] != IsReading);
                return;
            }
            catch (IOException)
            {
                return;
            }
            catch (KeyboardException e)
            {
                if (i == Tries || channel.IsFrozen)
                {
                    throw e as KeyboardFrozenException ?? new KeyboardFrozenException();
                }
            }
        }
    }

    /// <summary>Which values a message has, or null when it isn't one of these or is damaged.</summary>
    private static byte? ItemOf(byte[] message) => message.AsSpan(0, 5).SequenceEqual((ReadOnlySpan<byte>)[0, 0, 1, ReadingsGuard.Command, IsReading])
        && (byte)message.Sum(value => value) == 0x55 ? message[5] : null;

    private static IEnumerable<(byte Key, int Value)> Values(byte[] message, int bytesPerKey)
    {
        for (int i = FirstKey; i + bytesPerKey < message.Length; i += bytesPerKey)
        {
            if (message[i] != 0)
            {
                yield return (Keys.CodeOfSent(message[i]), (message[i + 1] << 8) | message[i + 2]);
            }
        }
    }
}
