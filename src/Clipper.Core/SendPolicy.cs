using Clipper.Formats;

namespace Clipper.Core;

internal static class Command
{
    public const byte Set = 0x01;
    public const byte Get = 0x02;
    public const byte Unbind = 0x05;
    public const byte BeginWrite = 0x06;
    public const byte WriteMore = 0x07;
    public const byte Read = 0x08;
    public const byte Describe = 0x09;
    public const byte Create = 0x0b;
    public const byte Delete = 0x0c;
    public const byte Open = 0x0d;
    public const byte Ping = 0x12;
    public const byte Session = 0x1b;
}

/// <summary>
/// The allow list, and all a real keyboard is ever sent. Never extend it without a decision from the project owner: some commands
/// (0x01 with property 3) can put the keyboard into its bootloader, others erase files.
/// Saving to the simulated keyboard goes through an <see cref="IWriteGuard"/> as well.
/// </summary>
internal static class SendPolicy
{
    public static void Check(ReadOnlySpan<byte> request, KeyboardModel model, IWriteGuard? guard = null)
    {
        if (request.Length != model.MessageLength || request[0] != 0 || request[1] != 1)
        {
            throw new CommandNotAllowedException("The request is not a valid frame.");
        }

        byte command = request[Frame.CommandOffset];
        byte first = request[Frame.DataOffset];
        bool allowed = command switch
        {
            Command.Get or Command.Unbind or Command.Read or Command.Describe or Command.Ping => true,
            Command.Open => first == 0, // 0 is open for reading
            Command.Session => first is 1 or 2, // start or end
            _ => false,
        };
        if (allowed)
        {
            guard?.Observe(request);
        }
        else if (guard?.Allows(request) != true)
        {
            throw new CommandNotAllowedException($"Command 0x{command:x2} (first data byte 0x{first:x2}) is not on the read-only list.");
        }
    }
}

internal static class Frame
{
    public const int SessionOffset = 2;
    public const int CommandOffset = 3;
    public const int DataOffset = 4;

    // Replies: [device][error][session][command][status][data...]
    public const int ErrorOffset = 1;
    public const int StatusOffset = 4;
    public const int ReplyDataOffset = 5;
    public const byte NoSessionError = 0x0f;

    // Statuses in the answer to opening a file.
    public const byte NoSuchFile = 6;

    /// <summary>A file was still open when an earlier session ended. No file can be opened until the keyboard is unplugged.</summary>
    public const byte FileLeftOpen = 7;

    /// <summary>How much of a file fits in one answer.</summary>
    public static int BytesPerRead(KeyboardModel model) => model.MessageLength - ReplyDataOffset;

    /// <summary>How much of a file fits in the request that starts writing it, after a zero and the length.</summary>
    public static int BytesInFirstWrite(KeyboardModel model) => model.MessageLength - DataOffset - 5;

    /// <summary>How much fits in each request after that.</summary>
    public static int BytesInNextWrite(KeyboardModel model) => model.MessageLength - DataOffset - 1;
}
