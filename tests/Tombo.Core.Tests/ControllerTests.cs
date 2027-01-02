using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

/// <summary>The keyboard as a game controller. The expected bytes are written by hand from docs/formats.md.</summary>
public sealed class ControllerTests : IDisposable
{
    private const ushort Café = 28100;
    private const byte A = 4, Q = 20;
    private const int Actions = 6, Options = 8, Curves = 20, Switches = 14;

    private const string Everything = """
        "remap":{"Q":"Left stick up","W":"Controller Guide"},
        "controller":{"leftStick":{"curve":"custom","points":[[0,10],[60,100],[100,100]],"square":true,"deeperWins":true,"diagonal":30},"leftTrigger":{"curve":"fast start"}}
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;
    private readonly SimulatedKeyboard _keyboard = SimulatedKeyboard.WithSampleProfiles();

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void AControllerIsWrittenAsDescribed()
    {
        StoredProfile before = Stored(), after = Apply(before, Everything);
        StoredPart actions = Part(after, Actions)!;
        Assert.Equal("75000000" + "140100000000410000000000" + "1a0100000000410000000000", Convert.ToHexStringLower(actions.Bytes));
        Assert.Equal(["6e070500000000001200", "6e070500000000001800"], actions.Files.Select(file => Convert.ToHexStringLower(file.Bytes)));
        Assert.Equal(Part(before, Switches)!.Bytes, Part(after, Switches)!.Bytes); // the keys type while the controller is off

        byte[] old = Part(before, Options)!.Bytes;
        int count = old[2] + 12;
        Assert.Equal(
            Convert.ToHexStringLower([.. old[..2], (byte)count, 0, .. old[4..]])
                + "7e0004000000" + "7f0002000000" + "800000000000" + "810002000000"
                + "1b0101000000" + "1c011e000000" + "1d0101000000" + "1e0101000000"
                + "1f0100000000" + "20012d000000" + "210100000000" + "220100000000",
            Convert.ToHexStringLower(Part(after, Options)!.Bytes));
        Assert.Equal("000001" + "0003" + "000a" + "3c64" + "6464", Convert.ToHexStringLower(Part(after, Curves)!.Bytes));
    }

    [Fact]
    public void AControllerIsSavedReadAndTakenBack()
    {
        StoredProfile before = Stored(), wanted = Apply(before, Everything);
        Assert.Equal(SaveOutcome.Saved, Save(before, wanted).Outcome);
        StoredProfile stored = Stored();
        Assert.Empty(stored.DifferencesFrom(wanted));
        ControllerSettings controller = stored.Document.Controller!;
        Assert.Equal(new StickSettings(new ControllerCurve("custom", [(0, 10), (60, 100), (100, 100)]), true, true, 30), controller.LeftStick);
        Assert.Equal((StickSettings.Standard, "fast start", ControllerCurve.Linear), (controller.RightStick, controller.LeftTrigger.Name, controller.RightTrigger));
        Assert.Equal("Left stick up", stored.Document.Remap!["Q"]);
        Assert.Contains("\"version\": 3", stored.Document.ToJson());
        Assert.Equal(stored.Document.ToJson(), ProfileDocument.Parse(stored.Document.ToJson()).ToJson());
        Assert.DoesNotContain(ProfileReader.ReadAll(_keyboard.Files, _keyboard.Model), entry => entry.FileId == Café && entry.Profile!.UnknownParts.Count > 0);

        var edits = new ProfileEdits(stored);
        edits.SetControllerKeys([Q, 26], null);
        edits.SetController(_ => ControllerSettings.Standard);
        wanted = edits.Build();
        Assert.Null(Part(wanted, Curves));
        Assert.Equal([0, 0], wanted.Raw[20..22]);
        Assert.Equal(SaveOutcome.Saved, Save(stored, wanted).Outcome);
        Assert.Empty(Stored().DifferencesFrom(wanted));
        Assert.Equal(0, _keyboard.ReturnsWithMissingFiles);
    }

    [Fact]
    public void ChangingBackLeavesNothingChanged()
    {
        var edits = new ProfileEdits(Stored());
        edits.SetController(now => now with { LeftTrigger = new ControllerCurve("slow start") });
        edits.SetControllerKeys([Q], "Left trigger");
        Assert.Equal(["controller keys and settings"], NewKinds.KindsOf(edits.Original.Document, edits.Document));
        edits.SetController(_ => ControllerSettings.Standard);
        edits.SetControllerKeys([Q], null);
        Assert.False(edits.IsChanged);
    }

    [Theory]
    [InlineData(""" "controller":{"leftStick":{"curve":"steep"}} """, "not a curve")]
    [InlineData(""" "controller":{"leftStick":{"curve":"linear","points":[[0,0],[100,100]]}} """, "Only the curve")]
    [InlineData(""" "controller":{"leftTrigger":{"curve":"custom","points":[[0,0]]}} """, "2 to 16 points")]
    [InlineData(""" "controller":{"leftTrigger":{"curve":"custom","points":[[0,0],[50,20],[50,30],[100,100]]}} """, "go up")]
    [InlineData(""" "controller":{"leftTrigger":{"curve":"custom","points":[[10,0],[100,100]]}} """, "from 0 to 100")]
    [InlineData(""" "controller":{"leftTrigger":{"curve":"custom","points":[[0,0],[100,101]]}} """, "percent")]
    [InlineData(""" "controller":{"rightStick":{"diagonal":91}} """, "0 to 90")]
    [InlineData(""" "controller":{"rightStick":{"square":"yes"}} """, "")]
    [InlineData(""" "controller":{"rightStick":{"squared":true}} """, "means nothing here")]
    [InlineData(""" "controller":{"leftTrigger":{"square":true}} """, "means nothing here")]
    [InlineData(""" "remap":{"Fn+Q":"Controller A"} """, "can't be used with Fn")]
    public void MistakesAreFound(string section, string problem)
    {
        string found = Assert.Single(ProfileChecker.Problems(File(3, section), Stored()));
        Assert.Contains(problem, found, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void EarlierVersionsOfTheFileHaveNoController(int version)
    {
        Assert.Contains("3", Assert.Throws<InvalidDataException>(() => ProfileDocument.Parse(File(version, """ "remap":{"Q":"Controller A"} """))).Message, StringComparison.Ordinal);
        Assert.Throws<InvalidDataException>(() => ProfileDocument.Parse(File(version, """ "controller":{"leftTrigger":{"curve":"fast start"}} """)));
    }

    [Fact]
    public void WhatHasNoControllerRefusesIt()
    {
        StoredProfile other = StoredProfile.ReadAll(SimulatedKeyboard.WithSampleProfiles(model: KeyboardModel.VanguardPro96).Files, KeyboardModel.VanguardPro96.Iso)[1].Profile!;
        Assert.Contains("does not know how", Assert.Throws<InvalidDataException>(() => Apply(other, """ "controller":{"leftTrigger":{"curve":"fast start"}} """)).Message, StringComparison.Ordinal);
        Assert.Contains("does not know how", Assert.Throws<InvalidDataException>(() => Apply(other, """ "remap":{"Q":"Controller A"} """)).Message, StringComparison.Ordinal);
        Assert.Contains("no place for a controller", Assert.Throws<InvalidDataException>(() => CorsairProfile.Write(Apply(Stored(), Everything), "2.0.70")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARealKeyboardGetsNoController()
    {
        StoredProfile before = Stored();
        foreach (string section in (string[])[""" "controller":{} """, """ "controller":{"rightStick":{"square":true}} """, """ "remap":{"Q":"Controller A"} """])
        {
            StoredProfile wanted = Apply(before, section);
            var real = new NotSimulated(_keyboard);
            SaveResult result = new ProfileSaver(real, _folder, Path.Combine(_folder, "state"), () => []).Save(new SaveApproval(Café, before.Raw, before, wanted));
            Assert.Equal((SaveOutcome.NothingWritten, 0), (result.Outcome, real.TimesOpened));
            Assert.Throws<CommandNotAllowedException>(() => ProtocolChannel.ForSaving(new RealTransport(), new SaveApproval(Café, before.Raw, before, wanted)));
            Assert.NotEmpty(UntriedChanges.Of(before.Document, wanted.Document));
        }
    }

    /// <summary>Some profiles store the usual settings. They can still be copied, and their files stay as they were.</summary>
    [Fact]
    public void TheUsualSettingsAreNothingNew()
    {
        StoredProfile usual = Apply(Stored(), """ "controller":{} """);
        Assert.Equal(ControllerSettings.Standard, usual.Document.Controller);
        Assert.Null(NewKinds.ProblemOf(NewProfiles.Plain(usual, "New")));
        Assert.NotNull(NewKinds.ProblemOf(Apply(usual, """ "controller":{"rightStick":{"square":true}} """)));
        Assert.Contains("\"version\": 1", usual.Document.ToJson(), StringComparison.Ordinal);
        Assert.NotEmpty(CorsairProfile.Write(NewProfiles.Plain(usual, "New"), "2.0.70"));
    }

    [Theory]
    [InlineData("xbox", false, true, "09000000")]
    [InlineData("standard", true, false, "06000000")]
    [InlineData("xbox", true, true, "0d000000")]
    public void TheSwitchIsWrittenAsDescribed(string type, bool keysAlsoType, bool othersType, string value)
    {
        foreach (bool restarts in (bool[])[false, true])
        {
            SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
            keyboard.RestartsForUsb = restarts;
            SettingsEdits edits = Settings(keyboard);
            Assert.Equal(new ControllerMode("off", false, false), edits.Board!.Controller);
            edits.Change((BoardSettings board) => board with { Controller = new ControllerMode(type, keysAlsoType, othersType), Brightness = 30 });
            SettingsPlan plan = edits.Plan();
            Assert.Equal((282, value), (plan.Controller!.Id, Convert.ToHexStringLower(plan.Controller.Value)));
            SettingsResult result = new SettingsSaver(keyboard, _folder, () => []) { Wait = _ => { } }.Save(new SettingsApproval(edits.Original, edits.Board, edits.Game));
            Assert.Equal((SettingsOutcome.Saved, null, false, false, true), (result.Outcome, result.Problem, result.IsModeUncertain, result.IsFrozen, result.MayRestart));
            Assert.Equal(edits.Board, Settings(keyboard).Board! with { Lights = edits.Board!.Lights });
            Assert.Equal([1, 0, 0, 0], keyboard.Properties[3]);

            // It comes last, in normal mode.
            byte[][] sets = [.. keyboard.Requests.Where(request => request[3] == 1)];
            Assert.Equal([1, 26, 1], (byte[])[sets[^1][3], sets[^1][4], sets[^1][5]]);
            Assert.Equal([3, 0, 1], sets[^2][4..7]);
        }
    }

    [Fact]
    public void ARealKeyboardMayGetTheSwitchWithAWarning()
    {
        SettingsEdits edits = Settings(_keyboard);
        edits.Change((BoardSettings board) => board with { Controller = new ControllerMode("xbox", false, true) });
        var real = new NotSimulated(_keyboard);
        Assert.Null(new SettingsSaver(real, _folder, () => []).ProblemOf(edits.Plan()));
        Assert.Equal([NewKinds.ControllerSwitch], UntriedChanges.Of(edits.Plan()));
        Assert.Contains("erases all profiles", UntriedChanges.Note(UntriedChanges.Of(edits.Plan())), StringComparison.Ordinal);
        Assert.DoesNotContain("Esc", UntriedChanges.Note([NewKinds.Controller]), StringComparison.Ordinal);
    }

    /// <summary>Only what was tried on a real keyboard goes without the warning.</summary>
    [Theory]
    [InlineData(0, "xbox", true, true, false)]
    [InlineData(13, "off", false, false, false)]
    [InlineData(0, "xbox", false, true, true)]
    [InlineData(0, "xbox", true, false, true)]
    [InlineData(0, "xbox", false, false, true)]
    [InlineData(0, "standard", true, true, true)]
    public void OnlyTheTriedWayToBeAControllerGoesWithoutTheWarning(byte stored, string type, bool keysAlsoType, bool othersType, bool isWarned)
    {
        _keyboard.Properties[282] = [stored, 0, 0, 0];
        SettingsEdits edits = Settings(_keyboard);
        edits.Change((BoardSettings board) => board with { Controller = new ControllerMode(type, keysAlsoType, othersType) });
        Assert.NotNull(edits.Plan().Controller);
        Assert.Equal(isWarned ? [NewKinds.ControllerSwitch] : [], UntriedChanges.Of(edits.Plan()));
    }

    [Fact]
    public void TheSwitchHasLimits()
    {
        SettingsEdits edits = Settings(_keyboard);
        Assert.Throws<InvalidDataException>(() => edits.Change((BoardSettings board) => board with { Controller = new ControllerMode("both", false, false) }));
        edits.Change((BoardSettings board) => board with { Controller = new ControllerMode("xbox", false, true) });
        Assert.Contains("one of them first", Assert.Throws<InvalidDataException>(() => edits.Change((BoardSettings board) => board with { PollingRate = 8000 })).Message, StringComparison.Ordinal);

        VerifiedBackup backup;
        using (KeyboardSession session = KeyboardSession.Start(_keyboard))
        {
            backup = VerifiedBackup.Create(session, _folder);
        }

        foreach ((ushort id, byte value) in ((ushort, byte)[])[(282, 3), (282, 7), (282, 16), (283, 1), (126, 1)])
        {
            Assert.Throws<ArgumentException>(() => new SettingsGuard(backup, new SettingsPlan([], null, [], null, new PropertyChange(id, [value, 0, 0, 0]))));
        }

        // A value that this app does not know stays, and everything else can be changed.
        _keyboard.Properties[282] = [3, 0, 0, 0];
        edits = Settings(_keyboard);
        Assert.Null(edits.Board!.Controller);
        edits.Change((BoardSettings board) => board with { Brightness = 30 });
        Assert.Throws<InvalidDataException>(() => edits.Change((BoardSettings board) => board with { Controller = new ControllerMode("off", false, false) }));
    }

    [Fact]
    public void ASettingsFileHasTheControllerOnlyWhenItIsOn()
    {
        SettingsEdits edits = Settings(_keyboard);
        Assert.DoesNotContain("controller", edits.Board!.ToJson(), StringComparison.Ordinal);
        Assert.Contains("\"version\": 1", edits.Board.ToJson(), StringComparison.Ordinal);
        edits.Change((BoardSettings board) => board with { Controller = new ControllerMode("xbox", false, true) });
        string file = edits.Board.ToJson();
        Assert.Contains("\"version\": 2", file, StringComparison.Ordinal);
        SettingsEdits other = Settings(_keyboard);
        other.Open(file);
        Assert.Equal(edits.Board.Controller, other.Board!.Controller);
        Assert.Throws<InvalidDataException>(() => other.Open(file.Replace("\"version\": 2", "\"version\": 1", StringComparison.Ordinal)));
    }

    [Fact]
    public void WatchedKeysReportTheirWholeWay()
    {
        var edits = new ProfileEdits(Stored());
        edits.Watch([26, A]);
        Assert.Equal(("Left trigger", "Right trigger"), (edits.Document.Remap!["W"], edits.Document.Remap["A"]));
        Assert.Equal((0.2, 0.2, false), (edits.Document.Press!.Of("W"), edits.Document.Press.Of("A"), edits.Document.RapidTrigger!.TryGet("W", out _)));
        edits.Build();
        edits.Watch([22]); // instead of the others
        Assert.Equal(("Left trigger", false), (edits.Document.Remap["S"], edits.Document.Remap.TryGet("A", out string? sends) && ControllerTargets.IsTarget(sends!)));
        Assert.Throws<InvalidDataException>(() => edits.Watch([4, 5, 6, 7, 8, 9, 10]));
    }

    private static string File(int version, string section) => $$"""{"format":"tombo-profile","version":{{version}},{{section}}}""";

    private static StoredProfile Apply(StoredProfile profile, string section) => ProfileEditor.Apply(profile, ProfileDocument.Parse(File(3, section)));

    private static StoredPart? Part(StoredProfile profile, int at) => profile.Parts.SingleOrDefault(part => part.At == at);

    private static SettingsEdits Settings(SimulatedKeyboard keyboard) => new(StoredSettings.Read(keyboard.Properties, keyboard.Files, keyboard.Model));

    private StoredProfile Stored() => StoredProfile.Collect(_keyboard.Files[Café], id => _keyboard.Files.GetValueOrDefault(id), _keyboard.Model.Iso);

    private SaveResult Save(StoredProfile before, StoredProfile wanted) =>
        new ProfileSaver(_keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } }.Save(new SaveApproval(Café, before.Raw, before, wanted));

    private sealed class RealTransport : IHidTransport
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
