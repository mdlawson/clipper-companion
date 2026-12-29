using Clipper.Core;
using Clipper.Core.Simulation;
using Clipper.Core.Tests.Firmware;

namespace Clipper.Firmware.Tests;

public class ConversationTests
{
    public static TheoryData<string> Names => [.. Conversation.All.Keys];

    /// <summary>The simulated keyboard has to give the firmware's answers byte for byte.</summary>
    [FirmwareTheory]
    [MemberData(nameof(Names))]
    public void TheFirmwareFollowsTheRulesAndTheSimulatedKeyboardAnswersTheSame(string name)
    {
        using var firmware = new FirmwareKeyboard();
        var real = new Conversation(firmware.Open(), firmware.Emulator.Wait);
        SimulatedKeyboard simulated = SimulatedKeyboard.FromBackup(new Backup(DateTimeOffset.UnixEpoch, "", [], new Dictionary<ushort, byte[]> { [3] = [1, 0, 0, 0] }, firmware.Emulator.Files()));
        var copy = new Conversation(simulated.Open(), simulated.Wait);

        Conversation.All[name](real);
        Conversation.All[name](copy);
        Assert.Equal(real.Answers, copy.Answers);
    }
}
