using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Raw reports of the length that the model has, without the Windows report id. Only <see cref="ProtocolChannel"/> may call Write.</summary>
internal interface IHidTransport : IDisposable
{
    string DeviceName { get; }

    /// <summary>Decides how long the messages are, and what may be written.</summary>
    KeyboardModel Model { get; }

    /// <summary>Only for a keyboard that isn't real. It gets the kinds of change in <see cref="Formats.NewKinds"/>.</summary>
    bool IsSimulated => false;

    void Write(ReadOnlySpan<byte> request);

    /// <summary>Returns the next report, or null when the timeout passes.</summary>
    byte[]? Read(TimeSpan timeout);
}

/// <summary>Finds the keyboard. Opening it is internal so that everything goes through <see cref="KeyboardSession"/>.</summary>
public abstract class KeyboardConnector
{
    /// <summary>Raised, on any thread, when a USB device is plugged in or removed.</summary>
    public abstract event EventHandler? DevicesChanged;

    /// <summary>Only a simulated keyboard may get the kinds of change in <see cref="Formats.NewKinds"/>.</summary>
    internal virtual bool IsSimulated => false;

    /// <summary>The kinds of change that this keyboard doesn't get yet, in the words of <see cref="Formats.NewKinds"/>.</summary>
    public IReadOnlyList<string> RefusedKinds => IsSimulated ? [] : Formats.NewKinds.Refused;

    /// <summary>Checks for the keyboard without sending it anything.</summary>
    public abstract bool IsPresent();

    internal abstract IHidTransport Open();
}
