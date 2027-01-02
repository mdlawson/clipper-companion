using Tombo.Formats;

namespace Tombo.Core;

/// <summary>
/// A person's yes to one change of the keyboard's settings, of exactly this content. It works once. Only make one when the person has just
/// seen what will change and pressed the button to save it.
/// </summary>
/// <param name="before">The settings as they were read. Nothing is written if they are others by now.</param>
/// <param name="gameFile">File 72 from a backup, to put back exactly, or null.</param>
public sealed class SettingsApproval(StoredSettings before, BoardSettings? board, GameMode? game, byte[]? gameFile = null)
{
    private int _uses;

    public StoredSettings Before { get; } = before;

    public BoardSettings? Board { get; } = board;

    public GameMode? Game { get; } = game;

    /// <summary>Exactly what this approves.</summary>
    /// <exception cref="InvalidDataException">A setting is outside what the keyboard accepts.</exception>
    internal SettingsPlan MakePlan() => SettingsPlan.Make(Before, Board, Game, gameFile);

    /// <summary>Called before the keyboard is opened.</summary>
    /// <exception cref="CommandNotAllowedException">It was used before.</exception>
    internal void Use()
    {
        if (Interlocked.Increment(ref _uses) != 1)
        {
            throw new CommandNotAllowedException("This save was already done once.");
        }
    }
}

public enum SettingsOutcome
{
    Saved,

    /// <summary>Failed before anything was written.</summary>
    NothingWritten,

    /// <summary>Failed on the way. Some settings may have changed.</summary>
    SomeWritten,
}

/// <param name="Problem">Why it failed, or null.</param>
/// <param name="BackupPath">The backup made before the first write, or null when there is none.</param>
/// <param name="IsModeUncertain">True when the keyboard may still be waiting for a program. Unplugging it helps.</param>
/// <param name="IsFrozen">True when it stopped responding. Nothing may be sent until it has been unplugged.</param>
/// <param name="MayRestart">True when it got a new polling rate, or became or stopped being a controller. It can restart then, so read it again after a moment to see whether it has it.</param>
public sealed record SettingsResult(SettingsOutcome Outcome, string? Problem, string? BackupPath, bool IsModeUncertain, bool IsFrozen, bool MayRestart);

/// <summary>
/// Saves the settings of the whole keyboard and of Game Mode, in this order: a backup; then what a program may only write while
/// it controls the keyboard, each value read back; then Game Mode's polling rate; then the keyboard's own,
/// or whether it is a controller, which can make it restart.
/// </summary>
/// <param name="findOtherPrograms">Names programs that may be using the keyboard. While there are any, nothing is sent to it.</param>
public sealed class SettingsSaver(KeyboardConnector keyboard, string backupFolder, Func<IReadOnlyList<string>> findOtherPrograms)
{
    private const int ReadsBack = 6;
    private static readonly TimeSpan BetweenReads = TimeSpan.FromMilliseconds(200);

    /// <summary>Tests replace this to save time.</summary>
    internal Action<TimeSpan>? Wait { get; init; }

    internal VerifiedBackup? ReadyBackup { get; init; }

    /// <summary>Why this can't be saved to this keyboard yet, or null.</summary>
    public string? ProblemOf(SettingsPlan plan) => keyboard.IsSimulated ? null : NewKinds.ProblemOf(plan);

    /// <param name="known">Every file that the profiles and settings used when the app last read them. The backup is then made from that, in a fraction of a second.</param>
    public SettingsResult Save(SettingsApproval approval, IProgress<BackupProgress>? progress = null, IReadOnlyDictionary<ushort, byte[]>? known = null)
    {
        SettingsOutcome outcome = SettingsOutcome.NothingWritten;
        VerifiedBackup? backup = null;
        bool isModeUncertain = false, mayRestart = false;
        WriteSession? open = null;
        string? problem = null;
        try
        {
            SettingsPlan plan = approval.MakePlan();
            if ((ProblemOf(plan) ?? (plan.IsEmpty ? "There is nothing to save." : null)) is { } refusal)
            {
                return Result(refusal);
            }

            if (findOtherPrograms() is { Count: > 0 } others)
            {
                return Result($"Another program may be using the keyboard: {string.Join(", ", others)}. Close it, then try again.");
            }

            using WriteSession session = open = WriteSession.StartForSettings(keyboard, approval, Wait);
            SavePrecautions.RequireModel(session.Reader.Model, approval.Before.Layout.Model);
            backup = ReadyBackup ?? VerifiedBackup.Create(session.Reader, backupFolder, progress, read =>
                StoredSettings.Read(read.Properties, read.Files, read.Model).HasSameContents(approval.Before) ? null : "The settings were changed by something else. Refresh, then try again.",
                isFull: known is null || !BackupStore.HasFull(backupFolder, session.Reader.Model), known);
            SavePrecautions.RequireKnownState(backup.Contents.Properties, backup.Contents.Model);
            new ProfileFiles(session.Reader.ReadFile).RequireFewLayers(backup.Contents.Files.GetValueOrDefault(FileReferences.ProfileListId)
                ?? throw new KeyboardException("The list of profiles could not be read."));
            session.Guard = new SettingsGuard(backup, plan);
            if (plan.Properties.Count > 0 || plan.GameFile is not null)
            {
                try
                {
                    session.SetMode(SaveGuard.SoftwareMode);
                    if (plan.GameFile is not null)
                    {
                        outcome = SettingsOutcome.SomeWritten;
                        session.WriteFile(StoredSettings.GameFileId, plan.GameFile, isNew: false);
                    }

                    foreach (PropertyChange change in plan.Properties)
                    {
                        Set(session, change);
                    }
                }
                finally
                {
                    isModeUncertain = !session.TryReturnToNormalMode();
                }

                if (isModeUncertain)
                {
                    throw new KeyboardException("The keyboard did not confirm its normal mode.");
                }

                session.StartChecking();
            }

            foreach (PropertyChange change in plan.GameRate)
            {
                Set(session, change);
            }

            if (plan.BoardRate is { } rate)
            {
                bool isSent = false;
                try
                {
                    session.SetMode(SaveGuard.SoftwareMode);
                    isSent = true;
                    outcome = SettingsOutcome.SomeWritten;
                    session.SendProperty(rate.Id, rate.Value);
                    mayRestart = true;
                }
                catch (Exception e) when (isSent && e is (KeyboardTimeoutException or KeyboardFrozenException or SessionLostException or IOException))
                {
                    mayRestart = true; // it may restart instead of answering, and is in normal mode after that
                }
                finally
                {
                    isModeUncertain = !(mayRestart && session.IsFrozen) && !session.TryReturnToNormalMode() && !(mayRestart && session.IsFrozen);
                }
            }

            if (plan.Controller is { } controller)
            {
                // In normal mode, so that it can't be left waiting for a program when USB starts again.
                outcome = SettingsOutcome.SomeWritten;
                try
                {
                    session.SendProperty(controller.Id, controller.Value);
                    mayRestart = true;
                }
                catch (Exception e) when (e is KeyboardTimeoutException or KeyboardFrozenException or SessionLostException or IOException)
                {
                    mayRestart = true;
                }
            }

            session.Guard = null;
            if (!mayRestart)
            {
                session.End(); // here a missing answer matters, even to the last request
            }

            outcome = SettingsOutcome.Saved;
        }
        catch (Exception e) when (e is KeyboardException or IOException or UnauthorizedAccessException or InvalidDataException or CommandNotAllowedException or ArgumentException)
        {
            problem = e.Message;
        }

        return Result(problem);

        SettingsResult Result(string? reason) => new(outcome, reason, backup?.Path, isModeUncertain, !mayRestart && open?.IsFrozen == true, mayRestart);

        void Set(WriteSession session, PropertyChange change)
        {
            outcome = SettingsOutcome.SomeWritten;
            session.SetProperty(change.Id, change.Value, ReadsBack, BetweenReads);
        }
    }
}
