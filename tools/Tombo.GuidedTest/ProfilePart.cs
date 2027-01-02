using Tombo.Core;
using Tombo.Formats;

namespace Tombo.GuidedTest;

/// <summary>Changes one profile, one set of changes after the other, and puts the original back.</summary>
/// <param name="during">What is tried, and put back, while each set is on the keyboard, or null.</param>
public sealed class ProfilePart(Guide guide, ProfileSaver saver, IReadOnlyList<PlannedSet> sets, bool offersRepair, Part? during = null) : Part(guide, "to-put-back.json")
{
    private const int SuggestedPosition = 3; // Profile 4

    private IGuideScreen Screen => Guide.Screen;

    /// <summary>What still has to be put back.</summary>
    private sealed record Original(ushort ProfileId, int Position, string BackupPath);

    public override bool IsRefused => sets.All(set => set.Kind is { } kind && Guide.IsRefused(kind));

    public override bool TryEverything()
    {
        foreach (PlannedSet refused in sets.Where(set => set.Kind is { } kind && Guide.IsRefused(kind)))
        {
            Guide.Record(refused.Kind!, "not agreed yet, so left out");
        }

        if (IsRefused)
        {
            return true;
        }

        Prepare();
        if (!TrySets())
        {
            return false;
        }

        if (offersRepair)
        {
            OfferRepair();
        }

        return true;
    }

    /// <summary>Puts the original back, after a yes, and compares it and every other profile with the backup.</summary>
    public override bool PutBack()
    {
        Guide.WaitForOtherPrograms();
        Original kept = ReadMark<Original>();
        StoredProfile original = LoadOriginal(kept, out KeyLayout layout);
        KeyboardInfo info = Guide.Read();
        byte[] stored = info.Files.GetValueOrDefault(kept.ProfileId) ?? throw new KeyboardException("The profile isn't on the keyboard any more. The backup still has it.");
        StoredProfile? now = Guide.Find(info.Files, layout, kept.ProfileId);
        if (now is null || !Guide.IsSame(now, original))
        {
            string title = now is null ? "Put your original profile back. (What is there now can't be read, and the keyboard may freeze once while it is replaced.)" : "Put your original profile back";
            SaveResult? result = null;
            try
            {
                result = SaveIfApproved(kept.ProfileId, stored, now, original, title, "yes", "press Enter to leave the test version there for now");
            }
            catch (StopRequestedException)
            {
                // The same as no.
            }

            if (result is null || !IsClean(result))
            {
                return false;
            }
        }

        Compare(kept, original, layout);
        ClearMark();
        saver.Unfinished.Clear(kept.ProfileId, KeyboardModel.Clipper); // it was just compared as a whole
        Screen.Say("Your profile is back, and everything matches the backup.");
        return true;
    }

    /// <summary>Checks everything, has the person switch to a suitable profile, and keeps the original on disk.</summary>
    private void Prepare()
    {
        KeyboardInfo info = Guide.ReadSuitable();
        KeyLayout layout = Guide.LayoutOf(info);
        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> profiles = StoredProfile.ReadAll(info.Files, layout);
        int[] suitable = [.. Enumerable.Range(0, profiles.Count).Where(i => profiles[i].Profile is { HasStandInDistances: false, Document.CanChangeActions: true })];
        int position = suitable.Length == 0 ? throw new KeyboardException("No profile is suitable for this test. Nothing was written.")
            : suitable.Contains(SuggestedPosition) ? SuggestedPosition : suitable[^1];
        Guide.SwitchTo(position, info, $"The test uses Profile {position + 1}, and puts it back afterwards.");
        (ushort id, StoredProfile? profile, _) = profiles[position];
        (_, string path) = Guide.MakeBackup(backup => KeyboardSettings.Read(backup.Properties).ActiveProfile == position
            && Guide.Find(backup.Files, layout, id) is { } original && Guide.IsSame(original, profile!));
        Mark(new Original(id, position, path));
    }

    /// <summary>Every set in turn, then the original.</summary>
    private bool TrySets()
    {
        Original kept = ReadMark<Original>();
        StoredProfile original = LoadOriginal(kept, out KeyLayout layout);
        bool isStopped = false;
        try
        {
            foreach (PlannedSet planned in sets.Where(set => set.Kind is not { } kind || !Guide.IsRefused(kind)))
            {
                TrySet set = planned.Make(original);
                set.Missing.ToList().ForEach(missing => Guide.Record(missing.Kind, $"not possible: {missing.Why}"));
                if (set.Steps.Count == 0)
                {
                    continue;
                }

                IReadOnlyDictionary<ushort, byte[]> files = Guide.Read().Files;
                byte[] stored = files.GetValueOrDefault(kept.ProfileId) ?? throw new KeyboardException("The profile isn't on the keyboard any more.");
                StoredProfile now = Guide.Find(files, layout, kept.ProfileId) ?? throw new KeyboardException("The profile can't be read any more.");
                SaveResult? result = SaveIfApproved(kept.ProfileId, stored, now, ProfileEditor.Apply(now, set.Document), set.Title, "yes", "press Enter to leave out this part");
                if (result is null)
                {
                    Guide.Record(set.Steps, "skipped");
                    continue;
                }

                if (!IsClean(result))
                {
                    Guide.Record(set.Steps, "the save FAILED");
                    if (!MustBeUnplugged(result))
                    {
                        PutBack();
                    }

                    return false;
                }

                Guide.Try(set.Steps);
                if (during?.TryEverything() == false)
                {
                    // When that could not be put back, the keyboard has to be unplugged first. The next start puts back both.
                    if (!during.MustPutBack)
                    {
                        PutBack();
                    }

                    return false;
                }
            }
        }
        catch (StopRequestedException)
        {
            Screen.Say("Stopping. Your profile still has to be put back.");
            isStopped = true;
        }

        return PutBack() && !isStopped;
    }

    private void Compare(Original kept, StoredProfile original, KeyLayout layout)
    {
        Backup before = Load(kept.BackupPath);
        IReadOnlyDictionary<ushort, byte[]> files = Guide.Read().Files;
        if (!files[FileReferences.ProfileListId].SequenceEqual(before.Files[FileReferences.ProfileListId]))
        {
            throw new KeyboardException("The list of profiles isn't as it was.");
        }

        foreach ((ushort id, StoredProfile? profile, _) in StoredProfile.ReadAll(before.Files, layout))
        {
            // Another profile must not have changed at all. One that can't be read has only its own file to compare.
            StoredProfile? now = Guide.Find(files, layout, id), wanted = id == kept.ProfileId ? original : profile;
            if ((now is null != wanted is null) || (now is not null && !Guide.IsSame(now, wanted!)) || (id != kept.ProfileId && !files[id].SequenceEqual(before.Files[id])))
            {
                throw new KeyboardException("A profile isn't as it was in the backup.");
            }
        }
    }

    /// <summary>
    /// The only place outside the app that approves saving a profile: right after the person has seen what will change and typed the word
    /// for it. Returns null when they didn't.
    /// </summary>
    private SaveResult? SaveIfApproved(ushort id, byte[] stored, StoredProfile? before, StoredProfile wanted, string title, string word, string otherwise)
    {
        Screen.Say("");
        Screen.Say(title);
        foreach (Detail change in before is null ? [new Detail("Whole profile", "as in the backup")] : ProfileChanges.Describe(before.Document, wanted.Document, wanted.Layout))
        {
            Screen.Say($"  {change.Name}: {change.Value}");
        }

        if (Screen.Ask($"Type {word} and press Enter to save this to the keyboard, or {otherwise}.") != word)
        {
            return null;
        }

        var approval = new SaveApproval(id, stored, before, wanted, isFreezeAccepted: before is null);
        Screen.Say("Saving. Please don't unplug the keyboard.");
        SaveResult result = saver.Save(approval);
        Screen.Say(IsClean(result) ? "Saved, and it reads back as wanted." : $"The save did not work: {result.Problem ?? result.Outcome.ToString()}");
        return result;
    }

    private static bool IsClean(SaveResult result) => result is { IsSaved: true, Problem: null, IsFrozen: false, IsModeUncertain: false };

    /// <summary>After a lost connection nothing more is sent. Any other failed save left a keyboard that still answers.</summary>
    private static bool MustBeUnplugged(SaveResult result) => result.IsFrozen || result.IsModeUncertain || result.IsContentWrong || result.Outcome is SaveOutcome.OldOrNewProfile || result.IsSaved;

    private static StoredProfile LoadOriginal(Original kept, out KeyLayout layout)
    {
        Backup backup = Load(kept.BackupPath);
        layout = KeyboardSettings.Read(backup.Properties).LayoutOf(backup.Model);
        return Guide.Find(backup.Files, layout, kept.ProfileId) ?? throw new InvalidDataException("The backup doesn't have this profile.");
    }

    /// <summary>Optional, and only for a profile whose stored distances are incomplete. The incomplete version isn't put back.</summary>
    private void OfferRepair()
    {
        const string Kind = "repairing press distances";
        KeyboardInfo info = Guide.Read();
        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> all = StoredProfile.ReadAll(info.Files, Guide.LayoutOf(info));
        int position = Enumerable.Range(0, all.Count).FirstOrDefault(i => all[i].Profile?.HasStandInDistances == true, -1);
        if (position < 0)
        {
            return;
        }

        (ushort id, StoredProfile? profile, _) = all[position];
        Screen.Say("");
        Screen.Say($"Optional: Profile {position + 1} has no complete press distances of its own on the keyboard. The app shows distances from another profile instead.");
        Screen.Say("A repair stores these in the profile. This one stays: an incomplete version can't sensibly be put back.");
        SaveResult? result = SaveIfApproved(id, info.Files[id], profile, ProfileEditor.Apply(profile!, profile!.Document), $"Repair Profile {position + 1}", "repair", "press Enter to skip it");
        if (result is null || !IsClean(result))
        {
            Guide.Record(Kind, result is null ? "skipped" : "the save FAILED");
            return;
        }

        bool isRepaired = Guide.Find(Guide.Read().Files, Guide.LayoutOf(info), id) is { HasStandInDistances: false };
        Screen.Say($"Switch to it with Fn+{Guide.SwitchKeys[position]} and type a few letters.");
        Screen.Watch(null, null);
        char answer = Screen.Choose("Do the keys work normally? Y = yes, N = no, U = not sure, S = skip", "ynus");
        Guide.Record(Kind, !isRepaired ? "DIDN'T WORK (still incomplete)" : answer switch { 'y' => "worked", 'n' => "DIDN'T WORK", 'u' => "not sure", _ => "saved, not tried" });
    }
}
