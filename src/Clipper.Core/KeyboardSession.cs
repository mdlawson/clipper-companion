using System.Buffers.Binary;
using System.Security.Cryptography;
using Clipper.Formats;

namespace Clipper.Core;

/// <summary>A read-only session with the keyboard. Always dispose it, which ends the session on the keyboard.</summary>
public sealed class KeyboardSession : IDisposable
{
    private const int MaxFileLength = 4_000_000;

    private readonly IHidTransport _transport;
    private readonly ProtocolChannel _channel;
    private readonly byte _sessionId;
    private bool _isDisposed;
    private bool _mayHaveOpenFile;

    private KeyboardSession(IHidTransport transport, ProtocolChannel channel, byte sessionId)
    {
        _transport = transport;
        _channel = channel;
        _sessionId = sessionId;
    }

    public string DeviceName => _transport.DeviceName;

    public KeyboardModel Model => _transport.Model;

    public int IgnoredReplies => _channel.IgnoredReplies;

    public static KeyboardSession Start(KeyboardConnector connector) => Start(connector, null);

    internal static KeyboardSession Start(KeyboardConnector connector, TimeSpan? replyTimeout, TimeSpan? sendTimeout = null, int maxMissedReplies = 2)
    {
        IHidTransport transport = ProtocolChannel.Open(connector);
        return Start(transport, new ProtocolChannel(transport, replyTimeout, sendTimeout, maxMissedReplies));
    }

    internal static KeyboardSession Start(IHidTransport transport, ProtocolChannel channel)
    {
        try
        {
            byte[] data = [1, 0, 0, 0, 0, 0];
            RandomNumberGenerator.Fill(data.AsSpan(1, 4));
            byte[] nonce = data[1..5];

            // No session id exists yet, so the echoed random bytes identify the reply.
            byte[] reply = channel.Send(0, Command.Session, data,
                r => r.AsSpan(Frame.ReplyDataOffset, 4).SequenceEqual(nonce));
            if (reply[Frame.StatusOffset] != 0)
            {
                throw new KeyboardException($"The keyboard refused a session (status {reply[Frame.StatusOffset]}).");
            }

            return new KeyboardSession(transport, channel, reply[9]);
        }
        catch
        {
            channel.Close();
            throw;
        }
    }

    /// <summary>Returns the four value bytes, or null when the keyboard has no such property.</summary>
    public byte[]? GetProperty(ushort id)
    {
        byte[] reply = Send(Command.Get, Low(id), High(id));
        return reply[Frame.StatusOffset] == 0 ? reply[5..9] : null;
    }

    /// <summary>Returns the file's bytes, or null when it doesn't exist.</summary>
    public byte[]? ReadFile(ushort id)
    {
        byte status;
        try
        {
            status = OpenFile(id);
        }
        catch (FilesBlockedException)
        {
            // Closing helps when the file was left open in this session, and does nothing when it was an earlier one.
            Unbind();
            status = OpenFile(id);
        }

        if (status == Frame.NoSuchFile)
        {
            return null;
        }

        if (status != 0)
        {
            throw new KeyboardReplyException($"File {id} could not be opened (status {status}).");
        }

        byte[] contents;
        try
        {
            contents = ReadOpenFile(id);
        }
        catch
        {
            try
            {
                Unbind();
            }
            catch (Exception e) when (e is KeyboardException or IOException)
            {
                // The original error says more.
            }

            throw;
        }

        Unbind();
        return contents;
    }

    public void Dispose()
    {
        try
        {
            End();
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            // The keyboard may be unplugged or frozen. It drops the session by itself.
        }
    }

    /// <summary>
    /// Like <see cref="Dispose"/>, but throws when the keyboard doesn't confirm the end. A file that may be open is closed first: if one
    /// stays open, the keyboard opens no file at all until it is unplugged.
    /// </summary>
    internal void End()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        try
        {
            try
            {
                if (_mayHaveOpenFile)
                {
                    _channel.Send(_sessionId, Command.Unbind, [1, 0]);
                }
            }
            finally
            {
                // The keyboard wants the session's number twice. With 0 in the header it answers "no session" and keeps the session.
                _channel.Send(_sessionId, Command.Session, [2, 0, 0, 0, 0, _sessionId], _ => true);
            }
        }
        finally
        {
            _channel.Close();
        }
    }

    private static byte Low(ushort id) => (byte)id;

    private static byte High(ushort id) => (byte)(id >> 8);

    private byte[] ReadOpenFile(ushort id)
    {
        byte[] description = Send(Command.Describe, 0);
        if (description[Frame.StatusOffset] != 0)
        {
            throw new KeyboardReplyException($"File {id} could not be described (status {description[Frame.StatusOffset]}).");
        }

        uint length = BinaryPrimitives.ReadUInt32LittleEndian(description.AsSpan(7));
        if (length > MaxFileLength)
        {
            throw new KeyboardReplyException($"File {id} claims an impossible length ({length}).");
        }

        byte[] contents = new byte[length];
        int most = Frame.BytesPerRead(Model);
        for (int offset = 0; offset < contents.Length; offset += most)
        {
            byte[] reply = Send(Command.Read, 0);
            if (reply[Frame.StatusOffset] != 0)
            {
                throw new KeyboardReplyException($"File {id} could not be read (status {reply[Frame.StatusOffset]}).");
            }

            int count = Math.Min(most, contents.Length - offset);
            reply.AsSpan(Frame.ReplyDataOffset, count).CopyTo(contents.AsSpan(offset));
        }

        return contents;
    }

    internal byte OpenFile(ushort id)
    {
        _mayHaveOpenFile = true; // even without an answer
        byte status = Send(Command.Open, 0, Low(id), High(id))[Frame.StatusOffset];
        _mayHaveOpenFile = status != Frame.NoSuchFile;
        return status;
    }

    internal void Unbind()
    {
        Send(Command.Unbind, 1, 0);
        _mayHaveOpenFile = false;
    }

    internal byte[] Send(byte command, params ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(_isDisposed, this);
        return _channel.Send(_sessionId, command, data);
    }
}
