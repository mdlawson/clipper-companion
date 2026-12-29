using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class UntriedChangesTests
{
    [Fact]
    public void KindsOfChangeNotSavedOnARealKeyboardAreNamed()
    {
        Assert.Empty(Find(_ => { }));
        Assert.Empty(Find(d => d.Lighting = new LightingSettings(new KeyMap<string> { ["A"] = "#ff0000" }, null)));
        Assert.Empty(Find(d => d.Press = new PressSettings(1.2, [])));
        Assert.Empty(Find(d => (d.Remap ??= [])["Menu"] = "8"));
        Assert.Equal(["mouse or media keys"], Find(d => (d.Remap ??= [])["Menu"] = "Mute"));
        Assert.Equal(["mouse or media keys"], Find(d => (d.Remap ??= [])["Menu"] = "Right click"));
        Assert.Equal(["key combinations"], Find(d => (d.Remap ??= [])["Menu"] = "L Ctrl + C"));
        Assert.Equal(["keys that do nothing"], Find(d => (d.Remap ??= [])["Menu"] = ProfileDocument.Nothing));
        Assert.Equal(["renaming"], Find(d => d.Name = "New"));
        Assert.Equal(["Fn keys"], Find(d => (d.Remap ??= [])["Fn+M"] = "8"));
        Assert.Empty(Find(d => d.Lighting = new LightingSettings(null, [new LayerSettings("rainbow wave", 2, 4, 4, [], null)])));
        Assert.Equal(["tap and hold"], Find(d => (d.TapHold ??= [])["Menu"] = new TapHoldSettings("F5", "F6", 200, false)));
        Assert.Equal(["Rapid Trigger"], Find(d => (d.RapidTrigger ??= [])["M"] = new RapidTriggerSettings(0.3, 0.3, false)));
    }

    private static IReadOnlyList<string> Find(Action<ProfileDocument> change)
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        StoredProfile before = StoredProfile.Collect(keyboard.Files[28100], id => keyboard.Files.GetValueOrDefault(id), isIso: true);
        ProfileDocument document = before.Document.Copy();
        change(document);
        return UntriedChanges.Find(before, ProfileEditor.Apply(before, document));
    }
}
