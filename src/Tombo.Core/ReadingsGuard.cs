namespace Tombo.Core;

/// <summary>
/// Allows exactly four messages of the command for the factory, compared byte by byte, see docs/firmware.md. Never add another one: others of the
/// same command overwrite the calibration, and differ in one number only.
/// </summary>
internal sealed class ReadingsGuard : IWriteGuard
{
    public const byte Command = 0x04;

    /// <summary>How far every key is pressed, again and again until <see cref="Stop"/>.</summary>
    public static ReadOnlySpan<byte> Start => [0x17, 0, 0, 0, 0, 0, 0, 0, 0, Readings, 1];

    /// <summary>What every key reads at rest, once.</summary>
    public static ReadOnlySpan<byte> StartRest => [0x17, 0, 0, 0, 0, 0, 0, 0, 0, Rest, 1];

    /// <summary>What every key reads at the bottom, once.</summary>
    public static ReadOnlySpan<byte> StartBottom => [0x17, 0, 0, 0, 0, 0, 0, 0, 0, Bottom, 1];

    public static ReadOnlySpan<byte> Stop => [0x05];

    public const byte Readings = 0x00, Rest = 0x06, Bottom = 0x07;

    public void Observe(ReadOnlySpan<byte> request)
    {
    }

    public bool Allows(ReadOnlySpan<byte> request) => request.Length == 64 && request.StartsWith((ReadOnlySpan<byte>)[0, 1, 0, Command])
        && (Is(request, Start) || Is(request, StartRest) || Is(request, StartBottom) || Is(request, Stop));

    private static bool Is(ReadOnlySpan<byte> request, ReadOnlySpan<byte> data) =>
        request[Frame.DataOffset..].StartsWith(data) && request[(Frame.DataOffset + data.Length)..].IndexOfAnyExcept((byte)0) < 0;
}
