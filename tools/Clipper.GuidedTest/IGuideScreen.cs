namespace Clipper.GuidedTest;

/// <summary>The person asked to stop. What was changed still has to be put back.</summary>
public sealed class StopRequestedException : Exception;

/// <summary>What the person sees and answers with. Tests answer by themselves.</summary>
public interface IGuideScreen
{
    void Say(string line);

    /// <summary>Asks for a word and Enter. Returns it in lower case.</summary>
    string Ask(string question);

    /// <summary>Asks for one of these letters.</summary>
    char Choose(string question, string letters);

    /// <summary>Shows what arrives from the keyboard until the person presses Enter.</summary>
    /// <param name="virtualKey">A key to look for that a terminal gets nothing from, as Windows numbers it.</param>
    void Watch(int? virtualKey, string? name);
}
