using Clipper.Core.Simulation;
using Clipper.GuidedTest;

namespace Clipper.Core.Tests;

/// <summary>The guided test without waiting, as each session starts it.</summary>
internal static class GuidedRuns
{
    public static GuidedRun Make(int session, KeyboardConnector keyboard, string folder, Person person, Func<IReadOnlyList<string>>? others = null, bool isRehearsed = false)
    {
        string saves = Path.Combine(folder, "Saves");
        var saver = new ProfileSaver(keyboard, saves, Path.Combine(folder, "Unfinished"), () => []) { Wait = _ => { }, SendTimeout = TimeSpan.FromMilliseconds(200) };
        var settings = new SettingsSaver(keyboard, saves, () => []) { Wait = _ => { } };
        var list = new ProfileListSaver(keyboard, saves, saver.Unfinished, () => []) { Wait = _ => { } };
        var guide = new Guide(keyboard, folder, person, others ?? (() => []), (keyboard as SimulatedKeyboard ?? new SimulatedKeyboard()).SwitchProfile, person.Wait ?? (_ => { }));
        return Sessions.Make(session, guide, saver, settings, list, isRehearsed ? null : (_, _, _) => { });
    }
}

internal sealed class WindowClosedException : Exception;

/// <summary>Answers like a person who says yes to everything, unless told otherwise.</summary>
internal sealed class Person : IGuideScreen
{
    private readonly List<string> _said = [];

    public int StopAt { get; init; }

    public int CloseAt { get; init; }

    public char Answer { get; init; } = 'y';

    public bool Repairs { get; init; }

    public bool IsOnlyPuttingBack { get; init; }

    public Func<string, bool> SaysYes { get; init; } = _ => true;

    /// <summary>Gets everything that is said and asked, for doing something to the keyboard then.</summary>
    public Action<string>? Does { get; init; }

    public Action<TimeSpan>? Wait { get; init; }

    public List<string> Questions { get; } = [];

    public int Count { get; private set; }

    public int Choices { get; private set; }

    public int Saves { get; private set; }

    public string Text => string.Join("\n", _said);

    public void Say(string line)
    {
        _said.Add(line);
        Saves += line.StartsWith("Saving.", StringComparison.Ordinal) ? 1 : 0;
        Does?.Invoke(line);
    }

    public string Ask(string question)
    {
        Next(question);
        return question.StartsWith("Type repair", StringComparison.Ordinal) ? Repairs ? "repair" : ""
            : question.Contains("from the beginning") ? IsOnlyPuttingBack ? "" : "yes"
            : question.StartsWith("Type yes", StringComparison.Ordinal) && SaysYes(question) ? "yes" : "";
    }

    public char Choose(string question, string letters)
    {
        Choices++;
        Next(question);
        Assert.Contains(Answer, letters);
        return Answer;
    }

    public void Watch(int? virtualKey, string? name) => Next("watch");

    private void Next(string question)
    {
        Questions.Add(question);
        Count++;
        Does?.Invoke(question);
        if (Count == StopAt)
        {
            throw new StopRequestedException();
        }

        if (Count == CloseAt)
        {
            throw new WindowClosedException();
        }
    }
}
