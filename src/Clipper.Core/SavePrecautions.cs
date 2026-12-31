using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Reasons not to start a save, checked against what the keyboard itself holds.</summary>
internal static class SavePrecautions
{
    public const ushort FreeSpaceProperty = 0x003e;

    /// <summary>The keyboard's storage is handed out in pieces of this size.</summary>
    public const int BlockSize = 4096;

    public const int StorageSize = 1024 * 1024;

    private const ushort ModeProperty = 3;

    /// <summary>Refuses firmware whose rules aren't known, and a keyboard that a program such as Web Hub has switched to its own mode.</summary>
    public static void RequireKnownState(IReadOnlyDictionary<ushort, byte[]> properties)
    {
        if (KeyboardInfo.Firmware(properties.GetValueOrDefault(KeyboardInfo.FirmwareProperty)) is var firmware && firmware != KeyboardInfo.ExaminedFirmware)
        {
            throw new KeyboardException($"The keyboard has firmware {firmware ?? "of an unknown version"}. This app only saves to version {KeyboardInfo.ExaminedFirmware}, because others may work differently.");
        }

        if (properties.GetValueOrDefault(ModeProperty) is not [SaveGuard.NormalMode, 0, 0, 0])
        {
            throw new KeyboardException("Another program is controlling the keyboard. Close Web Hub and other keyboard software, unplug the keyboard and plug it in again, then try again.");
        }
    }

    /// <summary>Refuses when the new files don't fit, or when the free space isn't known.</summary>
    /// <param name="freeSpace">The value of <see cref="FreeSpaceProperty"/>, or null when the keyboard has none.</param>
    public static void RequireSpace(byte[]? freeSpace, IEnumerable<int> newFileLengths)
    {
        if (freeSpace is not { Length: 4 } || BinaryPrimitives.ReadUInt32LittleEndian(freeSpace) is var free && (free > StorageSize || free % BlockSize != 0))
        {
            throw new KeyboardException("The keyboard did not give a usable answer about its free space, so it is not known whether the profile fits.");
        }

        if (newFileLengths.Sum(BlocksFor) * (long)BlockSize > free)
        {
            throw new KeyboardException("There is not enough free space on the keyboard for the new version of the profile.");
        }
    }

    /// <summary>Even an empty file is counted as one block.</summary>
    public static int BlocksFor(int length) => Math.Max(1, (length + BlockSize - 1) / BlockSize);
}
