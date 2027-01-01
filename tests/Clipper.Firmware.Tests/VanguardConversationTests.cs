using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Firmware.Tests;

/// <summary>Whether the simulated Vanguard gives the same errors as the firmware, for what the app sends and for what can go wrong with it.</summary>
/// <remarks>It is stricter in two ways: the firmware also answers questions without a session, and opens a file while another one is open.</remarks>
public class VanguardConversationTests
{
    private const ushort Profile = 28000, Missing = 30000;

    [VanguardFact]
    public void TheSimulatedKeyboardAnswersLikeTheFirmware()
    {
        using var firmware = new VanguardKeyboard();
        SimulatedKeyboard simulated = SimulatedKeyboard.WithSampleProfiles(model: KeyboardModel.VanguardPro96);
        simulated.Files.Remove(Missing);
        List<string> real = Talk(firmware.Open()), copy = Talk(simulated.Open());
        Assert.Equal(real, copy);
        Assert.Contains(real, answer => answer.EndsWith("0/6", StringComparison.Ordinal));
    }

    private static List<string> Talk(IHidTransport transport)
    {
        var answers = new List<string>();
        byte session = 0;
        session = Send("start", Command.Session, 1, 9, 8, 7, 6, 0)[9];
        Send("software mode", Command.Set, 3, 0, 2, 0, 0, 0);
        foreach ((ushort id, int value) in ((ushort, int)[])
        [
            (1, 8), (69, 2), (99, 3), (225, 2), (227, 2), (229, 0), (229, 8), (235, 2), (236, 2), (238, 2), (239, 2), (250, 2), (252, 3), (256, 2), (257, 3),
            (2, 1001), (234, 1001), (19, 0), (62, 0), (65, 0), (155, 1), (156, 1), (278, 1), (5000, 0), (69, 1), (69, 0), (99, 1), (229, 7), (2, 400),
        ])
        {
            Send($"setting {id} to {value}", Command.Set, [.. U16(id), .. BitConverter.GetBytes(value)]);
        }

        Send("open nothing", Command.Open, [0, .. U16(Missing)]);
        Send("read nothing", Command.Read, 0);
        Send("delete nothing", Command.Delete, U16(Missing));
        Send("delete the list", Command.Delete, U16(FileReferences.ProfileListId));
        Send("create", Command.Create, U16(Missing));
        Send("open", Command.Open, [0, .. U16(Missing)]);
        byte[] contents = [.. Enumerable.Range(0, 2500).Select(i => (byte)(i * 7))];
        Send("write", Command.BeginWrite, [0, .. BitConverter.GetBytes(contents.Length), .. contents[..1015]]);
        Send("write more", Command.WriteMore, [0, .. contents[1015..2034]]);
        Send("write the rest", Command.WriteMore, [0, .. contents[2034..]]);
        Send("close", Command.Unbind, 1, 0);
        Send("open again", Command.Open, [0, .. U16(Missing)]);
        Send("read too early", Command.Read, 0);
        Send("close", Command.Unbind, 1, 0);
        Send("open to read", Command.Open, [0, .. U16(Missing)]);
        byte[] description = Send("describe", Command.Describe, 0);
        answers.Add($"length {BitConverter.ToInt32(description, 7)}");
        byte[] read = [.. Send("read", Command.Read, 0)[5..], .. Send("read on", Command.Read, 0)[5..], .. Send("read the end", Command.Read, 0)[5..]];
        Assert.Equal(contents, read[..contents.Length]);
        Send("read past the end", Command.Read, 0);
        Send("close", Command.Unbind, 1, 0);
        Send("delete", Command.Delete, U16(Missing));
        Send("open what was deleted", Command.Open, [0, .. U16(Missing)]);
        Send("normal mode", Command.Set, 3, 0, 1, 0, 0, 0);
        Send("stop", Command.Session, 2, 0, 0, 0, 0, session);
        Send("after the end", Command.Get, 62, 0);
        return answers;

        byte[] Send(string what, byte command, params byte[] data)
        {
            byte[] request = new byte[KeyboardModel.VanguardPro96.MessageLength];
            (request[1], request[2], request[3]) = (1, session, command);
            data.CopyTo(request, 4);
            transport.Write(request);
            byte[] reply = transport.Read(TimeSpan.Zero) ?? throw new InvalidOperationException($"No answer to: {what}");
            answers.Add($"{what}: {reply[Frame.ErrorOffset]}/{reply[Frame.StatusOffset]}");
            return reply;
        }
    }

    private static byte[] U16(ushort value) => BitConverter.GetBytes(value);
}
