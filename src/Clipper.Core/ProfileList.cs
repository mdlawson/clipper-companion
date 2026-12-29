using System.Buffers.Binary;

namespace Clipper.Core;

/// <summary>The file that lists the profiles. Writing it isn't needed to change a profile, only to create or delete one.</summary>
internal static class ProfileList
{
    public const int MaxProfiles = 5;

    /// <summary>Without a list that makes sense, it isn't known which files other profiles use.</summary>
    /// <exception cref="KeyboardException">The list has no profiles, too many, or one twice.</exception>
    public static void Check(byte[] list)
    {
        int count = list.Length >= 4 ? BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(2)) : 0;
        if (count is 0 or > MaxProfiles || list.Length < 4 + (2 * count))
        {
            throw NotUnderstood();
        }

        ushort[] ids = [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt16LittleEndian(list.AsSpan(4 + (2 * i))))];
        if (ids.Contains((ushort)0) || ids.Distinct().Count() != count)
        {
            throw NotUnderstood();
        }

        static KeyboardException NotUnderstood() => new("The keyboard's list of profiles has an unexpected form.");
    }
}
