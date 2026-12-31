using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class KeyboardSessionTests
{
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromMilliseconds(50);

    [Fact]
    public void StartsAndEndsTheSession()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using (KeyboardSession.Start(keyboard))
        {
            Assert.Equal((byte)0x21, keyboard.ActiveSession);
        }

        Assert.Null(keyboard.ActiveSession);
        Assert.Equal([0, 1, 0, 0x1b, 1], keyboard.Requests[0][..5]);
        Assert.Equal(0, keyboard.Requests[0][9]);
        Assert.Equal([0, 1, 0x21, 0x1b, 2, 0, 0, 0, 0, 0x21], keyboard.Requests[^1][..10]);
    }

    [Fact]
    public void EndsTheSessionAfterAnError()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.DropsReply = r => r[3] == 0x02;

        Assert.Throws<KeyboardTimeoutException>(() =>
        {
            using KeyboardSession session = KeyboardSession.Start(keyboard, ShortTimeout);
            session.GetProperty(0x13);
        });

        Assert.Null(keyboard.ActiveSession);
    }

    [Fact]
    public void ReportsALostSession()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.ChangesReply = (request, reply) => reply[1] = request[3] == 0x02 ? (byte)0x0f : (byte)0;
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Throws<SessionLostException>(() => session.GetProperty(0x13));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(KeyboardInfo.TriesWhenPluggedIn - 1)]
    public async Task AKeyboardThatWasJustPluggedInMayAnswerLate(int unanswered)
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        await keyboard.ReplugAsync(TimeSpan.Zero, unanswered);

        KeyboardInfo info = KeyboardInfo.ReadWhenReady(keyboard, ShortTimeout, TimeSpan.Zero);

        Assert.Equal("Simulated keyboard", info.DeviceName);
        Assert.Equal(unanswered + 1, keyboard.Requests.Count(r => r[3] == 0x1b && r[4] == 1));
        Assert.Null(keyboard.ActiveSession);
    }

    [Fact]
    public async Task AKeyboardThatNeverAnswersIsNotAskedForEver()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        await keyboard.ReplugAsync(TimeSpan.Zero, int.MaxValue);

        Assert.Throws<KeyboardTimeoutException>(() => KeyboardInfo.ReadWhenReady(keyboard, ShortTimeout, TimeSpan.Zero));
        Assert.Equal(KeyboardInfo.TriesWhenPluggedIn, keyboard.Requests.Count);
    }

    [Fact]
    public void AFrozenKeyboardIsNotTriedAgain()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.Fault = (_, _) => SimulatedFault.Hangs;

        Assert.Throws<KeyboardFrozenException>(() => KeyboardInfo.ReadWhenReady(keyboard, ShortTimeout, TimeSpan.Zero));
        Assert.Single(keyboard.Requests);
    }

    [Fact]
    public void AKeyboardThatIsGoneAgainIsNotWaitedFor()
    {
        var keyboard = new SimulatedKeyboard { IsConnected = false };

        Assert.Throws<KeyboardNotFoundException>(() => KeyboardInfo.ReadWhenReady(keyboard, ShortTimeout, TimeSpan.Zero));
        Assert.Empty(keyboard.Requests);
    }

    [Fact]
    public void ALateAnswerDoesNotLookLikeAnotherProgram()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.Fault = (index, _) => index switch { 0 => SimulatedFault.Unanswered, 1 => SimulatedFault.ForeignReply, _ => SimulatedFault.None };

        Assert.Equal(0, KeyboardInfo.ReadWhenReady(keyboard, ShortTimeout, TimeSpan.Zero).IgnoredReplies);
    }

    [Fact]
    public void MissingKeyboardIsReported()
    {
        var keyboard = new SimulatedKeyboard { IsConnected = false };
        Assert.Throws<KeyboardNotFoundException>(() => KeyboardSession.Start(keyboard));
    }

    [Fact]
    public void RepliesForOtherProgramsAreIgnoredAndCounted()
    {
        var keyboard = SimulatedKeyboard.WithSampleData(hasOtherProgram: true);
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Equal([2, 0, 70, 0], session.GetProperty(0x13));
        Assert.Equal(2, session.IgnoredReplies);
    }

    [Fact]
    public void MissingPropertiesAndFilesAreNull()
    {
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleData());

        Assert.Null(session.GetProperty(0x7777));
        Assert.Null(session.ReadFile(29000));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(58)]
    [InlineData(59)]
    [InlineData(60)]
    [InlineData(118)]
    [InlineData(1000)]
    public void ReadsFilesOfAnyLength(int length)
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        byte[] contents = [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7))];
        keyboard.Files[29001] = contents;
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Equal(contents, session.ReadFile(29001));
        Assert.False(keyboard.IsFileOpen);
        Assert.Equal((length + 58) / 59, keyboard.Requests.Count(r => r[3] == 0x08));
    }

    [Fact]
    public void ClosesAFileLeftOpenThenTriesOnceMore()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        keyboard.IsFileOpen = true; // in this session

        Assert.Equal([1, 2, 3, 4], session.ReadFile(72));
        Assert.Equal([0x0d, 0x05, 0x0d], keyboard.Requests.Skip(1).Take(3).Select(r => r[3]));
        Assert.Equal([1, 0], keyboard.Requests[2][4..6]);
    }

    [Fact]
    public void AFileLeftOpenByAnEarlierSessionNeedsAnUnplug()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.IsFileOpen = true;
        using (KeyboardSession session = KeyboardSession.Start(keyboard))
        {
            Assert.Throws<FilesBlockedException>(() => session.ReadFile(72));
            Assert.Throws<FilesBlockedException>(() => BackupReader.Read(session)); // not a backup without files
        }

        keyboard.IsConnected = false;
        keyboard.IsConnected = true;
        using KeyboardSession again = KeyboardSession.Start(keyboard);
        Assert.Equal([1, 2, 3, 4], again.ReadFile(72));
    }

    /// <summary>Whatever goes wrong while a file is read, no file is left open while the keyboard still answers.</summary>
    [Fact]
    public void TheFileIsClosedBeforeTheSessionEnds()
    {
        foreach (SimulatedFault fault in Enum.GetValues<SimulatedFault>())
        {
            for (int step = 1; step <= 4 && fault is not (SimulatedFault.Hangs or SimulatedFault.Freezes or SimulatedFault.UnpluggedBefore or SimulatedFault.UnpluggedAfter); step++)
            {
                var keyboard = SimulatedKeyboard.WithSampleData();
                int failAt = step;
                keyboard.Fault = (number, _) => number == failAt ? fault : SimulatedFault.None;
                try
                {
                    using KeyboardSession session = KeyboardSession.Start(keyboard, TimeSpan.FromMilliseconds(50));
                    session.ReadFile(72);
                }
                catch (KeyboardException)
                {
                    // Expected for most.
                }

                // Refused and Ignored are answers to "close" that no program can do anything about.
                bool isCloseRefused = keyboard.Requests[failAt][3] == Command.Unbind && fault is SimulatedFault.Refused or SimulatedFault.Ignored;
                Assert.True(!keyboard.IsFileStuck || isCloseRefused, $"{fault} at {failAt}");
                Assert.Null(keyboard.ActiveSession);
            }
        }
    }

    [Fact]
    public void TheEndNeedsTheSessionNumberInTheHeaderToo()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        using IHidTransport other = keyboard.Open();
        byte[] request = new byte[64];
        (request[1], request[3], request[4], request[9]) = (1, Command.Session, 2, 0x21);
        other.Write(request);
        Assert.Equal(Frame.NoSessionError, other.Read(TimeSpan.Zero)![Frame.ErrorOffset]);
        Assert.NotNull(keyboard.ActiveSession);

        session.End();
        Assert.Null(keyboard.ActiveSession);
    }

    [Fact]
    public void ReadingNeedsADescriptionAndStopsAtTheEnd()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        session.OpenFile(72);
        Assert.Equal(2, session.Send(Command.Read, 0)[Frame.StatusOffset]);
        session.Send(Command.Describe, 0);
        Assert.Equal(0, session.Send(Command.Read, 0)[Frame.StatusOffset]);
        Assert.Equal(2, session.Send(Command.Read, 0)[Frame.StatusOffset]);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(300)]
    public void AnUnfinishedWriteOfLessThan256BytesKeepsTheOldContents(int length)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[29500] = [7, 7];
        keyboard.Properties[3] = [2, 0, 0, 0];
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        session.OpenFile(29500);
        using IHidTransport transport = keyboard.OpenSimulated();
        byte[] request = [0, 1, 0x21, Command.BeginWrite, 0, .. BitConverter.GetBytes(length), .. new byte[55]];
        SendTo(transport, [0, 1, 0x21, Command.Unbind, 1]);
        SendTo(transport, [0, 1, 0x21, Command.Open, 0, 0x3c, 0x73]);
        SendTo(transport, request);
        SendTo(transport, [0, 1, 0x21, Command.Unbind, 1]);
        Assert.Equal(2, keyboard.Files[29500].Length);

        SendTo(transport, [0, 1, 0x21, Command.Delete, 0x3d, 0x73]);
        Assert.Equal(0, transport.Read(TimeSpan.Zero)![Frame.StatusOffset]); // it wasn't there

        static void SendTo(IHidTransport transport, byte[] start)
        {
            while (transport.Read(TimeSpan.Zero) is not null)
            {
                // Only the last answer matters.
            }

            byte[] request = new byte[64];
            start.CopyTo(request, 0);
            transport.Write(request);
        }
    }

    [Fact]
    public void AnUnconfirmedEndIsAnError()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        KeyboardSession session = KeyboardSession.Start(keyboard);
        keyboard.ActiveSession = null;
        keyboard.ChangesReply = (_, reply) => reply[1] = Frame.NoSessionError;
        Assert.Throws<SessionLostException>(session.End);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 5)]
    [InlineData(1, 0)]
    public void OnlyStatusSixMeansThereIsNoSuchFile(byte error, byte status)
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        Assert.Null(session.ReadFile(29999));
        keyboard.ChangesReply = (request, reply) => (reply[1], reply[4]) = request[3] == Command.Open ? (error, status) : (reply[1], reply[4]);
        Assert.Throws<KeyboardReplyException>(() => session.ReadFile(29999));
    }

    [Fact]
    public void AnUnknownAnswerIsAnErrorNotAMissingFile()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.ChangesReply = (request, reply) => reply[4] = request[3] == 0x0d ? (byte)3 : reply[4];
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Throws<KeyboardReplyException>(() => session.ReadFile(72));
        Assert.Equal(1, keyboard.Requests.Count(r => r[3] == 0x0d));
    }

    [Fact]
    public void AnImpossibleLengthIsRefusedAndTheFileIsClosed()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.ChangesReply = (request, reply) =>
        {
            if (request[3] == 0x09)
            {
                BitConverter.GetBytes(4_000_001).CopyTo(reply, 7);
            }
        };
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Throws<KeyboardReplyException>(() => session.ReadFile(72));
        Assert.False(keyboard.IsFileOpen);
        Assert.DoesNotContain(keyboard.Requests, r => r[3] == 0x08);
    }

    [Fact]
    public void ClosesTheFileWhenReadingFails()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.ChangesReply = (request, reply) => reply[4] = request[3] == 0x08 ? (byte)9 : reply[4];
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        Assert.Throws<KeyboardReplyException>(() => session.ReadFile(72));
        Assert.False(keyboard.IsFileOpen);
    }

    [Fact]
    public void ReadsFirmwareAndProfileNames()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.Properties[0x0013] = [2, 0, 0x46, 0];
        using KeyboardSession session = KeyboardSession.Start(keyboard);

        KeyboardInfo info = KeyboardInfo.Read(session);

        Assert.Equal("2.0.70", info.FirmwareVersion);
        Assert.Equal(["Everyday", "Café 日本", "Games"], FileReferences.ProfileIds(info.Files[15]).Select(id => FileReferences.ProfileName(info.Files[id])));
        Assert.Equal(0, info.IgnoredReplies);
    }

    [Fact]
    public void TwoMissingAnswersInARowMeanFrozen()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard, ShortTimeout);
        keyboard.DropsReply = _ => true;
        Assert.Throws<KeyboardTimeoutException>(() => session.GetProperty(1));
        Assert.Throws<KeyboardFrozenException>(() => session.GetProperty(1));
        int sent = keyboard.Requests.Count;
        Assert.Throws<KeyboardFrozenException>(() => session.GetProperty(1));
        session.Dispose();
        Assert.Equal(sent, keyboard.Requests.Count);
    }

    [Fact]
    public void AnAnswerInBetweenStartsTheCountAgain()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard, ShortTimeout);
        for (int i = 0; i < 3; i++)
        {
            keyboard.DropsReply = _ => true;
            Assert.Throws<KeyboardTimeoutException>(() => session.GetProperty(1));
            keyboard.DropsReply = null;
            Assert.NotNull(session.GetProperty(1));
        }
    }

    [Fact]
    public void ASendThatNeverReturnsDoesNotHangTheApp()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard, ShortTimeout, sendTimeout: TimeSpan.FromMilliseconds(500));
        keyboard.Fault = (_, _) => SimulatedFault.Hangs;
        Assert.Throws<KeyboardFrozenException>(() => session.GetProperty(1));
        int sent = keyboard.Requests.Count;
        Assert.Throws<KeyboardFrozenException>(() => session.ReadFile(72));
        Assert.Equal(sent, keyboard.Requests.Count);
    }
}
