using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>
/// Allows exactly the writes that create or delete one profile: the only guard that lets the list of profiles be written, once and only
/// as planned. The channel takes one only together with a <see cref="Simulation.SimulatedTransport"/>.
/// </summary>
internal sealed class ListGuard : IWriteGuard
{
    /// <summary>New profiles get one of these ten numbers.</summary>
    public const ushort FirstNewProfileId = 30500;
    public const int NewProfileIds = 10;
    private const ushort FirstProfileFile = 28000;

    private readonly byte[] _list;
    private readonly ushort? _newProfile;
    private readonly SaveGuard? _files;
    private readonly IReadOnlySet<ushort> _inUse;
    private readonly HashSet<ushort> _deletable = [];
    private ushort _openFile;
    private bool _wasSoftwareModeSet;
    private bool _isProfileCreated;
    private bool _isListWritten;
    private byte? _position;

    /// <param name="backup">Proof that a complete backup was saved and read back.</param>
    /// <param name="list">The new list of profiles.</param>
    /// <param name="newProfile">The number of the new profile, or null when one is deleted.</param>
    /// <param name="position">Where the profile in use is afterwards, when moving a profile changes that.</param>
    /// <param name="inUse">Every profile that stays, and every file that one refers to.</param>
    public ListGuard(VerifiedBackup backup, byte[] list, ushort? newProfile, ushort bank, IReadOnlySet<ushort> inUse, IReadOnlySet<ushort> forbidden, byte? position = null)
    {
        ArgumentNullException.ThrowIfNull(backup);
        ProfileList.Check(list);
        IReadOnlyList<ushort> now = FileReferences.ProfileIds(backup.Contents.Files.GetValueOrDefault(FileReferences.ProfileListId) ?? []);
        IReadOnlyList<ushort> wanted = FileReferences.ProfileIds(list);
        bool isOneChange = newProfile is { } added
            ? added is >= FirstNewProfileId and < FirstNewProfileId + NewProfileIds && !now.Contains(added) && !forbidden.Contains(added) && !inUse.Contains(added) && wanted.SequenceEqual([.. now, added])
            : (wanted.Count == now.Count - 1 && now.Where(wanted.Contains).SequenceEqual(wanted)) || IsOneMove(now, wanted);
        if (position is { } place && (place >= wanted.Count || !IsOneMove(now, wanted)))
        {
            throw new ArgumentException("The profile in use can't be changed like this.");
        }

        if (!isOneChange || !now.Intersect(wanted).All(inUse.Contains) || list.Length != 4 + (2 * wanted.Count))
        {
            throw new ArgumentException("The list of profiles can't be changed safely like this.");
        }

        (_list, _newProfile, _inUse, _position) = (list, newProfile, inUse, position);
        _files = newProfile is { } id ? new SaveGuard(backup, bank, id, new HashSet<ushort>([.. inUse, id]), forbidden) : null;
    }

    /// <summary>Set only while the new profile's own file is written.</summary>
    public bool IsProfileUnlocked
    {
        set => _files!.IsProfileUnlocked = value;
    }

    /// <summary>Set only while the list is written, right after checking that it still holds what was read.</summary>
    public bool IsListUnlocked { get; set; }

    /// <summary>Allows deleting files that nothing uses any more. Never before the list is written.</summary>
    public void AllowDeleting(IEnumerable<ushort> ids) =>
        _deletable.UnionWith(_isListWritten ? ids.Where(id => id >= FirstProfileFile && !_inUse.Contains(id)) : throw new InvalidOperationException("The list still has this profile."));

    public void Observe(ReadOnlySpan<byte> request)
    {
        _files?.Observe(request);
        if (request[Frame.CommandOffset] is Command.Open or Command.Unbind)
        {
            _openFile = request[Frame.CommandOffset] == Command.Open ? BinaryPrimitives.ReadUInt16LittleEndian(request[(Frame.DataOffset + 1)..]) : (ushort)0;
        }
    }

    public bool Allows(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data);
        return request[Frame.CommandOffset] switch
        {
            Command.Set => id == KeyboardSettings.ActiveProfileProperty ? AllowsPosition(data[2..]) : id == SaveGuard.ModeProperty && AllowsMode(data[2..]),
            Command.Create when id == _newProfile => IsZero(data[2..]) && !_isProfileCreated && (_isProfileCreated = true),
            Command.Delete => _deletable.Contains(id) && IsZero(data[2..]),
            Command.BeginWrite when _openFile == FileReferences.ProfileListId => AllowsList(data),
            Command.Create or Command.BeginWrite or Command.WriteMore => _files?.Allows(request) == true,
            _ => false,
        };
    }

    /// <summary>The same profiles, with exactly one taken out and put in elsewhere.</summary>
    private static bool IsOneMove(IReadOnlyList<ushort> now, IReadOnlyList<ushort> wanted) =>
        now.Count == wanted.Count && !now.SequenceEqual(wanted) && now.Order().SequenceEqual(wanted.Order())
        && now.Any(moved => now.Where(id => id != moved).SequenceEqual(wanted.Where(id => id != moved)));

    // Only after the list, because the position counts in the new one.
    private bool AllowsPosition(ReadOnlySpan<byte> value)
    {
        if (!_isListWritten || value[0] != _position || !IsZero(value[1..]))
        {
            return false;
        }

        _position = null;
        return true;
    }

    private static bool IsZero(ReadOnlySpan<byte> data) => data.IndexOfAnyExcept((byte)0) < 0;

    private bool AllowsMode(ReadOnlySpan<byte> value)
    {
        if (!IsZero(value[1..]) || value[0] is not (SaveGuard.NormalMode or SaveGuard.SoftwareMode) || (value[0] == SaveGuard.SoftwareMode && _wasSoftwareModeSet))
        {
            return false;
        }

        _wasSoftwareModeSet |= value[0] == SaveGuard.SoftwareMode;
        return true;
    }

    // The list always fits in one request, so it is never half written.
    private bool AllowsList(ReadOnlySpan<byte> data)
    {
        ReadOnlySpan<byte> contents = data[5..];
        if (!IsListUnlocked || _isListWritten || data[0] != 0 || BinaryPrimitives.ReadUInt32LittleEndian(data[1..]) != _list.Length
            || !contents[.._list.Length].SequenceEqual(_list) || !IsZero(contents[_list.Length..]))
        {
            return false;
        }

        _isListWritten = true;
        return true;
    }
}
