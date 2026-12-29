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
}
