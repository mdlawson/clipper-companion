using Tombo.Core.Tests;
using Tombo.Core;
using Tombo.Formats;
using Tombo.GuidedTest;

namespace Tombo.Firmware.Tests;

/// <summary>The app's own reading and saving, done to the keyboard's firmware in an emulator.</summary>
public sealed class AppOnFirmwareTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;

    /// <summary>Changes, the layers they need, and what a key sends afterwards (its code on the keyboard, and what the computer gets).</summary>
    public static TheoryData<string, int, int, int> Changes => new()
    {
        { """ "lighting":{"keys":{"Q":"#ff0000","W":"#00ff00","E":"#0000ff","R":"#ffffff","T":"#123456"}} """, 5, 20, 20 },
        { """ "remap":{"Q":"Z","Fn+2":"A"} """, 1, 20, 29 },
        { """ "remap":{"Q":"Nothing"} """, 1, 20, 0 },
        { """ "pressDistance":{"default":1.2,"keys":{"A":3.8,"D":0.2}},"rapidTrigger":{"S":{"press":0.1,"release":3.8,"continuous":true}} """, 1, 4, 4 },
        { """ "macros":{"Q":{"steps":["A down","50 ms","A up"]},"Z":{"text":"Hello"}} """, 1, 4, 4 },
        { """ "tapHold":{"Caps":{"tap":"Esc","hold":"L Ctrl","holdMs":180}},"tapLock":["R Shift"] """, 1, 4, 4 },
        { """ "multiAction":{"W":{"deepAt":3.0,"actions":[{"key":"W","when":"press to release"},{"key":"L Shift","when":"deep press"}]}} """, 1, 4, 4 },
        { """ "flashTap":{"on":true,"keys":["A","D"],"mode":"last","colour":"#00a0ff"} """, 1, 20, 20 },
        { """ "name":"Shooters","remap":{"Q":"Z"} """, 1, 20, 29 }, // the end of this name is the number 29554
    };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [FirmwareFact]
    public void AFactoryKeyboardIsUnderstoodCompletely()
    {
        using var keyboard = new FirmwareKeyboard();
        Backup backup = Read(keyboard);
        Assert.Empty(backup.Problems);
        var profiles = StoredProfile.ReadAll(backup.Files, KeyboardModel.Clipper.Iso);
        Assert.Equal(5, profiles.Count);
        Assert.All(profiles, profile => Assert.Empty(ProfileEditor.Apply(profile.Profile!, profile.Profile!.Document).DifferencesFrom(profile.Profile)));
        AssertHealthy(keyboard, layers: 1);
    }

    [FirmwareTheory]
    [MemberData(nameof(Changes))]
    public void ASavedProfileRuns(string change, int layers, int key, int sends)
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort id = FileReferences.ProfileIds(before.Files[15])[0]; // the one in use
        StoredProfile old = Profile(before, id);
        StoredProfile wanted = ProfileEditor.Apply(old, ProfileDocument.Parse($$"""{"format":"tombo-profile","version":1,{{change}}}"""));
        Assert.NotEmpty(wanted.DifferencesFrom(old));

        SaveResult result = Saver(keyboard).Save(id, old, wanted);
        Assert.Equal((SaveOutcome.Saved, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        Assert.Empty(Profile(Read(keyboard), id).DifferencesFrom(wanted));
        AssertHealthy(keyboard, layers);
        Assert.Equal(sends == 0 ? [] : [("down", sends)], keyboard.Emulator.Press(key));

        // And back again.
        StoredProfile stored = Profile(Read(keyboard), id);
        result = Saver(keyboard).Save(id, stored, ProfileEditor.Apply(stored, old.Document));
        Assert.Equal((SaveOutcome.Saved, null), (result.Outcome, result.Problem));
        AssertHealthy(keyboard, layers: 1);
    }

    /// <summary>Everything that a profile can say about a controller, with a key for each of its 25 parts.</summary>
    [FirmwareFact]
    public void ASavedControllerRuns()
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort id = FileReferences.ProfileIds(before.Files[15])[0];
        StoredProfile old = Profile(before, id);
        var edits = new ProfileEdits(old);
        foreach ((int i, string target) in ControllerTargets.Names.Index())
        {
            edits.SetControllerKeys([(byte)(4 + i)], target);
        }

        (int, int)[] points = [.. Enumerable.Range(0, 15).Select(i => (i, i * 2)), (100, 100)]; // the most that fit
        var custom = new ControllerCurve("custom", points);
        edits.SetController(_ => new ControllerSettings(new StickSettings(custom, true, true, 30), new StickSettings(custom), custom, custom));
        StoredProfile wanted = edits.Build();
        SaveResult result = Saver(keyboard).Save(id, old, wanted);
        Assert.Equal((SaveOutcome.Saved, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));
        StoredProfile stored = Profile(Read(keyboard), id);
        Assert.Empty(stored.DifferencesFrom(wanted));
        Assert.Equal(edits.Document.ToJson(), stored.Document.ToJson());
        AssertHealthy(keyboard, layers: 1);

        FirmwareEmulator emulator = keyboard.Emulator;
        Assert.Equal([("down", 4)], emulator.Press(4).Distinct()); // the controller is off, so its keys type. It says so twice, which changes nothing
        Assert.True(emulator.IsDown(4));
        emulator.Release(4);
        Assert.False(emulator.IsDown(4));
        result = Saver(keyboard).Save(id, stored, ProfileEditor.Apply(stored, new ProfileDocument { Remap = [], Controller = ControllerSettings.Standard }));
        Assert.Equal((SaveOutcome.Saved, null), (result.Outcome, result.Problem));
        AssertHealthy(keyboard, layers: 1);
        Assert.Equal(ControllerSettings.Standard, Profile(Read(keyboard), id).Document.Controller);
    }

    /// <summary>The second one repeats in 16 blocks, the most that work. J is 13, 3 is 32, 4 is 33 and 5 is 34.</summary>
    [FirmwareTheory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(16, true)]
    public void AMacroPlaysOnceOrRepeatsWhileTheKeyIsHeld(int blocks, bool isWhileHeld)
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort id = FileReferences.ProfileIds(before.Files[15])[0];
        StoredProfile old = Profile(before, id);
        string[] steps = [.. Enumerable.Range(0, blocks - 1).SelectMany(i => (string[])[$"{3 + (i % 2)} down", "5 ms", $"{3 + (i % 2)} up", "5 ms"]), "5 down", "20 ms", "5 up"];
        ProfileDocument document = old.Document.Copy();
        (document.Macros ??= [])["J"] = new MacroSettings(steps, null, isWhileHeld);
        Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(id, old, ProfileEditor.Apply(old, document)).Outcome);
        AssertHealthy(keyboard, layers: 1);

        FirmwareEmulator emulator = keyboard.Emulator;
        int[] round = [.. Enumerable.Range(0, blocks - 1).Select(i => 32 + (i % 2)), 34];
        emulator.Press(13);
        int[] sent = [.. emulator.Play(blocks * 60).Where(report => report.What == "down").Select(report => report.Usage)];
        Assert.True(isWhileHeld ? sent.Length >= 2 * blocks : sent.Length == blocks, $"{sent.Length} presses");
        Assert.All(sent.Select((usage, i) => (usage, i)), press => Assert.Equal(round[press.i % blocks], press.usage));

        // Let go while the macro holds a key down. Nothing may stay down or come later.
        for (int i = 0; isWhileHeld && !round.Any(emulator.IsDown); i++)
        {
            Assert.True(i < 100);
            emulator.Play(1);
        }

        emulator.Release(13);
        Assert.DoesNotContain(emulator.Play(300), report => report.What == "down");
        Assert.DoesNotContain(round, emulator.IsDown);
    }

    [FirmwareFact]
    public void EveryAnimatedEffectIsShown()
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort id = FileReferences.ProfileIds(before.Files[15])[0];
        StoredProfile profile = Profile(before, id);
        foreach (AnimatedEffect effect in AnimatedEffect.All)
        {
            foreach (int direction in effect.Directions.DefaultIfEmpty())
            {
                foreach (bool isRandom in (bool[])[false, effect.RandomColours is not null])
                {
                    ProfileDocument document = profile.Document.Copy();
                    document.Lighting = new LightingSettings(null, [effect.With(direction: direction, isRandom: isRandom)]);
                    StoredProfile wanted = ProfileEditor.Apply(profile, document);
                    SaveResult result = Saver(keyboard).Save(id, profile, wanted);
                    Assert.True(result.IsSaved || wanted.DifferencesFrom(profile).Count == 0, $"{effect.Name}: {result.Problem}");
                    AssertHealthy(keyboard, layers: 1);
                    profile = Profile(Read(keyboard), id);
                }
            }
        }
    }

    [FirmwareFact]
    public void EffectsOnChosenKeysAreShown()
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort id = FileReferences.ProfileIds(before.Files[15])[0];
        StoredProfile old = Profile(before, id);
        TrySet set = Assert.Single(Sessions.Fifth).Make(old);
        Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(id, old, ProfileEditor.Apply(old, set.Document)).Outcome);
        AssertHealthy(keyboard, layers: 4);
        FirmwareEmulator emulator = keyboard.Emulator;
        int[] Look() => [.. ((int[])[26, 30, 9]).Select(emulator.Light)]; // W with the rainbow, 1 that pulses, F that is still
        int[] first = Look();
        emulator.Draw(frames: 7);
        int[] then = Look();
        Assert.True(first[0] != then[0] && first[1] != then[1] && first[2] == then[2] && first[2] != 0, $"{string.Join(" ", first)} / {string.Join(" ", then)}");
    }

    [FirmwareFact]
    public void SettingsAreSaved()
    {
        using var keyboard = new FirmwareKeyboard();
        SetGameMode(keyboard);
        Backup backup = Read(keyboard);
        var edits = new SettingsEdits(StoredSettings.Read(backup.Properties, backup.Files, backup.Model));
        edits.Change((BoardSettings board) => board with { WinLock = true });
        edits.Change((GameMode game) => game with { WinLock = false, FlashTap = new GameFlashTap(true, ["Q", "E"], "first", "#010203") });
        SettingsResult result = new SettingsSaver(keyboard, _folder, () => []) { Wait = _ => { } }.Save(new SettingsApproval(edits.Original, edits.Board, edits.Game));
        Assert.Equal((SettingsOutcome.Saved, null), (result.Outcome, result.Problem));
        backup = Read(keyboard);
        var after = StoredSettings.Read(backup.Properties, backup.Files, backup.Model);
        Assert.Equal((edits.Board!.ToJson(), edits.Game!.ToJson()), (after.Board!.ToJson(), after.Game!.ToJson()));
        AssertHealthy(keyboard, layers: 1);
    }

    [FirmwareFact]
    public void AProfileIsDeletedAndCreatedAgain()
    {
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        ushort last = FileReferences.ProfileIds(before.Files[15])[^1];
        StoredProfile profile = Profile(before, last);
        Change(keyboard, ProfileListChange.Delete(before.Files[15], last, before.Files[last]));
        Backup without = Read(keyboard);
        Assert.Equal(4, FileReferences.ProfileIds(without.Files[15]).Count);

        Change(keyboard, ProfileListChange.Create(without.Files[15], NewProfiles.Copy(profile, "Copy")));
        Backup after = Read(keyboard);
        Assert.Equal(5, FileReferences.ProfileIds(after.Files[15]).Count);
        Assert.Equal("Copy", Profile(after, FileReferences.ProfileIds(after.Files[15])[^1]).Name);
    }

    /// <summary>Told apart by what Q sends. The firmware loads the profile itself, so this shows more than the simulated keyboard can.</summary>
    [FirmwareFact]
    public void TheChosenProfileRunsAndStaysInUseWhenItMoves()
    {
        const int Q = 20, Z = 29;
        using var keyboard = new FirmwareKeyboard();
        Backup before = Read(keyboard);
        byte[] list = before.Files[15];
        ushort third = FileReferences.ProfileIds(list)[2];
        StoredProfile old = Profile(before, third);
        StoredProfile wanted = ProfileEditor.Apply(old, ProfileDocument.Parse("""{"format":"tombo-profile","version":1,"remap":{"Q":"Z"}}"""));
        Assert.Equal(SaveOutcome.Saved, Saver(keyboard).Save(third, old, wanted).Outcome);
        Assert.Equal([("down", Q)], keyboard.Emulator.Press(Q));

        Change(keyboard, ProfileListChange.Use(list, third));
        AssertUses(2, Z);

        Change(keyboard, ProfileListChange.Move(list, third, 0));
        AssertUses(0, Z);
        list = Read(keyboard).Files[15];
        Assert.Equal(third, FileReferences.ProfileIds(list)[0]);

        Change(keyboard, ProfileListChange.Move(list, third, 4));
        AssertUses(4, Z);
        list = Read(keyboard).Files[15];

        Change(keyboard, ProfileListChange.Move(list, FileReferences.ProfileIds(list)[0], 1)); // not the one in use
        AssertUses(4, Z);
        list = Read(keyboard).Files[15];

        Change(keyboard, ProfileListChange.Use(list, FileReferences.ProfileIds(list)[0]));
        AssertUses(0, Q);

        void AssertUses(int position, int sends)
        {
            Assert.Equal(position, KeyboardInfo.ReadActiveProfile(keyboard));
            Assert.Equal([("down", sends)], keyboard.Emulator.Press(Q));
        }
    }

    /// <summary>A real keyboard comes with these settings. The emulator starts with zeros.</summary>
    internal static void SetGameMode(FirmwareKeyboard keyboard)
    {
        IHidTransport transport = keyboard.Open();
        byte session = Send(0, Command.Session, 1, 1, 2, 3, 4, 0)[9];
        foreach ((byte id, byte high, byte value) in ((byte, byte, byte)[])[(1, 0, 4), (229, 0, 4), (1, 1, 1), (3, 1, 4), (4, 1, 7), (236, 0, 1), (238, 0, 1), (250, 0, 1)])
        {
            Assert.Equal(0, Send(session, Command.Set, id, high, value, 0, 0, 0)[Frame.StatusOffset]);
        }

        Send(session, Command.Session, 2, 0, 0, 0, 0, session);

        byte[] Send(byte number, byte command, params byte[] data)
        {
            transport.Write([0, 1, number, command, .. data, .. new byte[60 - data.Length]]);
            return transport.Read(TimeSpan.Zero)!;
        }
    }

    private void Change(FirmwareKeyboard keyboard, ProfileListChange change)
    {
        var saver = new ProfileListSaver(keyboard, _folder, new UnfinishedSaves(Path.Combine(_folder, "state")), () => []) { Wait = _ => { } };
        ListResult result = saver.Save(new ListApproval(change));
        Assert.Equal((ListOutcome.Done, null), (result.Outcome, result.Problem));
        AssertHealthy(keyboard, layers: 1);
    }

    private ProfileSaver Saver(FirmwareKeyboard keyboard) => new(keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } };

    private static Backup Read(FirmwareKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return BackupReader.ReadInUse(session);
    }

    private static StoredProfile Profile(Backup backup, ushort id) => StoredProfile.ReadAll(backup.Files, KeyboardModel.Clipper.Iso).Single(profile => profile.Id == id).Profile!;

    /// <summary>Everything the firmware can say about a save: right away, while it draws, and after it was unplugged.</summary>
    private static void AssertHealthy(FirmwareKeyboard keyboard, int layers)
    {
        AssertState();
        keyboard.Emulator.Draw(frames: 60);
        keyboard.Emulator.Replug();
        AssertState();
        keyboard.Emulator.Draw(frames: 60);

        void AssertState()
        {
            FirmwareEmulator emulator = keyboard.Emulator;
            Assert.Equal((1, layers, false), (emulator.Mode, emulator.Layers, emulator.IsFileOpen));
            Assert.Empty(emulator.TakeWarnings());
        }
    }
}
