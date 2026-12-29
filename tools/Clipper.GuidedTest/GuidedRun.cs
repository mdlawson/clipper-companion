using System.Text.Json;
using Clipper.Core;
using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <summary>
/// Leads a person through trying kinds of change on a keyboard. It saves with the app's own <see cref="ProfileSaver"/> and has no other
/// way to write. Every save, also the one that puts the original back, is shown first and needs a typed "yes".
/// </summary>
/// <param name="folder">Gets the backups, logs and results, and remembers what still has to be put back.</param>
/// <param name="switchProfile">Only for a simulated keyboard, where Fn does nothing.</param>
public sealed class GuidedRun(
    KeyboardConnector keyboard, ProfileSaver saver, string folder, IGuideScreen screen, Func<IReadOnlyList<string>> findOtherPrograms, Action<int>? switchProfile = null)
{
    private const int SuggestedPosition = 3; // Profile 4
    private const ushort ModeProperty = 3;
    private const string StartAgain = "Unplug the keyboard and plug it in again. Then start this program again with the same command: it first offers to put your profile back.";
    private static readonly string[] SwitchKeys = ["Q", "W", "E", "R", "T"];

    private readonly List<string> _results = [];
    private readonly string _resultPath = Path.Combine(folder, $"result-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");

    private string OriginalPath => Path.Combine(folder, "to-put-back.json");

    /// <summary>What still has to be put back, written to disk before the first save.</summary>
    private sealed record Original(ushort ProfileId, int Position, string BackupPath);

    /// <summary>Returns true when the keyboard holds what it held before.</summary>
    public bool Run()
    {
        try
        {
            Directory.CreateDirectory(folder);
            WaitForOtherPrograms();
            if (File.Exists(OriginalPath))
            {
                screen.Say("The last run ended before your profile was put back.");
                screen.Ask("Unplug the keyboard, plug it in again, wait for its lights, and press Enter.");
                if (!PutBack() || screen.Ask("Type yes to start the test from the beginning, or press Enter to finish.") != "yes")
                {
                    return !File.Exists(OriginalPath);
                }
            }

            Prepare();
            if (TryEverything())
            {
                OfferRepair();
            }
        }
        catch (StopRequestedException)
        {
            screen.Say("Stopped.");
        }
        catch (Exception e) when (e is KeyboardException or IOException or InvalidDataException or UnauthorizedAccessException or CommandNotAllowedException)
        {
            screen.Say($"STOPPED: {e.Message}");
        }

        bool isPutBack = !File.Exists(OriginalPath);
        if (!isPutBack)
        {
            screen.Say($"Your profile was NOT put back yet. {StartAgain}");
        }

        Report(isPutBack);
        return isPutBack;
    }

    private static StoredProfile? Find(IReadOnlyDictionary<ushort, byte[]> files, bool isIso, ushort id) =>
        StoredProfile.ReadAll(files, isIso).FirstOrDefault(entry => entry.Id == id).Profile;

    /// <summary>The profile file without its change time and file numbers, which every save changes.</summary>
    private static byte[] Essence(StoredProfile profile)
    {
        byte[] raw = [.. profile.Raw];
        raw.AsSpan(2, 4).Clear();
        foreach (StoredPart part in profile.Parts)
        {
            raw.AsSpan(part.At, 2).Clear();
        }

        return raw;
    }

    private static bool IsSame(StoredProfile one, StoredProfile other) => one.DifferencesFrom(other).Count == 0 && Essence(one).SequenceEqual(Essence(other));

    private bool IsIso(KeyboardInfo info) => info.Settings.IsIso ?? throw new KeyboardException("The keyboard doesn't say which layout it has.");

    private void WaitForOtherPrograms()
    {
        while (findOtherPrograms() is { Count: > 0 } others)
        {
            screen.Say($"Please close: {string.Join(", ", others)}. (Clipper Companion also has to be closed with the right mouse button on its icon near the clock.)");
            screen.Ask("Press Enter when it is closed.");
        }
    }

    private KeyboardInfo Read()
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        KeyboardInfo info = KeyboardInfo.Read(session);
        return info.IgnoredReplies == 0 ? info : throw new KeyboardException("Another program is using the keyboard. Close Web Hub and every page for the keyboard.");
    }

    /// <summary>Checks everything, has the person switch to a suitable profile, and keeps the original on disk.</summary>
    private void Prepare()
    {
        screen.Say("Reading the keyboard. Nothing is written yet.");
        KeyboardInfo info = Read();
        if (info.FirmwareVersion != KeyboardInfo.ExaminedFirmware)
        {
            throw new KeyboardException($"The keyboard has firmware {info.FirmwareVersion ?? "of an unknown version"}. This test is only for {KeyboardInfo.ExaminedFirmware}.");
        }

        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> profiles = StoredProfile.ReadAll(info.Files, IsIso(info));
        if (ProfileReader.ReadAll(info.Files).Any(entry => LightingLimits.HasTooManyLayers(entry.Profile)))
        {
            throw new KeyboardException($"A profile has more than {LightingLimits.MaxLayers} lighting layers, which can freeze the keyboard. Nothing was written.");
        }

        int[] suitable = [.. Enumerable.Range(0, profiles.Count).Where(i => profiles[i].Profile is { HasStandInDistances: false, Document.CanChangeActions: true })];
        int position = suitable.Length == 0 ? throw new KeyboardException("No profile is suitable for this test. Nothing was written.")
            : suitable.Contains(SuggestedPosition) ? SuggestedPosition : suitable[^1];
        while (info.Settings.ActiveProfile != position)
        {
            switchProfile?.Invoke(position);
            screen.Ask($"The test uses Profile {position + 1}, and puts it back afterwards. Press Fn+{SwitchKeys[position]} on the keyboard to switch to it, then Enter.");
            info = Read();
        }

        screen.Say("Making a backup of the whole keyboard. This takes about ten seconds.");
        Backup backup;
        using (KeyboardSession session = KeyboardSession.Start(keyboard))
        {
            backup = BackupReader.Read(session);
        }

        ushort id = profiles[position].Id;
        if (backup.Problems.Count > 0 || backup.Properties.GetValueOrDefault(ModeProperty) is not [1, 0, 0, 0] || KeyboardSettings.Read(backup.Properties).ActiveProfile != position
            || Find(backup.Files, IsIso(info), id) is not { } original || !IsSame(original, profiles[position].Profile!))
        {
            throw new KeyboardException("The backup isn't complete, or something else is changing the keyboard. Nothing was written.");
        }

        string path = backup.Save(folder);
        if (Backup.Parse(File.ReadAllText(path)).ToJson() != backup.ToJson())
        {
            throw new IOException("The backup on this PC doesn't hold what was read. Nothing was written.");
        }

        using var file = new FileStream(OriginalPath, FileMode.CreateNew, FileAccess.Write);
        JsonSerializer.Serialize(file, new Original(id, position, path));
        file.Flush(flushToDisk: true);
        screen.Say($"Backup saved: {Path.GetFileName(path)}");
    }

    /// <summary>Every set in turn, then the original.</summary>
    private bool TryEverything()
    {
        Original kept = ReadOriginal();
        StoredProfile original = Load(kept, out bool isIso);
        bool mayGoOn = true;
        try
        {
            foreach (Func<StoredProfile, TrySet> make in TrySet.Session1)
            {
                TrySet set = make(original);
                set.Missing.ToList().ForEach(missing => Record(missing.Kind, $"not possible: {missing.Why}"));
                IReadOnlyDictionary<ushort, byte[]> files = Read().Files;
                byte[] stored = files.GetValueOrDefault(kept.ProfileId) ?? throw new KeyboardException("The profile isn't on the keyboard any more.");
                StoredProfile now = Find(files, isIso, kept.ProfileId) ?? throw new KeyboardException("The profile can't be read any more.");
                SaveResult? result = SaveIfApproved(kept.ProfileId, stored, now, ProfileEditor.Apply(now, set.Document), set.Title, "yes", "press Enter to leave out this part");
                if (result is null)
                {
                    Record(set.Steps, "skipped");
                    continue;
                }

                if (!IsClean(result))
                {
                    Record(set.Steps, "the save FAILED");
                    mayGoOn = !MustBeUnplugged(result);
                    break;
                }

                Try(set);
            }
        }
        catch (StopRequestedException)
        {
            screen.Say("Stopping. Your profile still has to be put back.");
        }

        return mayGoOn && PutBack();
    }

    private void Try(TrySet set)
    {
        int tried = 0;
        foreach (TryStep step in set.Steps)
        {
            if (step.Instruction is null)
            {
                Record(step.Name, "worked (saved and read back)");
                continue;
            }

            screen.Say("");
            screen.Say($"[{++tried} of {set.Steps.Count(s => s.Instruction is not null)}] {step.Kind}");
            screen.Say($"  Do:     {step.Instruction}");
            screen.Say($"  Expect: {step.Expected}");
            try
            {
                screen.Watch(step.VirtualKey, step.KeyName);
                char answer = screen.Choose("Did that happen? Y = worked, N = didn't, U = not sure, S = skip, Q = stop and put back", "ynusq");
                if (answer == 'q')
                {
                    throw new StopRequestedException();
                }

                Record(step.Name, answer switch { 'y' => "worked", 'n' => "DIDN'T WORK", 'u' => "not sure", _ => "skipped" });
            }
            catch (StopRequestedException)
            {
                Record(set.Steps.SkipWhile(s => s != step), "not reached");
                throw;
            }
        }
    }

    /// <summary>Puts the original back, after a yes, and compares it and every other profile with the backup.</summary>
    private bool PutBack()
    {
        WaitForOtherPrograms();
        Original kept = ReadOriginal();
        StoredProfile original = Load(kept, out bool isIso);
        KeyboardInfo info = Read();
        byte[] stored = info.Files.GetValueOrDefault(kept.ProfileId) ?? throw new KeyboardException("The profile isn't on the keyboard any more. The backup still has it.");
        StoredProfile? now = Find(info.Files, isIso, kept.ProfileId);
        if (now is null || !IsSame(now, original))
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

        Compare(kept, original, isIso);
        File.Delete(OriginalPath);
        saver.Unfinished.Clear(kept.ProfileId); // it was just compared as a whole
        screen.Say("Your profile is back, and everything matches the backup.");
        return true;
    }

    private void Compare(Original kept, StoredProfile original, bool isIso)
    {
        Backup before = Backup.Parse(File.ReadAllText(kept.BackupPath));
        IReadOnlyDictionary<ushort, byte[]> files = Read().Files;
        if (!files[FileReferences.ProfileListId].SequenceEqual(before.Files[FileReferences.ProfileListId]))
        {
            throw new KeyboardException("The list of profiles isn't as it was.");
        }

        foreach ((ushort id, StoredProfile? profile, _) in StoredProfile.ReadAll(before.Files, isIso))
        {
            // Another profile must not have changed at all. One that can't be read has only its own file to compare.
            StoredProfile? now = Find(files, isIso, id), wanted = id == kept.ProfileId ? original : profile;
            if ((now is null != wanted is null) || (now is not null && !IsSame(now, wanted!)) || (id != kept.ProfileId && !files[id].SequenceEqual(before.Files[id])))
            {
                throw new KeyboardException("A profile isn't as it was in the backup.");
            }
        }
    }

    /// <summary>
    /// The only place outside the app that approves a save: right after the person has seen what will change and typed the word for it.
    /// Returns null when they didn't.
    /// </summary>
    private SaveResult? SaveIfApproved(ushort id, byte[] stored, StoredProfile? before, StoredProfile wanted, string title, string word, string otherwise)
    {
        screen.Say("");
        screen.Say(title);
        foreach (Detail change in before is null ? [new Detail("Whole profile", "as in the backup")] : ProfileChanges.Describe(before.Document, wanted.Document, wanted.IsIso))
        {
            screen.Say($"  {change.Name}: {change.Value}");
        }

        if (screen.Ask($"Type {word} and press Enter to save this to the keyboard, or {otherwise}.") != word)
        {
            return null;
        }

        var approval = new SaveApproval(id, stored, before, wanted, isFreezeAccepted: before is null);
        screen.Say("Saving. Please don't unplug the keyboard.");
        SaveResult result = saver.Save(approval);
        screen.Say(IsClean(result) ? "Saved, and it reads back as wanted." : $"The save did not work: {result.Problem ?? result.Outcome.ToString()}");
        return result;
    }

    private static bool IsClean(SaveResult result) => result is { IsSaved: true, Problem: null, IsFrozen: false, IsModeUncertain: false };

    /// <summary>After a lost connection nothing more is sent. Any other failed save left a keyboard that still answers.</summary>
    private static bool MustBeUnplugged(SaveResult result) => result.IsFrozen || result.IsModeUncertain || result.IsContentWrong || result.Outcome is SaveOutcome.OldOrNewProfile || result.IsSaved;

    private Original ReadOriginal()
    {
        try
        {
            return JsonSerializer.Deserialize<Original>(File.ReadAllText(OriginalPath)) ?? throw new JsonException();
        }
        catch (JsonException e)
        {
            throw new IOException($"{OriginalPath} can't be read. The backups are in the same folder.", e);
        }
    }

    private static StoredProfile Load(Original kept, out bool isIso)
    {
        Backup backup = Backup.Parse(File.ReadAllText(kept.BackupPath));
        isIso = KeyboardSettings.Read(backup.Properties).IsIso ?? true;
        return Find(backup.Files, isIso, kept.ProfileId) ?? throw new InvalidDataException("The backup doesn't have this profile.");
    }

    /// <summary>Optional, and only for a profile whose stored distances are incomplete. The incomplete version isn't put back.</summary>
    private void OfferRepair()
    {
        const string Kind = "repairing press distances";
        KeyboardInfo info = Read();
        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> all = StoredProfile.ReadAll(info.Files, IsIso(info));
        int position = Enumerable.Range(0, all.Count).FirstOrDefault(i => all[i].Profile?.HasStandInDistances == true, -1);
        if (position < 0)
        {
            Record(Kind, "not needed: no profile has this problem");
            return;
        }

        (ushort id, StoredProfile? profile, _) = all[position];
        screen.Say("");
        screen.Say($"Optional: Profile {position + 1} has no complete press distances of its own on the keyboard. The app shows distances from another profile instead.");
        screen.Say("A repair stores these in the profile. This one stays: an incomplete version can't sensibly be put back.");
        SaveResult? result = SaveIfApproved(id, info.Files[id], profile, ProfileEditor.Apply(profile!, profile!.Document), $"Repair Profile {position + 1}", "repair", "press Enter to skip it");
        if (result is null || !IsClean(result))
        {
            Record(Kind, result is null ? "skipped" : "the save FAILED");
            return;
        }

        bool isRepaired = Find(Read().Files, IsIso(info), id) is { HasStandInDistances: false };
        screen.Say($"Switch to it with Fn+{SwitchKeys[position]} and type a few letters.");
        screen.Watch(null, null);
        char answer = screen.Choose("Do the keys work normally? Y = yes, N = no, U = not sure, S = skip", "ynus");
        Record(Kind, !isRepaired ? "DIDN'T WORK (still incomplete)" : answer switch { 'y' => "worked", 'n' => "DIDN'T WORK", 'u' => "not sure", _ => "saved, not tried" });
    }

    /// <summary>Results only: no names, keys or other contents of the profiles. Written at once, in case the window is closed.</summary>
    private void Record(string kind, string result)
    {
        _results.Add($"- {kind}: {result}");
        try
        {
            File.AppendAllLines(_resultPath, [_results[^1]]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is on screen at the end.
        }
    }

    private void Record(IEnumerable<TryStep> steps, string result)
    {
        foreach (TryStep step in steps)
        {
            Record(step.Name, result);
        }
    }

    private void Report(bool isPutBack)
    {
        if (_results.Count == 0)
        {
            return;
        }

        Record("original profile put back and compared", isPutBack ? "yes" : "NO");
        screen.Say("");
        screen.Say("Result, to copy into the chat:");
        _results.ForEach(screen.Say);
    }
}
