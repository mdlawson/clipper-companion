using Clipper.Core;
using Clipper.Formats;

namespace Clipper.Firmware.Tests;

/// <summary>Lets the app's code use an emulated Vanguard. It has no USB, and can't reach a real keyboard.</summary>
internal sealed class VanguardKeyboard : KeyboardConnector, IDisposable
{
    public override event EventHandler? DevicesChanged
    {
        add { }
        remove { }
    }

    public VanguardEmulator Emulator { get; } = new();

    internal override bool IsSimulated => true;

    public override bool IsPresent() => true;

    public void Dispose() => Emulator.Dispose();

    internal override IHidTransport Open() => new Transport(Emulator);

    private sealed class Transport(VanguardEmulator emulator) : IHidTransport
    {
        private readonly Queue<byte[]> _replies = [];

        public string DeviceName => "Firmware in an emulator";

        public KeyboardModel Model => KeyboardModel.VanguardPro96;

        public bool IsSimulated => true;

        public void Write(ReadOnlySpan<byte> request)
        {
            try
            {
                _replies.Enqueue(emulator.Send(request));
            }
            catch (FirmwareCrashedException)
            {
                // No answer comes any more.
            }
        }

        public byte[]? Read(TimeSpan timeout) => _replies.TryDequeue(out byte[]? reply) ? reply : null;

        public void Dispose()
        {
        }
    }
}
