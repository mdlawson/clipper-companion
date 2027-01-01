using Clipper.Core;
using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <summary>
/// Creates and deletes a profile. With room for another profile it adds a copy and deletes it again. With five it has to delete the last
/// one first, and creates it again from the backup.
/// </summary>
/// <param name="rehearse">Only tests replace this, to save time.</param>
public sealed class ListPart(Guide guide, ProfileListSaver saver, Action<Backup, StoredProfile, string>? rehearse = null) : Part(guide, "list-to-put-back.json")
{
    private const string Creating = "creating a profile", Deleting = "deleting a profile";
    private const string CopyName = "Guided test";

    private IGuideScreen Screen => Guide.Screen;

    /// <param name="SourceId">The profile that the test copies, or the one that it deletes.</param>
    /// <param name="IsDeleted">True when there was no room for a copy.</param>
    private sealed record Original(string BackupPath, ushort SourceId, bool IsDeleted);

    private enum State
    {
        /// <summary>As in the backup.</summary>
        Untouched,

        /// <summary>The copy is still there.</summary>
        HasCopy,

        /// <summary>The deleted profile is still missing.</summary>
        IsMissing,

        /// <summary>The deleted profile is back, with new file numbers.</summary>
        IsBack,
    }

    public override bool IsRefused => Guide.IsRefused(NewKinds.Profiles);

    public override bool TryEverything()
    {
        if (IsRefused)
        {
            Guide.Record(NewKinds.Profiles, "not agreed yet, so left out");
            return true;
        }

        KeyboardInfo info = Guide.ReadSuitable();
        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> profiles = StoredProfile.ReadAll(info.Files, Guide.LayoutOf(info));
        bool isFull = profiles.Count >= ProfileListSaver.MaxProfiles;
        ushort source = isFull
            ? profiles[^1].Profile switch
            {
                { HasStandInDistances: false } => profiles[^1].Id,
                { } => throw new KeyboardException($"Profile {profiles.Count} has no complete press distances of its own, so it couldn't come back the same. Session 1 offers to repair that. Nothing was written."),
                null => throw new KeyboardException($"Profile {profiles.Count} can't be read completely, so it couldn't be created again. Nothing was written."),
            }
            : profiles.FirstOrDefault(entry => entry.Profile is { HasStandInDistances: false }).Id is > 0 and var id ? id : throw new KeyboardException("No profile can be copied. Nothing was written.");
        byte[] list = info.Files[FileReferences.ProfileListId];
        (Backup backup, string path) = Guide.MakeBackup(read => read.Files.GetValueOrDefault(FileReferences.ProfileListId)?.SequenceEqual(list) == true
            && profiles.All(entry => read.Files.GetValueOrDefault(entry.Id)?.SequenceEqual(info.Files[entry.Id]) == true));
        var original = new Original(path, source, isFull);
        StoredProfile wanted = Wanted(original, backup);
        if (saver.ProblemOf(wanted) is { } problem)
        {
            throw new KeyboardException($"{problem} Nothing was written."); // or a deleted profile couldn't come back
        }

        if (isFull)
        {
            Screen.Say("");
            Screen.Say($"The keyboard has no room for another profile. So this test deletes Profile {profiles.Count} and then creates it again from the backup.");
            Screen.Say("Its name, contents and place will be the same. Its change time and the numbers of its files on the keyboard will be new.");
            Screen.Say("Until it is back, it is only in the backup on this PC. Whether Web Hub shows such a profile as before was not checked.");
            Screen.Say("Trying that on a simulated copy of your keyboard first.");
            (rehearse ?? Rehearsal.DeleteAndCreate)(backup, wanted, Path.Combine(Guide.Folder, "Rehearsal"));
        }

        Mark(original);
        bool isStopped = false;
        try
        {
            ListResult? result = isFull
                ? DeleteLast(Guide.Read(), $"Delete Profile {profiles.Count}. It is created again afterwards", "press Enter to leave out this part")
                : SaveIfApproved(ProfileListChange.Create(list, wanted), $"Create Profile {profiles.Count + 1}, a copy of another one named \"{CopyName}\"", "press Enter to leave out this part");
            if (result is null)
            {
                Guide.Record(NewKinds.Profiles, "skipped");
            }
            else if (!IsClean(result))
            {
                Guide.Record(isFull ? Deleting : Creating, "the save FAILED");
                if (result.IsFrozen || result.IsModeUncertain)
                {
                    return false;
                }
            }
            else
            {
                Guide.Try([isFull
                    ? new(Deleting, "Switch through the other profiles with Fn+Q, W, E and R, and type a few letters.", "Each has its own lights as before, and the letters show here.")
                    : new(Creating, $"Press Fn+{Guide.SwitchKeys[profiles.Count]} to switch to the new profile. Look at the lights and type a few letters.", "It looks and types like the profile it was copied from.")]);
            }
        }
        catch (StopRequestedException)
        {
            Screen.Say("Stopping. The list of profiles may still have to be put back.");
            isStopped = true;
        }

        return PutBack() && !isStopped;
    }

    /// <summary>Works out from the keyboard itself what is left to do, so that it doesn't matter where the last run ended.</summary>
    public override bool PutBack()
    {
        Guide.WaitForOtherPrograms();
        Original kept = ReadMark<Original>();
        Backup backup = Load(kept.BackupPath);
        StoredProfile wanted = Wanted(kept, backup);
        KeyboardInfo info = Guide.Read();
        State state = Compare(kept, backup, wanted, info);
        if (state is State.HasCopy or State.IsMissing)
        {
            ListResult? result;
            try
            {
                result = state == State.HasCopy
                    ? DeleteLast(info, "Delete the test's own copy", "press Enter to leave it there for now")
                    : SaveIfApproved(ProfileListChange.Create(info.Files[FileReferences.ProfileListId], wanted), "Create your deleted profile again from the backup", "press Enter to leave it out for now");
            }
            catch (StopRequestedException)
            {
                return false; // the same as no
            }

            if (result is null || !IsClean(result))
            {
                return false;
            }

            state = Compare(kept, backup, wanted, Guide.Read());
            if (state is State.HasCopy or State.IsMissing)
            {
                throw new KeyboardException("The list of profiles isn't as it was.");
            }

            Guide.Record(kept.IsDeleted ? Creating : Deleting, "worked (saved and read back)");
        }

        ClearMark();
        Screen.Say(state == State.IsBack ? "Your profile is back. Everything matches the backup, apart from its change time and file numbers." : "The profiles match the backup.");
        return true;
    }

    /// <exception cref="KeyboardException">The profiles are neither as before nor as this test leaves them.</exception>
    private static State Compare(Original kept, Backup backup, StoredProfile wanted, KeyboardInfo info)
    {
        IReadOnlyList<ushort> before = FileReferences.ProfileIds(backup.Files[FileReferences.ProfileListId]), now = FileReferences.ProfileIds(info.Files[FileReferences.ProfileListId]);
        ushort[] others = [.. before.Take(kept.IsDeleted ? before.Count - 1 : before.Count)];
        KeyLayout layout = Guide.LayoutOf(info);
        bool areOthersSame = now.Take(others.Length).SequenceEqual(others) && others.All(id => info.Files.GetValueOrDefault(id)?.SequenceEqual(backup.Files[id]) == true
            && (Guide.Find(backup.Files, layout, id), Guide.Find(info.Files, layout, id)) is var (was, isNow) && (was is null ? isNow is null : isNow is not null && Guide.IsSame(isNow, was)));
        ushort[] rest = [.. now.Skip(others.Length)];
        return !areOthersSame || rest.Length > 1 || (rest.Length == 1 && (Guide.Find(info.Files, layout, rest[0]) is not { } last || !Guide.IsSame(last, wanted)))
            ? throw new KeyboardException("The profiles on the keyboard aren't what this test left there. The backup still has yours.")
            : (kept.IsDeleted, rest.Length) switch
            {
                (false, 0) => State.Untouched,
                (false, _) => State.HasCopy,
                (true, 0) => State.IsMissing,
                (true, _) => rest[0] == kept.SourceId ? State.Untouched : State.IsBack,
            };
    }

    /// <summary>The copy, or the profile that is deleted and created again.</summary>
    private static StoredProfile Wanted(Original kept, Backup backup)
    {
        StoredProfile source = Guide.Find(backup.Files, KeyboardSettings.Read(backup.Properties).LayoutOf(backup.Model), kept.SourceId) ?? throw new InvalidDataException("The backup doesn't have this profile.");
        if (kept.IsDeleted)
        {
            return source;
        }

        ProfileDocument copy = source.Document.Copy();
        copy.Name = CopyName;
        return ProfileEditor.Apply(source, copy);
    }

    /// <summary>The keyboard loads a profile by its place in the list, so the one in use must be above the deleted one.</summary>
    private ListResult? DeleteLast(KeyboardInfo info, string title, string otherwise)
    {
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(info.Files[FileReferences.ProfileListId]);
        if (ProfileListSaver.DeleteProblem(ids.Count - 1, ids.Count, info.Settings.ActiveProfile) is not null)
        {
            info = Guide.SwitchTo(0, info, "The keyboard can't use the last profile while it is deleted.");
        }

        return SaveIfApproved(ProfileListChange.Delete(info.Files[FileReferences.ProfileListId], ids[^1], info.Files[ids[^1]]), title, otherwise);
    }

    /// <summary>
    /// The only place outside the app that approves creating or deleting a profile: right after the person has seen what will happen and
    /// typed yes. Returns null when they didn't.
    /// </summary>
    private ListResult? SaveIfApproved(ProfileListChange change, string title, string otherwise)
    {
        Screen.Say("");
        Screen.Say($"{title}.");
        if (Screen.Ask($"Type yes and press Enter to save this to the keyboard, or {otherwise}.") != "yes")
        {
            return null;
        }

        var approval = new ListApproval(change);
        Screen.Say("Saving. Please don't unplug the keyboard.");
        ListResult result = saver.Save(approval);
        Screen.Say(IsClean(result) ? "Saved, and it reads back as wanted." : $"The save did not work: {result.Problem ?? result.Outcome.ToString()}");
        return result;
    }

    private static bool IsClean(ListResult result) => result is { IsDone: true, Problem: null, IsFrozen: false, IsModeUncertain: false };
}
