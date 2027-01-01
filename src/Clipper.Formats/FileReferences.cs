using System.Buffers.Binary;
using System.Text;

namespace Clipper.Formats;

/// <summary>Reads the parts of the keyboard's files needed to find other files. Damaged data gives fewer results, never an exception.</summary>
public static class FileReferences
{
    public const ushort ProfileListId = 15;
    private const int NameLengthOffset = 30;
    private const int NameOffset = 32;
    private const int ActionLength = 10;

    /// <summary>What storage holds that was erased and not written, such as after a save that was cut off. No file has this number.</summary>
    private const ushort Erased = 0xffff;

    public static IReadOnlyList<ushort> ProfileIds(byte[] profileList)
    {
        var ids = new List<ushort>();
        int count = U16(profileList, 2) ?? 0;
        for (int i = 0; i < count; i++)
        {
            if (U16(profileList, 4 + (2 * i)) is not { } id)
            {
                break;
            }

            AddId(ids, id);
        }

        return ids;
    }

    public static string? ProfileName(byte[] profile)
    {
        int? length = U16(profile, NameLengthOffset);
        return length is { } n && NameOffset + n <= profile.Length
            ? Encoding.UTF8.GetString(profile, NameOffset, n).TrimEnd('\0')
            : null;
    }

    public static IReadOnlyList<ushort> ProfileReferences(byte[] profile)
    {
        var ids = new List<ushort>();
        for (int offset = 6; offset <= 28; offset += 2)
        {
            AddId(ids, U16(profile, offset));
        }

        if (U16(profile, NameLengthOffset) is { } nameLength)
        {
            int end = NameOffset + nameLength + 1;
            for (int i = 0; i < 4; i++)
            {
                AddId(ids, U16(profile, end + (2 * i)));
            }
        }

        return ids;
    }

    /// <summary>
    /// The number that the firmware makes of the seventh and eighth byte of the name. Without a fourth reference after the name, it reads
    /// the file with this number as one of the profile's own. Found in the firmware, not seen on a real keyboard.
    /// </summary>
    public static ushort? NameAsFileId(byte[] profile) =>
        U16(profile, NameLengthOffset) is { } length and >= 7
            ? NonZero(length == 7 ? profile.ElementAtOrDefault(NameOffset + 6) : U16(profile, NameOffset + 6))
            : null;

    public static bool HasFourthReferenceAfterName(byte[] profile) =>
        U16(profile, NameLengthOffset) is { } length && U16(profile, NameOffset + length + 1 + 6) is not (null or 0);

    public static ushort? LightingListId(byte[] profile) => NonZero(U16(profile, 12));

    public static ushort? AssignmentMapId(byte[] profile) => NonZero(U16(profile, 6));

    public static IReadOnlyList<ushort> LightingEffectIds(byte[] list)
    {
        var ids = new List<ushort>();
        foreach (ushort id in LightingLayers(list))
        {
            AddId(ids, id);
        }

        return ids;
    }

    /// <summary>The file of every layer in turn. Equal layers can share one.</summary>
    public static IReadOnlyList<ushort> LightingLayers(byte[] list)
    {
        var layers = new List<ushort>();
        int count = StartsWith(list, 0x69, 0x6c) ? U16(list, 2) ?? 0 : 0;
        for (int i = 0; i < count && U16(list, 6 + (4 * i)) is { } id; i++)
        {
            layers.Add(id);
        }

        return layers;
    }

    public static IReadOnlyList<ushort> ActionFileIds(byte[] map)
    {
        var ids = new List<ushort>();
        if (!StartsWith(map, 0x75, 0x00))
        {
            return ids;
        }

        int offset = 4;
        while (offset + 2 <= map.Length)
        {
            int actions = map[offset + 1];
            offset += 2;
            for (int i = 0; i < actions && offset + ActionLength <= map.Length; i++, offset += ActionLength)
            {
                AddId(ids, U16(map, offset + 2));
            }
        }

        return ids;
    }

    private static bool StartsWith(byte[] data, byte first, byte second) =>
        data.Length >= 2 && data[0] == first && data[1] == second;

    private static ushort? U16(byte[] data, int offset) =>
        offset + 2 <= data.Length ? BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset)) : null;

    private static ushort? NonZero(ushort? id) => id is 0 or Erased ? null : id;

    private static void AddId(List<ushort> ids, ushort? id)
    {
        if (id is { } value and not (0 or Erased) && !ids.Contains(value))
        {
            ids.Add(value);
        }
    }
}
