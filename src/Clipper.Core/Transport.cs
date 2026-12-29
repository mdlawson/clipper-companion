namespace Clipper.Core;

/// <summary>Raw 64-byte reports, without the Windows report id. Only <see cref="ProtocolChannel"/> may call Write.</summary>
internal interface IHidTransport : IDisposable
{
    string DeviceName { get; }

    /// <summary>Only for a keyboard that isn't real. It gets the kinds of change in <see cref="Formats.NewKinds"/>.</summary>
    bool IsSimulated => false;

    void Write(ReadOnlySpan<byte> request);

    /// <summary>Returns the next report, or null when the timeout passes.</summary>
    byte[]? Read(TimeSpan timeout);
}

/// <summary>Finds the keyboard. Opening it is internal so that everything goes through <see cref="KeyboardSession"/>.</summary>
public abstract class KeyboardConnector
{
    public const int VendorId = 0x1b1c;
    public const int ProductId = 0x2b31;
    public const string UsbId = "1b1c:2b31";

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
