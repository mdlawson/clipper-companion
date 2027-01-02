using System.Buffers.Binary;
using System.Globalization;
using Tombo.Formats;

namespace Tombo.Core;

/// <summary>
/// Writes every request and the status of its answer to a log, the request before it is sent. The log has ids and lengths, but never
/// what a file holds, because that can be a macro or typed text.
/// </summary>
internal sealed class LoggingConnector(KeyboardConnector keyboard, TextWriter log) : KeyboardConnector
{
    public override event EventHandler? DevicesChanged
    {
        add => keyboard.DevicesChanged += value;
        remove => keyboard.DevicesChanged -= value;
    }

    public override bool IsPresent() => keyboard.IsPresent();

    internal override IHidTransport Open()
    {
        Write("opening the keyboard");
        return new Transport(keyboard.Open(), this);
    }

    private static string Describe(ReadOnlySpan<byte> request)
    {
        ReadOnlySpan<byte> data = request[Frame.DataOffset..];
        ushort first = BinaryPrimitives.ReadUInt16LittleEndian(data), second = BinaryPrimitives.ReadUInt16LittleEndian(data[1..]);
        return request[Frame.CommandOffset] switch
        {
            Command.Set => $"SET property 0x{first:x4} to {data[2]:x2} {data[3]:x2} {data[4]:x2} {data[5]:x2}",
            Command.Get => $"get property 0x{first:x4}",
            Command.Unbind => "close file",
            Command.BeginWrite => $"WRITE file, {BinaryPrimitives.ReadUInt32LittleEndian(data[1..])} bytes",
            Command.WriteMore => "WRITE more",
            Command.Read => "read",
            Command.Describe => "describe file",
            Command.Create => $"CREATE file {first}",
            Command.Delete => $"DELETE file {first}",
            Command.Open => $"open file {second}",
            Command.Session => data[0] == 1 ? "start session" : $"end session 0x{data[5]:x2}, header 0x{request[Frame.SessionOffset]:x2}",
            ReadingsGuard.Command => $"follow keys 0x{data[0]:x2} 0x{data[9]:x2}",
            byte other => $"command 0x{other:x2}",
        };
    }

    private void Write(string line)
    {
        try
        {
            log.WriteLine($"{DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture)} {line}");
        }
        catch (IOException)
        {
            // A full disk must not stop a save halfway.
        }
    }

    private sealed class Transport(IHidTransport inner, LoggingConnector owner) : IHidTransport
    {
        public string DeviceName => inner.DeviceName;

        public KeyboardModel Model => inner.Model;

        public void Write(ReadOnlySpan<byte> request)
        {
            owner.Write($"> {request[Frame.CommandOffset]:x2} {Describe(request)}");
            inner.Write(request);
        }

        public byte[]? Read(TimeSpan timeout)
        {
            byte[]? reply = inner.Read(timeout);
            owner.Write(reply is null ? "< no answer"
                : $"< {reply[Frame.CommandOffset]:x2} error {reply[Frame.ErrorOffset]}, status {reply[Frame.StatusOffset]}");
            return reply;
        }

        public void Dispose()
        {
            inner.Dispose();
            owner.Write("closed the keyboard");
        }
    }
}
