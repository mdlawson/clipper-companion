using Clipper.Core.Simulation;

namespace Clipper.Core.Tests.Firmware;

public class ConversationTests
{
    public static TheoryData<string> Names => [.. Conversation.All.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void TheSimulatedKeyboardFollowsTheRules(string name)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Conversation.All[name](new Conversation(keyboard.Open(), keyboard.Wait));
    }

    [FirmwareTheory]
    [MemberData(nameof(Names))]
    [Trait("Category", "Firmware")]
    public void TheFirmwareFollowsTheRulesAndTheSimulatedKeyboardAnswersTheSame(string name)
    {
        using var firmware = FirmwareKeyboard.Start();
        using KeyboardSession session = KeyboardSession.Start(firmware);
        Backup factory = BackupReader.Read(session);
        session.End();
        var real = new Conversation(firmware.Open(), firmware.Emulator.Wait);
        Conversation.All[name](real);

        SimulatedKeyboard simulated = SimulatedKeyboard.FromBackup(factory);
        var copy = new Conversation(simulated.Open(), simulated.Wait);
        Conversation.All[name](copy);
        Assert.Equal(real.Answers, copy.Answers);
    }
}
