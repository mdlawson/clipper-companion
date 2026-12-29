using System.Diagnostics;
using Clipper.Core.Simulation;

namespace Clipper.Core;

/// <summary>A session that can also write, within its <see cref="IWriteGuard"/>. Each needs a person's approval.</summary>
internal sealed class WriteSession : IDisposable
{
    private const ushort ModeProperty = 3;
    private const int BytesInFirstRequest = 55;
    private const int BytesInRequest = 59;
    private static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan AfterModeChange = TimeSpan.FromMilliseconds(400);

    private readonly ProtocolChannel _channel;

    private WriteSession(ProtocolChannel channel, KeyboardSession reader)
    {
        _channel = channel;
        Reader = reader;
    }

    public KeyboardSession Reader { get; }

    public bool IsFrozen => _channel.IsFrozen;

    /// <summary>Without a guard nothing can be written.</summary>
    public IWriteGuard? Guard
    {
        set => _channel.Guard = value;
    }

    /// <summary>Tests replace this to save time.</summary>
    public Action<TimeSpan> Wait { get; init; } = Thread.Sleep;

    public static WriteSession Start(KeyboardConnector keyboard, SaveApproval approval, Action<TimeSpan>? wait = null, TimeSpan? sendTimeout = null)
    {
        approval.Use();
        IHidTransport transport = ProtocolChannel.Open(keyboard);
        ProtocolChannel channel = ProtocolChannel.ForSaving(transport, approval, sendTimeout);
        return new WriteSession(channel, KeyboardSession.Start(transport, channel)) { Wait = wait ?? Thread.Sleep };
    }

    public static WriteSession StartForSettings(KeyboardConnector keyboard, SettingsApproval approval, Action<TimeSpan>? wait = null)
    {
        approval.Use();
        return Start(keyboard, transport => ProtocolChannel.ForSettings(transport, approval), wait);
    }

    public static WriteSession StartForList(KeyboardConnector keyboard, ListApproval approval, Action<TimeSpan>? wait = null)
    {
        approval.Use();
        return Start(keyboard, transport => ProtocolChannel.ForList(transport, approval), wait);
    }

    private static WriteSession Start(KeyboardConnector keyboard, Func<IHidTransport, ProtocolChannel> connect, Action<TimeSpan>? wait)
    {
        IHidTransport transport = ProtocolChannel.Open(keyboard);
        ProtocolChannel channel;
        try
        {
            channel = connect(transport);
        }
        catch
        {
            transport.Dispose();
            throw;
        }

        return new WriteSession(channel, KeyboardSession.Start(transport, channel)) { Wait = wait ?? Thread.Sleep };
    }

    public void SendProperty(ushort id, byte[] value) => Check(Reader.Send(Command.Set, [(byte)id, (byte)(id >> 8), .. value]), $"Changing setting {id}");

    /// <summary>Changes a setting and reads it back. It can read back its old value for a moment.</summary>
    public void SetProperty(ushort id, byte[] value, int tries, TimeSpan between)
    {
        SendProperty(id, value);
        for (int i = 0; i < tries; i++)
        {
            if (i > 0)
            {
                Wait(between);
            }

            if (Reader.GetProperty(id)?.SequenceEqual(value) == true)
            {
                return;
            }
        }

        throw new KeyboardReplyException($"The keyboard did not keep setting {id}.");
    }

    public void SetMode(byte mode) => Check(Reader.Send(Command.Set, (byte)ModeProperty, 0, mode, 0, 0, 0), $"Changing to mode {mode}");

    public void CloseFile() => Reader.Unbind();

    /// <summary>Replaces a file's contents and reads them back. The keyboard gives no error for a write that isn't finished.</summary>
    /// <param name="isNew">
    /// Whether to create it. Then it must not open before: creating a file twice leaves an empty second one, and the keyboard also opens
    /// some numbers that are no files, where writing would damage others.
    /// </param>
    public void WriteFile(ushort id, byte[] contents, bool isNew)
    {
        if (contents.Length > SaveGuard.MaxFileLength)
        {
            throw new CommandNotAllowedException($"File {id} is too long to write safely.");
        }

        Reader.Unbind();
        byte status = Reader.OpenFile(id);
        if (isNew && status == 0)
        {
            TryDo(Reader.Unbind);
            throw new KeyboardReplyException($"File {id} is already there. Unplug the keyboard, plug it in again and try once more.");
        }

        if (isNew && status == Frame.NoSuchFile)
        {
            Check(Reader.Send(Command.Create, (byte)id, (byte)(id >> 8)), $"Creating file {id}");
            status = Reader.OpenFile(id);
        }

        if (status != 0)
        {
            throw new KeyboardReplyException($"File {id} could not be opened (status {status}).");
        }

        try
        {
            int first = Math.Min(BytesInFirstRequest, contents.Length);
            Check(Reader.Send(Command.BeginWrite, [0, .. BitConverter.GetBytes(contents.Length), .. contents.AsSpan(0, first)]), $"Writing file {id}");
            for (int at = first; at < contents.Length; at += BytesInRequest)
            {
                Check(Reader.Send(Command.WriteMore, [0, .. contents.AsSpan(at, Math.Min(BytesInRequest, contents.Length - at))]), $"Writing file {id}");
            }
        }
        catch
        {
            TryDo(Reader.Unbind);
            throw;
        }

        Reader.Unbind();
        if (Reader.ReadFile(id)?.SequenceEqual(contents) != true)
        {
            throw new KeyboardReplyException($"File {id} did not read back as written.");
        }
    }

    public void DeleteFile(ushort id) => Check(Reader.Send(Command.Delete, (byte)id, (byte)(id >> 8)), $"Deleting file {id}");

    /// <summary>For cleaning up: replies for other programs no longer end the session.</summary>
    public void StopChecking() => _channel.StopsAtForeignReplies = false;

    /// <summary>For going on after <see cref="TryReturnToNormalMode"/>.</summary>
    public void StartChecking() => _channel.StopsAtForeignReplies = true;

    /// <summary>Always tried at the end of a save, even when another program interferes. True once the keyboard confirms it.</summary>
    public bool TryReturnToNormalMode()
    {
        StopChecking();
        TryDo(Reader.Unbind);
        return (TryDo(() => SetMode(SaveGuard.NormalMode)) || TryDo(() => SetMode(SaveGuard.NormalMode))) && TryDo(WaitForNormalMode);
    }

    public void End() => Reader.End();

    public void Dispose() => Reader.Dispose();

    // The keyboard gets time to settle first. A setting can read back its old value for a moment.
    private void WaitForNormalMode()
    {
        Wait(AfterModeChange);
        long started = Stopwatch.GetTimestamp();
        while (Reader.GetProperty(ModeProperty) is not [SaveGuard.NormalMode, 0, 0, 0])
        {
            if (Stopwatch.GetElapsedTime(started) >= SettleTime)
            {
                throw new KeyboardReplyException("The keyboard did not return to its normal mode.");
            }

            Wait(TimeSpan.FromMilliseconds(50));
        }
    }

    private static void Check(byte[] reply, string what)
    {
        if (reply[Frame.StatusOffset] != 0)
        {
            throw new KeyboardReplyException($"{what} failed (status {reply[Frame.StatusOffset]}).");
        }
    }

    private static bool TryDo(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            return false;
        }
    }
}
