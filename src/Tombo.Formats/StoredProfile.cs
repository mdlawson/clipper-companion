using System.Text;
using static Tombo.Formats.ProfileReader;

namespace Tombo.Formats;

/// <summary>A file that another file refers to at position <paramref name="At"/>.</summary>
public sealed record SubFile(int At, byte[] Bytes);

/// <summary>A file that the profile file refers to at position <paramref name="At"/>.</summary>
public sealed record StoredPart(int At, string What, byte[] Bytes, IReadOnlyList<SubFile> Files);

/// <summary>
/// Every byte of one profile, ready to be changed and stored again. Unlike <see cref="Profile"/>, which shows what it can,
/// this exists only when every part is understood well enough to be written back.
/// </summary>
public sealed class StoredProfile
{
    internal const int Actions = 6, Properties = 8, LightingList = 12, Switches = 14, Dial = 18, ControllerCurves = 20, Press = 24, SecondPress = 26;
    private const int NameLengthAt = 30, NameAt = 32;

    private static readonly (int At, byte First, byte? Second, string What)[] FixedParts =
    [
        (Actions, 0x75, null, "key actions"), (Properties, 0x3d, 0xd4, "colours and options"), (LightingList, 0x69, 0x6c, "lighting list"),
        (Switches, 0xaf, 0x0b, "key switches"), (Press, 0x30, 0x00, "press distances"), (SecondPress, 0x30, 0x00, "second press distances"),
    ];

    private ProfileDocument? _document;

    internal StoredProfile(byte[] raw, IReadOnlyList<StoredPart> parts, KeyLayout layout)
    {
        Raw = raw;
        Parts = parts;
        Layout = layout;
    }

    /// <summary>The profile file. Its file numbers mean nothing until the parts are stored.</summary>
    public byte[] Raw { get; }

    public IReadOnlyList<StoredPart> Parts { get; }

    /// <summary>The layout that key names refer to.</summary>
    public KeyLayout Layout { get; }

    /// <summary>True when the press distances pointed at another kind of file, and standard distances stand in for them.</summary>
    public bool HasStandInDistances { get; private init; }

    /// <summary>How many lighting layers it has, visible or not.</summary>
    public int LayerCount => Part(LightingList)?.Files.Count ?? 0;

    public string Name => Encoding.UTF8.GetString(Raw, NameAt, U16(Raw, NameLengthAt));

    /// <summary>The editable form. Don't change it: change a copy.</summary>
    public ProfileDocument Document => _document ??= ReadDocument();

    /// <summary>Where the references after the name start.</summary>
    internal int End => EndOf(Raw);

    /// <summary>Where the profile refers to files that the app knows but never changes: for a dial and for a screen.</summary>
    internal static IReadOnlyList<(int At, byte First, string What)> KeptFiles(byte[] raw, KeyboardModel model) =>
        model.HasDialAndScreen ? [(Dial, 0x16, "dial"), (EndOf(raw) + 6, 0x37, "screen")] : [];

    internal static int EndOf(byte[] raw) => NameAt + U16(raw, NameLengthAt) + 1;

    /// <summary>Reads the profiles the keyboard lists, in its order.</summary>
    /// <returns>For each profile, either the profile or why it can't be edited.</returns>
    public static IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> ReadAll(IReadOnlyDictionary<ushort, byte[]> files, KeyLayout layout)
    {
        if (!files.TryGetValue(FileReferences.ProfileListId, out byte[]? list))
        {
            return [];
        }

        (ushort Id, StoredProfile? Profile, string? Problem)[] results =
            [.. FileReferences.ProfileIds(list).Select(id => TryRead(files, id, layout, donor: null))];

        // One profile can lend its distance files to another whose own can't be read.
        StoredProfile? donor = results.Skip(1).Select(r => r.Profile).FirstOrDefault(p => p is not null) ?? results.Select(r => r.Profile).FirstOrDefault(p => p is not null);
        return donor is null ? results : [.. results.Select(r => r.Profile is null ? TryRead(files, r.Id, layout, donor) : r)];
    }

    /// <exception cref="InvalidDataException">Some part isn't understood.</exception>
    public static StoredProfile Collect(byte[]? raw, Func<ushort, byte[]?> read, KeyLayout layout) => Collect(raw, read, layout, donor: null);

    /// <summary>The names of the parts that behave differently, whatever their file numbers and change times.</summary>
    public IReadOnlyList<string> DifferencesFrom(StoredProfile other)
    {
        Dictionary<string, string> mine = Essence(), theirs = other.Essence();
        return
        [
            .. Name == other.Name ? (string[])[] : ["name"],
            .. KeptNumbers().SequenceEqual(other.KeptNumbers()) ? (string[])[] : ["dial or screen"],
            .. mine.Keys.Union(theirs.Keys).Where(what => mine.GetValueOrDefault(what) != theirs.GetValueOrDefault(what)),
        ];
    }

    /// <summary>The same profile in the form that is shown.</summary>
    public Profile ToProfile()
    {
        var files = new Dictionary<ushort, byte[]>();
        ushort next = 1;
        byte[] raw = [.. Raw];
        foreach (StoredPart part in Parts)
        {
            byte[] bytes = [.. part.Bytes];
            foreach (SubFile file in part.Files)
            {
                files[next] = file.Bytes;
                PutU16(bytes, file.At, next++);
            }

            files[next] = bytes;
            PutU16(raw, part.At, next++);
        }

        files[next] = raw;
        return ReadOne(files, next, Layout.Model).Profile ?? throw new InvalidDataException("The profile can't be read back.");
    }

    internal StoredProfile With(byte[] raw, IReadOnlyList<StoredPart> parts) => new(raw, parts, Layout) { HasStandInDistances = HasStandInDistances };

    internal static void PutU16(byte[] data, int offset, ushort value)
    {
        data[offset] = (byte)value;
        data[offset + 1] = (byte)(value >> 8);
    }

    internal StoredPart? Part(int at) => Parts.FirstOrDefault(part => part.At == at);

    private static (ushort Id, StoredProfile? Profile, string? Problem) TryRead(IReadOnlyDictionary<ushort, byte[]> files, ushort id, KeyLayout layout, StoredProfile? donor)
    {
        try
        {
            StoredProfile profile = Collect(files.GetValueOrDefault(id), part => files.GetValueOrDefault(part), layout, donor);
            _ = profile.Document;
            return (id, profile, null);
        }
        catch (InvalidDataException e)
        {
            return (id, null, e.Message);
        }
    }

    private static StoredProfile Collect(byte[]? raw, Func<ushort, byte[]?> read, KeyLayout layout, StoredProfile? donor)
    {
        if (raw is not [0x1e, 0xf1, ..] || raw.Length < NameAt)
        {
            throw new InvalidDataException("The profile file has an unknown form.");
        }

        int end = EndOf(raw);
        if (raw.Length < end + 6)
        {
            throw new InvalidDataException("The profile file is too short.");
        }

        (int At, byte First, string What)[] kept = [.. KeptFiles(raw, layout.Model).Where(k => k.At + 2 <= raw.Length && U16(raw, k.At) != 0)];
        if (kept.FirstOrDefault(k => read(U16(raw, k.At)) is not { Length: > 1 } file || file[0] != k.First || file[1] != 0) is { What: { } strange })
        {
            throw new InvalidDataException($"The file with the profile's settings for the {strange} is missing, or of a kind that this app does not know.");
        }

        bool hasCurves = layout.Model.HasController && U16(raw, ControllerCurves) != 0;
        if (hasCurves && !ControllerSettings.IsCurveFile(read(U16(raw, ControllerCurves))))
        {
            throw new InvalidDataException("The file with the profile's controller curves is missing, or of a kind that this app does not know.");
        }

        if (((int[])[10, 16, Dial, .. hasCurves ? (int[])[] : [ControllerCurves], 22, 28, end + 6]).Except(kept.Select(k => k.At)).Any(at => at + 2 <= raw.Length && U16(raw, at) != 0))
        {
            throw new InvalidDataException("The profile uses a kind of file this app does not know.");
        }

        (int At, byte First, byte? Second, string What)[] wanted =
            [.. FixedParts, (end, 0x30, 0x00, "release distances"), (end + 2, 0x30, 0x00, "second release distances"), (end + 4, 0x36, 0x00, "Rapid Trigger settings")];
        if (donor is not null && ((int[])[Press, SecondPress]).Any(at => read(U16(raw, at)) is { } file && file is not [0x30, 0x00, ..]))
        {
            Dictionary<int, byte[]> standIns = StandInDistances(donor, end);
            StoredPart[] others = [.. Curves(), .. wanted.Where(w => !standIns.ContainsKey(w.At)).Select(w => ReadPart(raw, w, read)).OfType<StoredPart>()];
            StoredPart[] all = [.. others.Concat(standIns.Select(s => new StoredPart(s.Key, wanted.First(w => w.At == s.Key).What, s.Value, []))).OrderBy(p => p.At)];
            return new StoredProfile(raw, all, layout) { HasStandInDistances = true };
        }

        return new StoredProfile(raw, [.. Curves(), .. wanted.Select(w => ReadPart(raw, w, read)).OfType<StoredPart>()], layout);

        StoredPart[] Curves() => hasCurves ? [new StoredPart(ControllerCurves, "controller curves", read(U16(raw, ControllerCurves))!, [])] : [];
    }

    private ProfileDocument ReadDocument()
    {
        ProfileDocument document = ProfileDocumentReader.Read(ToProfile(), Layout);
        document.Controller = Layout.Model.HasController ? ControllerSettings.Read(Part(Properties)!.Bytes, Part(ControllerCurves)?.Bytes) : null;
        return document;
    }

    // 2.0 mm to press and 1.9 mm to release. The second distances are the donor's.
    private static Dictionary<int, byte[]> StandInDistances(StoredProfile donor, int end)
    {
        return new Dictionary<int, byte[]>
        {
            [Press] = WithDistance(donor.Part(Press)!.Bytes, 20),
            [SecondPress] = [.. donor.Part(SecondPress)!.Bytes],
            [end] = WithDistance(donor.Part(donor.End)!.Bytes, 19),
            [end + 2] = [.. donor.Part(donor.End + 2)!.Bytes],
        };

        static byte[] WithDistance(byte[] source, byte tenths)
        {
            byte[] bytes = [.. source];
            for (int i = 3; i + 2 < bytes.Length; i += 3)
            {
                bytes[i + 2] = tenths;
            }

            return bytes;
        }
    }

    private static StoredPart? ReadPart(byte[] raw, (int At, byte First, byte? Second, string What) wanted, Func<ushort, byte[]?> read)
    {
        ushort id = U16(raw, wanted.At);
        if (id == 0)
        {
            return wanted.At == Actions ? null : throw new InvalidDataException($"The profile has no {wanted.What}.");
        }

        byte[] bytes = read(id) ?? throw new InvalidDataException($"The file with the profile's {wanted.What} is missing.");
        if (bytes.Length < 2 || bytes[0] != wanted.First || (wanted.Second is { } second && bytes[1] != second))
        {
            throw new InvalidDataException($"The profile's {wanted.What} point at another kind of file.");
        }

        SubFile[] files = wanted.At switch
        {
            LightingList => [.. LayerPositions(bytes).Select(at => ReadLayer(read, bytes, at))],
            Actions => [.. ActionPositions(bytes).Select(at => ReadAction(read, bytes, at))],
            _ => [],
        };
        return new StoredPart(wanted.At, wanted.What, bytes, files);
    }

    private static IEnumerable<int> LayerPositions(byte[] list)
    {
        int count = list.Length >= 4 ? U16(list, 2) : 0;
        return count is >= 1 and <= LightingLimits.MaxReadableLayers && list.Length == 4 + (4 * count)
            ? Enumerable.Range(0, count).Select(i => 6 + (4 * i))
            : throw new InvalidDataException($"The profile has {count} lighting layers. This app can change profiles with 1 to {LightingLimits.MaxReadableLayers}.");
    }

    private static List<int> ActionPositions(byte[] map)
    {
        var positions = new List<int>();
        int at = 4;
        while (at + 1 < map.Length)
        {
            int count = map[at + 1];
            at += 2;
            for (int i = 0; i < count; i++, at += 10)
            {
                positions.Add(at + 2);
            }
        }

        return at == map.Length ? positions : throw new InvalidDataException("The profile's key actions are cut off.");
    }

    private static SubFile ReadLayer(Func<ushort, byte[]?> read, byte[] list, int at)
    {
        byte[] bytes = read(U16(list, at)) ?? throw new InvalidDataException("A lighting file of the profile is missing.");
        return PartReader.Effect(bytes) is { KnownName: not null } ? new SubFile(at, bytes) : throw new InvalidDataException("The profile has an unknown lighting effect.");
    }

    private static SubFile ReadAction(Func<ushort, byte[]?> read, byte[] map, int at)
    {
        byte[] bytes = read(U16(map, at)) ?? throw new InvalidDataException("A key action file of the profile is missing.");
        return bytes is [0x6e, 0x07, ..] or [0xac, 0x30, ..] or [0xac, 0x03, ..] ? new SubFile(at, bytes) : throw new InvalidDataException("The profile has a key action of an unknown kind.");
    }

    private IEnumerable<ushort> KeptNumbers() => KeptFiles(Raw, Layout.Model).Select(kept => kept.At + 2 <= Raw.Length ? U16(Raw, kept.At) : (ushort)0);

    private Dictionary<string, string> Essence() => Parts.ToDictionary(
        part => part.What,
        part =>
        {
            byte[] bytes = [.. part.Bytes];
            foreach (SubFile file in part.Files)
            {
                PutU16(bytes, file.At, 0);
            }

            return Convert.ToHexString(bytes) + "|" + string.Join(",", part.Files.Select(file => Convert.ToHexString(file.Bytes)));
        });
}
