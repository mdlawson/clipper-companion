using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>What differs for the Vanguard Pro 96. The facts are in docs/vanguard.md, and come from its firmware only.</summary>
public sealed class VanguardTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte Q = 20, G1 = 131, Num5 = 93;
    private static readonly KeyboardModel Model = KeyboardModel.VanguardPro96;

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = SimulatedKeyboard.WithSampleProfiles(model: Model);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void ABackupSaysWhichKeyboardItIsFrom()
    {
        Backup backup = Backup.Parse(Read(_keyboard).ToJson());
        Assert.Equal(Model, backup.Model);
        Assert.Contains("1b1c:2b0e", backup.ToJson());
        Assert.Empty(backup.Problems);
        Assert.All(ProfileReader.ReadAll(backup.Files, backup.Model).SkipLast(1), entry => Assert.Empty(entry.Profile!.UnknownParts));
    }

    /// <summary>The files for the dial and the screen stay where they are, with what they hold.</summary>
    [Fact]
    public void SavingKeepsTheDialAndTheScreen()
    {
        Dictionary<ushort, byte[]> before = _keyboard.Files.ToDictionary(file => file.Key, file => file.Value.ToArray());
        StoredProfile old = Profile(_keyboard);
        StoredProfile wanted = ProfileEditor.Apply(old, Document("\"name\":\"A longer name than before\",\"remap\":{\"Num 5\":\"Z\"},\"pressDistance\":{\"default\":1.5}"));

        SaveResult result = Saver(_keyboard).Save(Café, old, wanted);

        Assert.Equal((SaveOutcome.Saved, null), (result.Outcome, result.Problem));
        byte[] profile = _keyboard.Files[Café];
        int end = 33 + "A longer name than before".Length;
        Assert.Equal((Café + 30, Café + 31), (BitConverter.ToUInt16(profile, 18), BitConverter.ToUInt16(profile, end + 6)));
        Assert.All((int[])[30, 31, 32], i => Assert.Equal(before[(ushort)(Café + i)], _keyboard.Files[(ushort)(Café + i)]));
        Assert.Equal(before[28000], _keyboard.Files[28000]);
        Assert.Equal(before[15], _keyboard.Files[15]);
        Assert.Empty(Profile(_keyboard).DifferencesFrom(wanted));
        Assert.DoesNotContain(_keyboard.Files, file => file.Value.Length > 4096);
    }

    [Theory]
    [InlineData("\"pressDistance\":{\"keys\":{\"G1\":1.0}}")]
    [InlineData("\"rapidTrigger\":{\"G1\":{\"press\":0.3,\"release\":0.3}}")]
    [InlineData("\"flashTap\":{\"on\":true,\"keys\":[\"G1\",\"D\"],\"mode\":\"last\",\"colour\":\"#ffffff\"}")]
    [InlineData("\"name\":\"1234567890123456789012345678901234\"")] // 34 bytes
    public void WhatTheKeyboardCannotDoIsRefused(string change)
    {
        string name = Keys.Label(G1);
        Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(Profile(_keyboard), Document(change.Replace("G1", name, StringComparison.Ordinal))));
    }

    [Fact]
    public void KeysWithoutDistancesCanStillSendAndLight()
    {
        StoredProfile old = Profile(_keyboard);
        string name = Keys.Label(G1);
        StoredProfile wanted = ProfileEditor.Apply(old, Document($"\"remap\":{{\"{name}\":\"A\"}},\"lighting\":{{\"keys\":{{\"{name}\":\"#ff0000\"}}}}"));
        Assert.True(Saver(_keyboard).Save(Café, old, wanted).IsSaved);
        Assert.Equal("A", Profile(_keyboard).Document.Remap![name]);
        Assert.Equal("#ff0000", Profile(_keyboard).Document.Lighting!.Keys![name]);
    }

    /// <summary>The lights for Caps Lock, Scroll Lock and Rapid Trigger have settings that only the keyboard itself changes, or none.</summary>
    [Fact]
    public void OnlyTheWinLockLightCanBeSwitched()
    {
        StoredSettings stored = Settings(_keyboard);
        Assert.Equal(new IndicatorLights(true, null, null, null), stored.Board!.Lights);
        Assert.Throws<InvalidDataException>(() => SettingsPlan.Make(stored, stored.Board with { Lights = new IndicatorLights(true, true, null, null) }, null));
        BoardSettings wanted = stored.Board with { Brightness = 40, Lights = new IndicatorLights(false, null, null, null) };
        SettingsResult result = new SettingsSaver(_keyboard, _folder, () => []) { Wait = _ => { } }.Save(new SettingsApproval(stored, wanted, null));
        Assert.Equal((SettingsOutcome.Saved, null), (result.Outcome, result.Problem));
        Assert.Equal([0x90, 1, 0, 0], _keyboard.Properties[2]);
        Assert.Equal([0, 0, 0, 0], _keyboard.Properties[99]);
    }

    /// <summary>A backup or a mark of one kind of keyboard must never be taken for one of the other. Both number their profiles in the same way.</summary>
    [Fact]
    public void TheKeyboardsKeepTheirBackupsApart()
    {
        SimulatedKeyboard clipper = SimulatedKeyboard.WithSampleProfiles();
        Assert.True(SaveName(clipper, "One").IsSaved);
        Assert.True(BackupStore.HasFull(_folder, KeyboardModel.Clipper));
        Assert.False(BackupStore.HasFull(_folder, Model));

        Assert.True(SaveName(_keyboard, "Two").IsSaved);
        Assert.True(BackupStore.HasFull(_folder, Model)); // the first save to it made a complete one

        UnfinishedSaves unfinished = Saver(clipper).Unfinished;
        unfinished.Mark(new UnfinishedSave(Café, "vanguard.json", DateTimeOffset.UnixEpoch), Model);
        Assert.Null(unfinished.Find(Café, KeyboardModel.Clipper));
        unfinished.Mark(new UnfinishedSave(Café, "clipper.json", DateTimeOffset.UnixEpoch), KeyboardModel.Clipper);
        unfinished.Clear(Café, KeyboardModel.Clipper);
        Assert.Equal("vanguard.json", unfinished.Find(Café, Model)?.BackupPath);
        Assert.Single(unfinished.NeededBackups()!);
    }

    [Fact]
    public void AChangeForTheOtherKeyboardIsNeverSaved()
    {
        SimulatedKeyboard clipper = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile old = Profile(clipper);
        StoredProfile wanted = ProfileEditor.Apply(old, Document("\"name\":\"Swapped\""));
        int count = _keyboard.Requests.Count;
        SaveResult result = Saver(_keyboard).Save(new SaveApproval(Café, _keyboard.Files[Café], old, wanted));
        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.DoesNotContain(_keyboard.Requests.Skip(count), request => request[3] is Command.BeginWrite or Command.Create or Command.Delete);
    }

    [Fact]
    public void AnotherFirmwareIsNotSavedTo()
    {
        _keyboard.Properties[19] = [2, 8, 172, 0];
        SaveResult result = SaveName(_keyboard, "New");
        Assert.Equal(SaveOutcome.NothingWritten, result.Outcome);
        Assert.Contains("2.8.171", result.Problem);
        Assert.Contains("nobody", UntriedChanges.OfModel(Model), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(UntriedChanges.OfModel(KeyboardModel.Clipper));
    }

    /// <summary>Its storage gives a file that fills its blocks exactly one more.</summary>
    [Theory]
    [InlineData(0, 1, 1)]
    [InlineData(4095, 1, 1)]
    [InlineData(4096, 1, 2)]
    public void BlocksAreCountedAsEachKeyboardDoes(int length, int clipper, int vanguard) =>
        Assert.Equal((clipper, vanguard), (SavePrecautions.BlocksFor(length, KeyboardModel.Clipper), SavePrecautions.BlocksFor(length, Model)));

    [Fact]
    public void ProfilesCanBeCopiedButNotSwitchedForProgramsOnARealOne()
    {
        byte[] list = _keyboard.Files[15];
        ListResult made = Lists(_keyboard).Save(new ListApproval(ProfileListChange.Create(list, NewProfiles.Copy(Profile(_keyboard), "Copy"))));
        Assert.Equal((ListOutcome.Done, null), (made.Outcome, made.Problem));
        Assert.Equal(4, FileReferences.ProfileIds(_keyboard.Files[15]).Count);

        list = _keyboard.Files[15];
        ListResult refused = Lists(new NotSimulated(_keyboard)).Save(new ListApproval(ProfileListChange.UseForGame(list, 28100)));
        Assert.Equal(ListOutcome.NotChanged, refused.Outcome);
        Assert.Contains("nobody has tried", refused.Problem);
        Assert.Equal(ListOutcome.Done, Lists(new NotSimulated(_keyboard)).Save(new ListApproval(ProfileListChange.Use(list, 28100))).Outcome);
    }

    /// <summary>The same words as for the Clipper, and nothing that isn't known about the Vanguard.</summary>
    [Fact]
    public void CorsairsOwnProfileFilesAreRefused()
    {
        StoredProfile profile = Profile(_keyboard);
        Assert.Contains("can't be used", Assert.Throws<InvalidDataException>(() => CorsairProfile.Write(profile, Model.Firmware)).Message);
    }

    [Fact]
    public void TheFnFunctionsThatAreKnownAreNamed()
    {
        Assert.Equal("Pause", Model.Fn.BuiltIn(19)!.Caption);
        Assert.True(Model.Fn.IsFixed(108));
        Assert.False(Model.Fn.IsFixed(Q));
        Assert.Null(Model.Fn.BuiltIn(Num5));
    }

    private static ProfileDocument Document(string change) => ProfileDocument.Parse($"{{\"format\":\"clipper-profile\",\"version\":1,{change}}}");

    private static Backup Read(SimulatedKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return BackupReader.ReadInUse(session);
    }

    private static StoredProfile Profile(SimulatedKeyboard keyboard) => StoredProfile.ReadAll(keyboard.Files, keyboard.Model.Iso)[1].Profile!;

    private static StoredSettings Settings(SimulatedKeyboard keyboard) => StoredSettings.Read(keyboard.Properties, keyboard.Files, keyboard.Model);

    private SaveResult SaveName(SimulatedKeyboard keyboard, string name)
    {
        StoredProfile old = Profile(keyboard);
        return Saver(keyboard).Save(Café, old, ProfileEditor.Apply(old, Document($"\"name\":\"{name}\"")));
    }

    private ProfileSaver Saver(KeyboardConnector keyboard) => new(keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } };

    private ProfileListSaver Lists(KeyboardConnector keyboard) => new(keyboard, _folder, new UnfinishedSaves(Path.Combine(_folder, "state")), () => []) { Wait = _ => { } };
}
