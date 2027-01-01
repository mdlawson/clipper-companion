using System.Buffers.Binary;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>
/// Decides which writes one save may send, checked on the finished request just before it leaves. It exists only for the
/// simulated keyboard: <see cref="ProtocolChannel"/> takes one only together with a <see cref="Simulation.SimulatedTransport"/>.
/// </summary>
internal sealed class SaveGuard : IWriteGuard
{
    public const ushort FirstOwnId = 29500;
    public const int BankSize = 100;
    public const int BankCount = 10;
    public const int MaxFileLength = 4096; // the keyboard accepts more, and then damages the next file
    public const byte NormalMode = 1;
    public const byte SoftwareMode = 2;
    public const ushort ModeProperty = 3;

    private readonly KeyboardModel _model;
    private readonly ushort _bank;
    private readonly ushort _profileId;
    private readonly IReadOnlySet<ushort> _forbidden;
    private readonly IReadOnlySet<ushort> _kept;
    private readonly HashSet<ushort> _deletable = [];
    private ushort _openFile;
    private uint _bytesLeft;
    private bool _wasSoftwareModeSet;

    /// <param name="backup">Proof that a complete backup was saved and read back.</param>
    /// <param name="inUse">Every file that some profile refers to, and the profiles themselves.</param>
    /// <param name="forbidden">Numbers in the names of profiles, see <see cref="FileReferences.NameAsFileId"/>.</param>
    /// <param name="kept">Old files that the new version uses as well. They can't be deleted.</param>
    public SaveGuard(VerifiedBackup backup, ushort bank, ushort profileId, IReadOnlySet<ushort> inUse, IReadOnlySet<ushort>? forbidden = null, IReadOnlySet<ushort>? kept = null)
    {
        ArgumentNullException.ThrowIfNull(backup);
        bool isBank = bank >= FirstOwnId && (bank - FirstOwnId) % BankSize == 0 && (bank - FirstOwnId) / BankSize < BankCount;
        if (!isBank || inUse.Any(id => IsIn(bank, id)) || !inUse.Contains(profileId))
        {
            throw new ArgumentException("These files can't be written safely.");
        }

        _forbidden = forbidden ?? new HashSet<ushort>();
        _kept = kept ?? new HashSet<ushort>();
        _model = backup.Contents.Model;
        _bank = bank;
        _profileId = profileId;
    }

    /// <summary>Set only while the profile file is being replaced, right after checking that it still holds what was read.</summary>
    public bool IsProfileUnlocked { get; set; }

    /// <summary>Set once the new profile file is in place and the whole profile was checked.</summary>
    public bool IsProfileReplaced { get; set; }

    public static bool IsOwn(ushort id) => id is >= FirstOwnId and < FirstOwnId + (BankSize * BankCount);

    /// <summary>Allows deleting files that nothing uses any more. Never before the new profile is in place, because the old one needs them.</summary>
    public void AllowDeleting(IEnumerable<ushort> ids) =>
        _deletable.UnionWith(IsProfileReplaced ? ids.Where(id => IsOwn(id) && !_kept.Contains(id)) : throw new InvalidOperationException("The profile still uses these files."));

    /// <summary>Follows which file is open, from the requests that pass anyway.</summary>
    public void Observe(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        if (request[Frame.CommandOffset] is Command.Open or Command.Unbind)
        {
            _openFile = request[Frame.CommandOffset] == Command.Open ? BinaryPrimitives.ReadUInt16LittleEndian(data[1..]) : (ushort)0;
            _bytesLeft = 0;
        }
    }

    public bool Allows(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data);
        return request[Frame.CommandOffset] switch
        {
            Command.Set => id == ModeProperty && AllowsMode(data[2..]),
            Command.Create => IsNew(id) && IsZero(data[2..]),
            Command.Delete => _deletable.Contains(id) && IsZero(data[2..]),
            Command.BeginWrite => AllowsStart(data),
            Command.WriteMore => AllowsMore(data),
            _ => false,
        };
    }

    private static bool IsIn(ushort bank, ushort id) => id >= bank && id < bank + BankSize;

    private bool IsNew(ushort id) => IsIn(_bank, id) && !_forbidden.Contains(id);

    private static bool IsZero(ReadOnlySpan<byte> data) => data.IndexOfAnyExcept((byte)0) < 0;

    // Other modes are bootloaders. Switching over is allowed only once in a save; going back always is.
    private bool AllowsMode(ReadOnlySpan<byte> value)
    {
        if (!IsZero(value[1..]) || value[0] is not (NormalMode or SoftwareMode) || (value[0] == SoftwareMode && _wasSoftwareModeSet))
        {
            return false;
        }

        _wasSoftwareModeSet |= value[0] == SoftwareMode;
        return true;
    }

    private bool AllowsStart(ReadOnlySpan<byte> data)
    {
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(data[1..]);
        ReadOnlySpan<byte> contents = data[5..];
        // A profile file has to fit in one request, so that it is never half written.
        bool isProfile = _openFile == _profileId && IsProfileUnlocked && length <= Frame.BytesInFirstWrite(_model) && contents is [0x1e, 0xf1, ..];
        if (data[0] != 0 || length is 0 or > MaxFileLength || !(IsNew(_openFile) || isProfile))
        {
            return false;
        }

        if (contents is [0x69, 0x6c, ..])
        {
            // The last check of the lighting limit: the keyboard can crash later with more layers than this.
            ushort layers = BinaryPrimitives.ReadUInt16LittleEndian(contents[2..]);
            if (layers is 0 or > LightingLimits.MaxLayers || length != 4 + (4 * layers))
            {
                return false;
            }
        }

        _bytesLeft = length - Math.Min(length, (uint)contents.Length);
        return true;
    }

    private bool AllowsMore(ReadOnlySpan<byte> data)
    {
        if (data[0] != 0 || _bytesLeft == 0 || !IsNew(_openFile))
        {
            return false;
        }

        _bytesLeft -= Math.Min(_bytesLeft, (uint)data.Length - 1);
        return true;
    }
}
