using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Creates, deletes or moves one profile, or makes the keyboard use one, from checking what the keyboard holds to tidying up. What was tried on a real keyboard is in docs/formats.md.</summary>
/// <param name="backup">Null only for choosing the profile in use, which changes nothing that is stored.</param>
internal sealed class ListRun(WriteSession session, VerifiedBackup? backup, ProfileListChange change, DateTimeOffset now)
{
    public const string ChangedProblem = "The profiles were changed by something else. Refresh, then try again.";

    private const int ReadsBack = 6;
    private static readonly TimeSpan BetweenReads = TimeSpan.FromMilliseconds(200);

    private readonly ProfileFiles _files = new(session.Reader.ReadFile);
    private byte[] _newList = [];
    private bool _isListTouched;
    private bool _isDone;

    public bool HasLeftovers { get; private set; }

    public bool IsModeUncertain { get; private set; }

    public ushort? NewId { get; private set; }

    public ListOutcome FailedOutcome { get; private set; } = ListOutcome.NotChanged;

    public void Execute()
    {
        SavePrecautions.RequireKnownState(backup?.Contents.Properties ?? ReadState(), session.Reader.Model);
        RequireSameList();
        ProfileList.Check(change.List);
        _files.RequireFewLayers(change.List);
        if (change.NewProfile is { } profile)
        {
            Create(profile);
        }
        else if (change.MovedId is { } moved)
        {
            Move(moved);
        }
        else if (change.UsedId is { } used)
        {
            Use(used);
        }
        else
        {
            Delete(change.DeletedId!.Value);
        }
    }

    private void Create(StoredProfile wanted)
    {
        SavePrecautions.RequireModel(session.Reader.Model, wanted.Layout.Model);
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(change.List);
        if (ids.Count >= ProfileList.MaxProfiles)
        {
            throw new KeyboardException($"The keyboard already has {ProfileList.MaxProfiles} profiles.");
        }

        HashSet<ushort> inUse = [.. _files.OfOthers(change.List, 0)];
        HashSet<ushort> forbidden = _files.NumbersInNames(change.List, wanted);
        ushort id = Enumerable.Range(ListGuard.FirstNewProfileId, ListGuard.NewProfileIds).Select(number => (ushort)number).Where(number => !inUse.Contains(number) && !forbidden.Contains(number)).OrderBy(number => session.Reader.ReadFile(number) is not null).First();
        bool isNew = session.Reader.ReadFile(id) is null; // or left from a time when this was cut off
        (ushort bank, List<ushort> leftovers) = _files.FreeBank(inUse);
        if (leftovers.Any(file => !backup!.Contents.Files.ContainsKey(file)))
        {
            throw new UnknownFilesException(); // nothing is written yet
        }

        (List<(ushort Id, byte[] Bytes)> files, byte[] profile) = ProfileFiles.LayOut(wanted, bank, forbidden, now);
        _files.CheckName(profile, []);
        SavePrecautions.RequireSpace(session.Reader.GetProperty(SavePrecautions.FreeSpaceProperty), [.. files.Select(file => file.Bytes.Length), profile.Length], session.Reader.Model);
        _newList = NewList([.. ids, id]);
        var guard = new ListGuard(backup!, _newList, id, bank, inUse, forbidden);
        IEnumerable<ushort> restOfBank = leftovers.Except(files.Select(file => file.Id));
        Hosted(guard, () =>
        {
            foreach ((ushort file, byte[] bytes) in files)
            {
                session.WriteFile(file, bytes, isNew: !leftovers.Contains(file));
            }

            guard.IsProfileUnlocked = true;
            session.WriteFile(id, profile, isNew);
            guard.IsProfileUnlocked = false;
            if (StoredProfile.Collect(session.Reader.ReadFile(id), session.Reader.ReadFile, wanted.Layout).DifferencesFrom(wanted).Count > 0)
            {
                throw new KeyboardException("The stored profile does not match what was sent.");
            }

            RequireSameList();
            WriteList(guard);
            NewId = id;
            TidyUp(guard, [.. restOfBank]);
        });
    }

    private void Delete(ushort id)
    {
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(change.List);
        int index = ids.ToList().IndexOf(id);
        if (index < 0)
        {
            throw new KeyboardException(ChangedProblem);
        }

        RequireDeletable();
        HashSet<ushort> inUse = [.. _files.OfOthers(change.List, id)];
        List<ushort> unused = [id, .. _files.Of(change.DeletedFile!).Except(inUse)];
        _newList = NewList([.. ids.Where(other => other != id)]);
        var guard = new ListGuard(backup!, _newList, null, 0, inUse, new HashSet<ushort>());
        Hosted(guard, () =>
        {
            RequireSameList();
            RequireDeletable();
            WriteList(guard);
            TidyUp(guard, unused);
        });

        void RequireDeletable()
        {
            if (ProfileListSaver.DeleteProblem(index, ids.Count, ReadActive()) is { } problem)
            {
                throw new KeyboardException(problem);
            }

            if (session.Reader.ReadFile(id)?.SequenceEqual(change.DeletedFile!) != true)
            {
                throw new KeyboardException("The profile was changed by something else. Refresh, then try again.");
            }
        }
    }

    /// <summary>
    /// Writing the list makes the keyboard load the profile at the old position. The new position follows at once, and the return to normal
    /// mode loads that one, so the same profile stays in use.
    /// </summary>
    private void Move(ushort id)
    {
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(change.List);
        if (!ids.Contains(id) || change.Place < 0 || change.Place >= ids.Count || ids[change.Place] == id)
        {
            throw new KeyboardException(ChangedProblem);
        }

        if (ReadActive() is not { } active || active >= ids.Count)
        {
            throw new KeyboardException("It isn't known which profile the keyboard is using.");
        }

        List<ushort> moved = [.. ids.Where(other => other != id)];
        moved.Insert(change.Place, id);
        int position = moved.IndexOf(ids[active]);
        _newList = NewList(moved);
        var guard = new ListGuard(backup!, _newList, null, 0, new HashSet<ushort>(_files.OfOthers(change.List, 0)), new HashSet<ushort>(), position == active ? null : (byte)position);
        Hosted(guard, () =>
        {
            RequireSameList();
            if (ReadActive() != active)
            {
                throw new KeyboardException("Another profile was chosen on the keyboard meanwhile. Try again.");
            }

            WriteList(guard);
            if (position != active)
            {
                SetActive(position);
            }
        });
    }

    /// <summary>The keyboard loads the profile at this position when it returns to normal mode.</summary>
    private void Use(ushort id)
    {
        int position = FileReferences.ProfileIds(change.List).ToList().IndexOf(id);
        if (position < 0)
        {
            throw new KeyboardException(ChangedProblem);
        }

        Hosted(new SwitchGuard((byte)position), () =>
        {
            RequireSameList();
            SetActive(position);
        });
    }

    private int? ReadActive() => session.Reader.GetProperty(KeyboardSettings.ActiveProfileProperty) is [var position, ..] ? position : null;

    private void SetActive(int position) => session.SetProperty(KeyboardSettings.ActiveProfileProperty, [(byte)position, 0, 0, 0], ReadsBack, BetweenReads);

    private Dictionary<ushort, byte[]> ReadState()
    {
        var state = new Dictionary<ushort, byte[]>();
        foreach (ushort id in (ushort[])[SaveGuard.ModeProperty, KeyboardInfo.FirmwareProperty])
        {
            if (session.Reader.GetProperty(id) is { } value)
            {
                state[id] = value;
            }
        }

        return state;
    }

    private void Hosted(IWriteGuard guard, Action write)
    {
        session.Guard = guard;
        try
        {
            session.SetMode(SaveGuard.SoftwareMode);
            write();
        }
        catch (Exception e) when (e is KeyboardException or IOException or InvalidDataException or CommandNotAllowedException)
        {
            FailedOutcome = !_isListTouched || HasOldList(e) ? ListOutcome.NotChanged : ListOutcome.Unknown;
            throw;
        }
        finally
        {
            IsModeUncertain = !session.TryReturnToNormalMode();
            session.Guard = null;
        }
    }

    private void RequireSameList()
    {
        if (session.Reader.ReadFile(FileReferences.ProfileListId)?.SequenceEqual(change.List) != true)
        {
            throw new KeyboardException(ChangedProblem);
        }
    }

    private byte[] NewList(IReadOnlyList<ushort> ids) => [change.List[0], change.List[1], (byte)ids.Count, 0, .. ids.SelectMany(BitConverter.GetBytes)];

    private void WriteList(ListGuard guard)
    {
        _isListTouched = true;
        guard.IsListUnlocked = true;
        session.WriteFile(FileReferences.ProfileListId, _newList, isNew: false); // reads it back
        guard.IsListUnlocked = false;
        _isDone = true;
    }

    /// <summary>The list is in place and checked, so a problem here doesn't undo it.</summary>
    private void TidyUp(ListGuard guard, List<ushort> unused)
    {
        try
        {
            guard.AllowDeleting(unused);
            foreach (ushort id in unused)
            {
                if (session.Reader.ReadFile(id) is not null)
                {
                    session.DeleteFile(id);
                }
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException or CommandNotAllowedException)
        {
            HasLeftovers = true;
        }
    }

    /// <summary>Only looks.</summary>
    private bool HasOldList(Exception cause)
    {
        if (_isDone || cause is SessionLostException or KeyboardFrozenException or IOException)
        {
            return false;
        }

        try
        {
            session.StopChecking();
            session.CloseFile();
            return session.Reader.ReadFile(FileReferences.ProfileListId)?.SequenceEqual(change.List) == true;
        }
        catch (Exception e) when (e is KeyboardException or IOException or CommandNotAllowedException)
        {
            return false;
        }
    }
}
