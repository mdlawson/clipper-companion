using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>Switching to the profile of a game. Which requests a switch sends, and nothing else, is written by hand from docs/saving.md.</summary>
public sealed class AutoSwitcherTests : IDisposable
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200;
    private const string Shooter = @"C:\Games\Shooter\shooter.exe", Racer = @"C:\Games\Racer\racer.exe", Mail = @"C:\Programs\mail.exe";

    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = SimulatedKeyboard.WithSampleProfiles();
    private readonly AutoSwitcher _switcher;
    private double _now = 100;

    public AutoSwitcherTests()
    {
        _keyboard.SwitchProfile(0);
        _switcher = Switcher(_keyboard);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void AGameGetsItsProfileAndTheOneFromBeforeComesBack()
    {
        Dictionary<ushort, byte[]> files = new(_keyboard.Files);
        Assert.Null(Look(Mail));
        AutoSwitch entered = Look(Shooter.ToUpperInvariant())!;
        Assert.Equal((Shooter, (ushort?)Games, null), (entered.Game?.Program, entered.Change?.UsedId, entered.Problem));
        Assert.Equal((Games, "mode 2|use 2|mode 1"), (InUse, Writes()));
        Assert.Null(entered.Result!.BackupPath);

        Assert.Null(Look(Shooter, 600));
        Assert.Null(Look(Mail));
        Assert.Null(Look(Mail, 2.9));
        Assert.Null(Look(Shooter)); // a short look at something else
        Assert.Null(Look(null, 5));
        Assert.Equal(Games, InUse);
        AutoSwitch left = Look(null, 3)!;
        Assert.Equal((null, (ushort?)Everyday, null), (left.Game, left.Change?.UsedId, left.Problem));
        Assert.Equal((Everyday, "mode 2|use 2|mode 1|mode 2|use 0|mode 1"), (InUse, Writes()));
        Assert.Null(Look(Mail, 60));
        Assert.Equal(files, _keyboard.Files);
        AssertHealthy(_keyboard);
    }

    [Fact]
    public void FromOneGameToTheNextTheFirstProfileComesBack()
    {
        Look(Shooter);
        Look(Racer);
        Assert.Equal(Café, InUse);
        Assert.Equal(Everyday, Leave());
    }

    [Fact]
    public void WhatThePersonChoosesStays()
    {
        Look(Shooter);
        _keyboard.SwitchProfile(1);
        Assert.Null(Look(Shooter, 60));
        Assert.Equal(Café, Leave());

        // Chosen in one game, it is what the next one comes back to.
        Look(Shooter);
        _keyboard.SwitchProfile(0);
        Look(Racer);
        Assert.Equal((Café, Everyday), (InUse, Leave()));

        // After leaving, the next visit switches again.
        Look(Shooter);
        Assert.Equal(Games, InUse);
    }

    [Fact]
    public void NothingIsWrittenWhenTheProfileIsAlreadyInUse()
    {
        _keyboard.SwitchProfile(2);
        Assert.Equal((null, null), (Look(Shooter)!.Change, Look(Mail)));
        Assert.Equal(Games, Leave());
        Assert.Equal("", Writes());
    }

    [Fact]
    public void AMovedProfileIsStillFoundAndAMissingOneIsSaid()
    {
        Assert.True(Saver(_keyboard).Save(new ListApproval(ProfileListChange.Move([.. _keyboard.Files[15]], Games, 0))).IsDone);
        Look(Shooter);
        Assert.Equal((Games, 0), (InUse, _keyboard.Properties[110][0]));
        Assert.Equal(Everyday, Leave());

        _switcher.Rules = _switcher.Rules.With(new GameRule(Shooter, 12345));
        int requests = _keyboard.Requests.Count(request => request[3] == Command.Set);
        Assert.Equal("Its profile is no longer on the keyboard.", Look(Shooter)!.Problem);
        Assert.Null(Look(Shooter, 1));
        Assert.Equal(Everyday, Leave());
        Assert.Equal(requests, _keyboard.Requests.Count(request => request[3] == Command.Set));
    }

    [Fact]
    public void AProblemIsNotTriedAgainUntilTheNextVisit()
    {
        string[] others = ["Web Hub"];
        var switcher = new AutoSwitcher(_keyboard, Saver(_keyboard, () => others)) { Rules = _switcher.Rules };
        Assert.True(switcher.See(Shooter, At(1)));
        Assert.Contains("Web Hub", switcher.Switch(List()).Problem);
        Assert.False(switcher.See(Shooter, At(2)));
        Assert.False(switcher.See(Mail, At(3)));
        Assert.True(switcher.See(Mail, At(6)));
        Assert.Null(switcher.Switch(List()).Problem);
        Assert.Equal("", Writes());
        others = [];
        Assert.True(switcher.See(Shooter, At(7)));
        Assert.Null(switcher.Switch(List()).Problem);
        Assert.Equal(Games, InUse);

        // When the next game's profile can't be set, the one from before the first still comes back.
        others = ["Web Hub"];
        Assert.True(switcher.See(Racer, At(8)));
        Assert.NotNull(switcher.Switch(List()).Problem);
        others = [];
        Assert.False(switcher.See(Mail, At(9)));
        Assert.True(switcher.See(Mail, At(12)));
        switcher.Switch(List());
        Assert.Equal(Everyday, InUse);
    }

    /// <summary>When the app is busy it doesn't call Switch, and is told again.</summary>
    [Fact]
    public void ASwitchThatHasToWaitIsStillDue()
    {
        Assert.True(_switcher.See(Shooter, At(1)));
        Assert.True(_switcher.See(Shooter, At(2)));
        _switcher.Switch(List());
        Assert.False(_switcher.See(Mail, At(3)));
        Assert.True(_switcher.See(Mail, At(6)));
        Assert.True(_switcher.See(Mail, At(7)));
        Assert.True(_switcher.See(Racer, At(8)));
        _switcher.Switch(List());
        Assert.Equal(Café, InUse);
    }

    [Fact]
    public void WithoutTheListNothingIsSent()
    {
        foreach (GameRules rules in (GameRules[])[GameRules.None, _switcher.Rules.Turn(false)])
        {
            _switcher.Rules = rules;
            Assert.False(_switcher.IsWatching);
            Assert.False(_switcher.See(Shooter, At(1)));
            Assert.Null(_switcher.Switch(List()).Change);
        }

        Assert.Empty(_keyboard.Requests);
    }

    [Fact]
    public void ChangingTheListDuringAGameEndsItsVisit()
    {
        Look(Shooter);
        _switcher.Rules = _switcher.Rules.Without(Racer);
        Assert.Null(Look(Mail)); // another line changes nothing
        Look(Shooter);
        _switcher.Rules = _switcher.Rules.Without(Shooter).With(new GameRule(Racer, Café));
        Assert.Equal(Games, Leave());
    }

    /// <summary>Allowed on a real keyboard since 31 December 2026. It gets the same requests as the simulated one, and can write nothing else.</summary>
    [Fact]
    public void ARealKeyboardIsSwitchedToo()
    {
        var real = new NotSimulated(_keyboard);
        AutoSwitcher switcher = Switcher(real);
        Assert.Null(switcher.Problem);
        Assert.False(switcher.See(Mail, At(1)));
        Assert.Equal(0, real.TimesOpened); // nothing is sent for a program that isn't on the list
        Assert.True(switcher.See(Shooter, At(2)));
        Assert.Null(switcher.Switch(List()).Problem);
        Assert.Equal((Games, "mode 2|use 2|mode 1"), (InUse, Writes()));
        ProfileListChange change = ProfileListChange.UseForGame(List(), Games);
        Assert.Equal(["the profile in use", "switching to the profile of a game"], change.Kinds);
        Assert.Empty(UntriedChanges.ForList(change.Kinds));
        ProtocolChannel channel = ProtocolChannel.ForList(new OnlyReal(), new ListApproval(change));
        Assert.Throws<InvalidOperationException>(() => channel.Guard = (ListGuard)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ListGuard)));
    }

    [Fact]
    public void AFailureAtAnyStepKeepsEveryProfile()
    {
        SimulatedKeyboard clean = SimulatedKeyboard.WithSampleProfiles();
        AutoSwitcher first = Switcher(clean);
        Assert.True(first.See(Shooter, At(1)));
        first.Switch([.. clean.Files[15]]);
        int steps = clean.Requests.Count;
        Assert.InRange(steps, 10, 90); // about 2 ms each
        foreach (SimulatedFault fault in Enum.GetValues<SimulatedFault>().Where(fault => fault is not (SimulatedFault.None or SimulatedFault.Hangs)))
        {
            for (int step = 0; step < steps; step++)
            {
                SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
                Dictionary<ushort, byte[]> before = new(keyboard.Files);
                int failing = step;
                keyboard.Fault = (i, _) => i == failing ? fault : SimulatedFault.None;
                AutoSwitcher switcher = Switcher(keyboard);
                Assert.True(switcher.See(Shooter, At(1)));
                ListResult? result = null;
                try
                {
                    result = switcher.Switch([.. keyboard.Files[15]]).Result;
                }
                catch (Exception e) when (e is KeyboardException or IOException)
                {
                    // The profile in use couldn't be read.
                }

                string at = $"{fault} at {step}";
                Assert.True(result?.IsDone != true || keyboard.Properties[110][0] == 2, at);
                Assert.Equal(before, keyboard.Files);
                Assert.True(keyboard.Properties[3][0] == 1 || result is { IsModeUncertain: true } or { IsFrozen: true }, at);
                Assert.Equal(0, keyboard.TwinsMade + keyboard.ReturnsWithMissingFiles + keyboard.LoadsOfTooManyLayers + keyboard.LoadsOfFilesFromNames);
            }
        }
    }

    [Fact]
    public void ManyLayersAreNeverLoaded()
    {
        _keyboard.UseSixLayers();
        Assert.Contains("lighting layers", Look(Shooter)!.Problem);
        Assert.Equal("", Writes());
    }

    [Fact]
    public void TheListIsKeptInAFile()
    {
        // Written by hand from docs/formats.md.
        const string Expected = """
            {
              "format": "clipper-game-rules",
              "version": 1,
              "isOn": false,
              "games": [
                {
                  "program": "C:\\Games\\Racer\\racer.exe",
                  "profile": 28100
                }
              ]
            }
            """;
        var store = new GameRulesStore(Path.Combine(_folder, "state", "games.json"));
        Assert.Equal((0, true, null), (store.Load().Rules.Rules.Count, store.Load().Rules.IsOn, store.Load().Problem));
        store.Save(_switcher.Rules);
        store.Save(_switcher.Rules.Without(Shooter.ToLowerInvariant()).Turn(false));
        Assert.Equal(Expected.ReplaceLineEndings("\n"), File.ReadAllText(Path.Combine(_folder, "state", "games.json")).ReplaceLineEndings("\n"));
        (GameRules rules, string? problem) = store.Load();
        Assert.Equal((false, null), (rules.IsOn, problem));
        Assert.Equal([new GameRule(Racer, Café)], rules.Rules);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "state")));

        foreach (string bad in (string[])["", "null", "[]", "{}", Expected.Replace("rules", "other"), Expected.Replace("\"version\": 1", "\"version\": 2"), Expected.Replace("28100", "-1"),
            Expected.Replace("racer.exe", "racer.txt"), Expected.Replace("C:\\\\", ""), """{"format":"clipper-game-rules","version":1,"isOn":true,"games":[null]}"""])
        {
            File.WriteAllText(Path.Combine(_folder, "state", "games.json"), bad);
            Assert.NotNull(store.Load().Problem);
            Assert.Empty(store.Load().Rules.Rules);
        }
    }

    [Fact]
    public void AProgramHasOneProfile()
    {
        GameRules rules = _switcher.Rules.With(new GameRule(Shooter.ToUpperInvariant(), Café));
        Assert.Equal((2, Café), (rules.Rules.Count, rules.Find(Shooter)!.ProfileId));
        Assert.Empty(rules.WithoutProfile(Café).Rules);
        Assert.Null(rules.Find(@"D:\Other\shooter.exe"));
        Assert.Throws<InvalidDataException>(() => rules.With(new GameRule("shooter.exe", Café)));
    }

    [Theory]
    [InlineData(@"C:\Games\Storm\Versions\Base91418\Storm_x64.exe", @"c:\games\storm\versions\base102264\storm_x64.exe", true)]
    [InlineData(@"C:\Store\Maker.Game_1.2.3.0_x64__abc\Game.exe", @"C:\Store\Maker.Game_1.10.0_x64__abc\Game.exe", true)]
    [InlineData(@"C:\Games\Storm\Versions\Base91418\Storm_x64.exe", @"C:\Games\Storm\Versions\Test91418\Storm_x64.exe", false)]
    [InlineData(@"C:\Games\Storm\Versions\Base91418\Storm_x64.exe", @"C:\Games\Storm\Versions\Base\Storm_x64.exe", false)]
    [InlineData(@"C:\Games\Storm\Versions\Base91418\Storm_x64.exe", @"C:\Games\Storm\Base91418\Storm_x64.exe", false)]
    [InlineData(@"C:\Games\Storm\Storm1.exe", @"C:\Games\Storm\Storm2.exe", false)]
    public void AGameIsStillFoundWhenAnUpdateMovesIt(string added, string running, bool isFound)
    {
        GameRules rules = GameRules.None.With(new GameRule(added, Games));
        Assert.Equal(isFound, rules.Find(running) is not null);

        // The exact path always wins, and adding or removing one leaves the other alone.
        GameRules both = rules.With(new GameRule(running, Café));
        Assert.Equal((2, Games, Café), (both.Rules.Count, both.Find(added)!.ProfileId, both.Find(running)!.ProfileId));
        Assert.Equal([new GameRule(added, Games)], both.Without(running).Rules);
    }

    [Fact]
    public void AMovedGameIsSwitchedLikeBefore()
    {
        _switcher.Rules = GameRules.None.With(new GameRule(@"C:\Games\Storm\Base1\storm.exe", Games));
        Assert.Equal(Games, Look(@"C:\Games\Storm\Base2\storm.exe")!.Change?.UsedId);
        Assert.Null(Look(@"C:\Games\Storm\Base2\storm.exe", 60));
        Assert.Equal(Everyday, Leave());
    }

    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>Looks once, some seconds after the last time, and switches when that is due.</summary>
    private AutoSwitch? Look(string? program, double after = 1)
    {
        _now += after;
        return _switcher.See(program, At(_now)) ? _switcher.Switch(List()) : null;
    }

    private ushort Leave()
    {
        Look(Mail);
        Look(Mail, 3);
        return InUse;
    }

    private byte[] List() => [.. _keyboard.Files[15]];

    private ushort InUse => FileReferences.ProfileIds(_keyboard.Files[15])[_keyboard.Properties[110][0]];

    private string Writes() => string.Join('|', _keyboard.Requests.Where(request => request[3] is Command.Set or Command.BeginWrite or Command.WriteMore or Command.Create or Command.Delete)
        .Select(request => request[3] != Command.Set ? $"command {request[3]}" : $"{(request[4] == 3 ? "mode" : request[4] == 110 ? "use" : $"set {request[4]}")} {request[6]}"));

    private static void AssertHealthy(SimulatedKeyboard keyboard)
    {
        Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);
        Assert.Null(keyboard.ActiveSession);
        Assert.False(keyboard.IsFileStuck);
    }

    private AutoSwitcher Switcher(KeyboardConnector keyboard) =>
        new(keyboard, Saver(keyboard)) { Rules = GameRules.None.With(new GameRule(Shooter, Games)).With(new GameRule(Racer, Café)) };

    private ProfileListSaver Saver(KeyboardConnector keyboard, Func<IReadOnlyList<string>>? others = null) =>
        new(keyboard, _folder, new UnfinishedSaves(Path.Combine(_folder, "unfinished")), others ?? (() => [])) { Wait = _ => { } };

    private sealed class OnlyReal : IHidTransport
    {
        public string DeviceName => "";

        public KeyboardModel Model => KeyboardModel.Clipper;

        public void Write(ReadOnlySpan<byte> request) => throw new InvalidOperationException();

        public byte[]? Read(TimeSpan timeout) => throw new InvalidOperationException();

        public void Dispose()
        {
        }
    }
}
