using Clipper.Formats;

namespace Clipper.Core;

public enum SaveOutcome
{
    Saved,

    /// <summary>Saved and checked, but files nothing uses any more could not all be deleted.</summary>
    SavedWithLeftovers,

    /// <summary>Failed before anything was written.</summary>
    NothingWritten,

    /// <summary>Failed, and the profile is as it was.</summary>
    OldProfileKept,

    /// <summary>Failed at the moment of switching, and it isn't known whether the old or the new version is in place. Both are complete.</summary>
    OldOrNewProfile,
}

/// <param name="Problem">Why it failed, or null.</param>
/// <param name="BackupPath">The backup made before the first write, or null when there is none.</param>
/// <param name="IsModeUncertain">True when the keyboard may still be waiting for a program. Unplugging it helps.</param>
/// <param name="IsFrozen">True when it stopped responding. Nothing may be sent until it has been unplugged.</param>
public sealed record SaveResult(SaveOutcome Outcome, string? Problem, string? BackupPath, bool IsModeUncertain, bool IsFrozen)
{
    /// <summary>True when the stored profile was read after a failure and is neither the old nor the new version.</summary>
    public bool IsContentWrong { get; init; }

    public bool IsSaved => Outcome is SaveOutcome.Saved or SaveOutcome.SavedWithLeftovers;
}

/// <summary>
/// Saves an edited profile: a backup first, with every file on the keyboard the first time or when
/// something unknown is found; new files where nothing in use can be, each read back; then the profile file; then the old files are deleted; and the return to normal mode makes the keyboard load the profile. The list of profiles is never written. It
/// does one save for each <see cref="SaveApproval"/>, stops at the first missing answer, and repairs nothing by itself.
/// </summary>
/// <param name="stateFolder">Where unfinished saves are remembered.</param>
/// <param name="findOtherPrograms">Names programs that may be using the keyboard. While there are any, nothing is sent to it.</param>
/// <param name="logFolder">Gets a log of each save without what the files hold, or null for no log.</param>
public sealed class ProfileSaver(
    KeyboardConnector keyboard, string backupFolder, string stateFolder, Func<IReadOnlyList<string>> findOtherPrograms, string? logFolder = null, TimeProvider? time = null)
{
    private const int LogsToKeep = 10;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public UnfinishedSaves Unfinished { get; } = new(stateFolder);

    /// <summary>Tests replace these to save time.</summary>
    internal Action<TimeSpan>? Wait { get; init; }

    internal TimeSpan? SendTimeout { get; init; }

    internal VerifiedBackup? ReadyBackup { get; init; }

    internal TextWriter? ReadyLog { get; init; }

    /// <summary>Why this change can't be saved to this keyboard yet, or null.</summary>
    public string? ProblemOf(ProfileDocument before, ProfileDocument after) => keyboard.IsSimulated ? null : NewKinds.ProblemOf(before, after);

    /// <param name="known">Every file that the profiles and settings used when the app last read them. The backup is then made from that, in a fraction of a second.</param>
    public SaveResult Save(SaveApproval approval, IProgress<BackupProgress>? progress = null, IReadOnlyDictionary<ushort, byte[]>? known = null)
    {
        // A damaged profile is replaced as a whole by what the keyboard had before, so nothing about it is new.
        if (approval.Before is { } before && ProblemOf(before.Document, approval.Wanted.Document) is { } problem)
        {
            return new SaveResult(SaveOutcome.NothingWritten, problem, null, false, false);
        }

        if (findOtherPrograms() is { Count: > 0 } others)
        {
            return new SaveResult(SaveOutcome.NothingWritten, $"Another program may be using the keyboard: {string.Join(", ", others)}. Close it, then try again.", null, false, false);
        }

        TextWriter? log = ReadyLog ?? OpenLog();
        try
        {
            return Save(approval, progress, known, log);
        }
        finally
        {
            TryLog(() => log?.Dispose()); // this writes again what did not fit before
        }
    }

    private SaveResult Save(SaveApproval approval, IProgress<BackupProgress>? progress, IReadOnlyDictionary<ushort, byte[]>? known, TextWriter? log)
    {
        bool wasUnfinished = Unfinished.Find(approval.ProfileId, approval.Wanted.Layout.Model) is not null;
        VerifiedBackup? backup = ReadyBackup;
        SaveRun? run = null;
        WriteSession? open = null;
        SaveOutcome? done = null;
        try
        {
            using WriteSession session = open = WriteSession.Start(log is null ? keyboard : new LoggingConnector(keyboard, log), approval, Wait, SendTimeout);
            backup ??= VerifiedBackup.Create(session.Reader, backupFolder, approval.ProfileId, approval.Stored, progress, isFull: wasUnfinished || !BackupStore.HasFull(backupFolder, session.Reader.Model), known);
            run = new SaveRun(session, backup, Unfinished, approval, _time.GetUtcNow());
            try
            {
                run.Execute();
            }
            catch (UnknownFilesException)
            {
                backup = VerifiedBackup.Create(session.Reader, backupFolder, approval.ProfileId, approval.Stored, progress);
                run = new SaveRun(session, backup, Unfinished, approval, _time.GetUtcNow());
                run.Execute();
            }

            done = run.HasLeftovers ? SaveOutcome.SavedWithLeftovers : SaveOutcome.Saved;
            session.End(); // here a missing answer matters, even to the last request
            return Result(done.Value, null);
        }
        catch (Exception e) when (e is KeyboardException or IOException or UnauthorizedAccessException or InvalidDataException or CommandNotAllowedException)
        {
            return Result(done ?? run?.FailedOutcome ?? SaveOutcome.NothingWritten, e.Message);
        }

        SaveResult Result(SaveOutcome outcome, string? problem)
        {
            // Without a known outcome, the mark and its backup stay for next time. So they do when the app is stopped halfway, and only
            // a save that worked settles an earlier one that was cut off.
            if (outcome is SaveOutcome.Saved or SaveOutcome.SavedWithLeftovers || (outcome != SaveOutcome.OldOrNewProfile && !wasUnfinished))
            {
                TryClearMark(approval.ProfileId, approval.Wanted.Layout.Model);
            }

            var result = new SaveResult(outcome, problem, backup?.Path, run?.IsModeUncertain ?? false, open?.IsFrozen ?? false) { IsContentWrong = run?.IsContentWrong ?? false };
            TryLog(() => log?.WriteLine($"== {result.Outcome}{(result.IsContentWrong ? ", content wrong" : "")}{(result.IsFrozen ? ", frozen" : "")}{(result.IsModeUncertain ? ", mode uncertain" : "")}"));
            return result;
        }
    }

    private static void TryLog(Action write)
    {
        try
        {
            write();
        }
        catch (IOException)
        {
            // The result is on screen.
        }
    }

    /// <summary>A save goes on without a log when there can't be one.</summary>
    private StreamWriter? OpenLog()
    {
        if (logFolder is null)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(logFolder);
            foreach (string old in Directory.GetFiles(logFolder, "save-*.log").Order().SkipLast(LogsToKeep - 1))
            {
                File.Delete(old);
            }

            return new StreamWriter(Path.Combine(logFolder, $"save-{_time.GetUtcNow():yyyyMMdd-HHmmss-fff}.log")) { AutoFlush = true };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void TryClearMark(ushort profileId, KeyboardModel model)
    {
        try
        {
            Unfinished.Clear(profileId, model);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then the next start offers the old version once too often.
        }
    }
}
