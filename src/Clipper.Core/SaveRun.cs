using Clipper.Formats;

namespace Clipper.Core;

/// <summary>
/// One save, from checking what the keyboard holds to tidying up. The order of the steps is only in <see cref="Execute"/> and
/// <see cref="Write"/>. It worked on a real keyboard in the trials of 28 and 29 December 2026.
/// </summary>
internal sealed class SaveRun(WriteSession session, VerifiedBackup backup, UnfinishedSaves unfinished, SaveApproval approval, DateTimeOffset now)
{
    private readonly ushort _profileId = approval.ProfileId;
    private readonly StoredProfile _wanted = approval.Wanted;
    private readonly byte[] _before = approval.Stored;
    private readonly Dictionary<ushort, byte[]?> _seen = [];
    private byte[] _list = [];
    private bool _isLooking = true;
    private bool _hasWritten;
    private bool _isReplacing;
    private bool _isChecked;

    private ProfileFiles Files => new(Read);

    public bool HasLeftovers { get; private set; }

    public bool IsModeUncertain { get; private set; }

    /// <summary>The stored profile was read after a failure, and is neither the old nor the new version. Nothing is put back without a new approval.</summary>
    public bool IsContentWrong { get; private set; }

    public SaveOutcome FailedOutcome { get; private set; } = SaveOutcome.NothingWritten;

    public void Execute()
    {
        SavePrecautions.RequireModel(session.Reader.Model, _wanted.Layout.Model);
        SavePrecautions.RequireKnownState(backup.Contents.Properties, session.Reader.Model);
        byte[] list = Read(FileReferences.ProfileListId) ?? throw new KeyboardException("The list of profiles could not be read.");
        _list = list;
        ProfileList.Check(list);
        if (!FileReferences.ProfileIds(list).Contains(_profileId))
        {
            throw new KeyboardException("The profiles were changed by something else. Refresh, then try again.");
        }

        if (Read(_profileId)?.SequenceEqual(_before) != true)
        {
            throw new KeyboardException("The profile was changed by something else. Refresh, then try again.");
        }

        // A profile with stand-in distances can't be read whole. Its own file is all there is to compare.
        if (approval.Before is { HasStandInDistances: false } before && ReadProfile().DifferencesFrom(before).Count > 0)
        {
            throw new KeyboardException("The profile was changed by something else. Refresh, then try again.");
        }

        CheckStoredLayers(list);
        List<ushort> others = Files.OfOthers(list, _profileId);
        List<ushort> mine = Files.Of(_before);
        HashSet<ushort> inUse = [_profileId, .. others, .. mine];
        (ushort bank, List<ushort> leftovers) = Files.FreeBank(inUse);
        HashSet<ushort> forbidden = Files.NumbersInNames(list, _wanted);
        List<ushort> onlyMine = [.. mine.Except(others).Where(SaveGuard.IsOwn)];
        IReadOnlyList<ushort> profiles = FileReferences.ProfileIds(list);
        int withoutBank = profiles.Count(id => id != _profileId && !Files.Of(Read(id)!).Any(SaveGuard.IsOwn));
        ReusableFiles? reusable = ReusableFiles.HasRoom(inUse, withoutBank, profiles.Count) ? new ReusableFiles(_before, onlyMine.Except(forbidden), Read) : null;
        (List<(ushort Id, byte[] Bytes)> files, byte[] profile) = ProfileFiles.LayOut(_wanted, bank, forbidden, now, reusable);
        HashSet<ushort> kept = reusable?.Used ?? [];
        List<ushort> unused = [.. onlyMine.Except(kept)];
        Files.CheckName(profile, [.. unused]);
        if (leftovers.Any(id => !backup.Contents.Files.ContainsKey(id)))
        {
            throw new UnknownFilesException();
        }

        SavePrecautions.RequireSpace(session.Reader.GetProperty(SavePrecautions.FreeSpaceProperty), [.. files.Select(file => file.Bytes.Length), profile.Length], session.Reader.Model);
        var guard = new SaveGuard(backup, bank, _profileId, inUse, forbidden, kept);
        unfinished.Mark(new UnfinishedSave(_profileId, backup.Path, now), session.Reader.Model);
        _isLooking = false;
        session.Guard = guard;
        try
        {
            session.SetMode(SaveGuard.SoftwareMode);
            Write(guard, files, profile, leftovers);
            TidyUp(guard, unused, [.. leftovers.Except(files.Select(file => file.Id))]);
        }
        catch (Exception e) when (e is KeyboardException or IOException or InvalidDataException or CommandNotAllowedException)
        {
            FailedOutcome = !_hasWritten ? SaveOutcome.NothingWritten : !_isReplacing || HasOldProfile(e) ? SaveOutcome.OldProfileKept : SaveOutcome.OldOrNewProfile;
            throw;
        }
        finally
        {
            IsModeUncertain = !session.TryReturnToNormalMode();
            session.Guard = null;
        }
    }

    private void Write(SaveGuard guard, List<(ushort Id, byte[] Bytes)> files, byte[] profile, List<ushort> leftovers)
    {
        foreach ((ushort id, byte[] bytes) in files)
        {
            _hasWritten = true;
            session.WriteFile(id, bytes, isNew: !leftovers.Contains(id));
        }

        if (Read(_profileId)?.SequenceEqual(_before) != true)
        {
            throw new KeyboardException("The profile was changed by something else while saving.");
        }

        _hasWritten = true; // there may have been no other file to write
        _isReplacing = true;
        guard.IsProfileUnlocked = true;
        session.WriteFile(_profileId, profile, isNew: false);
        guard.IsProfileUnlocked = false;

        if (ReadProfile().DifferencesFrom(_wanted).Count > 0)
        {
            throw new KeyboardException("The stored profile does not match what was sent.");
        }

        _isChecked = true;
        guard.IsProfileReplaced = true;
    }

    /// <summary>The new profile is in place and checked, so a problem here doesn't undo it.</summary>
    private void TidyUp(SaveGuard guard, List<ushort> unused, List<ushort> restOfBank)
    {
        try
        {
            if (Read(FileReferences.ProfileListId)?.SequenceEqual(_list) != true)
            {
                HasLeftovers = true; // a profile that wasn't there before may use these files
                return;
            }

            guard.AllowDeleting([.. unused, .. restOfBank]);
            foreach (ushort id in unused.Concat(restOfBank))
            {
                if (Read(id) is not null)
                {
                    session.DeleteFile(id);
                }
            }
        }
        catch (Exception e) when (e is KeyboardException or IOException)
        {
            HasLeftovers = true;
        }
    }

    /// <summary>Only looks. The files the old profile refers to are untouched, so it is complete when its own file is still there.</summary>
    private bool HasOldProfile(Exception cause)
    {
        if (_isChecked || cause is SessionLostException or KeyboardFrozenException or IOException)
        {
            return false;
        }

        try
        {
            session.StopChecking();
            session.CloseFile();
            if (Read(_profileId)?.SequenceEqual(_before) == true)
            {
                return true;
            }

            IsContentWrong = ReadProfile().DifferencesFrom(_wanted).Count > 0;
        }
        catch (Exception e) when (e is KeyboardException or IOException or InvalidDataException or CommandNotAllowedException)
        {
            IsContentWrong = e is InvalidDataException;
        }

        return false;
    }

    private StoredProfile ReadProfile() => StoredProfile.Collect(Read(_profileId), Read, _wanted.Layout);

    /// <summary>Until the first write, each file is read once and remembered. After that every read is a new one.</summary>
    private byte[]? Read(ushort id)
    {
        if (!_isLooking)
        {
            return session.Reader.ReadFile(id);
        }

        if (!_seen.TryGetValue(id, out byte[]? contents))
        {
            _seen[id] = contents = session.Reader.ReadFile(id);
        }

        return contents;
    }

    /// <summary>
    /// A profile with too many layers that was in use may have left one running, which can freeze the keyboard at the end of this save.
    /// If it is in use and stays as it is, this save would even make the keyboard load it again.
    /// </summary>
    private void CheckStoredLayers(byte[] list)
    {
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(list);
        ushort[] tooMany = [.. ids.Where(id => CountLayers(Read(id) ?? throw new KeyboardException("Not all profiles could be read.")) > LightingLimits.MaxLayers)];
        if (tooMany.Length == 0)
        {
            return;
        }

        byte[]? active = session.Reader.GetProperty(KeyboardSettings.ActiveProfileProperty);
        ushort? inUse = active is [var index, ..] && index < ids.Count ? ids[index] : null;
        if (tooMany.Any(id => id != _profileId && (inUse is null || id == inUse)))
        {
            throw new KeyboardException(LightingLimits.ProfileInUseProblem);
        }

        if (!approval.IsFreezeAccepted)
        {
            throw new KeyboardException($"A profile on the keyboard has more than {LightingLimits.MaxLayers} lighting layers, so the keyboard may freeze during a save. Refresh, then try again.");
        }
    }

    private int CountLayers(byte[] profile)
    {
        byte[]? lighting = FileReferences.LightingListId(profile) is { } id ? Read(id) : [];
        if (approval.Before is null && profile.SequenceEqual(_before) && lighting is not [0x69, 0x6c, ..])
        {
            return LightingLimits.MaxLayers + 1; // it is damaged and about to be replaced, so expect the worst
        }

        return FileReferences.LightingLayers(lighting ?? throw new KeyboardException("The lighting stored on the keyboard could not be read.")).Count;
    }
}
