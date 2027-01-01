using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class FnLayerTests
{
    private const byte V = 25, G = 10, Z = 29, Q = 20, W = 26, LeftAlt = 107, Win = 108;
    private const int SwitchesAt = 14;
    private readonly ProfileEdits _edits = ProfileEditsTests.Edits(28100);

    [Theory]
    [InlineData(Q, "Profile 1", "Q with Fn, Profile 1, built in", KeyMark.None)]
    [InlineData(V, "\u2013", "V with Fn, nothing", KeyMark.None)]
    [InlineData(G, "Game Mode", "G with Fn, Game Mode, built in, can't be changed", KeyMark.Fixed)]
    [InlineData(Keys.Fn, "", "Fn, can't be changed", KeyMark.Fixed)]
    public void EveryKeyShowsItsBuiltInFunction(byte key, string caption, string description, KeyMark mark)
    {
        KeyPicture picture = Picture(key);
        Assert.Equal((caption, description, mark), (picture.Caption, picture.Description, picture.Mark));
    }

    /// <summary>The keys that docs/fn-layer.md lists as doing nothing, and no others.</summary>
    [Fact]
    public void TheTableCoversTheWholeKeyboard()
    {
        byte[] nothing = [4, 22, 7, 9, 5, 6, 25, 28, 24, 14, 27, 44, 106, 105, 100];
        byte[] both = [.. KeyboardModel.Clipper.Keys.Where(key => key != Keys.Fn)];
        Assert.Equal(nothing.Order(), both.Where(key => KeyboardModel.Clipper.Fn.BuiltIn(key) is null).Order());
        Assert.Equal((byte[])[10, 29, 107, 108, 122], both.Append(Keys.Fn).Where(KeyboardModel.Clipper.Fn.IsFixed).Order().ToArray());
    }

    [Fact]
    public void AKeyCanBeAssignedTurnedOffAndReset()
    {
        _edits.SetWithFn(Q, "Volume up");
        Assert.Equal(("Volume up", "Q with Fn, Volume up, your own action", KeyMark.OwnAction), (Picture(Q).Caption, Picture(Q).Description, Picture(Q).Mark));
        Assert.Equal(["With Fn: Sends Volume up", "Built-in function: Switch to profile 1"], Details(Q));
        Assert.Equal("", ProfileDescriptions.Key(_edits.Preview, ProfileView.Assignments, Q).Caption);

        _edits.SetWithFn(Q, ProfileDocument.Nothing);
        Assert.Equal(("Off", "Q with Fn, turned off", KeyMark.Off), (Picture(Q).Caption, Picture(Q).Description, Picture(Q).Mark));
        _edits.SetWithFn(W, "F5");
        Assert.Equal(["Your own actions: W", "Turned off: Q"], Summary()[..2]);
        Assert.StartsWith("Can't be changed: G, Z, Left Alt, Windows, Fn", Summary()[2], StringComparison.Ordinal);

        _edits.SetWithFn(Q, null);
        _edits.Undo();
        Assert.Equal("Off", Picture(Q).Caption);
        _edits.Redo();
        _edits.SetWithFn(W, null);
        Assert.False(_edits.IsChanged);
    }

    [Theory]
    [InlineData(G)]
    [InlineData(Z)]
    [InlineData(LeftAlt)]
    [InlineData(Win)]
    [InlineData(Keys.Fn)]
    public void SomeKeysNeverGetAnActionWithFn(byte key)
    {
        foreach (string? sends in (string?[])["B", ProfileDocument.Nothing, null])
        {
            Assert.Throws<InvalidDataException>(() => _edits.SetWithFn(key, sends));
        }

        Assert.False(_edits.IsChanged);
        foreach (string section in (string[])[$$$""" "remap":{"Fn+{{{Keys.Label(key)}}}":"B"} """, $$$""" "remap":{"fn + {{{Keys.Label(key)}}}":"Nothing"} """, $$$""" "macros":{"Fn+{{{Keys.Label(key)}}}":{"text":"B"}} """])
        {
            ProfileDocument file = ProfileDocument.Parse($$"""{"format":"clipper-profile","version":1,{{section}}}""");
            Assert.Throws<InvalidDataException>(() => ProfileEditor.Apply(_edits.Original, file));
            Assert.Throws<InvalidDataException>(() => _edits.Open(file));
        }
    }

    /// <summary>Web Hub can assign them. Such a profile stays as it is, whatever else changes.</summary>
    [Fact]
    public void AProfileThatAlreadyHasSuchAnActionKeepsIt()
    {
        StoredProfile stored = Stored(files =>
        {
            files[28109] = [0x75, 0, 0, 0, G, 1, 1, 0, 0xdc, 0x6d, 0x41, 0, 0, 0, 0, 0]; // file 28124
            files[28124] = [0x6e, 7, 1, 0, 0, 0, 0, 0, 1, 5];
            BitConverter.GetBytes((ushort)28109).CopyTo(files[28100], 6);
            files[28103][2 + G] = 0x21;
        });
        var edits = new ProfileEdits(stored);
        Assert.Equal("B", edits.WithFn(G));
        edits.SetWithFn(Q, "F5");
        edits.SetName("Other");
        Assert.Equal("B", new ProfileEdits(edits.Build()).WithFn(G));
        Assert.Throws<InvalidDataException>(() => edits.SetWithFn(G, "A"));
        KeyPicture picture = ProfileDescriptions.Key(edits.Preview, ProfileView.FnLayer, G);
        Assert.Equal(("B", "G with Fn, B, your own action, can't be changed", KeyMark.Fixed), (picture.Caption, picture.Description, picture.Mark));
    }

    /// <summary>In the switches, bit 2 is the key's function with Fn. Profiles 2 to 5 are delivered with it off for 16 keys.</summary>
    [Theory]
    [InlineData(true, 0x23, 0x23)]
    [InlineData(false, 0x21, 0x21)]
    public void ResetGivesBackWhatTheProfileCameWith(bool isFirstProfile, byte v, byte leftAlt)
    {
        StoredProfile stored = isFirstProfile ? _edits.Original : Stored(files =>
        {
            foreach (byte key in (byte[])[4, 22, 7, 9, 5, 6, 25, 28, 24, 14, 27, 44, 106, 105, 100, LeftAlt, Keys.Fn])
            {
                files[28103][2 + key] = 0x21;
            }
        });
        var edits = new ProfileEdits(stored);
        Assert.Equal(("\u2013", "nothing"), (ProfileDescriptions.Key(edits.Preview, ProfileView.FnLayer, V).Caption, ProfileDescriptions.Key(edits.Preview, ProfileView.FnLayer, V).Description.Split(", ")[1]));
        Assert.Equal(isFirstProfile ? "Calibrate" : "Off", ProfileDescriptions.Key(edits.Preview, ProfileView.FnLayer, LeftAlt).Caption);

        edits.SetWithFn(V, "F5");
        StoredProfile assigned = edits.Build();
        Assert.Equal(0x21, Switch(assigned, V));
        edits = new ProfileEdits(assigned);
        edits.SetWithFn(V, ProfileDocument.Nothing); // the same as a reset here
        StoredProfile reset = edits.Build();
        Assert.Equal((v, leftAlt), (Switch(reset, V), Switch(reset, LeftAlt)));
        Assert.Empty(reset.DifferencesFrom(stored));

        // Another change to the same key leaves its bit for Fn alone.
        edits = new ProfileEdits(stored);
        edits.SetKind(V, AssignmentKind.Remap);
        edits.SetRemap(V, "B");
        Assert.Equal(v & ~1, Switch(edits.Build(), V));
        edits.SetKind(V, AssignmentKind.Normal);
        Assert.False(edits.IsChanged);
    }

    /// <summary>One key's bit can be off in a profile that has it on elsewhere. That isn't ours to repair.</summary>
    [Fact]
    public void AnUnusualBitStaysWhenOnlyTheKeysOwnActionChanges()
    {
        StoredProfile stored = Stored(files => files[28103][2 + V] = 0x21);
        var edits = new ProfileEdits(stored);
        edits.SetKind(V, AssignmentKind.TapLock);
        Assert.Equal(0x20, Switch(edits.Build(), V));
    }

    private static byte Switch(StoredProfile profile, byte key) => profile.Parts.Single(part => part.At == SwitchesAt).Bytes[2 + key];

    private static StoredProfile Stored(Action<Dictionary<ushort, byte[]>> change)
    {
        Dictionary<ushort, byte[]> files = SimulatedKeyboard.WithSampleProfiles().Files.ToDictionary(file => file.Key, file => file.Value.ToArray());
        change(files);
        return StoredProfile.ReadAll(files, KeyboardModel.Clipper.Iso).Single(entry => entry.Id == 28100).Profile!;
    }

    private KeyPicture Picture(byte key) => ProfileDescriptions.Key(_edits.Preview, ProfileView.FnLayer, key);

    private string[] Details(byte key) => Lines(ProfileDescriptions.KeyDetails(_edits.Preview, ProfileView.FnLayer, key));

    private string[] Summary() => Lines(ProfileDescriptions.Summary(_edits.Preview, ProfileView.FnLayer, KeyboardModel.Clipper.Iso));

    private static string[] Lines(IReadOnlyList<Detail> details) => [.. details.Select(detail => $"{detail.Name}: {detail.Value}")];
}
