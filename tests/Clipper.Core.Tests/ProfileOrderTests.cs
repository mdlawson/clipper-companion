using System.Buffers.Binary;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>Moving profiles and choosing the one in use. The expected requests are written by hand from CLAUDE.md and docs/firmware.md.</summary>
public sealed class ProfileOrderTests : IDisposable
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200; // 606d, c46d and 286e in the list

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = Keyboard(0);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData(0, Games, 0, "mode 2|list 00000300286e606dc46d|use 1|mode 1")] // the one in use moves down
    [InlineData(0, Everyday, 2, "mode 2|list 00000300c46d286e606d|use 2|mode 1")]
    [InlineData(0, Games, 1, "mode 2|list 00000300606d286ec46d|mode 1")] // the one in use stays
    [InlineData(2, Games, 1, "mode 2|list 00000300606d286ec46d|use 1|mode 1")]
    [InlineData(1, Everyday, 1, "mode 2|list 00000300c46d606d286e|use 0|mode 1")]
    public void TheSameProfileStaysInUseWhenOneMoves(int active, ushort moved, int place, string expected)
    {
        SimulatedKeyboard keyboard = Keyboard(active);
        ushort inUse = InUse(keyboard);
        Dictionary<ushort, byte[]> before = new(keyboard.Files);

        ListResult result = Save(keyboard, ProfileListChange.Move([.. keyboard.Files[15]], moved, place));

        Assert.Equal((ListOutcome.Done, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        Assert.Equal(expected, Writes(keyboard));
        Assert.Equal(inUse, InUse(keyboard));
        Assert.Equal(moved, Ids(keyboard)[place]);
        Assert.All(before.Where(file => file.Key != 15), file => Assert.Equal(file.Value, keyboard.Files[file.Key]));
        Assert.Equal(before.Count, keyboard.Files.Count);
        Assert.Equal(before[15], Backup.Parse(File.ReadAllText(result.BackupPath!)).Files[15]);
        AssertHealthy(keyboard);
    }

    [Fact]
    public void AProfileIsChosenWithOneSettingAndNoBackup()
    {
        Dictionary<ushort, byte[]> before = new(_keyboard.Files);
        ListResult result = Save(_keyboard, ProfileListChange.Use([.. _keyboard.Files[15]], Games));

        Assert.Equal((ListOutcome.Done, null, false, null), (result.Outcome, result.Problem, result.IsModeUncertain, result.BackupPath));
        Assert.Equal("mode 2|use 2|mode 1", Writes(_keyboard));
        Assert.Equal(Games, InUse(_keyboard));
        Assert.Equal(before, _keyboard.Files);
        Assert.InRange(_keyboard.Requests.Count, 10, 80); // about 2 ms each
        AssertHealthy(_keyboard);
    }

    [Fact]
    public void NothingIsWrittenWhenItIsNotPossible()
    {
        byte[] list = [.. _keyboard.Files[15]];
        ProfileListChange[] wrong =
        [
            ProfileListChange.Move(list, 1234, 0), ProfileListChange.Move(list, Café, 1), ProfileListChange.Move(list, Café, -1),
            ProfileListChange.Move(list, Café, 3), ProfileListChange.Use(list, 1234),
            ProfileListChange.Move([0, 0, 2, 0, .. BitConverter.GetBytes(Everyday), .. BitConverter.GetBytes(Café)], Café, 0),
            ProfileListChange.Use([0, 0, 2, 0, .. BitConverter.GetBytes(Everyday), .. BitConverter.GetBytes(Café)], Café),
        ];
        Assert.All(wrong, change => Assert.Equal(ListOutcome.NotChanged, Save(_keyboard, change).Outcome));

        _keyboard.Properties.Remove(110);
        Assert.Equal("It isn't known which profile the keyboard is using.", Save(_keyboard, ProfileListChange.Move(list, Café, 0)).Problem);
        _keyboard.SwitchProfile(0);
        _keyboard.UseSixLayers();
        Assert.Contains("lighting layers", Save(_keyboard, ProfileListChange.Move(list, Café, 0)).Problem);
        Assert.Contains("lighting layers", Save(_keyboard, ProfileListChange.Use(list, Café)).Problem);
        Assert.Equal("", Writes(_keyboard));
    }

    /// <summary>The owner agreed to try both on 30 December 2026. The app says that they are new until they have worked.</summary>
    [Fact]
    public void ARealKeyboardIsOpenedForBothWithANote()
    {
        var real = new NotSimulated(_keyboard);
        byte[] list = [.. _keyboard.Files[15]];
        foreach (Func<ProfileListChange> make in (Func<ProfileListChange>[])[() => ProfileListChange.Move(list, Café, 0), () => ProfileListChange.Use(list, Café)])
        {
            ProfileListChange change = make();
            Assert.Equal((ListOutcome.Done, null), (Save(real, change).Outcome, change.RealKeyboardProblem));
            list = [.. _keyboard.Files[15]];
            Assert.NotEmpty(UntriedChanges.ForList(change.Kinds));
        }

        Assert.Equal(2, real.TimesOpened);
        Assert.Empty(UntriedChanges.ForList(ProfileListChange.Delete(list, Café, []).Kinds));
    }

    [Fact]
    public void TheGuardsAllowOnlyWhatWasPlanned()
    {
        var choose = new SwitchGuard(2);
        byte[] use = Request(1, [110, 0, 2, 0, 0, 0]), software = Request(1, [3, 0, 2, 0, 0, 0]);
        Assert.False(choose.Allows(use)); // not in mode 2
        Assert.True(choose.Allows(software));
        Assert.False(choose.Allows(software));
        foreach (byte[] wrong in (byte[][])[Request(1, [110, 0, 1, 0, 0, 0]), Request(1, [110, 0, 2, 1, 0, 0]), Request(1, [110, 1, 2, 0, 0, 0]), Request(1, [3, 0, 3, 0, 0, 0]), Request(1, [3, 0, 0, 0, 0, 0]),
            Request(1, [2, 0, 2, 0, 0, 0]), Request(6, [110, 0, 2, 0, 0, 0]), Request(0x0b, [110, 0]), Request(0x0c, [110, 0]), Request(7, [0])])
        {
            Assert.False(choose.Allows(wrong));
        }

        Assert.True(choose.Allows(use));
        Assert.False(choose.Allows(use));
        Assert.True(choose.Allows(Request(1, [3, 0, 1, 0, 0, 0])));

        VerifiedBackup backup;
        using (KeyboardSession session = KeyboardSession.Start(_keyboard))
        {
            backup = VerifiedBackup.Create(session, _folder);
        }

        HashSet<ushort> none = [], all = [Everyday, Café, Games];
        byte[] list = Listing(Café, Everyday, Games);
        var move = new ListGuard(backup, list, null, 0, all, none, position: 1);
        byte[] position = Request(1, [110, 0, 1, 0, 0, 0]);
        Assert.True(move.Allows(software));
        Assert.False(move.Allows(position)); // the list comes first
        move.Observe(Request(0x0d, [0, 15, 0]));
        move.IsListUnlocked = true;
        Assert.True(move.Allows(Request(6, [0, (byte)list.Length, 0, 0, 0, .. list])));
        Assert.False(move.Allows(Request(1, [110, 0, 0, 0, 0, 0])));
        Assert.True(move.Allows(position));
        Assert.False(move.Allows(position));

        Assert.ThrowsAny<Exception>(() => new ListGuard(backup, Listing(Games, Café, Everyday), null, 0, all, none)); // two were exchanged, which is not one move
        Assert.ThrowsAny<Exception>(() => new ListGuard(backup, list, null, 0, all, none, position: 3));
        Assert.ThrowsAny<Exception>(() => new ListGuard(backup, Listing(Everyday, Games), null, 0, all, none, position: 0));
        Assert.ThrowsAny<Exception>(() => new ListGuard(backup, list, null, 0, new HashSet<ushort> { Everyday }, none, position: 1));

        static byte[] Listing(params ushort[] ids) => [0, 0, (byte)ids.Length, 0, .. ids.SelectMany(BitConverter.GetBytes)];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFailureAtAnyStepKeepsEveryProfile(bool isMove)
    {
        VerifiedBackup backup;
        using (KeyboardSession session = KeyboardSession.Start(Keyboard(0)))
        {
            backup = VerifiedBackup.Create(session, _folder);
        }

        SimulatedKeyboard clean = Keyboard(0);
        Assert.Equal(ListOutcome.Done, Save(clean, Change(clean), backup).Outcome);
        ushort[] old = [Everyday, Café, Games], wanted = [.. Ids(clean)];
        int steps = clean.Requests.Count;
        foreach (SimulatedFault fault in Enum.GetValues<SimulatedFault>().Where(fault => fault is not (SimulatedFault.None or SimulatedFault.Hangs)))
        {
            for (int step = 0; step < steps; step++)
            {
                SimulatedKeyboard keyboard = Keyboard(0);
                Dictionary<ushort, byte[]> before = new(keyboard.Files);
                int failing = step;
                keyboard.Fault = (i, _) => i == failing ? fault : SimulatedFault.None;
                ListResult result = Save(keyboard, Change(keyboard), backup);
                string at = $"{fault} at {step}";
                ushort[] now = [.. Ids(keyboard)];
                Assert.True(now.SequenceEqual(result.IsDone ? wanted : result.Outcome == ListOutcome.NotChanged ? old : now.SequenceEqual(old) ? old : wanted), at);
                Assert.True(!result.IsDone || InUse(keyboard) == InUse(clean), at);
                Assert.All(before.Where(file => file.Key != 15), file => Assert.Equal(file.Value, keyboard.Files[file.Key]));
                Assert.True(keyboard.Properties[3][0] == 1 || result.IsModeUncertain || result.IsFrozen, at);
                Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles + keyboard.LoadsOfTooManyLayers + keyboard.LoadsOfFilesFromNames);
            }
        }

        ProfileListChange Change(SimulatedKeyboard keyboard) => isMove ? ProfileListChange.Move([.. keyboard.Files[15]], Games, 0) : ProfileListChange.Use([.. keyboard.Files[15]], Games);
    }

    private static SimulatedKeyboard Keyboard(int active)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.SwitchProfile(active);
        return keyboard;
    }

    private static byte[] Request(byte command, byte[] data) => [0, 1, 0x21, command, .. data, .. new byte[60 - data.Length]];

    private static IReadOnlyList<ushort> Ids(SimulatedKeyboard keyboard) => FileReferences.ProfileIds(keyboard.Files[15]);

    private static ushort InUse(SimulatedKeyboard keyboard) => Ids(keyboard)[keyboard.Properties[110][0]];

    private static void AssertHealthy(SimulatedKeyboard keyboard)
    {
        Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);
        Assert.Null(keyboard.ActiveSession);
        Assert.False(keyboard.IsFileStuck);
        Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles + keyboard.WritesOverNextFile + keyboard.LoadsOfTooManyLayers + keyboard.LoadsOfFilesFromNames);
    }

    private static string Writes(SimulatedKeyboard keyboard)
    {
        ushort open = 0;
        var writes = new List<string>();
        foreach (byte[] request in keyboard.Requests)
        {
            byte[] data = request[4..];
            switch (request[3])
            {
                case Command.Open:
                    open = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1));
                    break;
                case Command.Set:
                    writes.Add($"{(data[0] == 3 ? "mode" : data[0] == 110 ? "use" : $"set {data[0]} to")} {data[2]}");
                    break;
                case Command.BeginWrite:
                    writes.Add($"{(open == 15 ? "list" : $"file {open}")} {Convert.ToHexStringLower(data[5..(5 + data[1])])}");
                    break;
                case Command.Create or Command.Delete or Command.WriteMore:
                    writes.Add($"command {request[3]}");
                    break;
            }
        }

        return string.Join('|', writes);
    }

    private ListResult Save(KeyboardConnector keyboard, ProfileListChange change, VerifiedBackup? backup = null) =>
        new ProfileListSaver(keyboard, _folder, new UnfinishedSaves(Path.Combine(_folder, "state")), () => []) { Wait = _ => { }, ReadyBackup = backup }.Save(new ListApproval(change));
}
