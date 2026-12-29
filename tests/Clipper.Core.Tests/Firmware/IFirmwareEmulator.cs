namespace Clipper.Core.Tests.Firmware;

/// <summary>The keyboard's own firmware 2.0.70 running in an emulator, with factory settings. Each call fails when the firmware has crashed.</summary>
internal interface IFirmwareEmulator : IDisposable
{
    /// <summary>Gives it a report of 64 bytes and returns its answer.</summary>
    byte[] Send(ReadOnlySpan<byte> report);

    /// <summary>Lets time pass without a command, in ticks of the timer that ends a session.</summary>
    void Wait(int ticks);

    /// <summary>Draws this many frames of the lighting.</summary>
    void Draw(int frames);

    /// <summary>Presses a key, by its code on the keyboard, and returns the usages the computer gets.</summary>
    IReadOnlyList<int> Press(int key);

    /// <summary>Cuts the power and starts it again with the same storage.</summary>
    void Replug();

    FirmwareState State();
}

/// <param name="Layers">Lighting layers that are running.</param>
/// <param name="Warnings">Damage since the last call, such as a file written over the next one.</param>
internal sealed record FirmwareState(int Mode, int Layers, bool IsFileOpen, IReadOnlyList<string> Warnings);
