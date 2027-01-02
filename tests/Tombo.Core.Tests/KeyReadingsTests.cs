using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

public class KeyReadingsTests
{
    private const byte A = 4, W = 26, RightShift = 110;

    // docs/firmware.md, "How far keys are pressed".
    private static readonly byte[][] Messages =
    [
        Message(0x00, 0x01, 0x00, 0x04, 0x17, 0, 0, 0, 0, 0, 0, 0, 0, 0x06, 0x01),
        Message(0x00, 0x01, 0x00, 0x04, 0x17, 0, 0, 0, 0, 0, 0, 0, 0, 0x07, 0x01),
        Message(0x00, 0x01, 0x00, 0x04, 0x17, 0, 0, 0, 0, 0, 0, 0, 0, 0x00, 0x01),
        Message(0x00, 0x01, 0x00, 0x04, 0x05),
    ];

    /// <summary>Messages that differ in one number only overwrite the calibration, so every other one must be refused.</summary>
    [Fact]
    public void OnlyFourMessagesAreAllowedByteForByte()
    {
        var guard = new ReadingsGuard();
        HashSet<string> allowed = [.. Messages.Select(Convert.ToHexString)];
        Assert.All(Messages, message => Assert.True(guard.Allows(message)));
        foreach (byte[] message in Messages)
        {
            for (int at = 0; at < message.Length; at++)
            {
                byte was = message[at];
                for (int value = 0; value <= 0xff; value++)
                {
                    message[at] = (byte)value;
                    Assert.Equal(allowed.Contains(Convert.ToHexString(message)), guard.Allows(message));
                }

                message[at] = was;
            }
        }

        // Every function with every item, with and without the number after them.
        int count = 0;
        for (int i = 0; i < 0x40000; i++)
        {
            byte[] message = Message(0x00, 0x01, 0x00, 0x04, (byte)i, 0, 0, 0, 0, 0, 0, 0, 0, (byte)(i >> 8), (byte)(i >> 16));
            count += guard.Allows(message) ? 1 : 0;
        }

        Assert.Equal(4, count);
        Assert.False(guard.Allows(Messages[0].AsSpan(0, 63)));
        Assert.False(guard.Allows((byte[])[.. Messages[0], 0]));
    }

    [Fact]
    public void NoOtherConnectionSendsThem()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        var channel = new ProtocolChannel(keyboard.Open());
        Assert.Throws<InvalidOperationException>(() => channel.Guard = new ReadingsGuard());
        ProtocolChannel readings = ProtocolChannel.ForReadings(keyboard.Open());
        foreach (byte[] message in Messages)
        {
            Assert.Throws<CommandNotAllowedException>(() => channel.Send(0, 4, message.AsSpan(4)));
            readings.Send(0, 4, message.AsSpan(4), _ => true);
        }

        // And this one saves nothing.
        foreach (byte command in (byte[])[1, 6, 7, 11, 12])
        {
            Assert.Throws<CommandNotAllowedException>(() => readings.Send(0, command, [3, 0, 1]));
        }

        foreach (byte item in (byte[])[0xe2, 0xe3, 0xf3]) // the ones that overwrite the calibration
        {
            Assert.Throws<CommandNotAllowedException>(() => readings.Send(0, 4, [0x17, 0, 0, 0, 0, 0, 0, 0, 0, item, 1]));
        }

        Assert.Equal(Messages, keyboard.Requests);
    }

    [Fact]
    public void ARealKeyboardGetsNothingYet()
    {
        var real = new NotSimulated(SimulatedKeyboard.WithSampleProfiles());
        Assert.Contains("real keyboard", KeyReadings.ProblemOf(real, KeyboardModel.Clipper));
        Assert.Throws<CommandNotAllowedException>(() => KeyReadings.Run(real, () => [], (_, _) => { }, CancellationToken.None));
        Assert.False(KeyReadings.EndLeftover(real));
        Assert.Equal((0, 0), (real.TimesOpened, real.Requests));
        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForReadings(((KeyboardConnector)real).Open()));
    }

    [Fact]
    public void AnotherModelOrFirmwareOrAnotherProgramGetsNothing()
    {
        SimulatedKeyboard vanguard = SimulatedKeyboard.WithSampleProfiles(model: KeyboardModel.VanguardPro96);
        Assert.NotNull(KeyReadings.ProblemOf(vanguard, vanguard.Model));
        Assert.Throws<CommandNotAllowedException>(() => KeyReadings.Run(vanguard, () => [], (_, _) => { }, CancellationToken.None));

        SimulatedKeyboard newer = SimulatedKeyboard.WithSampleProfiles();
        newer.Properties[KeyboardInfo.FirmwareProperty] = [2, 0, 71, 0];
        Assert.Contains("2.0.71", Assert.Throws<KeyboardException>(() => KeyReadings.Run(newer, () => [], (_, _) => { }, CancellationToken.None)).Message);

        SimulatedKeyboard busy = SimulatedKeyboard.WithSampleProfiles();
        busy.Properties[3] = [2, 0, 0, 0];
        Assert.Throws<KeyboardException>(() => KeyReadings.Run(busy, () => [], (_, _) => { }, CancellationToken.None));
        Assert.All((SimulatedKeyboard[])[vanguard, newer, busy], keyboard => Assert.DoesNotContain(keyboard.Requests, request => request[3] == 4));

        SimulatedKeyboard shared = SimulatedKeyboard.WithSampleProfiles();
        Assert.Throws<KeyboardException>(() => KeyReadings.Run(shared, () => ["Web Hub in msedge"], (_, _) => { }, CancellationToken.None));
        Assert.Empty(shared.Requests);
    }

    [Fact]
    public void DepthsArriveAndItStops()
    {
        SimulatedKeyboard keyboard = Keyboard();
        keyboard.Depth = key => key switch { W => 2.0, RightShift => 0.5, A => 9, _ => 0 };
        Dictionary<byte, double> depths = Follow(keyboard);
        Assert.Equal(KeyboardModel.Clipper.Iso.Keys.Order(), depths.Keys.Order());
        Assert.Equal(2.0, depths[W], 0.01);
        Assert.Equal(0.5, depths[RightShift], 0.01);
        Assert.Equal(4.0, depths[A], 0.01);
        Assert.Equal(0, depths[Keys.Fn], 0.01);
        Assert.Equal(Messages, keyboard.Requests.Where(request => request[3] == 4));
        Assert.Null(keyboard.ReadingItem);
        Assert.Null(keyboard.ActiveSession);
    }

    /// <summary>Whatever goes wrong, the last thing that is sent is the message to stop, unless the keyboard is gone or takes nothing any more.</summary>
    [Fact]
    public void ItStopsAfterEveryFailure()
    {
        SimulatedFault[] faults = [SimulatedFault.Unanswered, SimulatedFault.ReplyLost, SimulatedFault.UnpluggedBefore, SimulatedFault.UnpluggedAfter, SimulatedFault.Freezes];
        Parallel.ForEach(faults.SelectMany(fault => Enumerable.Range(0, 4).Select(failing => (fault, failing))), one =>
        {
            (SimulatedFault fault, int failing) = one;
            SimulatedKeyboard keyboard = Keyboard();
            int seen = 0;
            keyboard.Fault = (_, request) => request[3] == 4 && seen++ == failing ? fault : SimulatedFault.None;
            Exception? problem = Record.Exception(() => Follow(keyboard));
            Assert.True(problem is null or KeyboardException or IOException, $"{problem}");
            bool isGone = fault is SimulatedFault.UnpluggedBefore or SimulatedFault.UnpluggedAfter;
            if (!isGone)
            {
                Assert.Equal(Messages[3], keyboard.Requests[^1]);
                Assert.Equal(fault == SimulatedFault.Freezes, problem is KeyboardFrozenException);
            }

            if (fault is SimulatedFault.Unanswered or SimulatedFault.ReplyLost)
            {
                Assert.Null(keyboard.ReadingItem);
            }
        });
    }

    [Fact]
    public void ItStopsWhenTheAppItselfFails()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Assert.Throws<ArithmeticException>(() => KeyReadings.Run(keyboard, () => [], (_, _) => throw new ArithmeticException(), CancellationToken.None));
        Assert.Equal(Messages[3], keyboard.Requests[^1]);
        Assert.Null(keyboard.ReadingItem);
    }

    /// <summary>When the app was ended by force, the keyboard seems not to answer.</summary>
    [Fact]
    public void WhatWasLeftOnIsFoundAndEnded()
    {
        SimulatedKeyboard keyboard = Keyboard();
        Assert.False(KeyReadings.EndLeftover(keyboard));
        Assert.Empty(keyboard.Requests); // it only listened

        keyboard.ReadingItem = 0;
        Assert.Throws<KeyboardTimeoutException>(() => KeyboardSession.Start(keyboard, TimeSpan.FromMilliseconds(100)));
        keyboard.Requests.Clear();
        Assert.True(KeyReadings.EndLeftover(keyboard));
        Assert.Equal([Messages[3]], keyboard.Requests);
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        Assert.Equal("2.0.70", KeyboardInfo.Read(session).FirmwareVersion);

        keyboard.ReadingItem = 0;
        keyboard.IsConnected = false;
        keyboard.IsConnected = true;
        Assert.Null(keyboard.ReadingItem); // unplugging ends it too
    }

    private static SimulatedKeyboard Keyboard()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.BetweenReadings = TimeSpan.Zero;
        return keyboard;
    }

    /// <summary>Follows the keys until each of them was heard of.</summary>
    private static Dictionary<byte, double> Follow(SimulatedKeyboard keyboard)
    {
        var depths = new Dictionary<byte, double>();
        using var stop = new CancellationTokenSource();
        KeyReadings.Run(keyboard, () => [], (key, depth) =>
        {
            depths[key] = depth;
            if (depths.Count == KeyboardModel.Clipper.Iso.Keys.Count())
            {
                stop.Cancel();
            }
        }, stop.Token);
        return depths;
    }

    private static byte[] Message(params byte[] start) => [.. start, .. new byte[64 - start.Length]];
}
