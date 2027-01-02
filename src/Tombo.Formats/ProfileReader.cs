using System.Buffers.Binary;
using System.Text;

namespace Tombo.Formats;

/// <summary>Reads profiles from the keyboard's files. Damaged or unknown data is reported in the result, never guessed at or thrown.</summary>
public sealed class ProfileReader
{
    private const int NameLengthOffset = 30;
    private const int NameOffset = 32;
    private static readonly int[] UnknownOffsets = [10, 16, 18, 20, 22, 28];

    private readonly IReadOnlyDictionary<ushort, byte[]> _files;
    private readonly KeyboardModel _model;

    private ProfileReader(IReadOnlyDictionary<ushort, byte[]> files, KeyboardModel model) => (_files, _model) = (files, model);

    public static IReadOnlyList<ProfileEntry> ReadAll(IReadOnlyDictionary<ushort, byte[]> files, KeyboardModel model)
    {
        var reader = new ProfileReader(files, model);
        return files.TryGetValue(FileReferences.ProfileListId, out byte[]? list)
            ? [.. FileReferences.ProfileIds(list).Select(reader.Read)]
            : [];
    }

    /// <summary>Reads one profile file, whether or not it is in the profile list.</summary>
    internal static ProfileEntry ReadOne(IReadOnlyDictionary<ushort, byte[]> files, ushort id, KeyboardModel model) => new ProfileReader(files, model).Read(id);

    internal static ushort U16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);

    private ProfileEntry Read(ushort id)
    {
        if (!_files.TryGetValue(id, out byte[]? raw))
        {
            return new ProfileEntry(id, null, $"File {id} is missing.");
        }

        if (raw.Length < NameOffset || raw[0] != 0x1e || raw[1] != 0xf1)
        {
            return new ProfileEntry(id, null, $"File {id} is not a profile this app knows.");
        }

        int nameLength = U16(raw, NameLengthOffset);
        int end = NameOffset + nameLength + 1;
        if (raw.Length < end + 6)
        {
            return new ProfileEntry(id, null, $"File {id} is cut off.");
        }

        uint changed = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(2));
        Part<KeySwitches> switches = ReadPart(U16(raw, 14), 0xaf, 0x0b, PartReader.KeySwitches);
        Part<Distances> secondPress = ReadPart(U16(raw, 26), 0x30, 0x00, PartReader.Distances);
        ushort assignments = U16(raw, 6);
        var profile = new Profile(
            _model,
            id,
            Encoding.UTF8.GetString(raw, NameOffset, nameLength),
            changed == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(changed),
            ReadPart(U16(raw, 12), 0x69, 0x6c, ReadLighting),
            assignments == 0
                ? new Part<Assignments>(AssignmentReader.Read([], _files, switches.Value, secondPress.Value, _model.Fn), null)
                : ReadPart(assignments, 0x75, 0x00, map => AssignmentReader.Read(map, _files, switches.Value, secondPress.Value, _model.Fn)),
            switches,
            ReadPart(U16(raw, 24), 0x30, 0x00, PartReader.Distances),
            secondPress,
            ReadPart(U16(raw, end), 0x30, 0x00, PartReader.Distances),
            ReadPart(U16(raw, end + 2), 0x30, 0x00, PartReader.Distances),
            ReadPart(U16(raw, end + 4), 0x36, 0x00, PartReader.RapidTriggers),
            ReadPart(U16(raw, 8), 0x3d, 0xd4, PartReader.Properties),
            [.. UnknownOffsets.Append(end + 6).Except(StoredProfile.KeptFiles(raw, _model).Select(kept => kept.At)).Where(offset => offset + 2 <= raw.Length && U16(raw, offset) != 0
                && !(offset == StoredProfile.ControllerCurves && _model.HasController && ControllerSettings.IsCurveFile(_files.GetValueOrDefault(U16(raw, offset)))))
                .Select(offset => DescribeUnknown(offset, U16(raw, offset)))]);
        return new ProfileEntry(id, profile, null);
    }

    private Part<T> ReadPart<T>(ushort id, byte first, byte second, Func<byte[], T?> read)
        where T : class
    {
        if (id == 0)
        {
            return new Part<T>(null, "The profile doesn't have one.");
        }

        if (!_files.TryGetValue(id, out byte[]? data))
        {
            return new Part<T>(null, $"File {id} is missing.");
        }

        if (data.Length < 2 || data[0] != first || data[1] != second)
        {
            return new Part<T>(null, $"File {id} is another kind of file ({Head(data)}).");
        }

        return read(data) is { } value ? new Part<T>(value, null) : new Part<T>(null, $"File {id} is damaged.");
    }

    private Lighting? ReadLighting(byte[] list)
    {
        int count = list.Length >= 4 ? U16(list, 2) : -1;
        return count >= 0 && list.Length == 4 + (4 * count)
            ? new Lighting([.. Enumerable.Range(0, count).Select(i => ReadLayer(U16(list, 6 + (4 * i))))])
            : null;
    }

    private Part<Effect> ReadLayer(ushort id)
    {
        if (!_files.TryGetValue(id, out byte[]? data))
        {
            return new Part<Effect>(null, $"File {id} is missing.");
        }

        return PartReader.Effect(data) is { } effect ? new Part<Effect>(effect, null) : new Part<Effect>(null, $"File {id} is damaged.");
    }

    private string DescribeUnknown(int offset, ushort id) =>
        $"File {id} at position {offset} ({(_files.TryGetValue(id, out byte[]? data) ? Head(data) : "missing")})";

    private static string Head(byte[] data) => data.Length == 0 ? "empty" : "starts " + Convert.ToHexStringLower(data.AsSpan(0, Math.Min(2, data.Length)));
}
