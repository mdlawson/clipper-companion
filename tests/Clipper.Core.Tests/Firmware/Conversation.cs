namespace Clipper.Core.Tests.Firmware;

/// <summary>
/// Talks to a keyboard below everything else in this project, and checks the answers against the rules in docs/firmware.md. The rules
/// are written by hand: never fill them in from what a keyboard answered.
/// </summary>
internal sealed class Conversation(IHidTransport transport, Action<int> wait)
{
    private const int NoSession = 15, NoFile = 6, FileOpen = 7, NothingToRead = 2;
    private const ushort List = 15, Profile = 28000, Another = 28001, Missing = 30000;

    private byte _session;

    /// <summary>Every answer, for comparing two keyboards. The number of the session is left out: each keyboard may choose its own.</summary>
    public List<string> Answers { get; } = [];

    public static Dictionary<string, Action<Conversation>> All { get; } = new()
    {
        ["sessions"] = talk =>
        {
            talk.Expect(NoSession, 0, Command.Get, 62, 0);
            talk.Start();
            talk.Expect(0, 0, Command.Ping);
            byte old = talk._session;
            talk._session = 0;
            talk.Expect(NoSession, 0, Command.Session, 2, 0, 0, 0, 0, old); // the number has to be in the header as well
            talk._session = old;
            talk.Stop();
            talk._session = old;
            talk.Expect(NoSession, 0, Command.Ping);
        },
        ["a file that isn't there"] = talk =>
        {
            talk.Start(isWriting: true);
            talk.Expect(0, NoFile, Command.Open, [0, .. U16(Missing)]);
            talk.Expect(0, NoFile, Command.Describe, 0);
            talk.Expect(0, NoFile, Command.Read, 0);
            talk.Expect(0, NoFile, Command.BeginWrite, 0, 1, 0, 0, 0, 7);
            talk.Expect(0, NoFile, Command.Unbind, 1, 0);
            talk.Expect(0, 0, Command.Delete, U16(Missing)); // no error
            talk.Expect(0, NoFile, Command.Delete, U16(List)); // the list can't be deleted
            talk.Stop();
        },
        ["reading"] = talk =>
        {
            talk.Start();
            talk.Expect(0, 0, Command.Open, [0, .. U16(Profile)]);
            talk.Expect(0, NothingToRead, Command.Read, 0); // it wants to be asked for the length first, and then needs a new start
            talk.Expect(0, 0, Command.Unbind, 1, 0);
            talk.Expect(0, 0, Command.Open, [0, .. U16(Profile)]);
            talk.Expect(0, 0, Command.Describe, 0);
            talk.Expect(0, 0, Command.Read, 0);
            talk.Expect(0, NothingToRead, Command.Read, 0); // a profile fits into one answer
            talk.Expect(0, 0, Command.Unbind, 1, 0);
            talk.Stop();
        },
        ["writing"] = talk =>
        {
            talk.Start(isWriting: true);
            talk.Expect(0, NoFile, Command.Open, [0, .. U16(Missing)]);
            talk.Expect(0, 0, Command.Create, U16(Missing));
            foreach (int length in (int[])[1, 55, 56, 114, 115, 255, 256, 257, 4096])
            {
                byte[] contents = [.. Enumerable.Range(0, length).Select(i => (byte)(i * 7))];
                talk.Write(contents, length);
                Assert.Equal(contents, talk.Read());
            }

            talk.Write([.. Enumerable.Repeat((byte)1, 200)], 100); // these stop too early, without an error
            Assert.Equal(4096, talk.Read().Length);
            talk.Write([.. Enumerable.Repeat((byte)1, 700)], 600);
            Assert.Equal(Enumerable.Repeat((byte)1, 512), talk.Read());

            talk.Expect(0, 0, Command.Delete, U16(Missing));
            talk.Expect(0, NoFile, Command.Open, [0, .. U16(Missing)]);
            talk.Stop();
        },
        ["a file left open"] = talk =>
        {
            talk.Start(isWriting: true);
            talk.Expect(0, 0, Command.Open, [0, .. U16(Profile)]);
            talk.Expect(1, FileOpen, Command.Open, [0, .. U16(Another)]);
            talk.Expect(0, FileOpen, Command.Create, U16(Missing));
            talk.Expect(0, FileOpen, Command.Delete, U16(Missing));
            talk.Expect(0, 0, Command.Unbind, 1, 0); // in the same session it can still be closed
            talk.Expect(0, 0, Command.Open, [0, .. U16(Another)]);
            talk.Stop();

            talk.Start(); // but not in another one
            talk.Expect(1, FileOpen, Command.Open, [0, .. U16(Profile)]);
            talk.Expect(0, NoFile, Command.Unbind, 1, 0);
            talk.Expect(1, FileOpen, Command.Open, [0, .. U16(Profile)]);
            talk.Stop();
        },
        ["nothing sent for two minutes"] = talk =>
        {
            talk.Start(isWriting: true);
            talk.Wait(119);
            talk.Expect(0, 0, Command.Ping);
            talk.Wait(119);
            Assert.Equal(2, talk.Expect(0, 0, Command.Get, 3, 0)[Frame.ReplyDataOffset]);
            talk.Wait(122);
            talk.Expect(NoSession, 0, Command.Get, 3, 0);
            talk._session = 0;
            talk.Start();
            Assert.Equal(1, talk.Expect(0, 0, Command.Get, 3, 0)[Frame.ReplyDataOffset]);
            talk.Stop();
        },
        ["settings out of range"] = talk =>
        {
            talk.Start();
            foreach ((ushort id, int value, int status) in ((ushort, int, int)[])
            [
                (1, 8, 1), (69, 2, 1), (99, 3, 1), (155, 3, 1), (156, 3, 1), (278, 3, 1), (225, 2, 1), (227, 2, 1), (229, 0, 1), (229, 8, 1), (235, 2, 1),
                (236, 2, 1), (238, 2, 1), (239, 2, 1), (250, 2, 1), (252, 3, 1), (256, 2, 1), (257, 3, 1), (2, 1001, 15), (234, 1001, 15), (19, 0, 4), (62, 0, 4), (65, 0, 4), (5000, 0, 4),
            ])
            {
                talk.Expect(0, status, Command.Set, [.. U16(id), .. BitConverter.GetBytes(value)]);
            }

            talk.Stop();
        },
    };

    private void Start(bool isWriting = false)
    {
        _session = Expect(0, 0, Command.Session, 1, 9, 8, 7, 6, 0)[9];
        if (isWriting)
        {
            Expect(0, 0, Command.Set, 3, 0, 2, 0, 0, 0);
        }
    }

    private void Stop()
    {
        Expect(0, 0, Command.Session, 2, 0, 0, 0, 0, _session);
        _session = 0;
    }

    private void Wait(int ticks) => wait(ticks);

    private void Write(byte[] contents, int sent)
    {
        Expect(0, 0, Command.Open, [0, .. U16(Missing)]);
        Expect(0, 0, Command.BeginWrite, [0, .. BitConverter.GetBytes(contents.Length), .. contents[..Math.Min(55, sent)]]);
        for (int at = 55; at < sent; at += 59)
        {
            Expect(0, 0, Command.WriteMore, [0, .. contents[at..Math.Min(at + 59, sent)]]);
        }

        Expect(0, 0, Command.Unbind, 1, 0);
    }

    private byte[] Read()
    {
        Expect(0, 0, Command.Open, [0, .. U16(Missing)]);
        int length = BitConverter.ToInt32(Expect(0, 0, Command.Describe, 0), 7);
        byte[] contents = [];
        while (contents.Length < length)
        {
            contents = [.. contents, .. Expect(0, 0, Command.Read, 0)[Frame.ReplyDataOffset..]];
        }

        Expect(0, 0, Command.Unbind, 1, 0);
        return contents[..length];
    }

    private byte[] Expect(int error, int status, byte command, params byte[] data)
    {
        byte[] request = [0, 1, _session, command, .. data, .. new byte[60 - data.Length]];
        transport.Write(request);
        byte[] reply = transport.Read(TimeSpan.Zero) ?? throw new InvalidOperationException("No answer.");
        Assert.True((error, status) == (reply[Frame.ErrorOffset], reply[Frame.StatusOffset]),
            $"Answer {Answers.Count + 1}, {Convert.ToHexString(request[..16])}: error {reply[Frame.ErrorOffset]} and status {reply[Frame.StatusOffset]} instead of {error} and {status}");
        byte[] kept = [.. reply];
        kept[Frame.SessionOffset] = 0;
        kept[9] = command == Command.Session ? (byte)0 : kept[9];
        Answers.Add($"{Convert.ToHexString(request[3..8])}: {Convert.ToHexString(kept)}");
        return reply;
    }

    private static byte[] U16(ushort value) => BitConverter.GetBytes(value);
}
