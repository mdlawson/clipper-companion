using System.Text;

namespace Clipper.Formats.Tests;

public class ProfileReaderTests
{
    private const byte A = 4;
    private const byte B = 5;
    private const byte LeftCtrl = 105;
    private const ushort ProfileId = 28000;

    private readonly Dictionary<ushort, byte[]> _files = new()
    {
        [15] = [0, 0, 1, 0, 0x60, 0x6d], // 28000
        [100] = [0x75, 0, 0, 0],
        [101] = [0x3d, 0xd4, 0, 0],
        [102] = [0x69, 0x6c, 0, 0],
        [103] = [0xaf, 0x0b, .. Enumerable.Repeat((byte)0x23, 123)],
        [104] = [0x30, 0, 1, A, 1, 20],
        [105] = [0x30, 0, 1, A, 1, 32],
        [106] = [0x30, 0, 1, A, 1, 19],
        [107] = [0x30, 0, 1, A, 1, 31],
        [108] = [0x36, 0, 1, A, 3, 20, 3, 4],
    };

    public ProfileReaderTests() => _files[ProfileId] = MakeProfile("Tést");

    [Fact]
    public void ReadsNameAndChangeTime()
    {
        Profile profile = Read();
        Assert.Equal("Tést", profile.Name);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), profile.ChangedAt);
        Assert.Empty(profile.UnknownParts);
    }

    [Fact]
    public void NoChangeTimeIsNull()
    {
        _files[ProfileId].AsSpan(2, 4).Clear();
        Assert.Null(Read().ChangedAt);
    }

    [Fact]
    public void ReadsDistancesAndRapidTrigger()
    {
        _files[104] = [0x30, 0, 2, A, 1, 20, B, 0, 5];
        Profile profile = Read();
        Assert.Equal(new Distance(true, 2.0), profile.Press.Value!.Keys[A]);
        Assert.Equal(new Distance(false, 0.5), profile.Press.Value.Keys[B]);
        Assert.Equal(3.2, profile.SecondPress.Value!.Keys[A].Millimetres);
        Assert.Equal(1.9, profile.Release.Value!.Keys[A].Millimetres);
        Assert.Equal(3.1, profile.SecondRelease.Value!.Keys[A].Millimetres);
        Assert.Equal(new RapidTrigger(true, true, 2.0, 0.3, 0.4), profile.RapidTrigger.Value!.Keys[A]);
    }

    [Fact]
    public void RapidTriggerFlagsAreSeparate()
    {
        _files[108] = [0x36, 0, 2, A, 1, 20, 3, 4, B, 2, 20, 3, 4];
        IReadOnlyDictionary<byte, RapidTrigger> keys = Read().RapidTrigger.Value!.Keys;
        Assert.Equal((true, false), (keys[A].IsOn, keys[A].IsContinuous));
        Assert.Equal((false, true), (keys[B].IsOn, keys[B].IsContinuous));
    }

    [Fact]
    public void APointerToAnotherKindOfFileOnlyAffectsThatPart()
    {
        Point(24, 102); // press distances point at the lighting list
        Profile profile = Read();
        Assert.Null(profile.Press.Value);
        Assert.Contains("another kind of file (starts 696c)", profile.Press.Problem);
        Assert.NotNull(profile.Lighting.Value);
        Assert.NotNull(profile.SecondPress.Value);
        Assert.NotNull(profile.RapidTrigger.Value);
        Assert.NotNull(profile.Assignments.Value);
    }

    [Fact]
    public void AMissingFileOnlyAffectsThatPart()
    {
        _files.Remove(108);
        Profile profile = Read();
        Assert.Equal("File 108 is missing.", profile.RapidTrigger.Problem);
        Assert.NotNull(profile.Press.Value);
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(102)]
    [InlineData(104)]
    [InlineData(108)]
    public void ATruncatedPartIsReported(ushort id)
    {
        _files[100] = [0x75, 0, 0, 0, A, 1, 0, 0, 200, 0, 0x41, 0, 0, 0, 0, 0];
        _files[101] = [0x3d, 0xd4, 1, 0, 93, 0, 1, 2, 3, 0];
        _files[102] = [0x69, 0x6c, 1, 0, 0, 0, 200, 0];
        _files[id] = _files[id][..^1];
        Profile profile = Read();
        string?[] problems =
            [profile.Assignments.Problem, profile.Properties.Problem, profile.Lighting.Problem, profile.Press.Problem, profile.RapidTrigger.Problem];
        Assert.Equal($"File {id} is damaged.", Assert.Single(problems, p => p is not null));
    }

    [Fact]
    public void AReferenceAfterTheUsualEndIsReportedAsUnknown()
    {
        _files[ProfileId] = [.. MakeProfile("Tést"), 0x39, 0x30];
        Assert.Contains("12345", Assert.Single(Read().UnknownParts));
    }

    [Fact]
    public void UnusableProfilesAreReportedNotThrown()
    {
        _files[ProfileId][0] = 0;
        Assert.Contains("not a profile", Entry().Problem);
        _files[ProfileId] = MakeProfile("Tést")[..^1];
        Assert.Contains("cut off", Entry().Problem);
        _files.Remove(ProfileId);
        Assert.Contains("missing", Entry().Problem);
    }

    [Fact]
    public void UnknownPartsAreListed()
    {
        Point(16, 104);
        Assert.Equal("File 104 at position 16 (starts 3000)", Assert.Single(Read().UnknownParts));
    }

    [Fact]
    public void ReadsLightingAndIgnoresStaleBytes()
    {
        _files[102] = [0x69, 0x6c, 3, 0, 0, 0, 200, 0, 0, 0, 201, 0, 0, 0, 202, 0];
        _files[200] = [0x7e, 0x20, 1, 0, 0, 0, 1, 255, 0x30, 0x20, 0x10, 2, A, B, 99, 98, 97];
        _files[201] = [0xff, 0x7b, 1, 5, 7, 0, 2, 255, 1, 2, 3, 128, 4, 5, 6, 1, A];
        _files[202] = [0x12, 0x34, 0, 9, 9, 0, 0, 0];
        IReadOnlyList<Part<Effect>> layers = Read().Lighting.Value!.Layers;

        Effect plain = layers[0].Value!;
        Assert.Equal("static", plain.Name);
        Assert.Equal(new Rgba(0x10, 0x20, 0x30, 255), plain.SingleColour);
        Assert.Equal([A, B], plain.Keys);

        Effect wave = layers[1].Value!;
        Assert.Equal(("colour wave", "fast", "anticlockwise"), (wave.Name, wave.SpeedName, wave.DirectionName));
        Assert.Equal([new Rgba(3, 2, 1, 255), new Rgba(6, 5, 4, 128)], wave.Colours);
        Assert.Null(wave.SingleColour);

        Effect unknown = layers[2].Value!;
        Assert.Equal(("unknown effect (1234)", "unknown (9)", "unknown (9)"), (unknown.Name, unknown.SpeedName, unknown.DirectionName));
        Assert.Null(unknown.KnownName);
    }

    [Theory]
    [InlineData(new byte[] { 0x7e, 0x20, 1, 0, 0, 0, 9, 255 })] // more colours than bytes
    [InlineData(new byte[] { 0x7e, 0x20, 1, 0, 0, 0, 0, 3, 4 })] // more keys than bytes
    [InlineData(new byte[] { 0x7e })]
    public void ADamagedLayerLeavesTheOthersReadable(byte[] damaged)
    {
        _files[102] = [0x69, 0x6c, 2, 0, 0, 0, 200, 0, 0, 0, 201, 0];
        _files[200] = damaged;
        _files[201] = [0x7e, 0x20, 1, 0, 0, 0, 0, 1, A];
        IReadOnlyList<Part<Effect>> layers = Read().Lighting.Value!.Layers;
        Assert.Equal("File 200 is damaged.", layers[0].Problem);
        Assert.NotNull(layers[1].Value);
    }

    [Theory]
    [InlineData(0x7e20, "static")]
    [InlineData(0x6500, "horizon")]
    [InlineData(0x2200, "watercolour")]
    [InlineData(0x87ab, "spiral rainbow")]
    [InlineData(0xff7b, "colour wave")]
    [InlineData(0xc090, "visor")]
    [InlineData(0x7ea0, "rain")]
    [InlineData(0xa209, "type ripple")]
    [InlineData(0xf9b1, "type gradient")]
    [InlineData(0x4cb9, "rainbow wave")]
    [InlineData(0xfaa5, "colour shift")]
    [InlineData(0x4fad, "colour pulse")]
    [InlineData(0x8700, "solid")]
    [InlineData(0xf4eb, "gradient")]
    [InlineData(0xae0a, "ripple")]
    [InlineData(0xea1f, "wave")]
    [InlineData(0x2800, "type")]
    [InlineData(0x02a4, "rainbow")]
    public void NamesEveryEffect(int type, string name) => Assert.Equal(name, new Effect((ushort)type, 0, 0, 0, [], []).Name);

    [Fact]
    public void ReadsFlashTapAndIndicators()
    {
        _files[101] =
        [
            0x3d, 0xd4, 6, 0, 0xfb, 0, 1, 0, 0, 0, 0xfc, 0, 2, 0, 0, 0, 0xfd, 0, 3, 2, 1, 0,
            0xfe, 0, A, 0, 0, 0, 0xff, 0, B, 0, 0, 0, 0x17, 1, 6, 5, 4, 0,
        ];
        ProfileProperties properties = Read().Properties.Value!;
        Assert.Equal(new FlashTap(true, 2, new Rgba(1, 2, 3, 255), A, B), properties.FlashTap);
        Assert.Equal("first key wins", properties.FlashTap!.ModeName);
        Assert.Equal(("Rapid Trigger", new Rgba(4, 5, 6, 255)), Assert.Single(properties.Indicators));
    }

    [Fact]
    public void NoFlashTapSettingsIsNull() => Assert.Null(Read().Properties.Value!.FlashTap);

    [Fact]
    public void ReadsRemapsOnBothLayers()
    {
        Assign(A, (0, 200, 0x41, 0), (1, 201, 0x41, 0));
        _files[200] = [0x6e, 7, 1, 0, 0, 0, 0, 0, 2, 224, 6];
        _files[201] = [0x6e, 7, 3, 0, 0, 0, 0, 0, 233, 0];
        Assert.Equal(new KeyBindings(new RemapBinding("L Ctrl + C"), new RemapBinding("Volume up")), Bindings(A));
    }

    [Fact]
    public void ReadsMouseButtons()
    {
        Assign(A, (0, 200, 0x41, 0));
        _files[200] = [0x6e, 7, 2, 0, 0, 0, 0, 0, 2];
        Assert.Equal(new RemapBinding("Right click"), Bindings(A).Own);
    }

    [Theory]
    [InlineData(0x8004, false)]
    [InlineData(0x88004, true)]
    public void ReadsTapAndHold(uint options, bool isHeldByOtherKey)
    {
        Assign(A, (0x200, 200, 0x7000, 0), (0x40, 201, options, 180));
        _files[200] = Sends(A);
        _files[201] = Sends(224);
        Assert.Equal(new TapHoldBinding("A", "L Ctrl", 180, isHeldByOtherKey), Bindings(A).Own);
    }

    [Fact]
    public void ReadsTapLockOnlyWhenTheKeySendsItself()
    {
        Assign(LeftCtrl, (0, 200, 0x8009, 150));
        _files[200] = Sends(224);
        Assert.Equal(new TapLockBinding(), Bindings(LeftCtrl).Own);
        _files[200] = Sends(225);
        Assert.IsType<UnknownBinding>(Bindings(LeftCtrl).Own);
    }

    [Theory]
    [InlineData(0x31, 0, false)]
    [InlineData(0x71, 0, false)] // stops when the key is let go, but plays only once
    [InlineData(0x71, 1, true)]
    [InlineData(0x71, 2, true)]
    [InlineData(0x71, 3, false)]
    public void ReadsMacros(uint options, byte end, bool isWhileHeld)
    {
        Assign(A, (0, 200, options, 0));
        _files[200] = [0xac, 0x30, 2, 0, .. new byte[12], 1, 224, 12, 50, 1, 6, 0, 0, 7, 0x2c, 1, 2, 6, 2, 224, end];
        var macro = Assert.IsType<MacroBinding>(Bindings(A).Own);
        Assert.Equal(["L Ctrl down", "50 ms", "C down", "300 ms", "C up", "L Ctrl up"], macro.Steps);
        Assert.Equal(isWhileHeld, macro.IsWhileHeld);
    }

    [Fact]
    public void AMacroThatRepeatsWithoutTheKeyIsUnknown()
    {
        Assign(A, (0, 200, 0x31, 0));
        _files[200] = [0xac, 0x30, 1, 0, .. new byte[12], 1, 6, 12, 50, 2, 6, 0, 2];
        Assert.IsType<UnknownBinding>(Bindings(A).Own);
        _files[200] = [0xac, 0x30, 1, 0, .. new byte[12], 1, 6, 2, 6, 12, 50, 12, 2]; // the end of a wait, not of the macro
        Assert.False(Assert.IsType<MacroBinding>(Bindings(A).Own).IsWhileHeld);
    }

    [Theory]
    [InlineData(new byte[] { 9, 1 })] // unknown step
    [InlineData(new byte[] { 1 })] // cut off
    [InlineData(new byte[] { 7, 1 })]
    [InlineData(new byte[] { 1, 250 })] // unknown key
    [InlineData(new byte[] { })]
    public void UnreadableMacrosAreUnknown(byte[] steps)
    {
        Assign(A, (0, 200, 0x31, 0));
        _files[200] = [0xac, 0x30, 1, 0, .. new byte[12], .. steps];
        Assert.IsType<UnknownBinding>(Bindings(A).Own);
    }

    [Fact]
    public void ReadsTypedText()
    {
        Assign(A, (0, 200, 0x31, 0));
        _files[200] = [0xac, 3, 0, 0, 0, 0, 5, 0, .. new byte[8], .. "Hello"u8];
        Assert.Equal(new TextBinding("Hello"), Bindings(A).Own);
        _files[200][6] = 6;
        Assert.IsType<UnknownBinding>(Bindings(A).Own);
    }

    [Fact]
    public void ReadsSeveralActions()
    {
        Assign(A, (0x200, 200, 0x40001, 0), (0x40, 201, 0x500, 0));
        _files[200] = Sends(A);
        _files[201] = Sends(B);
        var several = Assert.IsType<MultiActionBinding>(Bindings(A).Own);
        Assert.Equal(3.2, several.DeepPress);
        Assert.Equal([("A", "press to release"), ("B", "deep press")], several.Actions);
    }

    [Fact]
    public void AnythingElseIsUnknownWithItsCodeButNotItsContents()
    {
        Assign(A, (0, 200, 0x12345678, 7));
        _files[200] = [0xac, 3, 0, 0, 0, 0, 6, 0, .. new byte[8], .. "secret"u8];
        Assert.Equal("flags 0000, options 12345678, delay 7, file 200 kind ac03", Assert.Single(Assert.IsType<UnknownBinding>(Bindings(A).Own).Codes));

        _files.Remove(200);
        Assert.Contains("file 200 missing", Assert.Single(Assert.IsType<UnknownBinding>(Bindings(A).Own).Codes));
    }

    [Fact]
    public void KeysThatAreSwitchedOffAreShown()
    {
        _files[103][2 + 41] = 0x22; // Esc itself off
        _files[103][2 + 42] = 0x21; // Backspace off with Fn
        _files[103][2 + A] = 0x21; // usual for A
        IReadOnlyDictionary<byte, KeyBindings> keys = Read().Assignments.Value!.Keys;
        Assert.Equal(new KeyBindings(new OffBinding(), null), keys[41]);
        Assert.Equal(new KeyBindings(null, new OffBinding()), keys[42]);
        Assert.DoesNotContain(A, keys.Keys);
    }

    [Fact]
    public void AProfileWithoutActionsHasNone()
    {
        Point(6, 0);
        Part<Assignments> assignments = Read().Assignments;
        Assert.Null(assignments.Problem);
        Assert.Empty(assignments.Value!.Keys);
    }

    [Fact]
    public void RandomDamageNeverThrows()
    {
        _files[102] = [0x69, 0x6c, 1, 0, 0, 0, 200, 0];
        _files[200] = [0x7e, 0x20, 1, 0, 0, 0, 1, 255, 0x30, 0x20, 0x10, 2, A, B];
        _files[100] = [0x75, 0, 0, 0, A, 2, 0, 0, 201, 0, 0x31, 0, 0, 0, 0, 0, 1, 0, 202, 0, 0x41, 0, 0, 0, 0, 0];
        _files[201] = [0xac, 0x30, 1, 0, .. new byte[12], 1, 6, 12, 5, 2, 6, 0, 0];
        _files[202] = Sends(5);
        var random = new Random(42);
        for (int i = 0; i < 20_000; i++)
        {
            Dictionary<ushort, byte[]> damaged = _files.ToDictionary(f => f.Key, f => (byte[])f.Value.Clone());
            foreach (ushort id in random.GetItems([.. damaged.Keys], 3))
            {
                byte[] file = damaged[id];
                if (file.Length > 0 && random.Next(2) == 0)
                {
                    file[random.Next(file.Length)] = (byte)random.Next(256);
                }
                else
                {
                    damaged[id] = file[..random.Next(file.Length + 1)];
                }
            }

            foreach (ProfileEntry entry in ProfileReader.ReadAll(damaged, KeyboardModel.Clipper))
            {
                Assert.True(entry.Profile is null != entry.Problem is null);
            }
        }
    }

    private static byte[] Sends(params byte[] usages) => [0x6e, 7, 1, 0, 0, 0, 0, 0, (byte)usages.Length, .. usages];

    private static byte[] MakeProfile(string name)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        byte[] profile = [0x1e, 0xf1, .. BitConverter.GetBytes(1767323045u), .. new byte[24], (byte)nameBytes.Length, 0, .. nameBytes, 0, .. new byte[6]];
        int end = 33 + nameBytes.Length;
        (int Offset, byte Id)[] parts = [(6, 100), (8, 101), (12, 102), (14, 103), (24, 104), (26, 105), (end, 106), (end + 2, 107), (end + 4, 108)];
        foreach ((int offset, byte id) in parts)
        {
            profile[offset] = id;
        }

        return profile;
    }

    private void Point(int offset, byte id) => _files[ProfileId][offset] = id;

    private void Assign(byte key, params (ushort Flags, byte File, uint Options, ushort Delay)[] actions) =>
        _files[100] =
        [
            0x75, 0, 0, 0, key, (byte)actions.Length,
            .. actions.SelectMany(a => (byte[])[.. BitConverter.GetBytes(a.Flags), a.File, 0, .. BitConverter.GetBytes(a.Options), .. BitConverter.GetBytes(a.Delay)]),
        ];

    private ProfileEntry Entry() => Assert.Single(ProfileReader.ReadAll(_files, KeyboardModel.Clipper));

    private Profile Read() => Entry().Profile!;

    private KeyBindings Bindings(byte key) => Read().Assignments.Value!.Keys[key];
}
