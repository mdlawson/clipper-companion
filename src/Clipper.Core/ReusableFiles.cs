using Clipper.Formats;

namespace Clipper.Core;

/// <summary>
/// Files of the stored profile that its new version can go on using because their contents stay the same. Each file written costs the
/// keyboard about 0.4 seconds, and each one deleted 0.15. They are never written, so the old version stays complete until the switch.
/// </summary>
internal sealed class ReusableFiles
{
    private const int NameLengthAt = 30;

    private readonly byte[] _profile;
    private readonly Dictionary<ushort, byte[]> _parts = [];
    private readonly Dictionary<string, ushort> _shared = [];

    /// <param name="ids">Only this app's own files that no other profile uses.</param>
    public ReusableFiles(byte[] profile, IEnumerable<ushort> ids, Func<ushort, byte[]?> read)
    {
        _profile = profile;
        HashSet<ushort> parts = [.. FileReferences.ProfileReferences(profile)];
        foreach (ushort id in ids.Where(SaveGuard.IsOwn))
        {
            if (read(id) is not { Length: > 0 } bytes)
            {
                continue;
            }

            if (parts.Contains(id))
            {
                _parts[id] = bytes;
            }
            else
            {
                _shared.TryAdd(Convert.ToHexString(bytes), id);
            }
        }
    }

    public HashSet<ushort> Used { get; } = [];

    /// <summary>
    /// Whether enough banks stay free when the old one can't be emptied: one for the next save, and one for every profile that has
    /// none yet. Otherwise everything moves to the new bank, which frees the others.
    /// </summary>
    /// <param name="othersWithoutBank">How many other profiles have no files of this app yet.</param>
    public static bool HasRoom(IReadOnlySet<ushort> inUse, int othersWithoutBank, int profiles)
    {
        int free = SaveGuard.BankCount - inUse.Where(SaveGuard.IsOwn).Select(id => (id - SaveGuard.FirstOwnId) / SaveGuard.BankSize).Distinct().Count();
        int possibleProfiles = Math.Max(0, ProfileList.MaxProfiles - profiles);
        return free - 1 >= 1 + othersWithoutBank + possibleProfiles;
    }

    /// <summary>The file that the stored profile uses for the same part, when it holds exactly these bytes.</summary>
    /// <param name="at">Where the new version refers to it. References after the name move when the name gets longer or shorter.</param>
    public ushort? FindPart(int at, byte[] newProfile, byte[] bytes) =>
        FindPart(at < NameLengthAt ? at : at - newProfile[NameLengthAt] + _profile.ElementAtOrDefault(NameLengthAt), bytes);

    private ushort? FindPart(int at, byte[] bytes) =>
        at + 2 <= _profile.Length && BitConverter.ToUInt16(_profile, at) is var id && _parts.TryGetValue(id, out byte[]? stored) && stored.AsSpan().SequenceEqual(bytes)
            ? Use(id) : null;

    /// <summary>A colour, effect or action with exactly these bytes.</summary>
    public ushort? FindShared(byte[] bytes) => _shared.TryGetValue(Convert.ToHexString(bytes), out ushort id) ? Use(id) : null;

    private ushort Use(ushort id)
    {
        Used.Add(id);
        return id;
    }
}
