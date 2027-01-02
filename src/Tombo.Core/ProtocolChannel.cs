using System.Diagnostics;
using Tombo.Core.Simulation;

namespace Tombo.Core;

/// <summary>
/// Sends one request at a time and waits for its reply. This is the only class that writes to a transport. Every call on the
/// transport is given a limited time, because a frozen keyboard can block one for ever.
/// </summary>
internal sealed class ProtocolChannel(IHidTransport transport, TimeSpan? replyTimeout = null, TimeSpan? sendTimeout = null, int maxMissedReplies = 2)
{
    public static readonly TimeSpan DefaultSendTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(1);

    private readonly TimeSpan _replyTimeout = replyTimeout ?? TimeSpan.FromSeconds(1.5);
    private readonly TimeSpan _sendTimeout = sendTimeout ?? DefaultSendTimeout;
    private Type? _guard;
    private int _missedReplies;

    /// <summary>Replies meant for someone else, which suggests another program is using the keyboard.</summary>
    public int IgnoredReplies { get; private set; }

    /// <summary>True once the keyboard counts as frozen. Nothing is sent any more.</summary>
    public bool IsFrozen { get; private set; }

    /// <summary>What may be written, or null for nothing. Only settable on a channel made by <see cref="ForSaving"/>.</summary>
    public IWriteGuard? Guard
    {
        get;
        set => field = value is null || value.GetType() == _guard ? value : throw new InvalidOperationException("This connection can't write that.");
    }

    /// <summary>While saving, a reply for another program ends everything, because both could be writing.</summary>
    public bool StopsAtForeignReplies { get; set; }

    /// <summary>The only kind of connection that can write, and only within a <see cref="SaveGuard"/>. One missing answer is enough to send nothing more.
    /// A real keyboard gets one only while <see cref="Formats.NewKinds"/> refuses nothing of the change.</summary>
    public static ProtocolChannel ForSaving(IHidTransport transport, SaveApproval approval, TimeSpan? sendTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(approval);
        // Without "before", a damaged profile gets back what this keyboard had, so nothing about it is new.
        if (!transport.IsSimulated && approval.Before is { } before && Formats.NewKinds.ProblemOf(before.Document, approval.Wanted.Document) is { } problem)
        {
            throw new CommandNotAllowedException(problem);
        }

        return new(transport, sendTimeout: sendTimeout, maxMissedReplies: 1) { _guard = typeof(SaveGuard), StopsAtForeignReplies = true };
    }

    /// <summary>
    /// The only kind of connection that can write settings outside the profiles, and only within a <see cref="SettingsGuard"/>. A real
    /// keyboard gets one only when somebody has agreed to try every kind of setting that the approval changes.
    /// </summary>
    public static ProtocolChannel ForSettings(IHidTransport transport, SettingsApproval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (!transport.IsSimulated)
        {
            Formats.SettingsPlan plan = approval.MakePlan();
            if ((plan.IsEmpty ? "There is nothing to save." : Formats.NewKinds.ProblemOf(plan)) is { } problem)
            {
                throw new CommandNotAllowedException(problem);
            }
        }

        return new(transport, maxMissedReplies: 1) { _guard = typeof(SettingsGuard), StopsAtForeignReplies = true };
    }

    /// <summary>
    /// The only kind of connection that can create, delete, move or choose a profile, and only within a <see cref="ListGuard"/> or <see cref="SwitchGuard"/>. A real keyboard
    /// gets one only while <see cref="Formats.NewKinds"/> does not refuse it.
    /// </summary>
    public static ProtocolChannel ForList(IHidTransport transport, ListApproval approval)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return !transport.IsSimulated && (approval.Change is null ? "There is nothing to change." : approval.Change.RealKeyboardProblem) is { } problem
            ? throw new CommandNotAllowedException(problem)
            : new(transport, maxMissedReplies: 1) { _guard = approval.Change?.UsedId is null ? typeof(ListGuard) : typeof(SwitchGuard), StopsAtForeignReplies = true };
    }

    /// <summary>
    /// The only kind of connection that can follow how far keys are pressed, and only with the four messages of <see cref="ReadingsGuard"/>. A real keyboard gets
    /// one only while <see cref="Formats.NewKinds"/> does not refuse it.
    /// </summary>
    public static ProtocolChannel ForReadings(IHidTransport transport) =>
        !transport.Model.HasReadings || (!transport.IsSimulated && Formats.NewKinds.Refused.Contains(Formats.NewKinds.Readings))
            ? throw new CommandNotAllowedException("This keyboard doesn't get this.")
            : new(transport, maxMissedReplies: 4) { _guard = typeof(ReadingsGuard), Guard = new ReadingsGuard() };

    /// <summary>Opening can block as well. A connection that opens too late is closed again.</summary>
    public static IHidTransport Open(KeyboardConnector connector)
    {
        Task<IHidTransport> opening = Task.Run(connector.Open);
        if (IsDoneWithin(opening, DefaultSendTimeout))
        {
            return opening.GetAwaiter().GetResult();
        }

        opening.ContinueWith(late => late.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        throw new KeyboardFrozenException();
    }

    public byte[] Send(byte sessionId, byte command, ReadOnlySpan<byte> data, Func<byte[], bool>? isReply = null)
    {
        if (data.Length > transport.Model.MessageLength - Frame.DataOffset)
        {
            throw new CommandNotAllowedException("The request is too long.");
        }

        if (IsFrozen)
        {
            throw new KeyboardFrozenException();
        }

        byte[] request = new byte[transport.Model.MessageLength];
        request[1] = 1;
        request[Frame.SessionOffset] = sessionId;
        request[Frame.CommandOffset] = command;
        data.CopyTo(request.AsSpan(Frame.DataOffset));

        SendPolicy.Check(request, transport.Model, Guard);
        try
        {
            return Exchange(request, isReply ?? (reply => reply[Frame.SessionOffset] == sessionId));
        }
        catch (IOException) when (maxMissedReplies == 1)
        {
            IsFrozen = true; // on a strict connection an unplugged or failing keyboard gets nothing more either
            throw;
        }
    }

    /// <summary>The next message that the keyboard sends by itself, or null when none comes in this time.</summary>
    public byte[]? Listen(TimeSpan time) => Read(time) is { } message && message.Length == transport.Model.MessageLength ? message : null;

    /// <summary>Closes the transport, or leaves that to the background when it blocks.</summary>
    public void Close()
    {
        Task closing = Task.Run(transport.Dispose);
        if (IsDoneWithin(closing, CloseTimeout))
        {
            closing.GetAwaiter().GetResult();
        }
    }

    private static bool IsDoneWithin(Task task, TimeSpan time) => Task.WaitAny([task], time) == 0;

    private byte[] Exchange(byte[] request, Func<byte[], bool> isReply)
    {
        byte command = request[Frame.CommandOffset];
        Write(request);

        long started = Stopwatch.GetTimestamp();
        while (true)
        {
            TimeSpan left = _replyTimeout - Stopwatch.GetElapsedTime(started);
            byte[]? reply = left > TimeSpan.Zero ? Read(left) : null;
            if (reply is null)
            {
                _missedReplies++;
                IsFrozen = _missedReplies >= maxMissedReplies;
                throw IsFrozen ? new KeyboardFrozenException() : new KeyboardTimeoutException(command);
            }

            if (reply.Length != transport.Model.MessageLength || reply[Frame.CommandOffset] != command || !isReply(reply))
            {
                IgnoredReplies++;
                if (StopsAtForeignReplies)
                {
                    throw new OtherProgramException();
                }

                continue;
            }

            _missedReplies = 0;
            if (command == Command.Open && reply[Frame.StatusOffset] == Frame.FileLeftOpen)
            {
                throw new FilesBlockedException();
            }

            return reply[Frame.ErrorOffset] switch
            {
                0 => reply,
                Frame.NoSessionError => throw new SessionLostException(),
                byte error => throw new KeyboardReplyException($"The keyboard reported error 0x{error:x2} for command 0x{command:x2}."),
            };
        }
    }

    private void Write(byte[] request)
    {
        Task writing = Task.Run(() => transport.Write(request));
        try
        {
            if (IsDoneWithin(writing, _sendTimeout))
            {
                writing.GetAwaiter().GetResult();
                return;
            }
        }
        catch (TimeoutException)
        {
            // The transport's own time limit passed first.
        }

        IsFrozen = true;
        throw new KeyboardFrozenException();
    }

    private byte[]? Read(TimeSpan timeout)
    {
        Task<byte[]?> reading = Task.Run(() => transport.Read(timeout));
        if (IsDoneWithin(reading, timeout + CloseTimeout))
        {
            return reading.GetAwaiter().GetResult();
        }

        IsFrozen = true;
        throw new KeyboardFrozenException();
    }
}
