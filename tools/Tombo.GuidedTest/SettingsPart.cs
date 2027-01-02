using Tombo.Core;
using Tombo.Formats;

namespace Tombo.GuidedTest;

/// <summary>Changes settings outside the profiles, one kind after the other. Each is put back before the next one is tried.</summary>
/// <param name="kinds">What to try, in this order. Every start puts back whatever is left, also of other kinds.</param>
public sealed class SettingsPart(Guide guide, SettingsSaver saver, IReadOnlyList<string> kinds) : Part(guide, "settings-to-put-back.json")
{
    private const int Rereads = 5;

    // The polling rate comes last, because the keyboard can restart when it gets a new one.
    public static IReadOnlyList<string> All { get; } = [NewKinds.Board, NewKinds.GameMode, NewKinds.GamePollingRate, NewKinds.PollingRate];

    private IGuideScreen Screen => Guide.Screen;

    private sealed record Original(string BackupPath);

    public override bool IsRefused => kinds.All(Guide.IsRefused);

    public override bool TryEverything()
    {
        foreach (string refused in kinds.Where(Guide.IsRefused))
        {
            Guide.Record(refused, "not agreed yet, so left out");
        }

        if (IsRefused)
        {
            return true;
        }

        KeyboardInfo info = LeaveGameMode(Guide.ReadSuitable());
        StoredSettings original = info.Stored;
        (_, string path) = Guide.MakeBackup(backup => StoredSettings.Read(backup.Properties, backup.Files, backup.Model).HasSameContents(original));
        ProfileDocument? active = info.Settings.ActiveProfile is { } position
            ? StoredProfile.ReadAll(info.Files, info.Stored.Layout).ElementAtOrDefault(position).Profile?.Document : null;
        return kinds.Where(kind => !Guide.IsRefused(kind)).All(kind => TryOne(kind, original, active, path));
    }

    /// <summary>Puts back what differs, after a yes, and compares every setting with the backup.</summary>
    public override bool PutBack()
    {
        Guide.WaitForOtherPrograms();
        Backup backup = Load(ReadMark<Original>().BackupPath);
        StoredSettings original = StoredSettings.Read(backup.Properties, backup.Files, backup.Model);
        KeyboardInfo info = LeaveGameMode(Guide.Read());
        if (!info.Stored.HasSameContents(original))
        {
            bool isSaved;
            try
            {
                isSaved = SaveIfApproved(info.Stored, original.Board, original.Game, "Put your original settings back", "press Enter to leave the test settings there for now", original.GameFile) is { } result && IsClean(result);
            }
            catch (StopRequestedException)
            {
                return false; // the same as no
            }

            if (!isSaved)
            {
                return false;
            }

            info = Guide.ReadAfterRestart();
        }

        for (int i = 0; i < Rereads && !info.Stored.HasSameContents(original); i++)
        {
            info = Guide.ReadAfterRestart(); // a new value can take a moment
        }

        if (!info.Stored.HasSameContents(original))
        {
            throw new KeyboardException("The settings aren't as they were in the backup.");
        }

        ClearMark();
        Screen.Say("Your settings are back, and they match the backup.");
        return true;
    }

    private bool TryOne(string kind, StoredSettings original, ProfileDocument? active, string backupPath)
    {
        // The first choice that can be put back exactly.
        SettingsSet? set = SettingsSet.Choices(kind, original, active).FirstOrDefault(choice => CanBePutBack(original, choice));
        if (set is null)
        {
            Guide.Record(kind, "not possible: this keyboard has a value that couldn't be put back exactly");
            return true;
        }

        if (set.LeftOut is { } leftOut)
        {
            Guide.Record(leftOut, "not possible: it couldn't be put back exactly");
        }

        Mark(new Original(backupPath));
        bool isStopped = false, mayGoOn = true;
        try
        {
            foreach (string line in set.Before ?? [])
            {
                Screen.Say(line);
            }

            SettingsResult? result = SaveIfApproved(original, set.Board, set.Game, set.Title, "press Enter to leave out this part");
            if (result is null)
            {
                Guide.Record(set.Steps, "skipped");
            }
            else if (!IsClean(result))
            {
                Guide.Record(set.Steps, "the save FAILED");
                if (result.IsFrozen || result.IsModeUncertain)
                {
                    return false; // nothing more is sent until it was unplugged
                }

                mayGoOn = false;
            }
            else if (result.MayRestart && Guide.ReadAfterRestart().Stored.Board is var now && (now?.PollingRate, now?.Controller) != (set.Board?.PollingRate, set.Board?.Controller))
            {
                Guide.Record(set.Steps, "DIDN'T WORK (the keyboard restarted without it)");
            }
            else
            {
                Guide.Try(set.Steps);
            }
        }
        catch (StopRequestedException)
        {
            Screen.Say("Stopping. Your settings still have to be put back.");
            isStopped = true;
        }

        return PutBack() && mayGoOn && !isStopped;
    }

    private KeyboardInfo LeaveGameMode(KeyboardInfo info)
    {
        while (info.Stored.IsGameModeOn)
        {
            Screen.Ask("Game Mode is on. Press Fn+G to turn it off, then Enter.");
            info = Guide.Read();
        }

        return info;
    }

    /// <summary>Works out what the keyboard would hold after both saves.</summary>
    private static bool CanBePutBack(StoredSettings original, SettingsSet set)
    {
        try
        {
            StoredSettings changed = After(original, set.Board, set.Game);
            return !changed.HasSameContents(original) && After(changed, original.Board, original.Game, original.GameFile).HasSameContents(original);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static StoredSettings After(StoredSettings before, BoardSettings? board, GameMode? game, byte[]? gameFile = null)
    {
        SettingsPlan plan = SettingsPlan.Make(before, board, game, gameFile);
        var values = new Dictionary<ushort, byte[]>(before.Values) { [KeyboardSettings.LayoutProperty] = [(byte)(before.Layout.IsIso ? 2 : 1), 0, 0, 0] };
        foreach (PropertyChange change in plan.Properties.Concat(plan.GameRate).Concat(plan.BoardRate is { } rate ? [rate] : []).Concat(plan.Controller is { } controller ? [controller] : []))
        {
            values[change.Id] = change.Value;
        }

        var files = new Dictionary<ushort, byte[]>();
        if ((plan.GameFile ?? before.GameFile) is { } file)
        {
            files[StoredSettings.GameFileId] = file;
        }

        return StoredSettings.Read(values, files, before.Layout.Model);
    }

    /// <summary>
    /// The only place outside the app that approves saving settings: right after the person has seen what will change and typed yes.
    /// Returns null when they didn't.
    /// </summary>
    private SettingsResult? SaveIfApproved(StoredSettings before, BoardSettings? board, GameMode? game, string title, string otherwise, byte[]? gameFile = null)
    {
        Screen.Say("");
        Screen.Say(title);
        foreach (Detail change in SettingsChanges.Describe(before, board, game))
        {
            Screen.Say($"  {change.Name}: {change.Value}");
        }

        if (gameFile is not null && before.GameFile is { } now && !gameFile.SequenceEqual(now))
        {
            Screen.Say("  Game Mode press distances: exactly as stored in the backup");
        }

        if (Screen.Ask($"Type yes and press Enter to save this to the keyboard, or {otherwise}.") != "yes")
        {
            return null;
        }

        var approval = new SettingsApproval(before, board, game, gameFile);
        Screen.Say("Saving. Please don't unplug the keyboard.");
        SettingsResult result = saver.Save(approval);
        Screen.Say(!IsClean(result) ? $"The save did not work: {result.Problem ?? result.Outcome.ToString()}"
            : result.MayRestart ? "Saved. The keyboard may go dark for a moment." : "Saved, and it reads back as wanted.");
        return result;
    }

    private static bool IsClean(SettingsResult result) => result is { Outcome: SettingsOutcome.Saved, Problem: null, IsFrozen: false, IsModeUncertain: false };
}
