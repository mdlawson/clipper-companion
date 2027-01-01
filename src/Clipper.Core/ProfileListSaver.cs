using Clipper.Formats;

namespace Clipper.Core;

/// <summary>One change of which profiles the keyboard has, their order, or which one it uses. Make one with the methods below.</summary>
public sealed class ProfileListChange
{
    private ProfileListChange(byte[] list) => List = list;

    /// <summary>The list of profiles as it was read. Nothing is written if it is another one by now.</summary>
    public byte[] List { get; }

    public StoredProfile? NewProfile { get; private init; }

    public ushort? DeletedId { get; private init; }

    /// <summary>The deleted profile's own file as it was read.</summary>
    public byte[]? DeletedFile { get; private init; }

    public ushort? MovedId { get; private init; }

    /// <summary>The new place of the moved profile, counted from 0.</summary>
    public int Place { get; private init; }

    /// <summary>The profile that the keyboard should use from now on.</summary>
    public ushort? UsedId { get; private init; }

    /// <summary>Whether a program on the person's list caused it, see <see cref="AutoSwitcher"/>, and not a click for exactly this.</summary>
    public bool IsAutomatic { get; private init; }

    /// <summary>The kinds in <see cref="NewKinds"/> that this has. Moving a profile can also write which position is in use.</summary>
    public IReadOnlyList<string> Kinds => MovedId is not null ? [NewKinds.Order, NewKinds.ActiveProfile] : IsAutomatic ? [NewKinds.ActiveProfile, NewKinds.AutomaticSwitching]
        : UsedId is not null ? [NewKinds.ActiveProfile] : [NewKinds.Profiles];

    /// <summary>Why a real keyboard can't get this yet, or null.</summary>
    public string? RealKeyboardProblem => NewProfile is { } created ? NewKinds.ProblemOf(created) : NewKinds.ListProblemOf(Kinds);

    /// <param name="place">Counted from 0.</param>
    public static ProfileListChange Move(byte[] list, ushort id, int place) => new(list) { MovedId = id, Place = place };

    public static ProfileListChange Use(byte[] list, ushort id) => new(list) { UsedId = id };

    /// <summary>The same as <see cref="Use"/>, for <see cref="AutoSwitcher"/> only.</summary>
    internal static ProfileListChange UseForGame(byte[] list, ushort id) => new(list) { UsedId = id, IsAutomatic = true };

    public static ProfileListChange Create(byte[] list, StoredProfile profile) => new(list) { NewProfile = profile };

    public static ProfileListChange Delete(byte[] list, ushort id, byte[] file) => new(list) { DeletedId = id, DeletedFile = file };
}

/// <summary>
/// A person's yes to creating, deleting, moving or using exactly one profile. It works once. Only make one when the person has just seen what will happen
/// and pressed the button for it. The one exception is <see cref="AutoSwitcher"/>, for a game that the person put on their list.
/// </summary>
public sealed class ListApproval(ProfileListChange change)
{
    private int _uses;

    public ProfileListChange Change { get; } = change;

    /// <summary>Called before the keyboard is opened.</summary>
    /// <exception cref="CommandNotAllowedException">It was used before.</exception>
    internal void Use()
    {
        if (Interlocked.Increment(ref _uses) != 1)
        {
            throw new CommandNotAllowedException("This change was already made once.");
        }
    }
}

public enum ListOutcome
{
    Done,

    /// <summary>Done and checked, but files nothing uses any more could not all be deleted.</summary>
    DoneWithLeftovers,

    /// <summary>Failed, and the keyboard has the same profiles as before.</summary>
    NotChanged,

    /// <summary>Failed at the moment of changing the list, and it isn't known which one the keyboard has. Every profile in either is complete.</summary>
    Unknown,
}

/// <param name="Problem">Why it failed, or null.</param>
/// <param name="BackupPath">The backup made before the first write, or null when there is none.</param>
/// <param name="IsModeUncertain">True when the keyboard may still be waiting for a program. Unplugging it helps.</param>
/// <param name="IsFrozen">True when it stopped responding. Nothing may be sent until it has been unplugged.</param>
public sealed record ListResult(ListOutcome Outcome, string? Problem, string? BackupPath, bool IsModeUncertain, bool IsFrozen)
{
    public bool IsDone => Outcome is ListOutcome.Done or ListOutcome.DoneWithLeftovers;
}

/// <summary>
/// Creates and deletes profiles so that the list never names one that isn't complete. New: the files, each read back; the profile; then the list. Delete: the list first,
/// then the files that nothing else uses. The list is one small write, so the keyboard always has a complete list of complete profiles.
/// </summary>
/// <param name="unfinished">Forgets a save that was cut off when its profile is deleted.</param>
/// <param name="findOtherPrograms">Names programs that may be using the keyboard. While there are any, nothing is sent to it.</param>
public sealed class ProfileListSaver(KeyboardConnector keyboard, string backupFolder, UnfinishedSaves unfinished, Func<IReadOnlyList<string>> findOtherPrograms, TimeProvider? time = null)
{
    public const int MaxProfiles = ProfileList.MaxProfiles;

    /// <summary>Tests replace this to save time.</summary>
    internal Action<TimeSpan>? Wait { get; init; }

    internal VerifiedBackup? ReadyBackup { get; init; }

    /// <summary>Why this can't be done on this keyboard yet, or null.</summary>
    public string? ProblemOf(ProfileListChange change) => keyboard.IsSimulated ? null : change.RealKeyboardProblem;

    /// <summary>Why this profile can't be created on this keyboard yet, or null.</summary>
    public string? ProblemOf(StoredProfile created) => keyboard.IsSimulated ? null : NewKinds.ProblemOf(created);

    /// <summary>Why the profile at this position can't be deleted now, or null. Writing the list makes the keyboard load the profile in use by its position.</summary>
    public static string? DeleteProblem(int index, int count, int? active) =>
        count < 2 ? "The last profile can't be deleted."
        : active is null ? "It isn't known which profile the keyboard is using."
        : index == 0 ? "The first profile can't be deleted. Move it down, and use the profile above it. Then it can be deleted."
        : active >= index ? "The keyboard is using this profile or one below it. Select a profile above this one and press “Use this profile” first."
        : null;

    /// <param name="known">Every file that the profiles and settings used when the app last read them. The backup is then made from that, in a fraction of a second.</param>
    public ListResult Save(ListApproval approval, IProgress<BackupProgress>? progress = null, IReadOnlyDictionary<ushort, byte[]>? known = null)
    {
        if (ProblemOf(approval.Change) is { } refusal)
        {
            return new ListResult(ListOutcome.NotChanged, refusal, null, false, false);
        }

        if (findOtherPrograms() is { Count: > 0 } others)
        {
            return new ListResult(ListOutcome.NotChanged, $"Another program may be using the keyboard: {string.Join(", ", others)}. Close it, then try again.", null, false, false);
        }

        VerifiedBackup? backup = ReadyBackup;
        WriteSession? open = null;
        ListRun? run = null;
        ListOutcome? done = null;
        try
        {
            using WriteSession session = open = WriteSession.StartForList(keyboard, approval, Wait);
            if (approval.Change.IsAutomatic && !session.Reader.Model.IsTried && !keyboard.IsSimulated)
            {
                throw new KeyboardException($"Switching for programs isn't possible on a {session.Reader.Model.Name} yet, because nobody has tried this app on one.");
            }

            if (approval.Change.UsedId is null) // choosing the profile in use changes nothing that is stored
            {
                backup ??= MakeBackup(session, isFull: known is null || !BackupStore.HasFull(backupFolder, session.Reader.Model));
            }

            run = new ListRun(session, backup, approval.Change, (time ?? TimeProvider.System).GetUtcNow());
            try
            {
                run.Execute();
            }
            catch (UnknownFilesException)
            {
                backup = MakeBackup(session, isFull: true);
                run = new ListRun(session, backup, approval.Change, (time ?? TimeProvider.System).GetUtcNow());
                run.Execute();
            }

            done = run.HasLeftovers ? ListOutcome.DoneWithLeftovers : ListOutcome.Done;
            session.End(); // here a missing answer matters, even to the last request
            return Result(done.Value, null);
        }
        catch (Exception e) when (e is KeyboardException or IOException or UnauthorizedAccessException or InvalidDataException or CommandNotAllowedException or ArgumentException)
        {
            return Result(done ?? run?.FailedOutcome ?? ListOutcome.NotChanged, e.Message);
        }

        VerifiedBackup MakeBackup(WriteSession session, bool isFull) => VerifiedBackup.Create(session.Reader, backupFolder, progress, read =>
            read.Files.GetValueOrDefault(FileReferences.ProfileListId)?.SequenceEqual(approval.Change.List) == true ? null : ListRun.ChangedProblem, isFull, known, approval.Change.DeletedId);

        ListResult Result(ListOutcome outcome, string? problem)
        {
            var result = new ListResult(outcome, problem, backup?.Path, run?.IsModeUncertain ?? false, open?.IsFrozen ?? false);
            if (result.IsDone && (approval.Change.DeletedId ?? run?.NewId) is { } id)
            {
                TryForget(id, open!.Reader.Model);
            }

            return result;
        }
    }

    // Its number can be given to a new profile later.
    private void TryForget(ushort id, KeyboardModel model)
    {
        try
        {
            unfinished.Clear(id, model);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Then the old version is offered once too often.
        }
    }
}
