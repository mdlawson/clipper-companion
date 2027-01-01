using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class ProfileEditsTests
{
    private const byte A = 4, D = 7, Q = 20, W = 26, One = 30, Caps = 57, Z = 29;
    private static readonly byte[] Board = [.. KeyboardModel.Clipper.Iso.Keys];

    private readonly ProfileEdits _edits = Edits(28100);

    [Fact]
    public void ChangingBackLeavesNothingChanged()
    {
        ProfileEdits edits = Edits(28000);
        KeyMap<string> colours = edits.Document.Lighting!.VisibleColours(KeyboardModel.Clipper.Iso)!;
        edits.SetColour([W, One], "#123456");
        edits.SetPress([W], 1.7);
        edits.SetRapidTrigger([W], isOn: false);
        Assert.True(edits.IsChanged);
        edits.SetColour([W], colours["W"]);
        edits.SetColour([One], colours["1"]);
        edits.SetPress([W], 0.8);
        edits.SetRapidTrigger([W], isOn: true);
        edits.SetRapidTrigger([W], press: 0.2);

        Assert.False(edits.IsChanged);
        Assert.Empty(edits.Build().DifferencesFrom(edits.Original));
        Assert.Empty(Changes(edits));
    }

    [Fact]
    public void UndoRedoAndDiscard()
    {
        _edits.SetName("One");
        _edits.SetName("Two");
        _edits.Undo();
        Assert.Equal("One", _edits.Preview.Name);
        _edits.Redo();
        Assert.Equal("Two", _edits.Preview.Name);
        _edits.Discard();
        Assert.False(_edits.IsChanged || _edits.CanRedo);
        _edits.Undo();
        Assert.Equal("Two", _edits.Document.Name);
        _edits.Undo();
        _edits.SetName("Three");
        Assert.False(_edits.CanRedo);
        _edits.Undo();
        _edits.Undo();
        Assert.False(_edits.IsChanged || _edits.CanUndo);
        _edits.Undo();
    }

    [Fact]
    public void AChangeThatIsRefusedChangesNothing()
    {
        _edits.SetName("Fine");
        string before = _edits.Document.ToJson();
        Assert.Throws<InvalidDataException>(() => _edits.SetName(""));
        Assert.Throws<InvalidDataException>(() => _edits.SetName("Longer than fourteen"));
        Assert.Throws<InvalidDataException>(() => _edits.SetPress([A], 3.9));
        Assert.Throws<InvalidDataException>(() => _edits.SetPress([A], double.NaN));
        Assert.Throws<InvalidDataException>(() => _edits.SetRapidTrigger([A], release: 0));
        Assert.Throws<InvalidDataException>(() => _edits.SetKind(A, AssignmentKind.TapLock)); // used by FlashTap
        Assert.Throws<InvalidDataException>(() => _edits.SetKind(Keys.Fn, AssignmentKind.Remap));
        Assert.Equal(before, _edits.Document.ToJson());
        _edits.Undo();
        Assert.False(_edits.CanUndo);
    }

    [Fact]
    public void MoreThanFiveColoursAreShownButNotBuilt()
    {
        string[] colours = ["#000001", "#000002", "#000003", "#000004", "#000005", "#000006"];
        _edits.SetColour(Board, colours[0]);
        for (int i = 1; i < 5; i++)
        {
            _edits.SetColour([Board[i]], colours[i]);
        }

        Assert.Equal((5, null), (_edits.ColourCount, _edits.LightingProblem));
        Assert.Equal(5, _edits.Build().LayerCount);
        Assert.Equal(_edits.Document.ToJson(), _edits.ToFile());

        _edits.SetColour([Board[5]], colours[5]);
        Assert.Equal(6, _edits.ColourCount);
        Assert.Contains("6 colours", _edits.LightingProblem);
        Assert.Throws<InvalidDataException>(_edits.Build);
        Assert.Throws<InvalidDataException>(_edits.ToFile);
        Assert.Equal("#000006", ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, Board[5]).Caption);
        _edits.SetPress([A], 1.1); // other changes still work
        Assert.Equal(1.1, _edits.Preview.Press.Value!.Keys[A].Millimetres);

        _edits.SetColour(Board, null);
        Assert.Contains("No key", _edits.LightingProblem);
        Assert.Equal("No light", ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, W).Caption);
    }

    /// <summary>The bottom layer is covered by the others, so the keys show only five colours.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AStoredProfileWithSixLayersIsShownAndCanBeRepaired(bool isAnimated)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        keyboard.UseSixLayers();
        if (!isAnimated)
        {
            keyboard.Files[28901] = [.. keyboard.Files[28902]];
        }

        StoredProfile stored = StoredProfile.ReadAll(keyboard.Files, KeyboardModel.Clipper.Iso)[0].Profile!;
        var edits = new ProfileEdits(stored);
        Assert.Equal((6, false, 6), (edits.LayerCount, edits.IsChanged, edits.Preview.Lighting.Value!.Layers.Count));
        Assert.Contains(isAnimated ? "6 different colours and effects" : "6 layers", edits.LightingProblem);
        Assert.Throws<InvalidDataException>(edits.Build);
        Assert.Throws<InvalidDataException>(edits.ToFile);

        edits.SetName("Other"); // other changes still work, and keep the layers as they are
        Assert.Equal((6, "Other"), (edits.LayerCount, edits.Preview.Name));
        Assert.Throws<InvalidDataException>(edits.Build);

        _edits.Open(edits.Document); // like a profile file from elsewhere
        Assert.Equal((6, 6), (_edits.LayerCount, _edits.Preview.Lighting.Value!.Layers.Count));
        Assert.Throws<InvalidDataException>(_edits.Build);

        if (isAnimated)
        {
            edits.SetEffect(AnimatedEffect.All[0]);
            Assert.Equal(1, edits.Build().LayerCount);
        }
        else
        {
            KeyMap<string> shown = stored.Document.Lighting!.VisibleColours(KeyboardModel.Clipper.Iso)!;
            edits.SetColour([31], shown["2"]); // the colour it has already
            Assert.Null(edits.LightingProblem);
            Assert.Equal(5, edits.Build().LayerCount);
        }
    }

    [Fact]
    public void EffectsAndKeyColoursReplaceEachOther()
    {
        _edits.SetColour(Board, "#FF2800");
        Assert.All(Board, key => Assert.Equal("#ff2800", _edits.Document.Lighting!.Keys![Keys.Label(key)]));
        _edits.SetColour([W], "#00ff00");
        AnimatedEffect wave = AnimatedEffect.All.Single(effect => effect.Name == "colour wave");
        _edits.SetEffect(wave, speed: 5, direction: 1);
        Assert.Equal(wave, AnimatedEffect.Of(_edits.Document.Lighting));
        Assert.Equal("Colour wave", ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, W).Caption);
        _edits.UseKeyColours("#0000ff");
        Assert.Equal("#00ff00", _edits.Document.Lighting!.Keys![Keys.Label(W)]);
    }

    /// <summary>Café has a green Backspace, a colour wave on the numbers and a rainbow on all other keys.</summary>
    [Fact]
    public void KeysKeepTheirEffectWhenOthersChange()
    {
        Assert.Equal((3, 2), (_edits.Lights!.Count, _edits.Lights.EffectCount));
        _edits.SetColour([W], "#00C040"); // the colour that Backspace has
        Assert.Equal((3, null), (_edits.LayerCount, _edits.LightingProblem));
        Assert.Equal(["Colour #00C040: W"], Changes(_edits));

        AnimatedEffect pulse = AnimatedEffect.Named("colour pulse")!;
        _edits.SetKeyEffect([Q, A], pulse, speed: 3, colours: ["#ff0000", "#0000ff"]);
        _edits.SetKeyEffect([D], pulse, speed: 5, colours: ["#ff0000", "#0000ff"]);
        Assert.Equal((5, null), (_edits.LayerCount, _edits.LightingProblem));
        Assert.Contains("Colour pulse: A, Q", Changes(_edits));

        StoredProfile stored = _edits.Build();
        LayerSettings[] layers = [.. stored.Document.Lighting!.Layers!];
        Assert.Equal(5, layers.Length);
        Assert.Equal(Board.Select(Keys.Label).Order(), layers.SelectMany(layer => layer.Keys!).Order()); // each key once
        Assert.Equal("static", layers[^1].Effect);
        Assert.True(new ProfileEdits(stored).Lights!.LooksLike(_edits.Lights!));

        _edits.SetColour([Z], "#ffffff");
        Assert.Contains("6 different colours and effects", _edits.LightingProblem);
        Assert.Throws<InvalidDataException>(_edits.Build);
        _edits.SetColour([One], "#eeeeee"); // more than the app can open is still shown
        Assert.Equal(("#EEEEEE", 7), (ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, One).Caption, _edits.LayerCount));
        Assert.Throws<InvalidDataException>(_edits.Build);
        _edits.SetColour(Board, "#ffffff");
        Assert.Equal((1, 62), (_edits.ColourCount, _edits.Document.Lighting!.Keys!.Count));
    }

    [Fact]
    public void AnEffectOnAllKeysButOneStaysThatWay()
    {
        _edits.SetEffect(AnimatedEffect.All[0]);
        _edits.SetColour([W], null);
        StoredProfile stored = _edits.Build();
        LayerSettings only = Assert.Single(stored.Document.Lighting!.Layers!);
        Assert.Equal((61, false), (only.Keys!.Count, only.Keys.Contains("W")));
        Assert.Equal("No light", ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, W).Caption);

        _edits.SetKeyEffect([W], AnimatedEffect.All[0]);
        Assert.Null(Assert.Single(_edits.Document.Lighting!.Layers!).Keys); // one effect on all keys again
    }

    /// <summary>As the firmware shows them, see docs/firmware.md.</summary>
    [Fact]
    public void WhereLayersOverlapTheFirstOneShows()
    {
        const string File = """{"format":"clipper-profile","version":1,"lighting":{"layers":[{"effect":"static","flags":1,"speed":0,"direction":0,"colours":["#ff0000"],"keys":["Q","W"]},{"effect":"static","flags":1,"speed":0,"direction":0,"colours":["#0000ff"],"keys":["W","A"]}]}}""";
        _edits.Open(ProfileDocument.Parse(File));
        Assert.Equal("#FF0000", ProfileDescriptions.Key(_edits.Preview, ProfileView.Lighting, W).Caption);
        _edits.SetColour([D], "#0000ff");
        Assert.Equal((2, "#ff0000", "#0000ff"), (_edits.ColourCount, _edits.Document.Lighting!.Keys!["W"], _edits.Document.Lighting.Keys["A"]));
    }

    [Fact]
    public void ADistanceForEveryKeyReplacesTheOthers()
    {
        _edits.SetPress([Q, W], 1.24);
        Assert.Equal(1.2, _edits.Document.Press!.Of("Q"));
        _edits.SetPress(Board, 1.5);
        Assert.Equal((1.5, 0), (_edits.Document.Press!.Default, _edits.Document.Press.Keys.Count));
    }

    [Fact]
    public void AssignmentsCanBeChanged()
    {
        _edits.SetKind(Caps, AssignmentKind.TapHold);
        _edits.SetTapHold(Caps, new TapHoldSettings("Esc", "L Ctrl", 5000, true));
        _edits.SetKind(Q, AssignmentKind.Remap);
        _edits.SetRemap(Q, "Volume up");
        _edits.SetKind(Z, AssignmentKind.TapLock);
        _edits.SetWithFn(One, ProfileDocument.Nothing);

        Assert.Equal(new TapHoldBinding("Esc", "L Ctrl", 1000, true), _edits.Preview.Assignments.Value!.Keys[Caps].Own);
        Assert.Equal(
            ["Q: sends Volume up", "Z: Tap Lock", "Caps: tap sends Esc, hold sends L Ctrl after 1000 ms or when another key is pressed", "Fn+1: does nothing"],
            Changes(_edits));

        _edits.SetKind(Caps, AssignmentKind.Normal);
        _edits.SetKind(Q, AssignmentKind.Normal);
        _edits.SetKind(Z, AssignmentKind.Normal);
        _edits.SetWithFn(One, null);
        Assert.False(_edits.IsChanged);
    }

    [Fact]
    public void MacrosAndTextCanBeEdited()
    {
        _edits.SetKind(Q, AssignmentKind.Macro);
        Assert.Equal(["Q down", "50 ms", "Q up"], _edits.Document.Macros!["Q"].Steps!);
        _edits.SetMacro(Q, [" l ctrl  down", "", "300 MS", "c down", "c up", "L Ctrl up "], isWhileHeld: true);
        Assert.Equal(["L Ctrl down", "300 ms", "C down", "C up", "L Ctrl up"], _edits.Document.Macros["Q"].Steps!);
        _edits.SetKind(Z, AssignmentKind.Text);
        _edits.SetText(Z, "Something private");
        Assert.Equal(new TextBinding("Something private"), _edits.Preview.Assignments.Value!.Keys[Z].Own);
        Assert.True(((MacroBinding)_edits.Preview.Assignments.Value.Keys[Q].Own!).IsWhileHeld);
        Assert.Equal(["Q: macro", "Z: types text"], Changes(_edits)); // never what it types
        Assert.Equal(_edits.Document.ToJson(), _edits.Build().Document.ToJson());

        _edits.SetKind(Q, AssignmentKind.Normal);
        _edits.SetKind(Z, AssignmentKind.Normal);
        Assert.False(_edits.IsChanged);
    }

    [Theory]
    [InlineData("A down")]
    [InlineData("A up")]
    [InlineData("A down;A down;A up")]
    [InlineData("A down;0 ms;A up")]
    [InlineData("A down;60001 ms;A up")]
    [InlineData("Left click down;Left click up")]
    [InlineData("nonsense")]
    [InlineData("")]
    public void AMacroThatCantWorkIsRefused(string steps)
    {
        _edits.SetKind(Q, AssignmentKind.Macro);
        string before = _edits.Document.ToJson();
        Assert.Throws<InvalidDataException>(() => _edits.SetMacro(Q, steps.Split(';'), false));
        Assert.Throws<InvalidDataException>(() => _edits.SetText(Q, "text")); // it isn't a text
        Assert.Throws<InvalidDataException>(() => _edits.SetText(Z, "text"));
        Assert.Equal(before, _edits.Document.ToJson());
    }

    [Theory]
    [InlineData("")]
    [InlineData("caf\u00e9")]
    [InlineData("two\nlines")]
    public void TextTheKeyboardCantTypeIsRefused(string text)
    {
        _edits.SetKind(Q, AssignmentKind.Text);
        Assert.Throws<InvalidDataException>(() => _edits.SetText(Q, text));
        Assert.Throws<InvalidDataException>(() => _edits.SetText(Q, new string('a', 201)));
        _edits.SetText(Q, new string('a', 200));
    }

    [Fact]
    public void AMacroWithFnCanBeReplaced()
    {
        _edits.Open(ProfileDocument.Parse("""{"format":"clipper-profile","version":1,"macros":{"Q":{"steps":["A down","5 ms","A up"]},"Fn+Q":{"text":"secret"}}}"""));
        Assert.Equal(AssignmentKind.Macro, _edits.KindOf(Q));
        Assert.True(_edits.HasFnMacro(Q));
        Assert.Equal(["Q: macro", "Fn+Q: types text"], Changes(_edits));
        _edits.SetKind(Q, AssignmentKind.TapLock);
        Assert.True(_edits.HasFnMacro(Q));
        _edits.SetWithFn(Q, "B");
        Assert.Equal((false, "B"), (_edits.HasFnMacro(Q), _edits.WithFn(Q)));
    }

    [Fact]
    public void AKeyCanHaveSeveralActions()
    {
        _edits.SetKind(W, AssignmentKind.MultiAction);
        Assert.False(_edits.Document.RapidTrigger!.Contains("W")); // the keyboard can't do both
        MultiActionSettings first = _edits.Document.MultiAction!["W"];
        Assert.Equal((3.2, ("W", "press to release")), (first.DeepAt, Assert.Single(first.Actions)));
        _edits.AddAction(W);
        Assert.Equal(("W", "deep press"), _edits.Document.MultiAction!["W"].Actions[1]);
        _edits.SetMultiAction(W, new MultiActionSettings(3.04, [("W", "press to release"), ("L Shift", "deep press to deep release")]));
        Assert.Equal(3.0, _edits.Document.MultiAction!["W"].DeepAt);
        Assert.Equal(["W: 2 actions", "Rapid Trigger: off: W"], Changes(_edits));
        Assert.Equal(_edits.Document.ToJson(), _edits.Build().Document.ToJson());

        Assert.Throws<InvalidDataException>(() => _edits.SetRapidTrigger([W], isOn: true));
        Assert.Throws<InvalidDataException>(() => _edits.SetPress([W], 3.0)); // no longer above the deep press
        Assert.Throws<InvalidDataException>(() => _edits.SetMultiAction(W, new MultiActionSettings(3, [])));
        Assert.Throws<InvalidDataException>(() => _edits.SetMultiAction(W, new MultiActionSettings(3, [("A", "press"), ("B", "press"), ("C", "press"), ("D", "press"), ("E", "press")])));
        Assert.Throws<InvalidDataException>(() => _edits.SetMultiAction(W, new MultiActionSettings(3, [("A", "release to press")])));
        Assert.Throws<InvalidDataException>(() => _edits.SetMultiAction(W, new MultiActionSettings(0.8, [("A", "press")])));

        _edits.SetPress([Q], 3.4);
        _edits.SetKind(Q, AssignmentKind.MultiAction); // the usual 3.2 would not be deeper
        Assert.Equal(3.5, _edits.Document.MultiAction["Q"].DeepAt);
        for (int i = 0; i < 3; i++)
        {
            _edits.AddAction(Q);
        }

        Assert.Throws<InvalidDataException>(() => _edits.AddAction(Q)); // at every point already
    }

    [Fact]
    public void AProfileWithUnknownActionsKeepsThem()
    {
        ProfileEdits edits = Edits(28000);
        Assert.False(edits.Document.CanChangeActions);
        Assert.Throws<InvalidDataException>(() => edits.SetKind(Q, AssignmentKind.Remap));
        Assert.Throws<InvalidDataException>(() => edits.SetWithFn(Q, "A"));
        edits.SetPress([W], 1);
        Assert.Equal(["press distances", "release distances", "Rapid Trigger settings"], edits.Build().DifferencesFrom(edits.Original));
    }

    [Fact]
    public void OpeningAFileReplacesOnlyWhatItHas()
    {
        _edits.SetName("Gone");
        _edits.Open(ProfileDocument.Parse("""{"format":"clipper-profile","version":1,"lighting":{"keys":{"A":"#FF0000"}}}"""));
        Assert.Equal((_edits.Original.Name, 1), (_edits.Document.Name, _edits.ColourCount));
        Assert.Equal("#ff0000", _edits.Document.Lighting!.Keys!["A"]);
        Assert.True(_edits.IsUnsaved);
        _edits.MarkSavedToFile();
        Assert.False(_edits.IsUnsaved);
        Assert.True(_edits.IsChanged);

        // A saved file opens as the same settings.
        ProfileEdits other = Edits(28100);
        other.Open(ProfileDocument.Parse(_edits.Document.ToJson()));
        Assert.Equal(_edits.Document.ToJson(), other.Document.ToJson());
        Assert.Throws<InvalidDataException>(() => other.Open(ProfileDocument.Parse("""{"format":"clipper-profile","version":1,"lighting":{"keys":{"A":"red"}}}""")));
        Assert.Throws<InvalidDataException>(() => other.Open(ProfileDocument.Parse("""{"format":"clipper-profile","version":1,"lighting":{"keys":{"Nope":"#ff0000"}}}""")));
    }

    [Fact]
    public void ChangesAreListedByWhatTheyWillBe()
    {
        ProfileEdits edits = Edits(28000);
        edits.SetName("New");
        edits.SetColour([W, A], "#ff0000");
        edits.SetColour([Q], null);
        edits.SetIndicator("capsLock", "#00ff00");
        edits.SetPress(Board, 1.5);
        edits.SetRapidTrigger([W], isOn: false);
        edits.SetRapidTrigger([D], press: 0.5, isContinuous: false);
        edits.SetFlashTap(edits.Document.FlashTap! with { Mode = "first" });
        Assert.Equal(
            [
                "Name: New", "Colour #FF0000: A, W", "No light: Q", "Caps Lock indicator: #00FF00", "Press distance: 1.5 mm: all keys",
                "Rapid Trigger: press 0.5 mm, release 0.3 mm: D", "Rapid Trigger: off: W", "FlashTap: A and D, the first key wins",
            ],
            Changes(edits));
    }

    [Fact]
    public void ThatFlashTapIsOffIsListedWithoutItsColour()
    {
        ProfileEdits edits = Edits(28000);
        edits.SetFlashTap(edits.Document.FlashTap! with { IsOn = false });
        Detail change = Assert.Single(ProfileChanges.Describe(edits.Original.Document, edits.Document, edits.Original.Layout));
        Assert.Equal(("FlashTap", "off", null), (change.Name, change.Value, change.Colour));
        edits.SetFlashTap(edits.Document.FlashTap! with { Colour = "#00ff00" });
        Assert.NotNull(Assert.Single(ProfileChanges.Describe(edits.Original.Document, edits.Document, edits.Original.Layout)).Colour);
    }

    private static string[] Changes(ProfileEdits edits) =>
        [.. ProfileChanges.Describe(edits.Original.Document, edits.Document, edits.Original.Layout).Select(change => $"{change.Name}: {change.Value}")];

    internal static ProfileEdits Edits(ushort id) =>
        new(StoredProfile.ReadAll(SimulatedKeyboard.WithSampleProfiles().Files, KeyboardModel.Clipper.Iso).Single(profile => profile.Id == id).Profile!);
}
