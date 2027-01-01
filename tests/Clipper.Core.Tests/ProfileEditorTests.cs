using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class ProfileEditorTests
{
    private const ushort Everyday = 28000, Café = 28100, Games = 28200;
    private const int LightingListId = 28010, ActionMapId = 28009;

    private readonly Dictionary<ushort, byte[]> _files = SimulatedKeyboard.WithSampleProfiles().Files;

    [Theory]
    [InlineData(Everyday)]
    [InlineData(Café)]
    public void AnUnchangedProfileKeepsItsBytes(ushort id)
    {
        StoredProfile profile = Collect(id);
        AssertSameBytes(profile, ProfileEditor.Apply(profile, profile.Document));
        AssertSameBytes(profile, ProfileEditor.Apply(profile, ProfileDocument.Parse(profile.Document.ToJson())));
        AssertSameBytes(profile, ProfileEditor.Apply(profile, new ProfileDocument()));
    }

    [Fact]
    public void EveryKindOfEditCanBeReadBackAndUndone()
    {
        MakeActionsKnown();
        StoredProfile before = Collect(Everyday);
        ProfileDocument edited = before.Document.Copy();
        edited.Name = "Büro";
        edited.Lighting = new LightingSettings(new KeyMap<string> { ["A"] = "#ff0000", ["1"] = "#00ff00", ["Esc"] = "#ff0000" }, null);
        edited.Press = new PressSettings(1.5, new KeyMap<double> { ["Space"] = 0.5 });
        edited.RapidTrigger = new KeyMap<RapidTriggerSettings> { ["Q"] = new(0.3, 0.4, true) };
        edited.FlashTap = new FlashTapSettings(true, "Z", "X", "first", "#010203");
        edited.Indicators!["fn"] = "#040506";
        edited.Remap = new KeyMap<string> { ["1"] = "Volume up", ["Fn+2"] = "L Ctrl + C", ["Fn+3"] = "Nothing", ["4"] = "Nothing" };
        edited.TapHold = new KeyMap<TapHoldSettings> { ["Caps"] = new("Esc", "L Ctrl", 150, false) };
        edited.TapLock = ["R Shift"];
        edited.Macros = new KeyMap<MacroSettings> { ["5"] = new(["A down", "300 ms", "A up"], null, true), ["6"] = new(null, "Made up", false) };
        edited.MultiAction = new KeyMap<MultiActionSettings> { ["7"] = new(3.0, [("A", "press"), ("B", "deep press to release")]) };

        StoredProfile after = ProfileEditor.Apply(before, edited);

        // A key's settings may come back in another order, which means nothing.
        Assert.Equal(Sorted(edited), Sorted(after.Document));
        Assert.Contains("name", after.DifferencesFrom(before));

        StoredProfile restored = ProfileEditor.Apply(after, before.Document);
        Assert.Equal(before.Document.ToJson(), restored.Document.ToJson());
        Assert.Empty(ProfileEditor.Apply(restored, edited).DifferencesFrom(after));
    }

    [Fact]
    public void AnEditOnlyChangesItsOwnPart()
    {
        StoredProfile before = Collect(Everyday);
        ProfileDocument edited = before.Document.Copy();
        edited.Lighting = new LightingSettings(new KeyMap<string> { ["A"] = "#112233" }, null);

        Assert.Equal(["lighting list"], ProfileEditor.Apply(before, edited).DifferencesFrom(before));
        byte[] layer = ProfileEditor.Apply(before, edited).Parts.Single(p => p.What == "lighting list").Files.Single().Bytes;
        Assert.Equal([0x7e, 0x20, 1, 0, 0, 0, 1, 255, 0x33, 0x22, 0x11, 1, 4], layer);
    }

    [Fact]
    public void FiveColoursAreAllowedAndSixAreNot()
    {
        StoredProfile profile = Collect(Everyday);
        Assert.Equal(5, ProfileEditor.Apply(profile, WithColours(5)).Parts.Single(p => p.What == "lighting list").Files.Count);
        Assert.Contains("only have 5", Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(profile, WithColours(6))).Message);

        LayerSettings layer = profile.Document.Lighting!.Keys is null ? profile.Document.Lighting.Layers![0] : new LayerSettings("static", 1, 0, 0, ["#ffffff"], null);
        var layers = new ProfileDocument { Lighting = new LightingSettings(null, [.. Enumerable.Repeat(layer, 6)]) };
        Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(profile, layers));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(49)]
    public void AStoredProfileWithTooManyLayersIsNotCollected(int count)
    {
        _files[LightingListId] = [0x69, 0x6c, (byte)count, 0, .. Enumerable.Repeat(new byte[] { 8, 0, 0x6b, 0x6d }, count).SelectMany(x => x)];
        Assert.Contains("lighting layers", Assert.Throws<InvalidDataException>(() => Collect(Everyday)).Message);
    }

    [Fact]
    public void MacrosTextAndSeveralActionsKeepTheirBytesWhenAnotherKeyChanges()
    {
        MakeActionsKnown();

        // The app would write this macro without the last, empty block.
        ushort macroFile = 28024;
        Assert.Equal(0x30, _files[macroFile][1]);
        _files[macroFile] = [.. _files[macroFile], .. new byte[8]];
        StoredProfile before = Collect(Everyday);
        ProfileDocument edited = before.Document.Copy();
        edited.Remap!["Q"] = "Z";

        StoredProfile after = ProfileEditor.Apply(before, edited);
        string[] kept = [.. Files(before).Where(f => f.StartsWith("AC", StringComparison.Ordinal))];
        Assert.Equal(2, kept.Length);
        Assert.All(kept, file => Assert.Contains(file, Files(after)));
        Assert.Contains(Convert.ToHexString(_files[macroFile]), Files(after));
        Assert.Equal(edited.SectionText("multiAction"), after.Document.SectionText("multiAction"));

        static IEnumerable<string> Files(StoredProfile profile) =>
            profile.Parts.Single(p => p.What == "key actions").Files.Select(f => Convert.ToHexString(f.Bytes));
    }

    [Fact]
    public void UnknownActionsCantBeChangedAndSurviveOtherEdits()
    {
        StoredProfile before = Collect(Everyday);
        Assert.False(before.Document.CanChangeActions);

        ProfileDocument remapped = before.Document.Copy();
        remapped.Remap = new KeyMap<string> { ["Q"] = "Z" };
        Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(before, remapped));

        ProfileDocument renamed = before.Document.Copy();
        renamed.Name = "A longer name";
        Assert.Equal(["name"], ProfileEditor.Apply(before, renamed).DifferencesFrom(before));
    }

    [Fact]
    public void DistancesThatPointAtLightingAreReplacedByStandIns()
    {
        MakeOnlyThePressDistancesOfGamesWrong();
        (ushort _, StoredProfile? games, string? problem) = StoredProfile.ReadAll(_files, KeyboardModel.Clipper.Iso).Single(p => p.Id == Games);

        Assert.Null(problem);
        Assert.True(games!.HasStandInDistances);
        Assert.Equal(2.0, games.Document.Press!.Default);
        Assert.Empty(games.Document.Press.Keys);
        Assert.Equal(0x30, games.Parts.Single(p => p.What == "press distances").Bytes[0]);
        Assert.True(ProfileEditor.Apply(games, games.Document).HasStandInDistances);
        Assert.Throws<InvalidDataException>(() => Collect(Games)); // never without a profile to take them from
    }

    [Theory]
    [InlineData("name", "\"\"")]
    [InlineData("name", "\"fifteen letters\"")]
    [InlineData("lighting", "{\"keys\":{}}")]
    [InlineData("lighting", "{\"keys\":{\"A\":\"red\"}}")]
    [InlineData("lighting", "{\"keys\":{\"No such key\":\"#ffffff\"}}")]
    [InlineData("pressDistance", "{\"default\":3.9,\"keys\":{}}")]
    [InlineData("pressDistance", "{\"default\":1.25,\"keys\":{}}")]
    [InlineData("rapidTrigger", "{\"A\":{\"press\":0,\"release\":1}}")]
    [InlineData("flashTap", "{\"on\":true,\"keys\":[\"A\",\"A\"],\"mode\":\"last\",\"colour\":\"#ffffff\"}")]
    [InlineData("tapHold", "{\"Fn\":{\"tap\":\"A\",\"hold\":\"B\"}}")]
    [InlineData("tapHold", "{\"A\":{\"tap\":\"A\",\"hold\":\"B\",\"holdMs\":10}}")]
    [InlineData("remap", "{\"A\":\"A + B + C\"}")]
    [InlineData("macros", "{\"A\":{\"steps\":[\"A down\"]}}")]
    [InlineData("multiAction", "{\"A\":{\"deepAt\":0.5,\"actions\":[{\"key\":\"A\",\"when\":\"press\"}]}}")]
    public void SettingsTheKeyboardCantStoreAreRefused(string section, string value)
    {
        MakeActionsKnown();
        ProfileDocument document = ProfileDocument.Parse($$"""{"format":"clipper-profile","version":1,"{{section}}":{{value}}}""");
        Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(Collect(Everyday), document));
    }

    [Fact]
    public void AKeyCantHaveTwoJobs()
    {
        StoredProfile profile = Collect(Café);
        ProfileDocument both = profile.Document.Copy();
        both.FlashTap = both.FlashTap! with { IsOn = false };
        both.Remap = new KeyMap<string> { ["Q"] = "Z" };
        both.TapLock = ["Q"];
        Assert.Contains("both", Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(profile, both)).Message);

        both.TapLock = [];
        both.FlashTap = new FlashTapSettings(true, "Q", "W", "last", "#ffffff");
        Assert.Contains("FlashTap", Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(profile, both)).Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":1}")]
    [InlineData("{\"format\":\"clipper-profile\",\"version\":3}")]
    [InlineData("{\"format\":\"clipper-profile\",\"version\":1,\"extra\":1}")]
    [InlineData("{\"format\":\"clipper-profile\",\"version\":1,\"tapHold\":[]}")]
    [InlineData("{\"format\":\"clipper-profile\",\"version\":1,\"pressDistance\":{\"default\":\"2\"}}")]
    public void OtherFilesAreNotOpened(string text) => Assert.Throws<InvalidDataException>(() => ProfileDocument.Parse(text));

    private static ProfileDocument WithColours(int count)
    {
        var keys = new KeyMap<string>();
        for (int i = 0; i < count; i++)
        {
            keys[((char)('A' + i)).ToString()] = $"#0000{i:x2}";
        }

        return new ProfileDocument { Lighting = new LightingSettings(keys, null) };
    }

    private static string Sorted(ProfileDocument document) =>
        string.Join("\n", document.ToJson().Split('\n').Select(line => line.Trim().TrimEnd(',')).Order(StringComparer.Ordinal));

    private static void AssertSameBytes(StoredProfile expected, StoredProfile actual)
    {
        Assert.Equal(expected.Raw, actual.Raw);
        Assert.Equal(expected.Parts.Select(p => p.At), actual.Parts.Select(p => p.At));
        Assert.Empty(actual.DifferencesFrom(expected));
    }

    private StoredProfile Collect(ushort id) => StoredProfile.Collect(_files[id], part => _files.GetValueOrDefault(part), KeyboardModel.Clipper.Iso);

    /// <summary>Removes the made-up action no one knows, the last in the map.</summary>
    private void MakeActionsKnown() => _files[ActionMapId] = _files[ActionMapId][..^12];

    private void MakeOnlyThePressDistancesOfGamesWrong()
    {
        _files[Games].AsSpan(16, 2).Clear();
        _files[28210] = [0x69, 0x6c, 1, 0, .. _files[28210][8..12]];
        BitConverter.GetBytes((ushort)28212).CopyTo(_files[Games], 24);
    }
}
