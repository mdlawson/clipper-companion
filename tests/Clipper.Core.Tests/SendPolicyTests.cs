using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class SendPolicyTests
{
    private static readonly byte[] AllowedCommands = [0x02, 0x05, 0x08, 0x09, 0x0d, 0x12, 0x1b];

    [Fact]
    public void EveryCommandOffTheListIsRefusedBeforeReachingTheKeyboard()
    {
        for (int command = 0; command <= 0xff; command++)
        {
            if (AllowedCommands.Contains((byte)command))
            {
                continue;
            }

            for (int first = 0; first <= 0xff; first++)
            {
                var keyboard = SimulatedKeyboard.WithSampleData();
                var channel = new ProtocolChannel(keyboard.Open());

                Assert.Throws<CommandNotAllowedException>(() => channel.Send(1, (byte)command, [(byte)first, 0, 0]));
                Assert.Empty(keyboard.Requests);
            }
        }
    }

    [Theory]
    [InlineData(0x01)] // set
    [InlineData(0x06)]
    [InlineData(0x07)]
    [InlineData(0x0b)]
    [InlineData(0x0c)]
    public void KnownWritingCommandsAreRefused(byte command)
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        var channel = new ProtocolChannel(keyboard.Open());

        Assert.Throws<CommandNotAllowedException>(() => channel.Send(1, command, [3, 0, 1]));
        Assert.Empty(keyboard.Requests);
    }

    [Fact]
    public void FilesCanOnlyBeOpenedForReading()
    {
        for (int mode = 1; mode <= 0xff; mode++)
        {
            var keyboard = SimulatedKeyboard.WithSampleData();
            var channel = new ProtocolChannel(keyboard.Open());

            Assert.Throws<CommandNotAllowedException>(() => channel.Send(1, 0x0d, [(byte)mode, 15, 0]));
            Assert.Empty(keyboard.Requests);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(0xff)]
    public void SessionCommandOnlyStartsOrEnds(byte action)
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        var channel = new ProtocolChannel(keyboard.Open());

        Assert.Throws<CommandNotAllowedException>(() => channel.Send(0, 0x1b, [action]));
        Assert.Empty(keyboard.Requests);
    }

    [Fact]
    public void TooMuchDataIsRefused()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        var channel = new ProtocolChannel(keyboard.Open());

        Assert.Throws<CommandNotAllowedException>(() => channel.Send(1, 0x02, new byte[61]));
        Assert.Empty(keyboard.Requests);
    }

    [Fact]
    public void AllowedCommandsPassThePolicy()
    {
        foreach (byte command in AllowedCommands)
        {
            byte[] frame = new byte[64];
            frame[1] = 1;
            frame[3] = command;
            frame[4] = command == 0x1b ? (byte)1 : (byte)0;
            SendPolicy.Check(frame, KeyboardModel.Clipper);
        }
    }

    [Fact]
    public void ACompleteBackupOnlySendsAllowedCommands()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using (KeyboardSession session = KeyboardSession.Start(keyboard))
        {
            KeyboardInfo.Read(session);
            BackupReader.Read(session);
        }

        Assert.All(keyboard.Requests, r => Assert.Contains(r[3], AllowedCommands));
        Assert.All(keyboard.Requests.Where(r => r[3] == 0x0d), r => Assert.Equal(0, r[4]));
        Assert.All(keyboard.Requests, r => Assert.Equal((64, 0, 1), (r.Length, r[0], r[1])));
    }

    [Fact]
    public void TestsCannotOpenARealKeyboard()
    {
        // HidSharp and Clipper.Hid are the only way to USB, and neither may be deployed with the tests.
        string[] files = [.. Directory.GetFiles(AppContext.BaseDirectory).Select(f => Path.GetFileName(f)!)];
        Assert.DoesNotContain("HidSharp.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Clipper.Hid.dll", files, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Clipper.Trial.dll", files, StringComparer.OrdinalIgnoreCase);
    }
}
