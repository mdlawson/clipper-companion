using System.Buffers.Binary;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>Creating, copying and deleting profiles. The expected order and bytes are written by hand from docs/saving.md and docs/formats.md.</summary>
public sealed class ProfileListTests : IDisposable
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200, New = 30500;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = Keyboard();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ACopyIsWrittenBeforeItIsListed() => AssertCreated(NewProfiles.Copy(Read(_keyboard, Café), "Copy"));

    [Fact]
    public void ANewProfileHasARainbowAndNothingElse()
    {
        StoredProfile profile = NewProfiles.Plain(Read(_keyboard, Café), "Profile 4");
        AssertCreated(profile);
        Assert.Equal([0, 0], profile.Raw[6..8]); // no key actions
        StoredPart lighting = profile.Parts.Single(part => part.At == 12);
        Assert.Equal([0x69, 0x6c, 1, 0, 8, 0, 0, 0], lighting.Bytes);
        Assert.Equal([0x4c, 0xb9, 0, 4, 4, 0, 0, 69, 4], lighting.Files.Single().Bytes[..9]); // rainbow wave on 69 lights
        Assert.All(profile.Parts.Single(part => part.At == 24).Bytes[3..].Chunk(3), key => Assert.Equal((1, 20), (key[1], key[2])));
        Assert.All(profile.Parts.Single(part => part.At == profile.Raw[30] + 37).Bytes[3..].Chunk(5), key => Assert.Equal(0, key[1]));
    }

    [Fact]
    public void AProfileIsDeletedAfterItLeavesTheList()
    {
        Dictionary<ushort, byte[]> before = new(_keyboard.Files);
        ListResult result = Delete(_keyboard, Café);
        Assert.Equal((ListOutcome.Done, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        string[] writes = Writes(_keyboard);
        Assert.Equal("write 15 00000200606d286e", writes[0]); // first the list with 28000 and 28200, then the files
        ushort[] files = [Café, 28102, 28103, 28104, 28105, 28106, 28107, 28108, 28110, 28111, 28112, 28113];
        Assert.Equal(files.Select(id => $"delete {id}"), writes[1..].Order());
        Assert.Equal([Everyday, Games], Ids(_keyboard));
        Assert.All(_keyboard.Files.Where(file => file.Key != 15), file => Assert.Equal(before[file.Key], file.Value));
        AssertHealthy(_keyboard);
    }

    [Fact]
    public void ANewProfileCanBeChangedAndDeletedAgain()
    {
        Dictionary<ushort, byte[]> before = new(_keyboard.Files);
        Assert.Equal(ListOutcome.Done, Create(_keyboard, NewProfiles.Copy(Read(_keyboard, Café), "Copy")).Outcome);
        StoredProfile copy = Read(_keyboard, New);
        StoredProfile changed = ProfileEditor.Apply(copy, new ProfileDocument { Name = "Changed" });
        var saver = new ProfileSaver(_keyboard, _folder, State, () => []) { Wait = _ => { } };
        Assert.Equal(SaveOutcome.Saved, saver.Save(new SaveApproval(New, copy.Raw, copy, changed)).Outcome);
        Assert.Equal("Changed", Read(_keyboard, New).Name);

        saver.Unfinished.Mark(new UnfinishedSave(New, "backup", DateTimeOffset.UnixEpoch), KeyboardModel.Clipper);
        Assert.Equal(ListOutcome.Done, Delete(_keyboard, New).Outcome);
        Assert.Null(saver.Unfinished.Find(New, KeyboardModel.Clipper));
        Assert.Equal(before.OrderBy(file => file.Key), _keyboard.Files.OrderBy(file => file.Key));
        AssertHealthy(_keyboard);
    }

    [Fact]
    public void AProfileFromABackupCanBeAdded()
    {
        StoredProfile games = Read(_keyboard, Café);
        Assert.Equal(ListOutcome.Done, Delete(_keyboard, Café).Outcome);
        Assert.Equal(ListOutcome.Done, Create(_keyboard, NewProfiles.Copy(games, games.Name)).Outcome);
        Assert.Empty(Read(_keyboard, New).DifferencesFrom(games));
    }

    [Fact]
    public void ThereIsRoomForFiveProfiles()
    {
        for (int i = 4; i <= 5; i++)
        {
            Assert.Equal(ListOutcome.Done, Create(_keyboard, NewProfiles.Plain(Read(_keyboard, Café), $"Profile {i}")).Outcome);
        }

        _keyboard.Requests.Clear();
        ListResult result = Create(_keyboard, NewProfiles.Plain(Read(_keyboard, Café), "Profile 6"));
        Assert.Equal((ListOutcome.NotChanged, "The keyboard already has 5 profiles."), (result.Outcome, result.Problem));
        Assert.Empty(Writes(_keyboard));
        AssertHealthy(_keyboard);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(null)]
    public void TheProfileInUseAndThoseAboveItStay(int? active)
    {
        _keyboard.Properties.Remove(110);
        if (active is { } index)
        {
            _keyboard.Properties[110] = [(byte)index, 0, 0, 0];
        }

        Assert.Equal(ListOutcome.NotChanged, Delete(_keyboard, Café).Outcome);
        Assert.Empty(Writes(_keyboard));
        Assert.Contains("Move it down", ProfileListSaver.DeleteProblem(0, 3, 0));
        Assert.Contains("Use this profile", ProfileListSaver.DeleteProblem(1, 3, 2));
        Assert.NotNull(ProfileListSaver.DeleteProblem(0, 1, 0));
        Assert.Null(ProfileListSaver.DeleteProblem(2, 3, 1));
    }

    [Fact]
    public void NothingIsWrittenWhenSomethingElseChangedTheProfiles()
    {
        ProfileListChange create = ProfileListChange.Create([.. _keyboard.Files[15]], NewProfiles.Copy(Read(_keyboard, Café), "Copy"));
        ProfileListChange delete = ProfileListChange.Delete([.. _keyboard.Files[15]], Café, [.. _keyboard.Files[Café]]);
        _keyboard.Files[Café][2] ^= 1;
        Assert.Equal(ListOutcome.NotChanged, Save(_keyboard, delete).Outcome);
        _keyboard.Files[15] = [0, 0, 2, 0, .. BitConverter.GetBytes(Everyday), .. BitConverter.GetBytes(Café)];
        Assert.Equal(ListOutcome.NotChanged, Save(_keyboard, create).Outcome);
        _keyboard.UseSixLayers();
        Assert.Contains("lighting layers", Create(_keyboard, NewProfiles.Copy(Read(_keyboard, Café), "Copy")).Problem);
        Assert.Empty(Writes(_keyboard));
    }

    /// <summary>Allowed on a real keyboard since 29 December 2026.</summary>
    [Fact]
    public void ARealKeyboardIsOpenedForAnApprovedChange()
    {
        var real = new NotSimulated(_keyboard);
        ProfileListChange change = ProfileListChange.Delete([.. _keyboard.Files[15]], Café, [.. _keyboard.Files[Café]]);
        ListResult result = Save(real, change);
        Assert.Null(NewKinds.ListProblem);
        Assert.Equal((ListOutcome.Done, null, 1), (result.Outcome, result.Problem, real.TimesOpened));
        Assert.DoesNotContain(Café, FileReferences.ProfileIds(_keyboard.Files[15]));
    }

    [Fact]
    public void AnApprovalWorksOnce()
    {
        var approval = new ListApproval(ProfileListChange.Delete([.. _keyboard.Files[15]], Café, [.. _keyboard.Files[Café]]));
        Assert.Equal(ListOutcome.Done, Saver(_keyboard).Save(approval).Outcome);
        Assert.Equal("This change was already made once.", Saver(_keyboard).Save(approval).Problem);
    }

    [Fact]
    public void TheGuardAllowsOnlyThePlannedList()
    {
        VerifiedBackup backup = Backup();
        HashSet<ushort> none = [], others = [Everyday, Games, 28001];
        byte[] list = [0, 0, 2, 0, .. BitConverter.GetBytes(Everyday), .. BitConverter.GetBytes(Games)];
        var guard = new ListGuard(backup, list, null, 0, others, none);
        byte[] write = Request(6, [0, 8, 0, 0, 0, .. list]);
        Assert.False(guard.Allows(write)); // not open
        guard.Observe(Request(0x0d, [0, 15, 0]));
        Assert.False(guard.Allows(write)); // not unlocked
        guard.IsListUnlocked = true;
        Assert.Throws<InvalidOperationException>(() => guard.AllowDeleting([Café]));
        Assert.False(guard.Allows(Request(6, [0, 8, 0, 0, 0, 0, 0, 2, 0, .. BitConverter.GetBytes(Games), .. BitConverter.GetBytes(Everyday)])));
        Assert.False(guard.Allows(Request(6, [0, 6, 0, 0, 0, .. list])));
        Assert.True(guard.Allows(write));
        Assert.False(guard.Allows(write));
        guard.AllowDeleting([Café, Everyday, 28001, 72, 15, 27999]);
        Assert.True(guard.Allows(Request(0x0c, BitConverter.GetBytes(Café))));
        foreach (ushort id in (ushort[])[Everyday, 28001, 72, 15, 27999])
        {
            Assert.False(guard.Allows(Request(0x0c, BitConverter.GetBytes(id))));
        }

        Assert.False(guard.Allows(Request(0x0b, BitConverter.GetBytes(New))));
        Assert.False(guard.Allows(Request(1, [110, 0, 0, 0, 0, 0])));
        Assert.False(guard.Allows(Request(1, [3, 0, 3, 0, 0, 0])));
        Assert.True(guard.Allows(Request(1, [3, 0, 2, 0, 0, 0])));
        Assert.False(guard.Allows(Request(1, [3, 0, 2, 0, 0, 0])));

        byte[] Listing(params ushort[] ids) => [0, 0, (byte)ids.Length, 0, .. ids.SelectMany(BitConverter.GetBytes)];
        HashSet<ushort> all = [Everyday, Café, Games];
        _ = new ListGuard(backup, Listing(Everyday, Café, Games, New), New, 29500, all, none);
        foreach ((byte[] wrong, ushort? added, HashSet<ushort> inUse) in (ReadOnlySpan<(byte[], ushort?, HashSet<ushort>)>)
        [
            (Listing(Everyday, Games), null, [Everyday]), // the files of one that stays aren't known
            (Listing(Games, Everyday), null, all),
            (Listing(Everyday), null, all),
            (Listing(Everyday, Café, Games), null, all),
            (Listing(Everyday, New), null, all),
            (Listing(Everyday, Café, Games, 30510), 30510, all),
            (Listing(Everyday, Café, Games, Café), Café, all),
            (Listing(New, Everyday, Café, Games), New, all),
            (Listing(Everyday, Café, New), New, all),
        ])
        {
            Assert.ThrowsAny<Exception>(() => new ListGuard(backup, wrong, added, 29500, inUse, none));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailureAtAnyStepOfAListChangeLeavesWholeProfiles(bool isNew)
    {
        VerifiedBackup backup = Backup();
        SimulatedKeyboard clean = Keyboard();
        Dictionary<ushort, byte[]> before = new(clean.Files);
        Assert.Equal(ListOutcome.Done, Change(clean).Outcome);
        ushort[] old = [Everyday, Café, Games], wanted = [.. Ids(clean)];
        int steps = clean.Requests.Count;
        foreach (SimulatedFault fault in Enum.GetValues<SimulatedFault>().Where(fault => fault is not (SimulatedFault.None or SimulatedFault.Hangs)))
        {
            for (int step = 0; step < steps; step++)
            {
                SimulatedKeyboard keyboard = Keyboard();
                int failing = step;
                keyboard.Fault = (i, _) => i == failing ? fault : SimulatedFault.None;
                ListResult result = Change(keyboard);
                string at = $"{fault} at {step}";
                ushort[] now = [.. Ids(keyboard)];
                Assert.True(now.SequenceEqual(result.IsDone ? wanted : result.Outcome == ListOutcome.NotChanged ? old : now.Length == old.Length ? old : wanted), at);
                foreach (ushort id in now)
                {
                    if (id == New)
                    {
                        Assert.Equal("Copy", Read(keyboard, id).Name);
                    }
                    else
                    {
                        List<ushort> files = new ProfileFiles(before.GetValueOrDefault).Of(before[id]);
                        Assert.All(files.Append(id).Where(before.ContainsKey), file => Assert.Equal(before[file], keyboard.Files.GetValueOrDefault(file)));
                    }
                }

                Assert.True(keyboard.Properties[3][0] == 1 || result.IsModeUncertain || result.IsFrozen, at);
                Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles + keyboard.LoadsOfTooManyLayers + keyboard.LoadsOfFilesFromNames);
            }
        }

        ListResult Change(SimulatedKeyboard keyboard) =>
            isNew ? Create(keyboard, NewProfiles.Copy(Read(keyboard, Café), "Copy"), backup) : Delete(keyboard, Café, backup);
    }

    [Theory]
    [InlineData("Games", "Games 2")]
    [InlineData("Other", "Other")]
    [InlineData("Twelve chars", "Twelve chars 2")]
    [InlineData("Fourteen chars", "Fourteen cha 2")]
    [InlineData("Café 日本", "Café 日本 2")]
    [InlineData("😀😀😀", "😀😀😀 2")]
    [InlineData("Again", "Again 3")]
    public void NamesAreFree(string name, string expected)
    {
        Assert.Equal(expected, NewProfiles.FreeName(name, ["Games", "Twelve chars", "Fourteen chars", "Café 日本", "😀😀😀", "Again", "Again 2"], KeyboardModel.Clipper));
        Assert.InRange(System.Text.Encoding.UTF8.GetByteCount(expected), 1, 14);
    }

    private string State => Path.Combine(_folder, "state");

    private static byte[] Request(byte command, byte[] data) => [0, 1, 0x21, command, .. data, .. new byte[60 - data.Length]];

    private static SimulatedKeyboard Keyboard()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.Properties[110] = [0, 0, 0, 0];
        return keyboard;
    }

    private static IReadOnlyList<ushort> Ids(SimulatedKeyboard keyboard) => FileReferences.ProfileIds(keyboard.Files[15]);

    private static StoredProfile Read(SimulatedKeyboard keyboard, ushort id) => StoredProfile.Collect(keyboard.Files[id], file => keyboard.Files.GetValueOrDefault(file), KeyboardModel.Clipper.Iso);

    private static void AssertHealthy(SimulatedKeyboard keyboard)
    {
        Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);
        Assert.Null(keyboard.ActiveSession);
        Assert.False(keyboard.IsFileStuck);
        Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles + keyboard.WritesOverNextFile + keyboard.LoadsOfTooManyLayers + keyboard.LoadsOfFilesFromNames);
    }

    /// <summary>What was written and deleted. The time in a new profile is left out.</summary>
    private static string[] Writes(SimulatedKeyboard keyboard)
    {
        var writes = new List<string>();
        ushort open = 0;
        byte[] written = [];
        int length = 0;
        foreach (byte[] request in keyboard.Requests)
        {
            byte[] data = request[4..];
            switch (request[3])
            {
                case Command.Open:
                    open = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1));
                    break;
                case Command.Delete:
                    writes.Add($"delete {BinaryPrimitives.ReadUInt16LittleEndian(data)}");
                    break;
                case Command.BeginWrite:
                    (length, written) = (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(1)), data[5..]);
                    Finish();
                    break;
                case Command.WriteMore:
                    written = [.. written, .. data[1..]];
                    Finish();
                    break;
            }
        }

        return [.. writes];

        void Finish()
        {
            if (written.Length >= length)
            {
                byte[] file = written[..length];
                if (open >= New)
                {
                    Array.Clear(file, 2, 4);
                }

                writes.Add($"write {open} {Convert.ToHexStringLower(file)}");
                length = int.MaxValue;
            }
        }
    }

    private void AssertCreated(StoredProfile profile)
    {
        Dictionary<ushort, byte[]> before = new(_keyboard.Files);
        ListResult result = Create(_keyboard, profile);
        Assert.Equal((ListOutcome.Done, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        string[] writes = Writes(_keyboard);
        int files = writes.Length - 2;
        Assert.InRange(files, 8, 20);
        Assert.Equal([.. Enumerable.Range(29500, files), New, 15], writes.Select(write => int.Parse(write.Split(' ')[1], null)));
        Assert.All(writes, write => Assert.StartsWith("write ", write));
        Assert.Equal("write 15 00000400606dc46d286e2477", writes[^1]); // 28000, 28100, 28200 and 30500
        Assert.Equal([Everyday, Café, Games, New], Ids(_keyboard));
        Assert.Empty(Read(_keyboard, New).DifferencesFrom(profile));
        Assert.All(before.Where(file => file.Key != 15), file => Assert.Equal(file.Value, _keyboard.Files[file.Key]));
        AssertHealthy(_keyboard);
    }

    private ListResult Create(SimulatedKeyboard keyboard, StoredProfile profile, VerifiedBackup? backup = null) =>
        Save(keyboard, ProfileListChange.Create([.. keyboard.Files[15]], profile), backup);

    private ListResult Delete(SimulatedKeyboard keyboard, ushort id, VerifiedBackup? backup = null) =>
        Save(keyboard, ProfileListChange.Delete([.. keyboard.Files[15]], id, [.. keyboard.Files[id]]), backup);

    private ListResult Save(KeyboardConnector keyboard, ProfileListChange change, VerifiedBackup? backup = null) => Saver(keyboard, backup).Save(new ListApproval(change));

    private ProfileListSaver Saver(KeyboardConnector keyboard, VerifiedBackup? backup = null) =>
        new(keyboard, _folder, new UnfinishedSaves(State), () => []) { Wait = _ => { }, ReadyBackup = backup };

    private VerifiedBackup Backup()
    {
        using KeyboardSession session = KeyboardSession.Start(Keyboard());
        return VerifiedBackup.Create(session, _folder);
    }
}
