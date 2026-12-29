namespace Clipper.Core;

public class KeyboardException(string message, Exception? inner = null) : Exception(message, inner);

public sealed class KeyboardNotFoundException() : KeyboardException("No supported keyboard is connected.");

public sealed class KeyboardTimeoutException(byte command)
    : KeyboardException($"The keyboard did not reply to command 0x{command:x2}.");

/// <summary>Nothing more is sent after this, because it could make things worse.</summary>
public sealed class KeyboardFrozenException()
    : KeyboardException("The keyboard stopped responding. Unplug it and plug it in again.");

public sealed class OtherProgramException() : KeyboardException("Another program is using the keyboard.");

public sealed class SessionLostException() : KeyboardException("The keyboard ended the session.");

/// <summary>Every file would fail the same way.</summary>
public sealed class FilesBlockedException()
    : KeyboardException("An earlier program left a file open, so the keyboard can't open any. Unplug the keyboard and plug it in again.");

/// <summary>The keyboard replied, but not with something usable. Affects one file, not the whole session.</summary>
public sealed class KeyboardReplyException(string message) : KeyboardException(message);

/// <summary>Thrown before anything reaches the keyboard.</summary>
public sealed class CommandNotAllowedException(string message) : InvalidOperationException(message);

/// <summary>There are files that no profile refers to and that the backup doesn't have. Nothing was written yet.</summary>
internal sealed class UnknownFilesException() : KeyboardException("There are unknown files where the profile would go.");
