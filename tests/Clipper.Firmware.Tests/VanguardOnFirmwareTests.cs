using Clipper.Core;
using Clipper.Core.Tests;
using Clipper.Formats;
using Xunit.Abstractions;

namespace Clipper.Firmware.Tests;

/// <summary>
/// The app's own reading and saving, done to a Vanguard Pro 96's firmware in an emulator. Saving to this model is only allowed because these pass. They
/// say nothing about its real storage chip, USB and timing.
/// </summary>
public sealed class VanguardOnFirmwareTests(ITestOutputHelper output) : IDisposable
{
    private const int Q = 20, W = 26, A = 4, D = 7, Z = 29, J = 13, Caps = 57, Fn = 122;
    private static readonly KeyboardModel Model = KeyboardModel.VanguardPro96;
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    /// <summary>Changes, the layers they need, and what a key sends afterwards (its code on the keyboard, and what the computer gets, or 0 for nothing).</summary>
    public static TheoryData<string, int, int, int> Changes => new()
    {
        { """ "lighting":{"keys":{"Q":"#ff0000","W":"#00ff00","E":"#0000ff","R":"#ffffff","T":"#123456"}} """, 5, Q, Q },
        { """ "remap":{"Q":"Z"} """, 1, Q, Z },
        { """ "remap":{"Q":"Nothing"} """, 1, Q, 0 },
        { """ "remap":{"Num 5":"Z"} """, 1, 93, Z },
        { """ "pressDistance":{"default":1.2,"keys":{"A":3.8,"D":0.2}},"rapidTrigger":{"S":{"press":0.1,"release":3.8,"continuous":true}} """, 1, A, A },
        { """ "macros":{"Q":{"steps":["A down","50 ms","A up"]},"Z":{"text":"Hello"}} """, 1, W, W },
        { """ "tapLock":["R Shift"] """, 1, W, W },
        { """ "flashTap":{"on":true,"keys":["A","D"],"mode":"last","colour":"#00a0ff"} """, 1, Q, Q },
        { """ "name":"VANGUARD PRO 96 Default Profile 2" """, 1, Q, Q }, // 33 bytes, the longest
        { """ "name":"X" """, 1, Q, Q },
    };

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [VanguardFact]
    public void AFactoryKeyboardIsUnderstoodCompletely()
    {
        using var keyboard = new VanguardKeyboard();
        Backup backup = Read(keyboard);
        Assert.Empty(backup.Problems);
        Assert.Equal(Model, backup.Model);
        StoredProfile profile = Assert.Single(StoredProfile.ReadAll(backup.Files, Model.Ansi)).Profile!;
        Assert.Empty(ProfileEditor.Apply(profile, profile.Document).DifferencesFrom(profile));
        Assert.Empty(Assert.Single(ProfileReader.ReadAll(backup.Files, Model)).Profile!.UnknownParts);
        AssertHealthy(keyboard, layers: 1);
    }

    [VanguardFact]
    public void ACompleteBackupHasNoProblems()
    {
        using var keyboard = new VanguardKeyboard();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        Backup backup = BackupReader.Read(session);
        Assert.Empty(backup.Problems);
        Assert.Equal(Model.KnownProperties.Order(), backup.Properties.Keys.Order());
        Assert.Equal(backup.ToJson(), Backup.Parse(backup.ToJson()).ToJson());
    }

    [VanguardTheory]
    [MemberData(nameof(Changes))]
    public void ASavedProfileRuns(string change, int layers, int key, int sends)
    {
        using var keyboard = new VanguardKeyboard();
        (StoredProfile old, StoredProfile wanted) = Save(keyboard, change);
        AssertHealthy(keyboard, layers);
        Assert.Equal(sends == 0 ? [] : [("down", sends)], keyboard.Emulator.Press(key));
        keyboard.Emulator.Release(key);

        // And back again.
        StoredProfile stored = Profile(Read(keyboard));
        Assert.Empty(stored.DifferencesFrom(wanted));
        AssertSaved(Saver(keyboard).Save(stored.Id(Read(keyboard)), stored, ProfileEditor.Apply(stored, old.Document)));
        AssertHealthy(keyboard, layers: 1);
    }

    [VanguardFact]
    public void EveryKeyCanGetAnotherKeyAndAColour()
    {
        using var keyboard = new VanguardKeyboard();
        byte[] keys = [.. Model.Ansi.Keys.Where(key => !Model.KeysWithoutActions.Contains(key))];
        string remap = string.Join(",", keys.Select((key, i) => $"{Json(key)}:\"{(char)('A' + (i % 26))}\""));
        string colours = string.Join(",", Model.Ansi.Keys.Select(key => $"{Json(key)}:\"#ffffff\""));
        Save(keyboard, $"\"remap\":{{{remap}}},\"lighting\":{{\"keys\":{{{colours}}}}}");
        AssertHealthy(keyboard, layers: 1);
        for (int i = 0; i < keys.Length; i++)
        {
            (string what, int usage) = keyboard.Emulator.Press(keys[i]).FirstOrDefault(("nothing", 0));
            Assert.Equal((Keys.Label(keys[i]), "down", A + (i % 26)), (Keys.Label(keys[i]), what, usage));
            keyboard.Emulator.Release(keys[i]);
        }

        keyboard.Emulator.Draw(3);
        Assert.All(Model.Ansi.Keys, key => Assert.True(keyboard.Emulator.Light(key) != 0, Keys.Label(key)));
    }

    [VanguardTheory]
    [InlineData("A", A)] // does nothing with Fn from the factory
    [InlineData("P", 19)] // Pause from the factory
    public void AnActionWithFnIsSent(string name, int key)
    {
        using var keyboard = new VanguardKeyboard();
        Save(keyboard, $"\"remap\":{{\"Fn+{name}\":\"Z\"}}");
        AssertHealthy(keyboard, layers: 1);
        Assert.Equal([("down", key)], keyboard.Emulator.Press(key)); // as before without Fn
        keyboard.Emulator.Release(key);
        keyboard.Emulator.Press(Fn);
        Assert.Equal([("down", Z)], keyboard.Emulator.Press(key));
    }

    [VanguardFact]
    public void HoldingAndTappingSendDifferentKeys()
    {
        using var keyboard = new VanguardKeyboard();
        Save(keyboard, """ "tapHold":{"Caps":{"tap":"Esc","hold":"Z","holdMs":180}} """);
        AssertHealthy(keyboard, layers: 1);
        VanguardEmulator emulator = keyboard.Emulator;
        emulator.Press(Caps, 50);
        Assert.Contains(("down", 41), emulator.Release(Caps, 50));
        Assert.Equal([("down", Z)], emulator.Press(Caps, 300));
        Assert.Contains(("up", Z), emulator.Release(Caps, 50));
    }

    [VanguardFact]
    public void TheLastKeyOfAFlashTapPairWins()
    {
        using var keyboard = new VanguardKeyboard();
        Save(keyboard, """ "flashTap":{"on":true,"keys":["A","D"],"mode":"last","colour":"#00a0ff"} """);
        VanguardEmulator emulator = keyboard.Emulator;
        Assert.Equal([("down", A)], emulator.Press(A));
        Assert.Equal([("down", D), ("up", A)], emulator.Press(D).Order().ToArray());
        Assert.Equal([("down", A), ("up", D)], emulator.Release(D).Order().ToArray());
    }

    [VanguardTheory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(16, true)]
    public void AMacroPlaysOnceOrRepeatsWhileTheKeyIsHeld(int blocks, bool isWhileHeld)
    {
        using var keyboard = new VanguardKeyboard();
        string[] steps = [.. Enumerable.Range(0, blocks - 1).SelectMany(i => (string[])[$"{3 + (i % 2)} down", "5 ms", $"{3 + (i % 2)} up", "5 ms"]), "5 down", "20 ms", "5 up"];
        Save(keyboard, $"\"macros\":{{\"J\":{{\"steps\":[{string.Join(",", steps.Select(step => $"\"{step}\""))}],\"whileHeld\":{(isWhileHeld ? "true" : "false")}}}}}");
        AssertHealthy(keyboard, layers: 1);

        int[] round = [.. Enumerable.Range(0, blocks - 1).Select(i => 32 + (i % 2)), 34];
        int[] sent = [.. keyboard.Emulator.Press(J, (blocks * 60) + 60).Where(report => report.What == "down").Select(report => report.Usage)];
        Assert.True(isWhileHeld ? sent.Length >= 2 * blocks : sent.Length == blocks, $"{sent.Length} presses");
        Assert.All(sent.Select((usage, i) => (usage, i)), press => Assert.Equal(round[press.i % blocks], press.usage));

        // Nothing may stay down or come later.
        keyboard.Emulator.Release(J, 100);
        Assert.DoesNotContain(keyboard.Emulator.Play(200), report => report.What == "down");
    }

    [VanguardFact]
    public void TheLongestTextAndMacroAreStoredAndTyped()
    {
        using var keyboard = new VanguardKeyboard();
        string text = string.Concat(Enumerable.Repeat("abcde ABCDE123456789", 10));
        string steps = string.Join(",", Enumerable.Range(0, 133).Select(i => $"\"{(char)('A' + (i % 26))} down\",\"1 ms\",\"{(char)('A' + (i % 26))} up\""));
        Save(keyboard, $"\"macros\":{{\"Z\":{{\"text\":\"{text}\"}},\"J\":{{\"steps\":[{steps}]}}}}");
        AssertHealthy(keyboard, layers: 1);
        Assert.Equal(200, keyboard.Emulator.Press(Z, 1500).Count(report => report.What == "down" && report.Usage < 224));
        keyboard.Emulator.Release(Z);
        Assert.Equal(133, keyboard.Emulator.Press(J, 1000).Count(report => report.What == "down"));
    }

    [VanguardFact]
    public void ADeepPressSendsItsOwnKey()
    {
        using var keyboard = new VanguardKeyboard();
        Save(keyboard, """ "multiAction":{"W":{"deepAt":3.0,"actions":[{"key":"W","when":"press to release"},{"key":"L Shift","when":"deep press"}]}} """);
        AssertHealthy(keyboard, layers: 1);
        Assert.Contains(("down", W), keyboard.Emulator.Press(W));
    }

    [VanguardFact]
    public void EveryAnimatedEffectIsShown()
    {
        using var keyboard = new VanguardKeyboard();
        StoredProfile profile = Profile(Read(keyboard));
        ushort id = profile.Id(Read(keyboard));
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
                    AssertHealthy(keyboard, layers: 1, frames: 20);
                    profile = Profile(Read(keyboard));
                }
            }
        }
    }

    [VanguardFact]
    public void SettingsAreSaved()
    {
        using var keyboard = new VanguardKeyboard();
        Backup backup = Read(keyboard);
        var edits = new SettingsEdits(StoredSettings.Read(backup.Properties, backup.Files, backup.Model));
        edits.Change((BoardSettings board) => board with { Brightness = 40, WinLock = true });
        edits.Change((GameMode game) => game with { WinLock = false, FlashTap = new GameFlashTap(true, ["Q", "E"], "first", "#010203") });
        Assert.NotNull(edits.Game);
        SettingsResult result = new SettingsSaver(keyboard, _folder, () => []) { Wait = _ => { } }.Save(new SettingsApproval(edits.Original, edits.Board, edits.Game));
        Assert.Equal((SettingsOutcome.Saved, null), (result.Outcome, result.Problem));
        backup = Read(keyboard);
        var after = StoredSettings.Read(backup.Properties, backup.Files, backup.Model);
        Assert.Equal(edits.Board!.ToJson(), after.Board!.ToJson());
        Assert.Equal(edits.Game!.ToJson(), after.Game!.ToJson());
    }

    /// <summary>Five profiles, told apart by what Q sends. Then they are used, moved and deleted.</summary>
    [VanguardFact]
    public void ProfilesAreCreatedUsedMovedAndDeleted()
    {
        using var keyboard = new VanguardKeyboard();
        StoredProfile first = Profile(Read(keyboard));
        for (int i = 1; i < 5; i++)
        {
            string letter = ((char)('A' + i)).ToString();
            StoredProfile made = ProfileEditor.Apply(NewProfiles.Copy(first, $"Copy {i}"), Document($"\"remap\":{{\"Q\":\"{letter}\"}}"));
            Change(keyboard, ProfileListChange.Create(List(), made));
        }

        ushort[] ids = [.. FileReferences.ProfileIds(List())];
        Assert.Equal(5, ids.Length);
        for (int i = 4; i >= 0; i--)
        {
            Change(keyboard, ProfileListChange.Use(List(), ids[i]));
            AssertUses(i, i == 0 ? Q : A + i);
        }

        Change(keyboard, ProfileListChange.Use(List(), ids[2]));
        Change(keyboard, ProfileListChange.Move(List(), ids[2], 0));
        AssertUses(0, A + 2);
        Change(keyboard, ProfileListChange.Move(List(), ids[2], 4));
        AssertUses(4, A + 2);
        Change(keyboard, ProfileListChange.Use(List(), ids[0]));
        AssertUses(0, Q);
        byte[] list = List();
        Change(keyboard, ProfileListChange.Delete(list, ids[2], Read(keyboard).Files[ids[2]]));
        Assert.Equal([ids[0], ids[1], ids[3], ids[4]], FileReferences.ProfileIds(List()));
        AssertUses(0, Q);

        byte[] List() => Read(keyboard).Files[15];

        void AssertUses(int position, int sends)
        {
            Assert.Equal(position, KeyboardInfo.ReadActiveProfile(keyboard));
            Assert.Equal([("down", sends)], keyboard.Emulator.Press(Q));
            keyboard.Emulator.Release(Q);
        }
    }

    /// <summary>
    /// The power goes away at every step of a save, halfway through that step. The keyboard must start, and the app must be able to put back the old
    /// version from its backup.
    /// </summary>
    [VanguardTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ASaveThatIsCutOffCanBePutRight(int part)
    {
        const string Change = """ "name":"Cut off","remap":{"Q":"Z"},"lighting":{"keys":{"Q":"#ff0000","W":"#00ff00"}},"rapidTrigger":{"S":{"press":0.5,"release":0.5}} """;
        int steps;
        using (var whole = new VanguardKeyboard())
        {
            int before = whole.Emulator.StorageSteps;
            Save(whole, Change);
            whole.Emulator.Replug();
            steps = whole.Emulator.StorageSteps - before;
        }

        Assert.InRange(steps, 20, 1000);
        int lost = 0, old = 0, changed = 0;
        for (int step = 1 + part; step <= steps; step += 4)
        {
            using var keyboard = new VanguardKeyboard();
            Backup before = Read(keyboard);
            StoredProfile original = Profile(before), wanted = ProfileEditor.Apply(original, Document(Change));
            ushort id = original.Id(before);
            string folder = Path.Combine(_folder, $"{step}");
            keyboard.Emulator.CutPowerAfter(step);
            Saver(keyboard, folder).Save(id, original, wanted);
            keyboard.Emulator.Replug();
            keyboard.Emulator.TakeWarnings();

            // It starts, and nothing else was touched.
            Backup after = Read(keyboard);
            Assert.Equal(before.Files[15], after.Files[15]);
            Assert.Equal(before.Files[72], after.Files[72]);
            StoredProfile? stored = StoredProfile.ReadAll(after.Files, Model.Ansi).Single().Profile;
            bool isOld = stored?.DifferencesFrom(original).Count == 0, isNew = stored?.DifferencesFrom(wanted).Count == 0;
            (lost, old, changed) = (lost + (isOld || isNew ? 0 : 1), old + (isOld ? 1 : 0), changed + (isNew ? 1 : 0));
            if (isOld)
            {
                continue;
            }

            // The backup that the app remembers has the old version. Put it back, the way the app does.
            UnfinishedSave? unfinished = new UnfinishedSaves(Path.Combine(folder, "state")).Find(id, Model);
            string path = unfinished?.BackupPath ?? Directory.GetFiles(folder, "before-save-*.json").Order().First();
            StoredProfile kept = Profile(Backup.Parse(File.ReadAllText(path)));
            byte[] raw = after.Files.TryGetValue(id, out byte[]? bytes) ? bytes : [];
            SaveResult result = Saver(keyboard, folder).Save(new SaveApproval(id, raw, stored, kept, isFreezeAccepted: stored is null));
            Assert.True(result.IsSaved, $"Step {step}: {result.Problem}");
            Assert.Empty(Profile(Read(keyboard)).DifferencesFrom(original));

            // Cut off while it writes its table of files, the firmware writes the next one over that half. What it reads afterwards is right.
            keyboard.Emulator.TakeWarnings();
            AssertHealthy(keyboard, layers: 1);
            Assert.Empty(Profile(Read(keyboard)).DifferencesFrom(original));
        }

        output.WriteLine($"{steps} steps. Of those tried: {old} left the old profile, {changed} the new one, {lost} neither.");
    }

    [VanguardFact]
    public void ManySavesInARowLeaveNothingBehind()
    {
        using var keyboard = new VanguardKeyboard();
        Save(keyboard, """ "remap":{"Q":"Z"} """);
        uint free = Free();
        for (int i = 0; i < 25; i++)
        {
            Save(keyboard, $"\"remap\":{{\"Q\":\"{(i % 2 == 0 ? "X" : "Z")}\"}}");
        }

        Assert.Equal(free, Free());
        AssertHealthy(keyboard, layers: 1);

        uint Free() => BitConverter.ToUInt32(Read(keyboard).Properties[62]);
    }

    private static string Json(byte key) => System.Text.Json.JsonSerializer.Serialize(Keys.Label(key));

    private static ProfileDocument Document(string change) => ProfileDocument.Parse($"{{\"format\":\"clipper-profile\",\"version\":1,{change}}}");

    private (StoredProfile Old, StoredProfile Wanted) Save(VanguardKeyboard keyboard, string change)
    {
        Backup before = Read(keyboard);
        StoredProfile old = Profile(before), wanted = ProfileEditor.Apply(old, Document(change));
        Assert.NotEmpty(wanted.DifferencesFrom(old));
        AssertSaved(Saver(keyboard).Save(old.Id(before), old, wanted));
        Assert.Empty(Profile(Read(keyboard)).DifferencesFrom(wanted));
        return (old, wanted);
    }

    private static void AssertSaved(SaveResult result) => Assert.Equal((SaveOutcome.Saved, null, false), (result.Outcome, result.Problem, result.IsModeUncertain));

    private void Change(VanguardKeyboard keyboard, ProfileListChange change)
    {
        var saver = new ProfileListSaver(keyboard, _folder, new UnfinishedSaves(Path.Combine(_folder, "state")), () => []) { Wait = _ => { } };
        ListResult result = saver.Save(new ListApproval(change));
        Assert.Equal((ListOutcome.Done, null), (result.Outcome, result.Problem));
        AssertHealthy(keyboard, layers: 1, frames: 5);
    }

    private ProfileSaver Saver(VanguardKeyboard keyboard, string? folder = null) => new(keyboard, folder ?? _folder, Path.Combine(folder ?? _folder, "state"), () => []) { Wait = _ => { } };

    private static Backup Read(VanguardKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return BackupReader.ReadInUse(session);
    }

    private static StoredProfile Profile(Backup backup) => StoredProfile.ReadAll(backup.Files, Model.Ansi)[0].Profile!;

    private static void AssertHealthy(VanguardKeyboard keyboard, int layers, int frames = 30)
    {
        AssertState();
        keyboard.Emulator.Draw(frames);
        keyboard.Emulator.Replug();
        AssertState();
        keyboard.Emulator.Draw(frames);

        void AssertState()
        {
            Assert.Equal(layers, keyboard.Emulator.Layers);
            Assert.Empty(keyboard.Emulator.TakeWarnings());
        }
    }
}

internal static class BackupExtensions
{
    /// <summary>The number of the first profile in the list.</summary>
    public static ushort Id(this StoredProfile _, Backup backup) => FileReferences.ProfileIds(backup.Files[15])[0];
}
