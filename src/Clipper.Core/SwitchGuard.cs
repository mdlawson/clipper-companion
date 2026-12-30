using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Allows only choosing the profile in use: its position once, and the changes of mode around it. No file can be written.</summary>
internal sealed class SwitchGuard(byte position) : IWriteGuard
{
    private bool _wasSoftwareModeSet;
    private bool _isPositionSet;

    public void Observe(ReadOnlySpan<byte> request)
    {
    }

    public bool Allows(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        if (request[Frame.CommandOffset] != Command.Set || data[3..].IndexOfAnyExcept((byte)0) >= 0)
        {
            return false;
        }

        switch (BinaryPrimitives.ReadUInt16LittleEndian(data))
        {
            case SaveGuard.ModeProperty when data[2] == SaveGuard.NormalMode:
                return true;
            case SaveGuard.ModeProperty when data[2] == SaveGuard.SoftwareMode && !_wasSoftwareModeSet:
                return _wasSoftwareModeSet = true;
            case KeyboardSettings.ActiveProfileProperty when data[2] == position && position < ProfileList.MaxProfiles && _wasSoftwareModeSet && !_isPositionSet:
                return _isPositionSet = true;
            default:
                return false;
        }
    }
}
