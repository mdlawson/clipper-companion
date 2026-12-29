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
        Assert.Empty(Find(d => d.Lighting = new LightingSettings(null, [new LayerSettings("rainbow wave", 2, 4, 4, [], null)])));
        Assert.Empty(Find(d =>
        {
            d.Name = "New";
            d.Remap ??= [];
            (d.Remap["Menu"], d.Remap["Fn+M"], d.Remap["V"]) = ("Mute", "L Ctrl + C", ProfileDocument.Nothing);
            (d.TapHold ??= [])["B"] = new TapHoldSettings("F5", "F6", 200, false);
            (d.RapidTrigger ??= [])["M"] = new RapidTriggerSettings(0.3, 0.3, false);
        }));
        Assert.Empty(Find(d =>
        {
            (d.Macros ??= [])["Menu"] = new MacroSettings(null, "Hello", false);
            d.Macros["V"] = new MacroSettings(["A down", "50 ms", "A up"], null, false);
            (d.MultiAction ??= [])["B"] = new MultiActionSettings(3, [("A", "press to release")]);
        }));
        Assert.Equal(["macros that repeat while the key is held"], Find(d => (d.Macros ??= [])["Menu"] = new MacroSettings(["A down", "50 ms", "A up"], null, true)));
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
