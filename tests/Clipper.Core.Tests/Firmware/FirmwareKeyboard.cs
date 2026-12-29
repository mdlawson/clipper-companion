namespace Clipper.Core.Tests.Firmware;

/// <summary>Lets the app's code use an emulated keyboard. It has no USB, and can't reach a real keyboard.</summary>
internal sealed class FirmwareKeyboard(IFirmwareEmulator emulator) : KeyboardConnector, IDisposable
{
    private const ushort VersionProperty = 0x13;

    public override event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    /// <summary>Null when the firmware tests can run.</summary>
    public static string? WhyNot => "NOT CHECKED against the firmware: the emulator isn't part of the project yet, see tools/firmware/README.md.";

    public IFirmwareEmulator Emulator => emulator;

    /// <summary>It is not a real keyboard, so it may get the changes that a real one must still refuse.</summary>
    internal override bool IsSimulated => true;

    /// <summary>The one place that chooses an emulator.</summary>
    public static FirmwareKeyboard Start() => throw new NotSupportedException(WhyNot);

    public override bool IsPresent() => true;

    public void Dispose() => emulator.Dispose();

    internal override IHidTransport Open() => new Transport(emulator);

    private sealed class Transport(IFirmwareEmulator emulator) : IHidTransport
    {
        private readonly Queue<byte[]> _replies = [];

        public string DeviceName => "Firmware in an emulator";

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
