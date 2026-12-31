namespace ClipperCompanion.ViewModels;

/// <summary>Remembers why the keyboard has to be unplugged, and whether that has happened, so that the messages about it go away by themselves.</summary>
internal sealed class UnplugReminder
{
    /// <summary>The message on show that asks to unplug the keyboard, or null.</summary>
    private string? _message;

    /// <summary>Whether an answer now means that it was unplugged: it was gone, or it had stopped answering.</summary>
    private bool _isDone;

    /// <summary>True after a save that may have left a lighting layer running, until the keyboard was unplugged.</summary>
    public bool MayHaveLeftover { get; private set; }

    /// <summary>After a save, unplugging it earlier doesn't count.</summary>
    public void StartAgain(bool leavesLayer = false)
    {
        _isDone = false;
        MayHaveLeftover |= leavesLayer;
    }

    /// <param name="message">What asks for it, or null when nothing does.</param>
    /// <param name="isDone">Whether the next answer means that it was unplugged.</param>
    public void Expect(string? message, bool isDone) => (_message, _isDone) = (message, isDone);

    public void KeyboardIsGone() => _isDone = true;

    /// <summary>Another message may have replaced the one about unplugging by now.</summary>
    public void KeyboardAnswered(ResultMessage result)
    {
        if (!_isDone)
        {
            return;
        }

        MayHaveLeftover = false;
        if (_message is not null && result.Detail == _message)
        {
            result.Close();
        }

        _message = null;
    }
}
