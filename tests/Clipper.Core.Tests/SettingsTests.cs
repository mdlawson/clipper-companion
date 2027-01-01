using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    // What to change, and the writes that follow from docs/formats.md: properties, Game Mode's polling rate, file 72, and the polling rate.
    private static readonly Dictionary<string, (Func<BoardSettings, BoardSettings>? Board, Func<GameMode, GameMode>? Game, string[] Sets, string[] Rate, string? File, string? BoardRate)> Expected = new()
    {
        ["nothing"] = (b => b, g => g, [], [], null, null),
        ["dark"] = (b => b with { Brightness = 0 }, null, ["2: 00000000"], [], null, null),
        ["bright"] = (b => b with { Brightness = 100 }, null, ["2: e8030000"], [], null, null),
        ["Win lock and lights"] = (b => b with { WinLock = true, Lights = new IndicatorLights(false, true, true, false) }, null,
            ["69: 01000000", "99: 00000000", "156: 02000000", "278: 00000000"], [], null, null),
        ["slowest"] = (b => b with { PollingRate = 125 }, null, [], [], null, "1: 01000000"),
        ["fastest"] = (b => b with { PollingRate = 8000 }, null, [], [], null, "1: 07000000"),
        ["game light off"] = (null, g => g with { Light = new GameLight(false, "#12abef", 33) }, ["228: efab1200", "234: 4a010000", "227: 00000000"], [], null, null),
        ["game switches"] = (null, g => g with { WinLock = false, SwitchAnimation = false }, ["235: 00000000", "238: 00000000"], [], null, null),
        ["game FlashTap"] = (null, g => g with { FlashTap = new GameFlashTap(true, ["L Shift", "-"], "first", "#010203") },
            ["256: 01000000", "257: 02000000", "258: 03020100", "259: 6a000000", "260: 2d000000"], [], null, null),
        ["game press off"] = (null, g => g with { PressDistance = g.PressDistance! with { IsOn = false } }, ["250: 00000000"], [], null, null),
        ["game press"] = (null, g => g with { PressDistance = new GamePress(true, 3.8, new GameRapidTrigger(true, 0.1, 3.8, true)) },
            [], [], "6300 01260125 00000000 03260126", null),
        ["game Rapid Trigger off"] = (null, g => g with { PressDistance = new GamePress(true, 0.2, new GameRapidTrigger(false, 1.1, 2.3, false)) },
            ["236: 00000000"], [], "6300 01020101 00000000 00020b17", null),
        ["game rate"] = (null, g => g with { PollingRate = new GameRate(true, 2000) }, [], ["239: 01000000", "229: 05000000"], null, null),
        ["everything"] = (_ => new BoardSettings(50, 4000, true, new IndicatorLights(false, false, true, false)),
            _ => new GameMode(new GameLight(false, "#00ffff", 7), false, false, new GameRate(true, 125), new GamePress(false, 1.2, new GameRapidTrigger(true, 0.4, 0.5, false)),
                new GameFlashTap(true, ["Q", "E"], "neutral", "#808080")),
            ["2: f4010000", "69: 01000000", "99: 00000000", "155: 00000000", "156: 02000000", "278: 00000000", "228: ffff0000", "234: 46000000", "235: 00000000", "238: 00000000",
             "256: 01000000", "257: 00000000", "258: 80808000", "259: 14000000", "260: 08000000", "250: 00000000", "227: 00000000"],
            ["239: 01000000", "229: 01000000"], "6300 010c010b 00000000 010c0405", "1: 06000000"),
    };

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = SimulatedKeyboard.WithSampleProfiles();
    private readonly SettingsEdits _edits;

    public SettingsTests() => _edits = new SettingsEdits(Stored(_keyboard));

    public static TheoryData<string> Cases => [.. Expected.Keys];

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void SettingsAreReadAsDescribed()
    {
        Assert.Equal(new BoardSettings(70, 1000, false, new IndicatorLights(true, true, false, true)).ToJson(), _edits.Board!.ToJson());
        var press = new GamePress(true, 1.5, new GameRapidTrigger(true, 0.3, 0.3, false));
        Assert.Equal(
            new GameMode(new GameLight(true, "#ff0000", 100), true, true, new GameRate(false, 8000), press, new GameFlashTap(false, ["A", "D"], "last", "#00a0ff")).ToJson(),
            _edits.Game!.ToJson());
        Assert.False(_edits.IsChanged);
        Assert.True(_edits.Plan().IsEmpty);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ChangesBecomeTheDescribedWrites(string name)
    {
        var expected = Expected[name];
        _edits.Change(expected.Board ?? (board => board));
        _edits.Change(expected.Game ?? (game => game));
        SettingsPlan plan = _edits.Plan();
        Assert.Equal(expected.Sets, plan.Properties.Select(Text));
        Assert.Equal(expected.Rate, plan.GameRate.Select(Text));
        Assert.Equal(expected.File?.Replace(" ", "", StringComparison.Ordinal), plan.GameFile is null ? null : Convert.ToHexStringLower(plan.GameFile));
        Assert.Equal(expected.BoardRate, plan.BoardRate is null ? null : Text(plan.BoardRate));
        Assert.Equal(!plan.IsEmpty, _edits.Changes().Count > 0);

        SettingsResult result = Save(_keyboard);
        if (plan.IsEmpty)
        {
            Assert.Equal(SettingsOutcome.NothingWritten, result.Outcome);
            return;
        }

        Assert.Equal((SettingsOutcome.Saved, null, false, plan.BoardRate is not null), (result.Outcome, result.Problem, result.IsModeUncertain, result.MayRestart));
        var after = new SettingsEdits(Stored(_keyboard));
        Assert.Equal((_edits.Board!.ToJson(), _edits.Game!.ToJson()), (after.Board!.ToJson(), after.Game!.ToJson()));
        Assert.Equal([1, 0, 0, 0], _keyboard.Properties[3]);
        Assert.Null(_keyboard.ActiveSession);
        Assert.False(_keyboard.IsFileStuck);
    }

    /// <summary>Only the depth where Rapid Trigger starts may differ from what the app writes, and only in a file to put back.</summary>
    [Fact]
    public void AGameFileIsPutBackExactly()
    {
        StoredSettings stored = Stored(_keyboard);
        GameMode wanted = stored.Game! with { PressDistance = new GamePress(true, 2, new GameRapidTrigger(true, 0.3, 0.3, false)) };
        Assert.Equal("6300011401130000000001140303", Convert.ToHexStringLower(SettingsPlan.Make(stored, null, wanted).GameFile!));
        Assert.Equal("63000114011300000000010a0303", Convert.ToHexStringLower(Plan("63000114011300000000010a0303").GameFile!));
        Assert.Null(SettingsPlan.Make(stored, null, stored.Game, stored.GameFile).GameFile);

        foreach (string file in (string[])
        [
            "63000115011400000000010a0303", // another distance than what is shown
            "63000114011300000000000a0303", // Rapid Trigger off
            "6300011401130000000001010303", // starts too early
            "6300011401130000000001270303", // starts too late
            "63000114011300010000010a0303", // another second pair
            "63000114011300000000010a03", "63000114011300000000010a030300", "",
        ])
        {
            Assert.Throws<InvalidDataException>(() => Plan(file));
        }

        SettingsPlan Plan(string file) => SettingsPlan.Make(stored, null, wanted, Convert.FromHexString(file));
    }

    [Fact]
    public void ImpossibleSettingsAreRefused()
    {
        string before = _edits.Board!.ToJson() + _edits.Game!.ToJson();
        foreach (Func<BoardSettings, BoardSettings> change in (Func<BoardSettings, BoardSettings>[])
            [b => b with { Brightness = 45 }, b => b with { Brightness = 110 }, b => b with { Brightness = -10 }, b => b with { PollingRate = 999 }])
        {
            Assert.Throws<InvalidDataException>(() => _edits.Change(change));
        }

        foreach (Func<GameMode, GameMode> change in (Func<GameMode, GameMode>[])
        [
            g => g with { Light = g.Light! with { Colour = "red" } },
            g => g with { Light = g.Light! with { Brightness = 101 } },
            g => g with { Light = g.Light! with { Brightness = double.NaN } },
            g => g with { PressDistance = g.PressDistance! with { Millimetres = 0.1 } },
            g => g with { PressDistance = g.PressDistance! with { Millimetres = 3.9 } },
            g => g with { PressDistance = g.PressDistance! with { Millimetres = 1.25 } },
            g => g with { PressDistance = g.PressDistance! with { RapidTrigger = new(true, 0, 1) } },
            g => g with { FlashTap = g.FlashTap! with { Keys = ["A", "A"] } },
            g => g with { FlashTap = g.FlashTap! with { Keys = ["A", "Fn"] } },
            g => g with { FlashTap = g.FlashTap! with { Keys = ["A"] } },
            g => g with { FlashTap = g.FlashTap! with { Mode = "both" } },
            g => g with { PollingRate = new(true, 1) },
        ])
        {
            Assert.Throws<InvalidDataException>(() => _edits.Change(change));
        }

        foreach (string file in (string[])["{", "[]", "{}", """{"format":"clipper-profile","version":1}""", """{"format":"clipper-keyboard","version":2}""",
            """{"format":"clipper-keyboard","version":1,"mode":2}""", """{"format":"clipper-keyboard","version":1,"brightness":"70"}""", """{"format":"clipper-game-mode","version":1,"light":{"on":true}}"""])
        {
            Assert.Throws<InvalidDataException>(() => _edits.Open(file));
        }

        Assert.Equal(before, _edits.Board.ToJson() + _edits.Game.ToJson());
    }

    [Fact]
    public void AFileChangesOnlyWhatItSays()
    {
        _edits.Open("""{"format":"clipper-keyboard","version":1,"lights":{"scrollLock":true}}""");
        Assert.Equal(["Scroll Lock light: on"], _edits.Changes().Select(change => $"{change.Name}: {change.Value}"));
        _edits.Discard();
        Assert.False(_edits.IsChanged);
    }

    [Fact]
    public void ChangesAreCarriedOverToWhatWasReadAgain()
    {
        _edits.Change((BoardSettings b) => b with { Brightness = 100 });
        _edits.Change((GameMode g) => g with { Light = g.Light! with { IsOn = false } });
        _keyboard.Properties[2] = [100, 0, 0, 0];
        _keyboard.Properties[69] = [1, 0, 0, 0]; // Win lock was turned on with the keyboard
        _keyboard.Properties[234] = [100, 0, 0, 0];
        var again = new SettingsEdits(Stored(_keyboard));
        again.TakeChangesFrom(_edits);
        Assert.Equal((100, true, false, 10), (again.Board!.Brightness, again.Board.WinLock, again.Game!.Light!.IsOn, again.Game.Light.Brightness));
        Assert.Equal(["Brightness: 100 %", "Game Mode light: off"], again.Changes().Select(change => $"{change.Name}: {change.Value}"));
    }

    [Fact]
    public void WhatIsNotUnderstoodCantBeChanged()
    {
        _keyboard.Properties[1] = [9, 0, 0, 0];
        _keyboard.Properties[229] = [0, 0, 0, 0];
        _keyboard.Properties[257] = [7, 0, 0, 0];
        _keyboard.Files[72] = [0x30, 0, 0];
        var edits = new SettingsEdits(Stored(_keyboard));
        Assert.Null(edits.Board!.PollingRate);
        Assert.Equal((null, null, null), (edits.Game!.PollingRate, edits.Game.PressDistance, edits.Game.FlashTap));
        edits.Change((BoardSettings b) => b with { Brightness = 10 });
        edits.Change((GameMode g) => g with { WinLock = false });
        Assert.Equal((2, null, 0), (edits.Plan().Properties.Count, edits.Plan().BoardRate, edits.Plan().GameRate.Count)); // the unknown values stay
        Assert.Throws<InvalidDataException>(() => edits.Change((GameMode g) => g with { PressDistance = _edits.Game!.PressDistance }));

        _keyboard.Properties.Remove(278);
        _keyboard.Properties.Remove(260);
        Assert.Equal((null, null), (Stored(_keyboard).Board, Stored(_keyboard).Game));
    }

    [Fact]
    public void GameModeHasToBeOffForItsPollingRate()
    {
        _keyboard.Properties[225] = [1, 0, 0, 0];
        var edits = new SettingsEdits(Stored(_keyboard));
        edits.Change((GameMode g) => g with { PollingRate = new(true, 8000) });
        Assert.Throws<InvalidDataException>(edits.Plan);
        edits.Discard();
        edits.Change((GameMode g) => g with { WinLock = false });
        Assert.False(edits.Plan().IsEmpty);
    }

    [Fact]
    public void ARealKeyboardGetsNoSettingsWithoutAChange()
    {
        var real = new NotSimulated(_keyboard);
        SettingsResult result = Save(real);
        Assert.Equal((SettingsOutcome.NothingWritten, "There is nothing to save.", 0), (result.Outcome, result.Problem, real.TimesOpened));

        // Even if that check were gone, no connection to a real keyboard can write settings then.
        Assert.Throws<CommandNotAllowedException>(() => WriteSession.StartForSettings(real, Approval()));
        Assert.Equal((1, 0), (real.TimesOpened, real.Requests));
    }

    /// <summary>Every kind of setting is allowed on a real keyboard since 29 December 2026.</summary>
    [Fact]
    public void ARealKeyboardGetsTheSettingsTheOwnerAgreedTo()
    {
        ChangeEverything();
        var real = new NotSimulated(_keyboard);
        SettingsResult result = Save(real);
        Assert.Equal((SettingsOutcome.Saved, null, 1), (result.Outcome, result.Problem, real.TimesOpened));
        Assert.True(SettingsPlan.Make(Stored(_keyboard), _edits.Board, _edits.Game).IsEmpty);
    }

    [Fact]
    public void TheGuardAllowsOnlyThePlanOnce()
    {
        ChangeEverything();
        SettingsPlan plan = _edits.Plan();
        VerifiedBackup backup = Backup();
        SettingsGuard guard = new(backup, plan);
        Assert.False(guard.Allows(Request(1, [3, 0, 3, 0, 0, 0]))); // bootloader
        Assert.False(guard.Allows(Request(1, [110, 0, 1, 0, 0, 0])));
        Assert.False(guard.Allows(Request(1, [2, 0, 1, 0, 0, 0]))); // not the planned value
        Assert.False(guard.Allows(Request(0x0b, [72, 0])));
        Assert.False(guard.Allows(Request(0x0c, [72, 0])));
        Assert.False(guard.Allows(Request(6, [0, 14, 0, 0, 0, .. plan.GameFile!]))); // not open
        Assert.False(guard.Allows([.. Request(1, [2, 0, .. plan.Properties[0].Value]).SkipLast(1), 1]));
        Assert.True(guard.Allows(Request(1, [2, 0, .. plan.Properties[0].Value])));
        Assert.False(guard.Allows(Request(1, [2, 0, .. plan.Properties[0].Value])));
        guard.Observe(Request(0x0d, [0, 15, 0]));
        Assert.False(guard.Allows(Request(6, [0, 14, 0, 0, 0, .. plan.GameFile])));
        guard.Observe(Request(0x0d, [0, 72, 0]));
        Assert.False(guard.Allows(Request(6, [0, 15, 0, 0, 0, .. plan.GameFile])));
        Assert.True(guard.Allows(Request(6, [0, 14, 0, 0, 0, .. plan.GameFile])));
        Assert.False(guard.Allows(Request(7, [0, 1])));
        Assert.True(guard.Allows(Request(1, [3, 0, 2, 0, 0, 0])));
        Assert.True(guard.Allows(Request(1, [3, 0, 2, 0, 0, 0]))); // for the polling rate
        Assert.False(guard.Allows(Request(1, [3, 0, 2, 0, 0, 0])));
        Assert.True(guard.Allows(Request(1, [3, 0, 1, 0, 0, 0])));

        foreach ((ushort id, byte[] value) in (ReadOnlySpan<(ushort, byte[])>)
            [(3, [2, 0, 0, 0]), (15, [0, 0, 0, 0]), (110, [0, 0, 0, 0]), (1, [0, 0, 0, 0]), (1, [8, 0, 0, 0]), (2, [0xe9, 3, 0, 0]), (69, [2, 0, 0, 0]), (99, [1, 0, 0, 0]), (225, [1, 0, 0, 0]), (259, [122, 0, 0, 0]), (228, [1, 2, 3, 255])])
        {
            Assert.Throws<ArgumentException>(() => new SettingsGuard(backup, new SettingsPlan([new PropertyChange(id, value)], null, [], null)));
        }

        Assert.Throws<ArgumentException>(() => new SettingsGuard(backup, plan with { GameFile = [0x63, 0] }));
    }

    [Fact]
    public void NothingIsWrittenWhenTheSettingsChangedMeanwhile()
    {
        ChangeEverything();
        _keyboard.Properties[225] = [1, 0, 0, 0];
        SettingsResult result = Save(_keyboard);
        Assert.Equal(SettingsOutcome.NothingWritten, result.Outcome);
        Assert.Contains("changed by something else", result.Problem);
        Assert.DoesNotContain(_keyboard.Requests, request => request[3] == 1);
    }

    /// <summary>The end of the save makes the keyboard load the profile in use, which is what freezes it.</summary>
    [Fact]
    public void NothingIsWrittenWhileAProfileHasTooManyLayers()
    {
        ChangeEverything();
        _keyboard.UseSixLayers();
        SettingsResult result = Save(_keyboard);
        Assert.Equal(SettingsOutcome.NothingWritten, result.Outcome);
        Assert.Contains("more than 5 lighting layers", result.Problem);
        Assert.DoesNotContain(_keyboard.Requests, request => request[3] == 1);
    }

    [Fact]
    public void AnApprovalWorksOnce()
    {
        ChangeEverything();
        SettingsApproval approval = Approval();
        Assert.Equal(SettingsOutcome.Saved, Saver(_keyboard).Save(approval).Outcome);
        SettingsResult again = Saver(_keyboard).Save(approval);
        Assert.Equal((SettingsOutcome.NothingWritten, "This save was already done once."), (again.Outcome, again.Problem));
    }

    [Fact]
    public void ASettingMayReadBackItsOldValueForAMoment()
    {
        _edits.Change((BoardSettings b) => b with { Brightness = 100 });
        _keyboard.StaleReads = 3;
        Assert.Equal(SettingsOutcome.Saved, Save(_keyboard).Outcome);
        Assert.Equal([0xe8, 3, 0, 0], _keyboard.Properties[2]);
    }

    [Fact]
    public void ARestartForTheNewPollingRateIsNoFault()
    {
        ChangeEverything();
        _keyboard.RestartsForPollingRate = true;
        SettingsResult result = Save(_keyboard);
        Assert.Equal((SettingsOutcome.Saved, null, false, false, true), (result.Outcome, result.Problem, result.IsModeUncertain, result.IsFrozen, result.MayRestart));
        Assert.Equal((6, 1), (_keyboard.Properties[1][0], _keyboard.Properties[3][0]));
    }

    [Fact]
    public void AFailureAtAnyStepOfASettingsSaveIsReported()
    {
        VerifiedBackup backup = Backup();
        ChangeEverything();
        SimulatedKeyboard clean = SimulatedKeyboard.WithSampleProfiles();
        Assert.Equal(SettingsOutcome.Saved, Save(clean, backup).Outcome);
        int steps = clean.Requests.Count;
        Assert.InRange(steps, 40, 120);
        foreach (SimulatedFault fault in Enum.GetValues<SimulatedFault>().Where(fault => fault is not (SimulatedFault.None or SimulatedFault.Hangs)))
        {
            for (int step = 0; step < steps; step++)
            {
                SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
                int failing = step;
                keyboard.Fault = (i, _) => i == failing ? fault : SimulatedFault.None;
                SettingsResult result = Save(keyboard, backup);
                string at = $"{fault} at {step}";
                bool isChanged = !Stored(keyboard).HasSameContents(_edits.Original);
                Assert.True(result.Outcome != SettingsOutcome.NothingWritten || !isChanged, at);
                Assert.True(result.Outcome != SettingsOutcome.Saved || result.MayRestart || Stored(keyboard).Game!.ToJson() == _edits.Game!.ToJson(), at);
                Assert.True(result.Outcome == SettingsOutcome.Saved == (result.Problem is null), at);
                Assert.True(keyboard.Properties[3][0] == 1 || result.IsModeUncertain || result.IsFrozen || result.MayRestart, at);
                Assert.True(!keyboard.IsFrozen || result.IsFrozen || result.MayRestart, at);
                Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles);
            }
        }
    }

    private static string Text(PropertyChange change) => $"{change.Id}: {Convert.ToHexStringLower(change.Value)}";

    private static byte[] Request(byte command, byte[] data) => [0, 1, 0x21, command, .. data, .. new byte[60 - data.Length]];

    private static StoredSettings Stored(SimulatedKeyboard keyboard) => StoredSettings.Read(keyboard.Properties, keyboard.Files, keyboard.Model);

    private void ChangeEverything()
    {
        _edits.Change(Expected["everything"].Board!);
        _edits.Change(Expected["everything"].Game!);
    }

    private SettingsApproval Approval() => new(_edits.Original, _edits.Board, _edits.Game);

    private SettingsResult Save(KeyboardConnector keyboard, VerifiedBackup? backup = null) => Saver(keyboard, backup).Save(Approval());

    private SettingsSaver Saver(KeyboardConnector keyboard, VerifiedBackup? backup = null) => new(keyboard, _folder, () => []) { Wait = _ => { }, ReadyBackup = backup };

    private VerifiedBackup Backup()
    {
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles());
        return VerifiedBackup.Create(session, _folder);
    }
}
