using System.Buffers.Binary;
using Tombo.Formats;

namespace Tombo.Core;

/// <summary>
/// Allows exactly the writes of one <see cref="SettingsPlan"/>, each once, and the changes of mode around them. The channel takes one only
/// together with a <see cref="Simulation.SimulatedTransport"/>.
/// </summary>
internal sealed class SettingsGuard : IWriteGuard
{
    private const ushort ModeProperty = 3;
    private readonly KeyboardModel _model;
    private readonly List<PropertyChange> _allowed;
    private readonly byte[]? _file;
    private int _switchesLeft;
    private ushort _openFile;
    private bool _isFileStarted;
    private int _written;

    /// <param name="backup">Proof that a complete backup was saved and read back.</param>
    public SettingsGuard(VerifiedBackup backup, SettingsPlan plan)
    {
        ArgumentNullException.ThrowIfNull(backup);
        _model = backup.Contents.Model;
        PropertyChange[] all = [.. plan.Properties, .. plan.GameRate, .. plan.BoardRate is { } rate ? [rate] : (PropertyChange[])[], .. plan.Controller is { } controller ? [controller] : (PropertyChange[])[]];
        bool isFileKnown = plan.GameFile is null || (plan.GameFile is [0x63, 0, ..] && plan.GameFile.Length <= SaveGuard.MaxFileLength
            && backup.Contents.Files.GetValueOrDefault(StoredSettings.GameFileId)?.Length == plan.GameFile.Length);
        if (!isFileKnown || (plan.BoardRate is not null && plan.Controller is not null) || !all.All(IsPossible) || all.DistinctBy(change => change.Id).Count() != all.Length)
        {
            throw new ArgumentException("These settings can't be written safely.");
        }

        _allowed = [.. all];
        _file = plan.GameFile;
        _switchesLeft = plan.BoardRate is null ? 1 : 2; // the polling rate comes after everything else was finished
    }

    public void Observe(ReadOnlySpan<byte> request)
    {
        if (request[Frame.CommandOffset] is Command.Open or Command.Unbind)
        {
            _openFile = request[Frame.CommandOffset] == Command.Open ? BinaryPrimitives.ReadUInt16LittleEndian(request[(Frame.DataOffset + 1)..]) : (ushort)0;
        }
    }

    public bool Allows(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        return request[Frame.CommandOffset] switch
        {
            Command.Set => AllowsSet(BinaryPrimitives.ReadUInt16LittleEndian(data), data[2..]),
            Command.BeginWrite => AllowsStart(data),
            Command.WriteMore => AllowsMore(data),
            _ => false,
        };
    }

    /// <summary>The limits found in the firmware, and only the settings that Web Hub also writes.</summary>
    private bool IsPossible(PropertyChange change)
    {
        if (change.Value.Length != 4)
        {
            return false;
        }

        int value = BinaryPrimitives.ReadUInt16LittleEndian(change.Value);
        bool isSmall = change.Value[2] == 0 && change.Value[3] == 0;
        return change.Id switch
        {
            1 or 229 => isSmall && value is >= 1 and <= 7,
            2 or 234 => isSmall && value <= 1000,
            69 or 227 or 235 or 236 or 238 or 239 or 250 or 256 => isSmall && value <= 1,
            99 or 155 or 156 or 278 => isSmall && value is 0 or 2 && _model.IndicatorSwitches.Contains(change.Id),
            257 => isSmall && value <= 2,
            228 or 258 => change.Value[3] == 0,
            259 or 260 => isSmall && value <= 255 && !_model.KeysWithoutFlashTap.Contains((byte)value) && _model.Keys.Contains((byte)value),
            282 => isSmall && value <= 15 && (value & 3) != 3 && _model.HasController,
            _ => false,
        };
    }

    private static bool IsZero(ReadOnlySpan<byte> data) => data.IndexOfAnyExcept((byte)0) < 0;

    private bool AllowsSet(ushort id, ReadOnlySpan<byte> value)
    {
        if (!IsZero(value[4..]))
        {
            return false;
        }

        if (id == ModeProperty)
        {
            return IsZero(value[1..]) && (value[0] == SaveGuard.NormalMode || (value[0] == SaveGuard.SoftwareMode && _switchesLeft-- > 0));
        }

        byte[] wanted = value[..4].ToArray();
        int found = _allowed.FindIndex(change => change.Id == id && change.Value.SequenceEqual(wanted));
        if (found < 0)
        {
            return false;
        }

        _allowed.RemoveAt(found);
        return true;
    }

    private bool AllowsStart(ReadOnlySpan<byte> data)
    {
        if (_file is null || _isFileStarted || _openFile != StoredSettings.GameFileId || data[0] != 0 || BinaryPrimitives.ReadUInt32LittleEndian(data[1..]) != _file.Length)
        {
            return false;
        }

        _isFileStarted = true;
        return Continues(data[5..]);
    }

    private bool AllowsMore(ReadOnlySpan<byte> data) =>
        _isFileStarted && _openFile == StoredSettings.GameFileId && data[0] == 0 && _written < _file!.Length && Continues(data[1..]);

    private bool Continues(ReadOnlySpan<byte> contents)
    {
        int count = Math.Min(contents.Length, _file!.Length - _written);
        bool isPlanned = contents[..count].SequenceEqual(_file.AsSpan(_written, count)) && IsZero(contents[count..]);
        _written += count;
        return isPlanned;
    }
}
