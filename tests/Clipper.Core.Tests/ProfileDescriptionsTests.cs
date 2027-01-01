using System.Globalization;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>The words shown for the simulated keyboard's made-up profiles.</summary>
public sealed class ProfileDescriptionsTests : IDisposable
{
    private const byte A = 4, C = 6, E = 8, F = 9, G = 10, H = 11, J = 13, K = 14, W = 26, Q = 20, One = 30, Caps = 57, LeftCtrl = 105, LeftShift = 106;

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly Profile[] _profiles = Read(SimulatedKeyboard.WithSampleProfiles());

    public ProfileDescriptionsTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    private Profile Everyday => _profiles[0];
    private Profile Cafe => _profiles[1];
    private Profile Games => _profiles[2];

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [Fact]
    public void LightingShowsTheTopLayer()
    {
        Assert.Equal(new KeyPicture("W", "#FF8000", new Rgba(255, 128, 0, 255), "W, #FF8000"), Key(Everyday, ProfileView.Lighting, W));
        Assert.Equal("#2060FF", Key(Everyday, ProfileView.Lighting, Q).Caption);
        Assert.Equal(new KeyPicture("1", "Colour wave", null, "1, Colour wave"), Key(Cafe, ProfileView.Lighting, One));
        Assert.Equal("Unknown 1234", Key(Games, ProfileView.Lighting, W).Caption);
    }

    [Fact]
    public void LightingDetailsListEveryLayerFromTheTop()
    {
        Assert.Equal(
            ["Layer 1 (on top): Static", "Colour: #FF8000", "Layer 3: Static", "Colour: #2060FF"],
            Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Lighting, W)));
        Assert.Equal(
            ["Layer 1 (on top): Unknown effect (1234), speed slow, direction unknown (9)", "Layer 2: Static", "Colour: #8000FF"],
            Lines(ProfileDescriptions.KeyDetails(Games, ProfileView.Lighting, W)));
    }

    [Fact]
    public void LightingSummaryCountsKeysAndNamesIndicators()
    {
        string[] lines = Lines(ProfileDescriptions.Summary(Cafe, ProfileView.Lighting, KeyboardModel.Clipper.Iso));
        Assert.Equal("Layer 1 (on top): Colour wave, speed fast, direction left, 10 keys", lines[0]);
        Assert.Contains("Layer 2: Static, 1 key", lines);
        Assert.Contains("Layer 3: Rainbow wave, speed medium, direction right, all keys", lines);
        Assert.Contains("Win lock indicator: #FF0000", lines);
        Assert.Equal(["Layer 3: Rainbow wave, speed medium, direction right"], Lines(ProfileDescriptions.KeyDetails(Cafe, ProfileView.Lighting, Q)));
    }

    [Theory]
    [InlineData(Caps, "Esc / L Ctrl", "Caps Lock, Esc / L Ctrl")]
    [InlineData(E, "L Ctrl + C", "E, L Ctrl + C")]
    [InlineData(F, "", "F")]
    [InlineData(G, "Macro", "G, Macro")]
    [InlineData(H, "Text", "H, Text")]
    [InlineData(LeftShift, "Tap lock", "Left Shift, Tap lock")]
    [InlineData(J, "2 actions", "J, 2 actions")]
    [InlineData(K, "Unknown", "K, Unknown")]
    [InlineData(LeftCtrl, "Off", "Left Ctrl, Off")]
    [InlineData(Q, "", "Q")]
    public void AssignmentsHaveShortCaptions(byte key, string caption, string description)
    {
        KeyPicture picture = Key(Everyday, ProfileView.Assignments, key);
        Assert.Equal((caption, description), (picture.Caption, picture.Description));
    }

    [Fact]
    public void AssignmentDetailsSayWhatHappens()
    {
        Assert.Equal(
            ["On its own: Tap and hold", "Tap: Esc", "Hold: L Ctrl", "Hold starts after: 180 ms, or when another key is pressed", "With Fn: Normal"],
            Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Assignments, Caps)));
        Assert.Contains("Text: Hello world", Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Assignments, H)));
        Assert.Contains(Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Assignments, K)), line => line.StartsWith("Codes: ", StringComparison.Ordinal));
        Assert.Equal(["On its own: Normal"], Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Assignments, Keys.Fn)));
        Assert.Equal(["Changed on their own: 8 keys", "Changed with Fn: 1 key"], Lines(ProfileDescriptions.Summary(Everyday, ProfileView.Assignments, KeyboardModel.Clipper.Iso)));
    }

    [Fact]
    public void KeysThatAreNotOnTheKeyboardAreListedOnlyIfTheyDoSomething()
    {
        var bindings = new Dictionary<byte, KeyBindings>
        {
            [115] = new(null, new OffBinding()),
            [117] = new(new RemapBinding("A"), null),
            [100] = new(new RemapBinding("B"), null),
        };
        Profile profile = Everyday with { Assignments = new Part<Assignments>(new Assignments(bindings), null) };
        Assert.Contains("Not on this layout: Key 117", Lines(ProfileDescriptions.Summary(profile, ProfileView.Assignments, KeyboardModel.Clipper.Iso)));
        Assert.Contains("Not on this layout: Key 117, Backslash", Lines(ProfileDescriptions.Summary(profile, ProfileView.Assignments, KeyboardModel.Clipper.Ansi)));
    }

    [Fact]
    public void PressShowsDistancesRapidTriggerAndFlashTap()
    {
        Assert.Equal("0.8 mm\nRT 0.2\nFlashTap", Key(Everyday, ProfileView.Press, A).Caption);
        Assert.Equal("A, 0.8 mm, RT 0.2, FlashTap", Key(Everyday, ProfileView.Press, A).Description);
        Assert.Equal("2.0 mm", Key(Everyday, ProfileView.Press, C).Caption);
        string[] details = Lines(ProfileDescriptions.KeyDetails(Everyday, ProfileView.Press, A));
        Assert.Contains("Release: 0.7 mm", details);
        Assert.Contains("Rapid Trigger: On, continuous", details);
        Assert.Contains("FlashTap: On, paired with D, last key wins", details);
        string[] summary = Lines(ProfileDescriptions.Summary(Everyday, ProfileView.Press, KeyboardModel.Clipper.Ansi));
        Assert.Equal(["Press: 2.0 mm: most keys", ": 0.8 mm: A, D, S, W", ": 3.0 mm: Escape", "Rapid Trigger: A, D, S, W"], summary[..4]);
    }

    [Fact]
    public void OnlyThePartThatCannotBeReadIsMissing()
    {
        Assert.Contains("press distances: File 28202 is another kind of file", ProfileDescriptions.Problem(Games, ProfileView.Press));
        Assert.Null(ProfileDescriptions.Problem(Games, ProfileView.Lighting));
        Assert.Null(ProfileDescriptions.Problem(Games, ProfileView.Assignments));
        Assert.Null(ProfileDescriptions.Problem(Everyday, ProfileView.Press));
        Assert.StartsWith("?", Key(Games, ProfileView.Press, W).Caption, StringComparison.Ordinal);
        string[] details = Lines(ProfileDescriptions.KeyDetails(Games, ProfileView.Press, W));
        Assert.Contains("Press: Can't be read", details);
        Assert.Contains("Release: 0.7 mm", details);
    }

    [Fact]
    public void EveryKeyInEveryViewCanBeDescribedWithNothingReadable()
    {
        SimulatedKeyboard keyboard = SimulatedKeyboard.WithSampleProfiles();
        foreach (ushort id in keyboard.Files.Keys.Where(id => id is not (15 or 28000 or 28100 or 28200)).ToArray())
        {
            keyboard.Files.Remove(id);
        }

        foreach (Profile profile in Read(keyboard))
        {
            foreach (ProfileView view in Enum.GetValues<ProfileView>())
            {
                Assert.NotEmpty(ProfileDescriptions.Problem(profile, view)!);
                Assert.NotEmpty(ProfileDescriptions.Summary(profile, view, KeyboardModel.Clipper.Iso));
                foreach (byte key in KeyboardModel.Clipper.Iso.Keys)
                {
                    Assert.NotEmpty(Key(profile, view, key).Description);
                    Assert.NotEmpty(ProfileDescriptions.KeyDetails(profile, view, key));
                }
            }
        }
    }

    private static Profile[] Read(SimulatedKeyboard keyboard) => [.. ProfileReader.ReadAll(keyboard.Files, keyboard.Model).Select(entry => entry.Profile!)];

    private static KeyPicture Key(Profile profile, ProfileView view, byte key) => ProfileDescriptions.Key(profile, view, key);

    private static string[] Lines(IReadOnlyList<Detail> details) => [.. details.Select(d => $"{d.Name}: {d.Value}")];
}
