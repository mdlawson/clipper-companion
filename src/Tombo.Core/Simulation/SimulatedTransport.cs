using System.Buffers.Binary;
using Tombo.Formats;

namespace Tombo.Core.Simulation;

/// <summary>What goes wrong with one request, for testing.</summary>
internal enum SimulatedFault
{
    None,

    /// <summary>The keyboard says no and does nothing.</summary>
    Refused,

    /// <summary>The keyboard says yes and does nothing.</summary>
    Ignored,

    /// <summary>The request never arrives.</summary>
    Unanswered,

    /// <summary>The keyboard does it, but the reply is lost.</summary>
    ReplyLost,
    UnpluggedBefore,

    /// <summary>The keyboard does it and is then unplugged.</summary>
    UnpluggedAfter,

    /// <summary>A reply for another program arrives first.</summary>
    ForeignReply,

    /// <summary>Sending blocks until the connection is closed.</summary>
    Hangs,

    /// <summary>It answers nothing any more.</summary>
    Freezes,
}

/// <summary>
/// The simulated keyboard's side of a connection. It gives the answers that the firmware gave in the recorded conversations. It is
/// stricter in one way: writing files needs software mode.
/// </summary>
internal sealed class SimulatedTransport(SimulatedKeyboard keyboard) : IHidTransport
{
    public bool IsSimulated => true;

    private const byte StatusOk = 0;
    private const byte StatusNoSuchProperty = 5;
    private const byte StatusNotNow = 3; // made up, for writing in normal mode
    private const byte StatusRefused = 5;
    private const byte StatusOutOfRange = 1;
    private const byte StatusReadOnly = 4;
    private const byte StatusTooHigh = 15;
    private const byte StatusNoFile = 6;
    private const byte StatusFileOpen = 7;
    private const byte StatusNothingToRead = 2;
    private const byte StatusFull = 6;
    private const int KeptUntilFinished = 256;
    private const ushort ModeProperty = 3;

    private readonly Queue<byte[]> _replies = [];
    private readonly Dictionary<ushort, (byte[] OldValue, int Reads)> _stale = [];
    private ushort _openFile;
    private int _position;
    private int _expectedLength;
    private byte[] _written = [];
    private bool _isDescribed;
    private int _reads;
    private int _readingTurn;
    private readonly ManualResetEventSlim _closed = new();
    private bool _isUnplugged;
    private bool _isFrozen;

    public string DeviceName => "Simulated keyboard";

    public KeyboardModel Model => keyboard.Model;

    private bool IsWritable => keyboard.Properties.GetValueOrDefault(ModeProperty) is [2, ..];

    public void Write(ReadOnlySpan<byte> request)
    {
        byte[] copy = request.ToArray();
        SimulatedFault fault = _isUnplugged ? SimulatedFault.UnpluggedBefore : keyboard.Fault?.Invoke(keyboard.Requests.Count, copy) ?? SimulatedFault.None;
        keyboard.Requests.Add(copy);
        if (keyboard.Loaded is null)
        {
            keyboard.Load();
        }

        if (fault == SimulatedFault.Hangs)
        {
            _closed.Wait();
            return;
        }

        _isFrozen |= fault == SimulatedFault.Freezes;
        if (fault == SimulatedFault.UnpluggedBefore)
        {
            _isUnplugged = true;
            throw new IOException("The simulated keyboard was unplugged.");
        }

        if (_isFrozen || keyboard.IsFrozen || fault == SimulatedFault.Unanswered || keyboard.DropsReply?.Invoke(copy) == true)
        {
            return;
        }

        byte[] reply = fault switch
        {
            SimulatedFault.Refused => Answer(copy, StatusRefused),
            SimulatedFault.Ignored => Answer(copy, StatusOk),
            _ => Answer(copy),
        };
        if (keyboard.IsFrozen)
        {
            return;
        }

        keyboard.ChangesReply?.Invoke(copy, reply);
        if (keyboard.HasOtherProgram || fault == SimulatedFault.ForeignReply)
        {
            byte[] foreign = [.. reply];
            foreign[2] = 0xee;
            foreign.AsSpan(5, 4).Fill(0xff);
            _replies.Enqueue(foreign);
        }

        _isUnplugged |= fault == SimulatedFault.UnpluggedAfter;
        if (fault != SimulatedFault.ReplyLost && (keyboard.ReadingItem is null || copy[3] == ReadingsGuard.Command))
        {
            _replies.Enqueue(reply);
        }
    }

    public byte[]? Read(TimeSpan timeout)
    {
        if (_isUnplugged)
        {
            throw new IOException("The simulated keyboard was unplugged.");
        }

        if (keyboard.ReplyDelay > TimeSpan.Zero && ++_reads % 20 == 0)
        {
            Thread.Sleep(keyboard.ReplyDelay);
        }

        return _replies.TryDequeue(out byte[]? reply) ? reply : _isFrozen || keyboard.IsFrozen ? null : NextReading();
    }

    /// <summary>Six messages are a turn. What the keys read at rest and at the bottom takes one turn and then ends.</summary>
    private byte[]? NextReading()
    {
        if (keyboard.ReadingItem is not { } item)
        {
            return null;
        }

        Thread.Sleep(keyboard.BetweenReadings);
        if (!keyboard.IsConnected)
        {
            throw new IOException("The simulated keyboard was unplugged.");
        }

        const int Messages = 6, Rest = 1000, Span = 5000;
        byte[] message = new byte[Model.MessageLength];
        (message[2], message[3], message[4], message[5]) = (1, ReadingsGuard.Command, 0x20, item);
        byte[] keys = [.. Model.Iso.Keys.Order().Where((_, i) => i % Messages == _readingTurn)];
        int width = item == ReadingsGuard.Readings ? 3 : 4;
        for (int i = 0; i < keys.Length; i++)
        {
            int value = Rest + keys[i] + (int)Math.Round(item switch
            {
                ReadingsGuard.Rest => 0,
                ReadingsGuard.Bottom => Span,
                _ => Span * Formats.KeyTravel.Signal(keyboard.Depth(keys[i])),
            });
            Span<byte> place = message.AsSpan(6 + (width * i));
            (place[0], place[1], place[2]) = (Formats.Keys.SentBy(keys[i]), (byte)(value >> 8), (byte)value);
        }

        message[^1] = (byte)(0x55 - message.Sum(value => value));
        _readingTurn = (_readingTurn + 1) % Messages;
        keyboard.ReadingItem = _readingTurn == 0 && item != ReadingsGuard.Readings ? null : item;
        return message;
    }

    public void Dispose() => _closed.Set();

    private byte[] Answer(byte[] request, byte status)
    {
        byte[] reply = new byte[Model.MessageLength];
        (reply[2], reply[3], reply[4]) = (request[2], request[3], status);
        return reply;
    }

    private byte[] Answer(byte[] request)
    {
        byte[] reply = new byte[Model.MessageLength];
        reply[2] = request[2];
        reply[3] = request[3];
        Span<byte> data = request.AsSpan(4);
        if (request[3] == ReadingsGuard.Command && Model.HasReadings)
        {
            // Only what the app sends. On a real one, other messages of this command overwrite the calibration.
            (keyboard.ReadingItem, _readingTurn) = (data[0], data[9], data[10]) switch
            {
                (0x17, ReadingsGuard.Readings or ReadingsGuard.Rest or ReadingsGuard.Bottom, 1) => (data[9], 0),
                (0x05, 0, 0) => ((byte?)null, 0),
                _ => throw new InvalidOperationException("The simulated keyboard was sent a message that could overwrite the calibration."),
            };
            return reply;
        }

        if (request[3] == Command.Session)
        {
            if (data[0] == 1)
            {
                keyboard.LeaveSession();
                keyboard.ActiveSession = keyboard.SessionNumber;
                data.Slice(1, 4).CopyTo(reply.AsSpan(5));
                reply[9] = keyboard.SessionNumber;
            }
            else if (data[5] == keyboard.ActiveSession && request[2] == keyboard.ActiveSession)
            {
                keyboard.LeaveSession();
            }
            else
            {
                reply[1] = 0x0f; // the firmware wants the number in both places
            }

            return reply;
        }

        if (keyboard.ActiveSession is null || request[2] != keyboard.ActiveSession)
        {
            reply[1] = 0x0f;
            return reply;
        }

        keyboard.IdleTicks = 0;
        ushort id = BinaryPrimitives.ReadUInt16LittleEndian(data);
        switch (request[3])
        {
            case Command.Get when CurrentValue(id) is { } value:
                value.CopyTo(reply, 5);
                break;
            case Command.Get:
                reply[4] = StatusNoSuchProperty;
                break;
            case Command.Set when Refusal(id, BinaryPrimitives.ReadUInt32LittleEndian(data[2..])) is { } refusal:
                reply[4] = refusal;
                break;
            case Command.Set:
                _stale[id] = (keyboard.Properties.GetValueOrDefault(id) ?? new byte[4], keyboard.StaleReads);
                keyboard.Properties[id] = data.Slice(2, 4).ToArray();
                if (id is 1 or 282 && keyboard.RestartsForUsb)
                {
                    keyboard.Restart();
                    _isUnplugged = true;
                }
                else if (id == ModeProperty && data[2] == 1)
                {
                    keyboard.ReturnToNormalMode();
                }

                break;
            case Command.Open when keyboard.IsFileStuck || keyboard.IsFileOpen:
                (reply[1], reply[4]) = (1, Frame.FileLeftOpen);
                break;
            case Command.Open when keyboard.Files.ContainsKey(BinaryPrimitives.ReadUInt16LittleEndian(data[1..])):
                keyboard.IsFileOpen = true;
                _openFile = BinaryPrimitives.ReadUInt16LittleEndian(data[1..]);
                _position = 0;
                _isDescribed = false;
                break;
            case Command.Open:
                reply[4] = Frame.NoSuchFile;
                break;
            case Command.Describe or Command.Read or Command.BeginWrite or Command.WriteMore or Command.Unbind when !keyboard.IsFileOpen:
                reply[4] = StatusNoFile;
                break;
            case Command.Create or Command.Delete when keyboard.IsFileOpen || keyboard.IsFileStuck:
                reply[4] = StatusFileOpen;
                break;
            case Command.Describe:
                _isDescribed = true;
                BinaryPrimitives.WriteInt32LittleEndian(reply.AsSpan(7), keyboard.Files[_openFile].Length);
                break;
            case Command.Read when !_isDescribed || _position >= keyboard.Files[_openFile].Length:
                reply[4] = StatusNothingToRead;
                break;
            case Command.Read:
                byte[] file = keyboard.Files[_openFile];
                int count = Math.Min(Frame.BytesPerRead(Model), file.Length - _position);
                file.AsSpan(_position, count).CopyTo(reply.AsSpan(5));
                _position += count;
                break;
            case Command.Create or Command.Delete or Command.BeginWrite or Command.WriteMore when !IsWritable:
                reply[4] = StatusNotNow;
                break;
            case Command.Create when BitConverter.ToInt32(keyboard.FreeSpace()) < SavePrecautions.BlockSize:
                reply[4] = StatusFull;
                break;
            case Command.Create:
                keyboard.TwinsMade += keyboard.Files.ContainsKey(id) ? 1 : 0;
                keyboard.Files[id] = [];
                break;
            case Command.Delete when id == Formats.FileReferences.ProfileListId || (Model != KeyboardModel.Clipper && !keyboard.Files.ContainsKey(id)):
                reply[4] = StatusNoFile;
                break;
            case Command.Delete:
                keyboard.Files.Remove(id); // no error when it is missing
                break;
            case Command.BeginWrite:
                _expectedLength = BinaryPrimitives.ReadInt32LittleEndian(data[1..]);
                keyboard.WritesOverNextFile += _expectedLength > SaveGuard.MaxFileLength ? 1 : 0;
                _written = data.Slice(5, Math.Min(Frame.BytesInFirstWrite(Model), _expectedLength)).ToArray();
                Store();
                if (_openFile == Formats.FileReferences.ProfileListId)
                {
                    keyboard.Load();
                }

                break;
            case Command.WriteMore:
                _written = [.. _written, .. data.Slice(1, Math.Min(Frame.BytesInNextWrite(Model), _expectedLength - _written.Length))];
                Store();
                break;
            case Command.Unbind:
                keyboard.IsFileOpen = false;
                break;
            case Command.Ping:
                reply[4] = StatusOk;
                break;
            default:
                throw new InvalidOperationException($"The simulated keyboard was sent command 0x{request[3]:x2}.");
        }

        return reply;
    }

    // An unfinished write keeps only whole blocks of 256 bytes, and with less than one the old contents stay. There is no error.
    private void Store()
    {
        int kept = _written.Length == _expectedLength ? _expectedLength : _written.Length / KeptUntilFinished * KeptUntilFinished;
        if (kept > 0)
        {
            keyboard.Files[_openFile] = _written[..kept];
        }
    }

    /// <summary>The firmware's own limits, see docs/firmware.md.</summary>
    private byte? Refusal(ushort id, uint value)
    {
        (uint Min, uint Max)? range = id switch
        {
            1 => (0, 7),
            2 or 234 => (0, 1000),
            69 or 225 or 227 or 235 or 236 or 238 or 239 or 250 or 251 or 256 => (0, 1),
            98 or 99 or 155 or 156 or 252 or 257 or 278 => (0, 2),
            229 => (1, 7),
            282 when Model.HasController => (0, 15),
            >= 126 and <= 129 when Model.HasController => (0, 5),
            283 or 285 or 286 or 287 or 289 or 290 when Model.HasController => (0, 1),
            284 or 288 when Model.HasController => (0, 90),
            _ => null,
        };
        bool isOtherLight = StoredSettings.BoardProperties.Contains(id) && id is 155 or 156 or 278 && !Model.IndicatorSwitches.Contains(id);
        return isOtherLight || id is (>= 17 and <= 20) or 61 or 62 or 64 or 65 || (range is null && !keyboard.Properties.ContainsKey(id)) ? Model == KeyboardModel.Clipper ? StatusReadOnly : StatusRefused
            : range is null || (value >= range.Value.Min && value <= range.Value.Max) ? null
            : id is 2 or 234 && Model == KeyboardModel.Clipper ? StatusTooHigh
            : StatusOutOfRange;
    }

    private byte[]? CurrentValue(ushort id)
    {
        if (_stale.TryGetValue(id, out (byte[] OldValue, int Reads) stale) && stale.Reads > 0)
        {
            _stale[id] = (stale.OldValue, stale.Reads - 1);
            return stale.OldValue;
        }

        return keyboard.Properties.GetValueOrDefault(id) ?? (id == SavePrecautions.FreeSpaceProperty ? keyboard.FreeSpace() : null);
    }
}
