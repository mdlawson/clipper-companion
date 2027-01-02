using Tombo.Core;
using Tombo.Formats;

namespace Tombo.Firmware.Tests;

/// <summary>Lets the app's code use an emulated keyboard. It has no USB, and can't reach a real keyboard.</summary>
internal sealed class FirmwareKeyboard : KeyboardConnector, IDisposable
{
    private const ushort VersionProperty = 0x13, BrightnessProperty = 2, GameBrightnessProperty = 234;

    // What the emulator can't know, because it comes from hardware: the version, and both kinds of brightness, which it always reads as 0.
    private readonly Dictionary<ushort, byte[]> _hardware = new() { [VersionProperty] = [2, 0, 70, 0], [BrightnessProperty] = [0xf4, 1, 0, 0], [GameBrightnessProperty] = [0xe8, 3, 0, 0] };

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

    internal override IHidTransport Open() => new Transport(Emulator, _hardware);

    private sealed class Transport(FirmwareEmulator emulator, Dictionary<ushort, byte[]> hardware) : IHidTransport
    {
        private readonly Queue<byte[]> _replies = [];

        public string DeviceName => "Firmware in an emulator";

        public KeyboardModel Model => KeyboardModel.Clipper;

        public bool IsSimulated => true;

        public void Write(ReadOnlySpan<byte> request)
        {
            byte[] reply = emulator.Send(request);
            if (request[Frame.CommandOffset] is Command.Get or Command.Set && reply[Frame.StatusOffset] == 0
                && BitConverter.ToUInt16(request[Frame.DataOffset..]) is var id && hardware.TryGetValue(id, out byte[]? value))
            {
                if (request[Frame.CommandOffset] == Command.Set)
                {
                    hardware[id] = request.Slice(Frame.DataOffset + 2, 4).ToArray();
                }
                else
                {
                    value.CopyTo(reply, Frame.ReplyDataOffset);
                }
            }

            _replies.Enqueue(reply);
        }

        public byte[]? Read(TimeSpan timeout) => _replies.TryDequeue(out byte[]? reply) ? reply : emulator.NextReading();

        public void Dispose()
        {
        }
    }
}
