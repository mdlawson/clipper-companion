using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>Stands for a USB keyboard. It answers like one, but counts what it gets.</summary>
internal sealed class NotSimulated(SimulatedKeyboard inner) : KeyboardConnector
{
    public override event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    public int TimesOpened { get; private set; }

    public int Requests { get; private set; }

    public override bool IsPresent() => true;

    internal override IHidTransport Open()
    {
        TimesOpened++;
        return new Transport(this, inner.Open());
    }

    private sealed class Transport(NotSimulated owner, IHidTransport inner) : IHidTransport
    {
        public string DeviceName => inner.DeviceName;

        public KeyboardModel Model => inner.Model;

        public void Write(ReadOnlySpan<byte> request)
        {
            owner.Requests++;
            inner.Write(request);
        }

        public byte[]? Read(TimeSpan timeout) => inner.Read(timeout);

        public void Dispose() => inner.Dispose();
    }
}
