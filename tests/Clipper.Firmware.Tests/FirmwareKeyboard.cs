using Clipper.Core;

namespace Clipper.Firmware.Tests;

/// <summary>Lets the app's code use an emulated keyboard. It has no USB, and can't reach a real keyboard.</summary>
internal sealed class FirmwareKeyboard : KeyboardConnector, IDisposable
{
    private const ushort VersionProperty = 0x13;

    public override event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    public FirmwareEmulator Emulator { get; } = new();

    /// <summary>It is not a real keyboard, so it may get the changes that a real one must still refuse.</summary>
    internal override bool IsSimulated => true;

    public override bool IsPresent() => true;

    public void Dispose() => Emulator.Dispose();

    internal override IHidTransport Open() => new Transport(Emulator);

    private sealed class Transport(FirmwareEmulator emulator) : IHidTransport
    {
        private readonly Queue<byte[]> _replies = [];

        public string DeviceName => "Firmware in an emulator";

        public bool IsSimulated => true;

        public void Write(ReadOnlySpan<byte> request)
        {
            byte[] reply = emulator.Send(request);
            if (request[Frame.CommandOffset] == Command.Get && BitConverter.ToUInt16(request[Frame.DataOffset..]) == VersionProperty && reply[Frame.StatusOffset] == 0)
            {
                ((byte[])[2, 0, 70, 0]).CopyTo(reply, Frame.ReplyDataOffset); // the version comes from hardware that isn't emulated
            }

            _replies.Enqueue(reply);
        }

        public byte[]? Read(TimeSpan timeout) => _replies.TryDequeue(out byte[]? reply) ? reply : null;

        public void Dispose()
        {
        }
    }
}
