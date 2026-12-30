using Clipper.Formats;

namespace Clipper.Core;

/// <summary>Creates or deletes one profile, from checking what the keyboard holds to tidying up. What was tried on a real keyboard is in docs/formats.md.</summary>
internal sealed class ListRun(WriteSession session, VerifiedBackup backup, ProfileListChange change, DateTimeOffset now)
{
    public const string ChangedProblem = "The profiles were changed by something else. Refresh, then try again.";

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
        SavePrecautions.RequireKnownState(backup.Contents.Properties);
        RequireSameList();
        ProfileList.Check(change.List);
        _files.RequireFewLayers(change.List);
        if (change.NewProfile is { } profile)
        {
            Create(profile);
        }
        else
        {
            Delete(change.DeletedId!.Value);
        }
    }

    private void Create(StoredProfile wanted)
    {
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
        if (leftovers.Any(file => !backup.Contents.Files.ContainsKey(file)))
        {
            throw new UnknownFilesException(); // nothing is written yet
        }

        (List<(ushort Id, byte[] Bytes)> files, byte[] profile) = ProfileFiles.LayOut(wanted, bank, forbidden, now);
        _files.CheckName(profile, []);
        SavePrecautions.RequireSpace(session.Reader.GetProperty(SavePrecautions.FreeSpaceProperty), [.. files.Select(file => file.Bytes.Length), profile.Length]);
        _newList = NewList([.. ids, id]);
        var guard = new ListGuard(backup, _newList, id, bank, inUse, forbidden);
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
            if (StoredProfile.Collect(session.Reader.ReadFile(id), session.Reader.ReadFile, wanted.IsIso).DifferencesFrom(wanted).Count > 0)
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
        var guard = new ListGuard(backup, _newList, null, 0, inUse, new HashSet<ushort>());
        Hosted(guard, () =>
        {
            RequireSameList();
            RequireDeletable();
            WriteList(guard);
            TidyUp(guard, unused);
        });

        void RequireDeletable()
        {
            int? active = session.Reader.GetProperty(KeyboardSettings.ActiveProfileProperty) is [var position, ..] ? position : null;
            if (ProfileListSaver.DeleteProblem(index, ids.Count, active) is { } problem)
            {
                throw new KeyboardException(problem);
            }

            if (session.Reader.ReadFile(id)?.SequenceEqual(change.DeletedFile!) != true)
            {
                throw new KeyboardException("The profile was changed by something else. Refresh, then try again.");
            }
        }
    }

    private void Hosted(ListGuard guard, Action write)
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
