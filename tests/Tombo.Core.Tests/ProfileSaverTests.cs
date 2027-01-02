using System.Reflection;
using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

public sealed class ProfileSaverTests : IDisposable
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200;
    private static readonly byte[] WritingCommands = [Command.Set, Command.BeginWrite, Command.WriteMore, Command.Create, Command.Delete];

    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;

    private string StateFolder => Path.Combine(_folder, "state");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void SavingChangesTheProfileAndNothingElse()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Dictionary<ushort, byte[]> before = Copy(keyboard);

        SaveResult result = Save(keyboard, Café, out StoredProfile wanted);

        Assert.Equal((SaveOutcome.Saved, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(wanted));
        Assert.All(before.Where(f => f.Key != Café), f => Assert.Equal(f.Value, keyboard.Files[f.Key]));
        Assert.All(keyboard.Files.Keys.Except(before.Keys), id => Assert.InRange(id, 29500, 29599));
        Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);
        Assert.Null(keyboard.ActiveSession);
        Assert.False(keyboard.IsFileOpen);
    }

    [Fact]
    public void SavingAgainMovesToAnotherBankAndTidiesUp()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[29650] = [1, 2, 3]; // it can be no file at all, so the bank that comes next is left alone
        Save(keyboard, Café, out _);
        int count = keyboard.Files.Count;

        SaveResult result = Save(keyboard, Café, out StoredProfile wanted, name: "Again");

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(wanted));
        Assert.All(keyboard.Files.Keys.Where(SaveGuard.IsOwn), id => Assert.False(id is >= 29600 and < 29700 && id != 29650));
        Assert.Equal(count, keyboard.Files.Count);
        Assert.Equal([1, 2, 3], keyboard.Files[29650]);
    }

    [Fact]
    public void EditingBackGivesTheOriginalBehaviour()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile original = Read(keyboard, Everyday);
        Save(keyboard, Everyday, out _);
        StoredProfile saved = Read(keyboard, Everyday);
        Assert.NotEmpty(saved.DifferencesFrom(original));

        SaveResult result = Saver(keyboard).Save(Everyday, saved, ProfileEditor.Apply(saved, original.Document));

        Assert.True(result.IsSaved);

        // "All keys" is stored as Corsair's own list of lights, which can differ from the list that was there.
        Assert.Equal(original.Document.ToJson(), Read(keyboard, Everyday).Document.ToJson());
        Assert.Equal(["lighting list"], Read(keyboard, Everyday).DifferencesFrom(original));
    }

    [Fact]
    public void FilesOfOtherProfilesAreKeptAndTheirBanksAvoided()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Everyday, out _);
        Dictionary<ushort, byte[]> before = Copy(keyboard);

        Assert.True(Save(keyboard, Café, out _).IsSaved);

        Assert.All(before.Where(f => f.Key != Café), f => Assert.Equal(f.Value, keyboard.Files[f.Key]));
        Assert.All(keyboard.Files.Keys.Except(before.Keys), id => Assert.InRange(id, 29600, 29699));
    }

    [Fact]
    public void NothingIsWrittenWhenEveryBankIsInUse()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        for (int i = 0; i < 10; i++)
        {
            // Point the pointers of another profile, known or not, into every bank.
            int[] offsets = [8, 10, 14, 16, 18, 20, 22, 26, 28, 38];
            BitConverter.GetBytes((ushort)(29500 + (100 * i) + 42)).CopyTo(keyboard.Files[Games], offsets[i]);
        }

        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains("no free place", result.Problem);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void ADistancePointerIntoTheLightingIsNeverWrittenThrough()
    {
        SimulatedKeyboard keyboard = WithDistancesPointingAtLighting();
        byte[] lighting = [.. keyboard.Files[28212]];
        IReadOnlyList<(ushort Id, StoredProfile? Profile, string? Problem)> all = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso);
        StoredProfile games = all.Single(p => p.Id == Games).Profile!;
        Assert.True(games.HasStandInDistances);

        SaveResult result = Saver(keyboard).Save(Games, games, games);

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal(lighting, keyboard.Files[28212]);
        Assert.Equal(2.0, Read(keyboard, Games).Document.Press!.Default); // no stand-in needed any more
    }

    [Fact]
    public void AProfileChangedByAnotherProgramIsNotOverwritten()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = Read(keyboard, Café);
        keyboard.Files[Café][2] ^= 1;

        SaveResult result = Saver(keyboard).Save(Café, before, Edit(before, "New"));

        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void AProfileChangedWhileSavingIsNotOverwritten()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        byte[] changed = [];
        keyboard.Fault = (_, request) =>
        {
            if (request[3] == Command.Create && changed.Length == 0)
            {
                keyboard.Files[Café][2] ^= 1;
                changed = [.. keyboard.Files[Café]];
            }

            return SimulatedFault.None;
        };

        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal(SaveOutcome.OldProfileKept, result.Outcome);
        Assert.Equal(changed, keyboard.Files[Café]);
    }

    [Fact]
    public void ACheckedBackupComesBeforeTheFirstWriteOfEverySave()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Dictionary<ushort, byte[]> before = Copy(keyboard);
        int backups = -1;
        keyboard.Fault = (_, request) =>
        {
            backups = backups < 0 && WritingCommands.Contains(request[3]) ? Directory.GetFiles(_folder).Length : backups;
            return SimulatedFault.None;
        };
        var saver = Saver(keyboard);
        StoredProfile old = Read(keyboard, Café);

        SaveResult result = saver.Save(Café, old, Edit(old, "One"));
        Assert.Equal(1, backups);
        Assert.Equal(before[Café], Backup.Parse(File.ReadAllText(result.BackupPath!)).Files[Café]);

        old = Read(keyboard, Café);
        byte[] second = [.. keyboard.Files[Café]];
        result = saver.Save(Café, old, Edit(old, "Two"));
        Assert.True(result.IsSaved);
        Assert.Equal(second, Backup.Parse(File.ReadAllText(result.BackupPath!)).Files[Café]);
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void NothingIsWrittenWithoutABackup()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        string file = Path.Combine(_folder, "not-a-folder");
        File.WriteAllText(file, "");

        SaveResult result = Saver(keyboard, file).Save(Café, old, Edit(old, "New"));
        Assert.Equal((SaveOutcome.NothingWritten, null), (result.Outcome, result.BackupPath));
        AssertNoWrites(keyboard);

        // A backup with a problem isn't complete.
        keyboard.ChangesReply = (request, reply) => reply[4] = request[3] == Command.Get && request[4] == 0x13 ? (byte)0 : reply[4];
        keyboard.Fault = (_, request) => request[3] == Command.Get && request[4] == 0x41 ? SimulatedFault.Unanswered : SimulatedFault.None;
        Assert.Equal(SaveOutcome.NothingWritten, Saver(keyboard).Save(Café, old, Edit(old, "New")).Outcome);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void ASettingMayReadBackItsOldValueForAMoment()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.StaleReads = 3;
        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal((SaveOutcome.Saved, false), (result.Outcome, result.IsModeUncertain));

        keyboard.StaleReads = int.MaxValue;
        result = Save(keyboard, Café, out _, name: "Again");
        Assert.Equal((SaveOutcome.Saved, true), (result.Outcome, result.IsModeUncertain));
    }

    [Fact]
    public void TheModeChangesOnceEachWayAndTheListIsNeverWritten()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        byte[] before = [.. keyboard.Files[15]];
        Save(keyboard, Café, out _); // the second save has old files to delete
        keyboard.Requests.Clear();
        Save(keyboard, Café, out _, name: "Again");
        Assert.Contains(keyboard.Requests, r => r[3] == Command.Delete);

        byte[][] sets = [.. keyboard.Requests.Where(r => r[3] == Command.Set)];
        Assert.Equal([2, 1], sets.Select(r => r[6]));
        Assert.All(sets, r => Assert.Equal([3, 0], r[4..6]));
        Assert.Equal(Café, WrittenFiles(keyboard)[^1]);
        Assert.DoesNotContain(FileReferences.ProfileListId, WrittenFiles(keyboard));
        byte[] commands = [.. keyboard.Requests.Select(r => r[3])];
        Assert.True(Array.LastIndexOf(commands, Command.BeginWrite) < Array.IndexOf(commands, Command.Delete));
        Assert.True(Array.LastIndexOf(commands, Command.Delete) < Array.LastIndexOf(commands, Command.Set));
        Assert.Equal(before, keyboard.Files[15]);
    }

    [Fact]
    public void OnlyFilesThatChangeAreWrittenAndDeleted()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Café, out _);
        foreach ((string what, int files, Action<ProfileEdits> edit) in ((string, int, Action<ProfileEdits>)[])
        [
            ("name", 0, edits => edits.SetName("Other")),
            ("colour", 2, edits => edits.SetColour([4], "#123456")), // the new colour and the list; the options hold the keys
        ])
        {
            Dictionary<ushort, byte[]> before = Copy(keyboard);
            var edits = new ProfileEdits(Read(keyboard, Café));
            edit(edits);
            StoredProfile wanted = edits.Build();
            keyboard.Requests.Clear();

            Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(Café, edits.Original, wanted).Outcome);

            Assert.Empty(Read(keyboard, Café).DifferencesFrom(wanted));
            int created = keyboard.Requests.Count(r => r[3] == Command.Create), deleted = keyboard.Requests.Count(r => r[3] == Command.Delete);
            Assert.True(created <= files && deleted <= files, $"{what}: {created} created, {deleted} deleted");
            ushort[] used = [.. FileReferences.ProfileReferences(keyboard.Files[Café])];
            Assert.All(before.Where(f => f.Key != Café && keyboard.Files.ContainsKey(f.Key)), f => Assert.Equal(f.Value, keyboard.Files[f.Key]));
            Assert.All(used, id => Assert.True(keyboard.Files.ContainsKey(id)));
            Assert.Equal(before.Count + created - deleted, keyboard.Files.Count);
        }
    }

    /// <summary>Unchanged files stay in older banks, so without the reserve the banks would run out.</summary>
    [Fact]
    public void BanksNeverRunOut()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        var random = new Random(1);
        for (int i = 0; i < 150; i++)
        {
            ushort id = i < 40 ? Café : random.GetItems([Everyday, Café], 1)[0];
            var edits = new ProfileEdits(Read(keyboard, id));
            edits.SetColour([(byte)(4 + random.Next(20))], $"#{random.Next(8) * 0x203040:x6}");
            edits.SetName($"N{i}");
            if (random.Next(3) == 0)
            {
                edits.SetPress([(byte)(4 + random.Next(20))], 1 + (random.Next(10) / 10.0));
            }

            if (edits.LightingProblem is not null)
            {
                continue;
            }

            StoredProfile wanted = edits.Build();
            SaveResult result = Saver(keyboard).Save(id, edits.Original, wanted);
            Assert.True(result.Outcome == SaveOutcome.Saved, $"{i}: {result}");
            Assert.Empty(Read(keyboard, id).DifferencesFrom(wanted));
        }

        HashSet<ushort> used = [.. BackupFiles(keyboard)];
        Assert.All(keyboard.Files.Keys.Where(SaveGuard.IsOwn), id => Assert.Contains(id, used)); // nothing is left behind
        Assert.Equal((0, 0, 0), (keyboard.ReturnsWithMissingFiles, keyboard.LoadsOfTooManyLayers, keyboard.TwinsMade));
    }

    /// <summary>Each request takes about 2 ms, each file written about 400 ms and each one deleted about 150 ms.</summary>
    [Fact]
    public void ASaveStaysFast()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Café, out _);
        Assert.True(keyboard.Requests.Count > 2000); // the first one looks at every file there may be
        Assert.True(BackupStore.HasFull(_folder, KeyboardModel.Clipper));

        keyboard.Requests.Clear();
        var edits = new ProfileEdits(Read(keyboard, Café));
        edits.SetColour([4], "#123456");
        Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(Café, edits.Original, edits.Build()).Outcome);

        List<byte[]> requests = keyboard.Requests;
        int mode = requests.FindIndex(IsSwitchToSoftwareMode), firstDelete = requests.FindIndex(r => r[3] == Command.Delete);
        int properties = requests.Take(mode).Count(r => r[3] == Command.Get);
        int files = requests.Take(mode).Count(r => r[3] == Command.Open);
        int perFile = requests.Take(mode).Where(r => r[3] == Command.Open).GroupBy(r => (r[5], r[6])).Max(g => g.Count());
        string counts = $"before writing {mode} ({properties} properties, {files} files opened, one up to {perFile} times), writing {firstDelete - mode}, tidying up {requests.Count - firstDelete}";
        Assert.True(properties <= 62 && perFile <= 3 && mode <= 800 && firstDelete - mode <= 150 && requests.Count - firstDelete <= 40, counts);
        Assert.True(requests.Count(r => r[3] == Command.BeginWrite) <= 4, counts);
    }

    [Fact]
    public void UnknownFilesInTheWayAreBackedUpFirst()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Café, out _);
        byte[] unknown = [9, 8, 7];
        for (ushort id = 29650; id < 30500; id += SaveGuard.BankSize)
        {
            keyboard.Files[id] = unknown; // only when every free bank has some are they removed
        }

        SaveResult result = Save(keyboard, Café, out _, name: "Again");

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.False(keyboard.Files.ContainsKey(29650));
        Assert.Equal(unknown, Backup.Parse(File.ReadAllText(result.BackupPath!)).Files[29650]);
    }

    /// <summary>Every request of a save goes wrong in turn, in every way. When the banks are nearly full, every file is written again.</summary>
    [Theory]
    [InlineData(nameof(SimulatedFault.Refused), false)]
    [InlineData(nameof(SimulatedFault.Refused), true)]
    [InlineData(nameof(SimulatedFault.Unanswered), false)]
    [InlineData(nameof(SimulatedFault.Unanswered), true)]
    [InlineData(nameof(SimulatedFault.ReplyLost), false)]
    [InlineData(nameof(SimulatedFault.ReplyLost), true)]
    [InlineData(nameof(SimulatedFault.UnpluggedBefore), false)]
    [InlineData(nameof(SimulatedFault.UnpluggedBefore), true)]
    [InlineData(nameof(SimulatedFault.UnpluggedAfter), false)]
    [InlineData(nameof(SimulatedFault.UnpluggedAfter), true)]
    [InlineData(nameof(SimulatedFault.ForeignReply), false)]
    [InlineData(nameof(SimulatedFault.ForeignReply), true)]
    [InlineData(nameof(SimulatedFault.Freezes), false)]
    [InlineData(nameof(SimulatedFault.Freezes), true)]
    [InlineData(nameof(SimulatedFault.Hangs), false, 25)]
    [InlineData(nameof(SimulatedFault.Hangs), true, 25)] // a few steps only, because each one waits
    public void AFailureAtAnyStepLeavesAWorkingProfile(string faultName, bool isNearlyFull, int stride = 1)
    {
        var fault = Enum.Parse<SimulatedFault>(faultName);
        SimulatedKeyboard start = SimulatedKeyboard.WithSampleProfiles();
        for (int i = 2; isNearlyFull && i < 10; i++)
        {
            int[] offsets = [8, 10, 14, 16, 18, 20, 22, 26];
            BitConverter.GetBytes((ushort)(29500 + (100 * i) + 42)).CopyTo(start.Files[Games], offsets[i - 2]);
        }

        Save(start, Café, out _); // so that there are old files to tidy up
        Dictionary<ushort, byte[]> files = Copy(start);
        VerifiedBackup backup;
        using (KeyboardSession session = KeyboardSession.Start(start))
        {
            backup = VerifiedBackup.Create(session, _folder); // so the steps below are the save itself
        }

        ProfileSaver saver = Saver(start, sendTimeout: TimeSpan.FromMilliseconds(fault == SimulatedFault.Hangs ? 250 : 4000), backup: backup);
        StoredProfile old = Read(start, Café), wanted = EditAgain(old);
        ushort[] oldFiles = [.. files.Keys.Where(SaveGuard.IsOwn)];
        var outcomes = new Dictionary<SaveOutcome, int>();

        for (int step = 0; ; step += stride)
        {
            start.Fault = null;
            Restore(start, files);
            int first = start.Requests.Count, failing = step;
            bool hasFailed = false;
            start.Fault = (number, _) => !hasFailed && number - first == failing && (hasFailed = true) ? fault : SimulatedFault.None;

            SaveResult result = saver.Save(Café, old, wanted);
            start.Fault = null;
            Assert.Equal((0, 0), (start.ReturnsWithMissingFiles, start.LoadsOfTooManyLayers));
            Assert.False(start.IsFrozen);
            Assert.DoesNotContain(FileReferences.ProfileListId, WrittenFiles(start));
            Assert.True(start.Requests.Skip(first).Count(IsSwitchToSoftwareMode) <= 1);
            if (hasFailed && fault is not (SimulatedFault.Refused or SimulatedFault.ForeignReply))
            {
                Assert.True(start.Requests.Count - first - step <= 1, "sent more after a missing answer");
            }

            Assert.False(result.IsContentWrong);
            Assert.Equal(result.Outcome == SaveOutcome.OldOrNewProfile, saver.Unfinished.Find(Café, KeyboardModel.Clipper) is not null);
            saver.Unfinished.Clear(Café, KeyboardModel.Clipper);
            if (!hasFailed)
            {
                Assert.Equal(SaveOutcome.Saved, result.Outcome);
                Assert.Equal(isNearlyFull, !oldFiles.Any(start.Files.ContainsKey));
                break;
            }

            outcomes[result.Outcome] = outcomes.GetValueOrDefault(result.Outcome) + 1;
            string where = $"{fault} at step {step} (command {start.Requests[first + step][3]:x2}): {result}";
            Assert.All(files.Where(f => f.Key != Café && !oldFiles.Contains(f.Key)), f => Assert.True(f.Value.SequenceEqual(start.Files[f.Key]), where));
            StoredProfile now = Read(start, Café); // throws when a file is missing or damaged
            bool isOld = now.Raw.SequenceEqual(old.Raw) && now.DifferencesFrom(old).Count == 0;
            bool isNew = now.DifferencesFrom(wanted).Count == 0;
            Assert.True(
                result.Outcome switch
                {
                    SaveOutcome.Saved or SaveOutcome.SavedWithLeftovers => isNew,
                    SaveOutcome.OldOrNewProfile => isOld || isNew,
                    _ => isOld,
                },
                where);
            Assert.True(result.IsSaved || result.Problem is not null, where);
            if (!isNew)
            {
                Assert.All(oldFiles, id => Assert.True(files[id].SequenceEqual(start.Files[id]), where));
            }

            Assert.True(result.IsModeUncertain || start.Properties[3][0] == 1, where);
        }

        Assert.True(outcomes.GetValueOrDefault(SaveOutcome.OldProfileKept) > (isNearlyFull ? 60 : 10) / stride);
    }

    /// <summary>
    /// What the firmware does when run in an emulator, with every mix of still and animated layers. It is not confirmed on a real
    /// keyboard, so passing tests do not show that saving to one is safe.
    /// </summary>
    [Fact]
    public void FiveLayersOfAnyMixNeverFreezeTheSimulatedKeyboardAndSixDo()
    {
        for (int count = 1; count <= 6; count++)
        {
            for (int animated = 0; animated < 1 << count; animated++)
            {
                foreach (int single in (int[])[0, 1])
                {
                    SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
                    LoadLayers(keyboard, 1, single);
                    LoadLayers(keyboard, count, animated);
                    Assert.False(keyboard.IsFrozen);
                    LoadLayers(keyboard, 1, single);

                    bool isFirstAnimated = (animated & 1) == 1, isNextStill = single == 0;
                    Assert.Equal(count == 6 && isFirstAnimated && isNextStill, keyboard.IsFrozen);
                    Assert.Equal(count == 6 ? 1 : 0, keyboard.LoadsOfTooManyLayers);
                }
            }
        }
    }

    [Theory]
    [InlineData(0b00000)]
    [InlineData(0b00001)]
    [InlineData(0b11110)]
    [InlineData(0b11111)]
    public void SavesToAndFromFiveLayersNeverLoadTooMany(int animated)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        LoadLayers(keyboard, 5, animated);
        foreach (int count in (int[])[1, 5, 1])
        {
            SaveResult result = SaveColours(keyboard, count);
            Assert.Equal((SaveOutcome.Saved, false), (result.Outcome, result.IsFrozen));
        }

        Assert.Equal(0, keyboard.LoadsOfTooManyLayers);
    }

    [Fact]
    public void ReplacingSixLayersNeedsAYesAndCanFreezeUntilItIsUnplugged()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.UseSixLayers();
        keyboard.Load();
        int loads = keyboard.LoadsOfTooManyLayers;

        SaveResult refused = SaveColours(keyboard, 1);
        Assert.Equal(SaveOutcome.NothingWritten, refused.Outcome);
        Assert.Contains("may freeze", refused.Problem);
        AssertNoWrites(keyboard);
        Assert.DoesNotContain(keyboard.Requests, IsSwitchToSoftwareMode);

        SaveResult result = SaveColours(keyboard, 1, isFreezeAccepted: true);
        Assert.Equal((SaveOutcome.Saved, true, true), (result.Outcome, result.IsFrozen, result.IsModeUncertain));
        Assert.True(keyboard.IsFrozen);

        keyboard.IsConnected = false;
        keyboard.IsConnected = true;
        Assert.Equal(1, Read(keyboard, Everyday).LayerCount);
        Assert.Equal((SaveOutcome.Saved, false), (SaveColours(keyboard, 5) is var after ? after.Outcome : default, keyboard.IsFrozen));
        Assert.Equal(loads, keyboard.LoadsOfTooManyLayers);
    }

    [Fact]
    public void NothingElseIsSavedWhileTheProfileInUseHasSixLayers()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.UseSixLayers();
        keyboard.Load();
        StoredProfile old = Read(keyboard, Café);

        SaveResult result = Saver(keyboard).Save(Café, old, Edit(old, "New name"), isFreezeAccepted: true);

        Assert.Equal((SaveOutcome.NothingWritten, LightingLimits.ProfileInUseProblem), (result.Outcome, result.Problem?.Trim()));
        AssertNoWrites(keyboard);
        Assert.Equal(1, keyboard.LoadsOfTooManyLayers);
    }

    [Fact]
    public void AProfileWithSixLayersThatIsNotInUseOnlyNeedsAYes()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.UseSixLayers();
        keyboard.Properties[KeyboardSettings.ActiveProfileProperty] = [1, 0, 0, 0];
        StoredProfile old = Read(keyboard, Café), wanted = Edit(old, "New name");

        Assert.Equal(SaveOutcome.NothingWritten, Saver(keyboard).Save(Café, old, wanted).Outcome);
        Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(Café, old, wanted, isFreezeAccepted: true).Outcome);
        Assert.Equal(0, keyboard.LoadsOfTooManyLayers);
    }

    [Fact]
    public void SixLayersAreNeverWritten()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.UseSixLayers();
        StoredProfile six = Read(keyboard, Everyday);

        SaveResult result = Saver(keyboard).Save(Everyday, six, six, isFreezeAccepted: true);

        Assert.Equal((6, SaveOutcome.NothingWritten), (six.LayerCount, result.Outcome));
        Assert.Contains("can only have 5", result.Problem);
        AssertNoWrites(keyboard);
    }

    [Theory]
    [InlineData(null, "usable answer")]
    [InlineData(new byte[] { 1, 0x90, 8, 0 }, "usable answer")]
    [InlineData(new byte[] { 0, 0, 0x20, 0 }, "usable answer")] // more than there is
    [InlineData(new byte[] { 0, 0, 0, 0 }, "not enough free space")]
    [InlineData(new byte[] { 0, 0x10, 0, 0 }, "not enough free space")]
    public void NothingIsWrittenWithoutKnownFreeSpace(byte[]? space, string problem)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        if (space is not null)
        {
            keyboard.Properties[SavePrecautions.FreeSpaceProperty] = space;
        }
        else
        {
            keyboard.ChangesReply = (request, reply) => reply[4] = request[3] == Command.Get && request[4] == 0x3e ? (byte)5 : reply[4];
        }

        SaveResult result = Save(keyboard, Café, out _);

        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains(problem, result.Problem);
        AssertNoWrites(keyboard);
        Assert.DoesNotContain(keyboard.Requests, IsSwitchToSoftwareMode);
    }

    [Fact]
    public void ExactlyEnoughSpaceIsEnough()
    {
        SavePrecautions.RequireSpace([0, 0x30, 0, 0], [0, 4096, 100], KeyboardModel.Clipper);
        Assert.Throws<KeyboardException>(() => SavePrecautions.RequireSpace([0, 0x30, 0, 0], [0, 4097, 100], KeyboardModel.Clipper));
    }

    /// <summary>Shows that the count notices a profile that is loaded without its files.</summary>
    [Fact]
    public void ReturningWithoutTheNewProfileWouldBeNoticed()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Café, out _);
        Dictionary<ushort, byte[]> files = Copy(keyboard);
        keyboard.Requests.Clear();
        Save(keyboard, Café, out _, name: "Again");
        byte[][] sent = [.. keyboard.Requests];

        Restore(keyboard, files);
        Replay(keyboard, sent);
        Assert.Equal(0, keyboard.ReturnsWithMissingFiles);

        // The old files go, but the profile file still names them.
        int write = Array.FindLastIndex(sent, r => r[3] == Command.BeginWrite);
        Restore(keyboard, files);
        Replay(keyboard, [.. sent[..write], .. sent[(write + 1)..]]);
        Assert.Equal(1, keyboard.ReturnsWithMissingFiles);
    }

    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 0 })]
    [InlineData(new byte[] { 0, 0, 2, 0, 0xc4, 0x6d, 0xc4, 0x6d })] // twice the same
    [InlineData(new byte[] { 0, 0, 2, 0, 0xc4, 0x6d, 0, 0 })]
    [InlineData(new byte[] { 0, 0, 2, 0, 0xc4, 0x6d })] // cut off
    [InlineData(new byte[] { 0, 0, 6, 0, 0xc4, 0x6d, 1, 0, 2, 0, 3, 0, 4, 0, 5, 0 })]
    public void AStrangeListOfProfilesStopsTheSaveBeforeItStarts(byte[] list)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[15] = list;
        Assert.Throws<KeyboardException>(() => ProfileList.Check(list));
        Assert.Equal(SaveOutcome.NothingWritten, Save(keyboard, Café, out _).Outcome);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void NothingIsDeletedWhenTheListChangedWhileSaving()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        Save(keyboard, Café, out _);
        keyboard.Requests.Clear();
        keyboard.Fault = (_, request) =>
        {
            keyboard.Files[15] = request[3] == Command.Create ? [0, 0, 2, 0, .. keyboard.Files[15][4..8]] : keyboard.Files[15];
            return SimulatedFault.None;
        };

        SaveResult result = Save(keyboard, Café, out StoredProfile wanted, name: "Again");
        Assert.Equal(SaveOutcome.SavedWithLeftovers, result.Outcome);
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(wanted));
        Assert.Equal(8, keyboard.Files[15].Length);
        Assert.DoesNotContain(keyboard.Requests, r => r[3] == Command.Delete);
    }

    [Fact]
    public void AnInterruptedSaveIsRememberedWithTheBackupFromBefore()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        bool isStopped = false;
        keyboard.Fault = (_, request) =>
        {
            isStopped |= request[3] == Command.BeginWrite && request[9] == 0x1e;
            return isStopped ? SimulatedFault.UnpluggedAfter : SimulatedFault.None;
        };
        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal(SaveOutcome.OldOrNewProfile, result.Outcome);
        keyboard.Fault = null;
        keyboard.IsConnected = true;

        // Another start of the app finds it, and the backup has the profile from before.
        UnfinishedSave unfinished = new UnfinishedSaves(StateFolder).Find(Café, KeyboardModel.Clipper)!;
        Assert.Equal(result.BackupPath, unfinished.BackupPath);
        Backup backup = Backup.Parse(File.ReadAllText(unfinished.BackupPath));
        StoredProfile original = StoredProfile.ReadAll(backup.Files, KeyboardModel.Clipper.Iso).Single(p => p.Id == Café).Profile!;
        Assert.Empty(original.DifferencesFrom(old));

        // Another interrupted save doesn't replace the older original, and a finished one clears the mark.
        isStopped = false;
        keyboard.Fault = (_, request) => (isStopped |= request[3] == Command.BeginWrite && request[9] == 0x1e) ? SimulatedFault.UnpluggedAfter : SimulatedFault.None;
        Save(keyboard, Café, out _, name: "Again");
        Assert.Equal(unfinished, new UnfinishedSaves(StateFolder).Find(Café, KeyboardModel.Clipper));
        keyboard.Fault = null;
        keyboard.IsConnected = true;
        StoredProfile now = Read(keyboard, Café);
        Assert.True(Saver(keyboard).Save(Café, now, ProfileEditor.Apply(now, original.Document)).IsSaved);
        Assert.Null(new UnfinishedSaves(StateFolder).Find(Café, KeyboardModel.Clipper));
        Assert.Equal(old.Document.ToJson(), Read(keyboard, Café).Document.ToJson());
    }

    [Fact]
    public void AFreezeIsReportedAndTheNextTrySavesAgain()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = Read(keyboard, Café);
        keyboard.FreezeDuringNextSave();

        SaveResult result = Save(keyboard, Café, out _);

        Assert.Equal((SaveOutcome.OldOrNewProfile, true, true), (result.Outcome, result.IsFrozen, result.IsModeUncertain));

        // The next connection stands for plugging it in again, which the app's simulated freeze needs too.
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(before));
        Assert.Equal(result.BackupPath, Saver(keyboard).Unfinished.Find(Café, KeyboardModel.Clipper)?.BackupPath);

        SaveResult again = Save(keyboard, Café, out StoredProfile wanted);
        Assert.Equal((SaveOutcome.Saved, false), (again.Outcome, again.IsFrozen));
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(wanted));
        Assert.Null(Saver(keyboard).Unfinished.Find(Café, KeyboardModel.Clipper));
    }

    [Fact]
    public void NothingIsWrittenWhenTheSaveCannotBeMarked()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        File.WriteAllText(StateFolder, "");
        Assert.Equal(SaveOutcome.NothingWritten, Save(keyboard, Café, out _).Outcome);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void APartChangedByAnotherProgramStopsTheSave()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = Read(keyboard, Café);
        keyboard.Files[28104][5] ^= 1; // a press distance, not the profile file
        Assert.Equal(SaveOutcome.NothingWritten, Saver(keyboard).Save(Café, before, Edit(before, "New")).Outcome);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void ADamagedNewFileIsNoticedAndTheOldProfileStays()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        bool isWriting = false;
        keyboard.ChangesReply = (request, _) =>
        {
            isWriting |= request[3] == Command.BeginWrite && request[9] == 0x36;
            if (isWriting && request[3] == Command.Unbind) // finished
            {
                isWriting = false;
                keyboard.Files.Where(f => SaveGuard.IsOwn(f.Key)).MaxBy(f => f.Key).Value[1] ^= 0xff;
            }
        };

        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal(SaveOutcome.OldProfileKept, result.Outcome);
        Assert.Contains("did not read back", result.Problem);
        Assert.Equal(old.Raw, keyboard.Files[Café]);
    }

    /// <summary>The keyboard answers everything, but then holds something else than it was sent.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // so damaged that the profile can't be read any more
    public void ADamagedProfileIsReportedAndOnlyPutBackWithANewApproval(bool isUnreadable)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        int profileWrites = 0;
        keyboard.ChangesReply = (request, _) =>
        {
            if (request[3] == Command.BeginWrite && request[9] == 0x1e && profileWrites++ == 0)
            {
                ushort list = keyboard.Files.Where(f => SaveGuard.IsOwn(f.Key) && f.Value is [0x69, 0x6c, ..]).Max(f => f.Key);
                byte[] layer = keyboard.Files[BitConverter.ToUInt16(keyboard.Files[list], 6)];
                layer[isUnreadable ? 0 : ^1] ^= 1; // after it was checked
            }
        };

        SaveResult result = Save(keyboard, Café, out _);

        Assert.Equal((SaveOutcome.OldOrNewProfile, true, 1), (result.Outcome, result.IsContentWrong, profileWrites));
        Assert.Equal(1, keyboard.Properties[3][0]);
        Backup backup = Backup.Parse(File.ReadAllText(Saver(keyboard).Unfinished.Find(Café, KeyboardModel.Clipper)!.BackupPath));
        StoredProfile original = StoredProfile.ReadAll(backup.Files, KeyboardModel.Clipper.Iso).Single(p => p.Id == Café).Profile!;

        SaveResult back = Saver(keyboard).Save(new SaveApproval(Café, [.. keyboard.Files[Café]], null, original));

        Assert.Equal((SaveOutcome.Saved, null), (back.Outcome, back.Problem));
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(old));
        Assert.Null(Saver(keyboard).Unfinished.Find(Café, KeyboardModel.Clipper));
        Assert.Equal((0, 0), (keyboard.ReturnsWithMissingFiles, keyboard.LoadsOfTooManyLayers));
    }

    [Fact]
    public void ASaveThatWroteNothingDoesNotSettleAnEarlierOneThatWasCutOff()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        ProfileSaver saver = Saver(keyboard);
        var earlier = new UnfinishedSave(Café, "earlier.json", DateTimeOffset.UnixEpoch);
        saver.Unfinished.Mark(earlier, KeyboardModel.Clipper);
        keyboard.Fault = (_, request) => request[3] == Command.Create ? SimulatedFault.Refused : SimulatedFault.None;
        Assert.Equal(SaveOutcome.OldProfileKept, Save(keyboard, Café, out _).Outcome);
        Assert.Equal(earlier, saver.Unfinished.Find(Café, KeyboardModel.Clipper));
        keyboard.Properties[3] = [2, 0, 0, 0];
        Assert.Equal(SaveOutcome.NothingWritten, Save(keyboard, Café, out _).Outcome);
        Assert.Equal(earlier, saver.Unfinished.Find(Café, KeyboardModel.Clipper));
    }

    [Fact]
    public void AnotherProgramStopsItBeforeAnythingIsSent()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        var saver = new ProfileSaver(keyboard, _folder, StateFolder, () => ["Web Hub in msedge"]);
        SaveResult result = saver.Save(Café, old, Edit(old, "New"));
        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains("Web Hub in msedge", result.Problem);
        Assert.Empty(keyboard.Requests);

        // One that only shows by its traffic is noticed too.
        keyboard.Fault = (number, _) => number == 50 ? SimulatedFault.ForeignReply : SimulatedFault.None;
        Assert.Equal(SaveOutcome.NothingWritten, Save(keyboard, Café, out _).Outcome);
        AssertNoWrites(keyboard);
    }

    [Theory]
    [InlineData("iCUE", "", true)]
    [InlineData("CorsairService", "", true)]
    [InlineData("msedge", "CORSAIR Web Hub - Microsoft Edge", true)]
    [InlineData("msedge", "Weather", false)]
    [InlineData("Tombo.App", "Tombo", false)]
    public void ProgramsAreKnownByNameOrTitle(string process, string title, bool isFound) =>
        Assert.Equal(isFound, OtherPrograms.Describe(process, title) is not null);

    [Theory]
    [InlineData(0x13, new byte[] { 2, 0, 71, 0 }, "firmware 2.0.71")]
    [InlineData(0x13, null, "unknown version")]
    [InlineData(3, new byte[] { 2, 0, 0, 0 }, "Another program")]
    public void AnUnknownStateStopsItBeforeTheFirstWrite(int property, byte[]? value, string problem)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Properties.Remove((ushort)property);
        if (value is not null)
        {
            keyboard.Properties[(ushort)property] = value;
        }

        SaveResult result = Save(keyboard, Café, out _);

        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains(problem, result.Problem);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void AnApprovalWorksOnce()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        var approval = new SaveApproval(Café, old.Raw, old, Edit(old, "New"));
        Assert.True(Saver(keyboard).Save(approval).IsSaved);
        keyboard.Requests.Clear();
        Assert.Equal(SaveOutcome.NothingWritten, Saver(keyboard).Save(approval).Outcome);
        Assert.Empty(keyboard.Requests);
    }

    [Fact]
    public void EachSaveIsLoggedWithoutWhatTheFilesHold()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        string logs = Path.Combine(_folder, "logs");
        Directory.CreateDirectory(logs);
        for (int i = 0; i < 12; i++)
        {
            File.WriteAllText(Path.Combine(logs, $"save-20200101-0000{i:00}-000.log"), "");
        }

        StoredProfile old = Read(keyboard, Café);
        var saver = new ProfileSaver(keyboard, _folder, StateFolder, () => [], logs) { Wait = _ => { } };
        Assert.True(saver.Save(Café, old, Edit(old, "Secret")).IsSaved);

        string[] files = [.. Directory.GetFiles(logs).Order()];
        Assert.Equal(10, files.Length);
        string log = File.ReadAllText(files[^1]);
        Assert.Equal(keyboard.Requests.Count, log.Split('\n').Count(line => line.Contains(" > ")));
        Assert.Contains("== Saved", log);
        Assert.DoesNotContain("Secret", log);
        Assert.DoesNotContain(Convert.ToHexString("Secret"u8), log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AFullDiskForTheLogDoesNotStopASaveHalfway()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        var logged = new LoggingConnector(keyboard, new FailingWriter());
        var saver = new ProfileSaver(logged, _folder, StateFolder, () => []) { Wait = _ => { } };
        Assert.True(saver.Save(Café, old, Edit(old, "New")).IsSaved);

        old = Read(keyboard, Café);
        saver = new ProfileSaver(keyboard, _folder, StateFolder, () => []) { Wait = _ => { }, ReadyLog = new FailingWriter() }; // fails when it is closed, too
        Assert.True(saver.Save(Café, old, Edit(old, "Again")).IsSaved);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(new byte[] { 1, 2, 3, 4 })]
    public void AProfileWithoutUsableLightingCanBeReplacedAsAWhole(byte[]? lighting)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Read(keyboard, Café);
        ushort list = FileReferences.LightingListId(keyboard.Files[Café])!.Value;
        keyboard.Files.Remove(list);
        if (lighting is not null)
        {
            keyboard.Files[list] = lighting;
        }

        SaveResult refused = Saver(keyboard).Save(new SaveApproval(Café, keyboard.Files[Café], null, old));
        Assert.Equal(SaveOutcome.NothingWritten, refused.Outcome);
        Assert.Contains("may freeze", refused.Problem);
        SaveResult result = Saver(keyboard).Save(new SaveApproval(Café, keyboard.Files[Café], null, old, isFreezeAccepted: true));
        Assert.Equal((SaveOutcome.Saved, null), (result.Outcome, result.Problem));
        Assert.Empty(Read(keyboard, Café).DifferencesFrom(old));
    }

    /// <summary>29500, the first number for new files, is 0x733c, which is "<s" as text.</summary>
    [Theory]
    [InlineData(Café)]
    [InlineData(Games)]
    public void NewFilesAvoidTheNumberInAnyName(ushort named)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        if (named != Café)
        {
            keyboard.Files[named] = WithName(keyboard.Files[named], "abcdef<s");
        }

        SaveResult result = Save(keyboard, Café, out _, name: named == Café ? "abcdef<s" : "Again");

        Assert.Equal(SaveOutcome.Saved, result.Outcome);
        Assert.Equal((ushort)29500, FileReferences.NameAsFileId(keyboard.Files[named]));
        Assert.DoesNotContain((ushort)29500, keyboard.Files.Keys);
        Assert.Contains((ushort)29501, keyboard.Files.Keys);
        Assert.Equal((0, 0, 0), (keyboard.LoadsOfFilesFromNames, keyboard.TwinsMade, keyboard.WritesOverNextFile));
    }

    [Fact]
    public void ANameThatIsTheNumberOfAStoredFileIsRefused()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[28010] = [1, 2, 3]; // 0x6d6a, "jm"
        SaveResult result = Save(keyboard, Café, out _, name: "abcdefjm");
        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains("seventh or eighth letter", result.Problem);
        AssertNoWrites(keyboard);
    }

    [Theory]
    [InlineData("short", null)]
    [InlineData("seven77", 0x37)]
    [InlineData("Profile 4", 8293)]
    public void TheNumberInANameIsTheOneTheFirmwareReads(string name, int? id)
    {
        byte[] profile = WithName(SimulatedKeyboard.WithSampleProfiles().Files[Café], name);
        Assert.Equal((ushort?)id, FileReferences.NameAsFileId(profile));
    }

    [Fact]
    public void AFileThatIsTooLongIsRefusedBeforeAnythingIsSent()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        using WriteSession session = WriteSession.Start(keyboard, Approval(keyboard), _ => { });
        session.Guard = Guard();
        int sent = keyboard.Requests.Count;
        Assert.Throws<CommandNotAllowedException>(() => session.WriteFile(SaveGuard.FirstOwnId, new byte[4097], isNew: true));
        Assert.Equal(sent, keyboard.Requests.Count);
        Assert.Equal(0, keyboard.WritesOverNextFile);
    }

    [Fact]
    public void APartThatIsTooLongStopsTheSaveBeforeItStarts()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        foreach (ushort id in keyboard.Files.Where(f => f.Value is [0xac, 0x30, ..]).Select(f => f.Key).ToArray())
        {
            keyboard.Files[id] = [0xac, 0x30, .. BitConverter.GetBytes((ushort)600), .. new byte[12], .. Enumerable.Repeat((byte[])[1, 4, 2, 4, 0, 0, 0, 0], 600).SelectMany(b => b)];
        }

        SaveResult result = Save(keyboard, Everyday, out _); // its macro is longer than this app can make

        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains("too long", result.Problem);
        AssertNoWrites(keyboard);
    }

    [Fact]
    public void AFileIsOnlyCreatedWhenItIsMissing()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.ChangesReply = (request, reply) => reply[4] = request[3] == Command.Open && BitConverter.ToUInt16(request, 5) >= SaveGuard.FirstOwnId ? (byte)5 : reply[4];
        SaveResult result = Save(keyboard, Café, out _);
        Assert.False(result.IsSaved);
        Assert.DoesNotContain(keyboard.Requests, r => r[3] == Command.Create);
    }

    [Fact]
    public void AFullKeyboardKeepsTheOldProfile()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Properties[SavePrecautions.FreeSpaceProperty] = BitConverter.GetBytes(512 * 1024); // it says there is room
        for (ushort id = 100; BitConverter.ToInt32(keyboard.FreeSpace()) >= 3 * SavePrecautions.BlockSize; id++)
        {
            keyboard.Files[id] = [1];
        }

        SaveResult result = Save(keyboard, Café, out _);
        Assert.Equal(SaveOutcome.OldProfileKept, result.Outcome);
        Assert.Contains("Creating file", result.Problem);
    }

    [Fact]
    public void AnUnfinishedWriteIsNoticed()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        bool isDone = false;
        keyboard.Fault = (_, request) =>
        {
            bool isFirst = request[3] == Command.WriteMore && !isDone;
            isDone |= isFirst;
            return isFirst ? SimulatedFault.Ignored : SimulatedFault.None;
        };
        SaveResult result = Save(keyboard, Café, out _);
        Assert.True(isDone);
        Assert.Equal(SaveOutcome.OldProfileKept, result.Outcome);
        Assert.Contains("did not read back", result.Problem);
    }

    [Fact]
    public void NothingCanBeSavedWithoutAnApproval()
    {
        Assert.All(typeof(ProfileSaver).GetMethods().Where(m => m.Name == nameof(ProfileSaver.Save)), m => Assert.Equal(typeof(SaveApproval), m.GetParameters()[0].ParameterType));
        MethodInfo[] makers = [.. typeof(ProtocolChannel).GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).Where(m => m.ReturnType == typeof(ProtocolChannel))];
        Assert.Equal(["ForList ListApproval", "ForReadings ", "ForSaving SaveApproval", "ForSettings SettingsApproval"], makers.Select(m => $"{m.Name} {m.GetParameters().ElementAtOrDefault(1)?.ParameterType.Name}").Order());
        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSettings(new OtherTransport(), new SettingsApproval(null!, null, null)));
        Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForList(new OtherTransport(), new ListApproval(null!)));
        Assert.Throws<ArgumentNullException>(() => ProtocolChannel.ForSaving(new OtherTransport(), null!));
        Assert.Equal(
            ["Tombo.Core.Tests", "Tombo.Firmware.Tests", "Tombo.Hid"],
            typeof(ProfileSaver).Assembly.GetCustomAttributes<System.Runtime.CompilerServices.InternalsVisibleToAttribute>().Select(a => a.AssemblyName).Order());
    }

    /// <summary>A save must follow from a person's yes, never from a start, a refresh or another profile.</summary>
    [Fact]
    public void SavesAreApprovedInOnePlaceOfTheAppAndOneOfTheGuidedTest()
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Tombo.slnx")))
        {
            root = root.Parent;
        }

        string[] code = [.. ((string[])["src", "tools"]).SelectMany(folder => Directory.GetFiles(Path.Combine(root!.FullName, folder), "*.cs", SearchOption.AllDirectories)).Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))];
        foreach (string approval in (string[])["new SaveApproval(", "new SettingsApproval(", "new ListApproval("])
        {
            (string part, string describes) = approval switch
            {
                "new SaveApproval(" => ("ProfilePart.cs", @"ProfileChanges\.Describe\("),
                "new SettingsApproval(" => ("SettingsPart.cs", @"SettingsChanges\.Describe\("),
                _ => ("ListPart.cs", @"Screen\.Say\(\$""\{title\}"),
            };
            string[] expected = [.. ((string[])["MainPage.xaml.cs", part, .. approval == "new ListApproval(" ? (string[])["AutoSwitcher.cs", "Rehearsal.cs"] : []]).Order()];
            Assert.Equal(expected, code.Where(file => File.ReadAllText(file).Contains(approval)).Select(Path.GetFileName).Order());
            string page = File.ReadAllText(code.Single(file => Path.GetFileName(file) == "MainPage.xaml.cs"));
            Assert.Equal(2, page.Split(approval).Length);
            int made = page.IndexOf(approval, StringComparison.Ordinal);
            int ask = page.LastIndexOf("if (await ShowAsync(new ChangesDialog(", made, StringComparison.Ordinal);
            Assert.InRange(made, ask, ask + 400);

            // Each part of the guided test has one method for it. It shows the changes, asks, and returns without the word.
            string guide = File.ReadAllText(code.Single(file => Path.GetFileName(file) == part));
            string[] around = guide.Split(approval);
            Assert.Equal(2, around.Length);
            string before = around[0][around[0].LastIndexOf("Result? SaveIfApproved(", StringComparison.Ordinal)..];
            Assert.Matches($@"(?s){describes}.*if \(Screen\.Ask\([^\n]*\) != (word|""yes"")\)\s*\{{\s*return null;\s*\}}\s*var approval = $", before);
            Assert.Equal(2, guide.Split("saver.Save(").Length);
        }

        // Switching for a game has the person's list instead of a click. It can only choose the profile in use, and only two dialogs add to the list.
        string switcher = File.ReadAllText(code.Single(file => Path.GetFileName(file) == "AutoSwitcher.cs"));
        Assert.Matches(@"ProfileListChange change = ProfileListChange\.UseForGame\(list, id\);\s*ListResult result = saver\.Save\(new ListApproval\(change\)\);", switcher);
        Assert.Equal((2, 2), (switcher.Split("new ListApproval(").Length, switcher.Split("ProfileListChange.").Length));
        Assert.Equal(["AutoSwitcher.cs"], code.Where(file => File.ReadAllText(file).Contains(".UseForGame(")).Select(Path.GetFileName));
        Assert.Equal(["GameRules.cs", "GamesViewModel.cs"], code.Where(file => File.ReadAllText(file).Contains("new GameRule(")).Select(Path.GetFileName).Order());
        Assert.Equal(["GamesDialog.xaml.cs"], code.Where(file => File.ReadAllText(file).Contains(".AddGameAsync(")).Select(Path.GetFileName));
        Assert.Equal(["MainPage.xaml.cs", "MainViewModel.Suggestions.cs"], code.Where(file => File.ReadAllText(file).Contains(".AddSuggestedAsync(")).Select(Path.GetFileName).Order());

        // Keys are only followed in one place, and that needs somebody who chose it on the page.
        Assert.Equal(["MainViewModel.Keys.cs"], code.Where(file => File.ReadAllText(file).Contains("KeyReadings.Run(")).Select(Path.GetFileName));
        Assert.Equal(["KeyReadings.cs"], code.Where(file => File.ReadAllText(file).Contains("ProtocolChannel.ForReadings(")).Select(Path.GetFileName));

        // A suggested profile is used only after its dialog, on the page.
        string suggested = File.ReadAllText(code.Single(file => Path.GetFileName(file) == "MainPage.xaml.cs"));
        Assert.Matches(@"(?s)ShowAsync\(new SuggestionDialog\(suggestion\)\) != ContentDialogResult\.Primary\)\s*\{\s*return;\s*\}\s*if \(suggestion\.Target\?\.Id is not null\)\s*\{\s*await ViewModel\.EditSuggestionAsync", suggested);
        Assert.Equal(["MainPage.xaml.cs"], code.Where(file => File.ReadAllText(file).Contains("ViewModel.EditSuggestionAsync(")).Select(Path.GetFileName));

        // The rehearsal has nobody to ask, so it must only know a simulated keyboard that it made itself.
        string rehearsal = File.ReadAllText(code.Single(file => Path.GetFileName(file) == "Rehearsal.cs"));
        Assert.DoesNotContain("KeyboardConnector", rehearsal);
        Assert.Contains("SimulatedKeyboard copy = SimulatedKeyboard.FromBackup(backup);", rehearsal);
        Assert.Contains("new ProfileListSaver(copy,", rehearsal);
        Assert.Equal(2, rehearsal.Split("new ProfileListSaver(").Length);
    }

    [Fact]
    public void AnyOtherConnectionRefusesAGuardAndEveryWrite()
    {
        var transport = new OtherTransport();
        var channel = new ProtocolChannel(transport);
        Assert.Throws<InvalidOperationException>(() => channel.Guard = Guard());

        // The usual way to open even a simulated keyboard is read-only as well.
        Assert.Throws<InvalidOperationException>(() => new ProtocolChannel(new SimulatedKeyboard().Open()).Guard = Guard());
        foreach (byte command in WritingCommands)
        {
            for (int first = 0; first <= 0xff; first++)
            {
                Assert.Throws<CommandNotAllowedException>(() => channel.Send(1, command, [(byte)first, 0, 1, 0, 0, 0]));
            }
        }

        Assert.Equal(0, transport.Writes);
    }

    private ProfileSaver Saver(SimulatedKeyboard keyboard, string? backupFolder = null, TimeSpan? sendTimeout = null, VerifiedBackup? backup = null) =>
        new(keyboard, backupFolder ?? _folder, StateFolder, () => []) { Wait = _ => { }, SendTimeout = sendTimeout, ReadyBackup = backup };

    private static SaveApproval Approval(SimulatedKeyboard keyboard) => new(Café, keyboard.Files[Café], null, Read(keyboard, Café));

    private static SaveGuard Guard() => SaveGuardTests.MakeGuard();

    private static StoredProfile Read(SimulatedKeyboard keyboard, ushort id) =>
        StoredProfile.Collect([.. keyboard.Files[id]], part => keyboard.Files.TryGetValue(part, out byte[]? file) ? [.. file] : null, KeyboardModel.Clipper.Iso);

    private static byte[] WithName(byte[] profile, string name)
    {
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(name);
        return [.. profile[..30], (byte)bytes.Length, 0, .. bytes, .. profile[(32 + profile[30])..]];
    }

    private static StoredProfile Edit(StoredProfile profile, string name)
    {
        ProfileDocument document = profile.Document.Copy();
        document.Name = name;
        document.Lighting = new LightingSettings(new KeyMap<string> { ["A"] = "#ff0000", ["B"] = "#00ff00", ["C"] = $"#0000{name.Length:x2}" }, null);
        document.Press = new PressSettings(1.2, []);
        return ProfileEditor.Apply(profile, document);
    }

    private static StoredProfile EditAgain(StoredProfile profile)
    {
        ProfileDocument document = profile.Document.Copy();
        document.Name = "New name";
        document.Lighting = new LightingSettings(new KeyMap<string> { ["A"] = "#ff0000", ["B"] = "#00ff00", ["C"] = "#ff00ff" }, null);
        return ProfileEditor.Apply(profile, document);
    }

    /// <summary>Every file that a profile uses, found the way a backup finds them.</summary>
    private static IEnumerable<ushort> BackupFiles(SimulatedKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return BackupReader.ReadProfileFiles(session).Keys;
    }

    private SaveResult SaveColours(SimulatedKeyboard keyboard, int count, bool isFreezeAccepted = false)
    {
        var edits = new ProfileEdits(Read(keyboard, Everyday));
        byte[] keys = [.. KeyboardModel.Clipper.Iso.Keys];
        for (int i = 0; i < count; i++)
        {
            edits.SetColour([.. keys.Where((_, at) => at % count == i)], $"#0000{16 * (i + 1):x2}");
        }

        return Saver(keyboard).Save(Everyday, edits.Original, edits.Build(), isFreezeAccepted: isFreezeAccepted);
    }

    /// <summary>Makes the keyboard load layers past every check.</summary>
    /// <param name="animated">One bit for each layer, the first one lowest. Those are rainbow waves without colours. The others stand still.</param>
    private static void LoadLayers(SimulatedKeyboard keyboard, int count, int animated)
    {
        const ushort First = 28800;
        byte[] list = [0x69, 0x6c, (byte)count, 0];
        for (int i = 0; i < count; i++)
        {
            byte key = (byte)(30 + i);
            keyboard.Files[(ushort)(First + i)] = (animated >> i & 1) == 1 ? [0x4c, 0xb9, 0, 4, 4, 0, 0, 1, key] : [0x7e, 0x20, 1, 0, 0, 0, 1, 0xff, 0, 0, (byte)(i + 1), 1, key];
            list = [.. list, 8, 0, .. BitConverter.GetBytes((ushort)(First + i))];
        }

        keyboard.Files[FileReferences.LightingListId(keyboard.Files[Everyday])!.Value] = list;
        keyboard.Load();
    }

    /// <summary>Sends requests past every check. Returns how many were answered before the first silence.</summary>
    private static int Replay(SimulatedKeyboard keyboard, byte[][] requests)
    {
        using SimulatedTransport transport = keyboard.OpenSimulated();
        for (int i = 0; i < requests.Length; i++)
        {
            transport.Write(requests[i]);
            if (transport.Read(TimeSpan.Zero) is not { } reply)
            {
                return i;
            }

            Assert.Equal(0, reply[1]);
        }

        return requests.Length;
    }

    private static Dictionary<ushort, byte[]> Copy(SimulatedKeyboard keyboard) => keyboard.Files.ToDictionary(f => f.Key, f => (byte[])[.. f.Value]);

    private static void Restore(SimulatedKeyboard keyboard, Dictionary<ushort, byte[]> files)
    {
        keyboard.Files.Clear();
        foreach ((ushort id, byte[] bytes) in files)
        {
            keyboard.Files[id] = [.. bytes];
        }

        keyboard.Properties[3] = [1, 0, 0, 0];
        keyboard.Load();
        keyboard.IsFileOpen = false;
        keyboard.ActiveSession = null;
    }

    private static List<ushort> WrittenFiles(SimulatedKeyboard keyboard)
    {
        var written = new List<ushort>();
        ushort open = 0;
        foreach (byte[] request in keyboard.Requests)
        {
            open = request[3] == Command.Open ? BitConverter.ToUInt16(request, 5) : open;
            if (request[3] == Command.BeginWrite)
            {
                written.Add(open);
            }
        }

        return written;
    }

    private static bool IsSwitchToSoftwareMode(byte[] request) => request[3] == Command.Set && request[6] == SaveGuard.SoftwareMode;

    private static void AssertNoWrites(SimulatedKeyboard keyboard) =>
        Assert.DoesNotContain(keyboard.Requests, r => WritingCommands.Contains(r[3]));

    private static SimulatedKeyboard WithDistancesPointingAtLighting()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Files[Games].AsSpan(16, 2).Clear();
        keyboard.Files[28210] = [0x69, 0x6c, 1, 0, .. keyboard.Files[28210][8..12]];
        BitConverter.GetBytes((ushort)28212).CopyTo(keyboard.Files[Games], 24);
        return keyboard;
    }

    private SaveResult Save(SimulatedKeyboard keyboard, ushort id, out StoredProfile wanted, string name = "New name")
    {
        StoredProfile old = Read(keyboard, id);
        wanted = Edit(old, name);
        return Saver(keyboard).Save(id, old, wanted);
    }

    private sealed class FailingWriter : StringWriter
    {
        public override void WriteLine(string? value) => throw new IOException("The disk is full.");

        protected override void Dispose(bool disposing) => throw new IOException("The disk is full.");
    }

    private sealed class OtherTransport : IHidTransport
    {
        public int Writes { get; private set; }

        public string DeviceName => "Not simulated";

        public KeyboardModel Model => KeyboardModel.Clipper;

        public void Write(ReadOnlySpan<byte> request) => Writes++;

        public byte[]? Read(TimeSpan timeout) => null;

        public void Dispose()
        {
        }
    }
}
