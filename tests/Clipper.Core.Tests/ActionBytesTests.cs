using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>The bytes of key actions, written by hand from docs/formats.md. Never take the expected bytes from what the app writes.</summary>
public class ActionBytesTests
{
    private const int Actions = 6, Switches = 14, SecondPress = 26, SecondRelease = 47;

    [Theory]
    [InlineData("a key", """ "remap":{"Q":"Z"} """, 0x14, 0x22, "1401 0000 0000 41000000 0000", "6e07010000000000 01 1d")]
    [InlineData("two keys with Fn", """ "remap":{"Fn+2":"L Ctrl + C"} """, 0x1f, 0x21, "1f01 0100 0000 41000000 0000", "6e07010000000000 02 e006")]
    [InlineData("a mouse button", """ "remap":{"Q":"Right click"} """, 0x14, 0x22, "1401 0000 0000 41000000 0000", "6e07020000000000 02")]
    [InlineData("a media key", """ "remap":{"Q":"Volume up"} """, 0x14, 0x22, "1401 0000 0000 41000000 0000", "6e07030000000000 e900")]
    [InlineData("tap and hold", """ "tapHold":{"Caps":{"tap":"Esc","hold":"L Ctrl","holdMs":180}} """, 0x39, 0x22,
        "3902 0002 0000 00700000 0000 4000 0000 04800000 b400", "6e07010000000000 01 29", "6e07010000000000 01 e0")]
    [InlineData("Tap Lock", """ "tapLock":["R Shift"] """, 0x6e, 0x22, "6e01 0000 0000 09800000 9600", "6e07010000000000 01 e5")]
    [InlineData("a macro", """ "macros":{"Q":{"steps":["Q down","50 ms","Q up"]}} """, 0x14, 0x22,
        "1401 0000 0000 31000000 0000", "ac30 0100 000000000000000000000000 0114 0c32 0214 0000")]
    [InlineData("a macro with long waits, repeated while held", """ "macros":{"Q":{"steps":["C down","255 ms","256 ms","60000 ms","C up"],"whileHeld":true}} """, 0x14, 0x22,
        "1401 0000 0000 71000000 0000", "ac30 0200 000000000000000000000000 0106 0cff 070001 00 0760ea 0206 000002")]
    [InlineData("a full block, repeated while held", """ "macros":{"Q":{"steps":["C down","50 ms","C up","200 ms"],"whileHeld":true}} """, 0x14, 0x22,
        "1401 0000 0000 71000000 0000", "ac30 0200 000000000000000000000000 0106 0c32 0206 0cc8 0000000000000002")]
    [InlineData("typed text with Fn", """ "macros":{"Fn+Q":{"text":"Hi!"}} """, 0x14, 0x21, "1401 0100 0000 31000000 0000", "ac03 00000000 0300 0000000000000000 486921")]
    [InlineData("several actions", """ "multiAction":{"1":{"deepAt":3.0,"actions":[{"key":"1","when":"press to release"},{"key":"A","when":"deep press"}]}} """, 0x1e, 0x02,
        "1e02 0002 0000 01000400 0000 4000 0000 00050000 0000", "6e07010000000000 01 1e", "6e07010000000000 01 04")]
    [InlineData("one key at every point", """ "multiAction":{"1":{"deepAt":3.0,"actions":[{"key":"B","when":"press"},{"key":"B","when":"deep press"},{"key":"B","when":"deep release"},{"key":"B","when":"release"}]}} """,
        0x1e, 0x02, "1e01 0002 0000 c30f0000 0000", "6e07010000000000 01 05")]
    public void ActionsAreWrittenAsDescribed(string what, string section, int key, int keySwitch, string map, params string[] files)
    {
        StoredProfile before = ProfileEditsTests.Edits(28100).Original, after = Apply(before, section);

        StoredPart actions = Part(after, Actions);
        Assert.Equal("75000000" + Plain(map), Convert.ToHexStringLower(actions.Bytes));
        Assert.Equal(files.Select(Plain), actions.Files.Select(file => Convert.ToHexStringLower(file.Bytes)));
        Assert.True(actions.Files.Select((file, i) => file.At == 8 + (10 * i)).All(isRight => isRight), what);

        byte[] switches = [.. Part(before, Switches).Bytes];
        Assert.Equal(0x23, switches[2 + key]);
        switches[2 + key] = (byte)keySwitch;
        Assert.Equal(switches, Part(after, Switches).Bytes);

        // Read back, it is what was asked for.
        Assert.Empty(ProfileEditor.Apply(after, after.Document).DifferencesFrom(after));
        Assert.Contains(Plain(section)[..12], Plain(after.Document.ToJson()), StringComparison.Ordinal);
    }

    [Fact]
    public void ADeepPressHasItsOwnDistances()
    {
        StoredProfile before = ProfileEditsTests.Edits(28100).Original;
        StoredProfile after = Apply(before, """ "multiAction":{"1":{"deepAt":2.8,"actions":[{"key":"1","when":"deep press"}]}} """);
        foreach ((int at, byte old, byte now) in ((int, byte, byte)[])[(SecondPress, 32, 28), (SecondRelease, 31, 27)])
        {
            byte[] expected = [.. Part(before, at).Bytes];
            int key = 3 + (3 * Enumerable.Range(0, expected[2]).Single(i => expected[3 + (3 * i)] == 30));
            Assert.Equal([30, 1, old], expected[key..(key + 3)]);
            expected[key + 2] = now;
            Assert.Equal(expected, Part(after, at).Bytes);
        }
    }

    [Fact]
    public void AKeySwitchedOffHasNoAction()
    {
        StoredProfile after = Apply(ProfileEditsTests.Edits(28100).Original, """ "remap":{"Q":"Nothing","Fn+2":"Nothing"} """);
        Assert.DoesNotContain(after.Parts, part => part.At == Actions);
        Assert.Equal([0, 0], after.Raw[6..8]);
        Assert.Equal((0x22, 0x21), (Part(after, Switches).Bytes[2 + 20], Part(after, Switches).Bytes[2 + 31]));
    }

    /// <summary>16 blocks with the byte that repeats it: 63 steps of two bytes.</summary>
    [Fact]
    public void AMacroThatRepeatsHasALimitOfItsOwn()
    {
        StoredProfile before = ProfileEditsTests.Edits(28100).Original;
        byte[] macro = Part(Apply(before, Repeated(31, "9 ms")), Actions).Files.Single().Bytes;
        Assert.Equal((144, 16, 0, 2), (macro.Length, macro[2], macro[^2], macro[^1]));
        Assert.Contains("60 steps", Assert.Throws<InvalidDataException>(() => Apply(before, Repeated(32))).Message);
        Assert.Equal(16 + 128, Part(Apply(before, Repeated(32).Replace("true", "false", StringComparison.Ordinal)), Actions).Files.Single().Bytes.Length);

        static string Repeated(int presses, params string[] more) =>
            $$$""" "macros":{"Q":{"steps":[{{{string.Join(",", Enumerable.Repeat("\"A down\",\"A up\"", presses).Concat(more.Select(step => $"\"{step}\"")))}}}],"whileHeld":true}} """;
    }

    [Fact]
    public void TheLongestMacroAndTextFit()
    {
        string steps = string.Join(",", Enumerable.Repeat("\"A down\",\"A up\"", 200));
        byte[] macro = Part(Apply(ProfileEditsTests.Edits(28100).Original, $$$""" "macros":{"Q":{"steps":[{{{steps}}}]}} """), Actions).Files.Single().Bytes;
        Assert.Equal((816, 100, 0), (macro.Length, macro[2], macro[3])); // 100 blocks of 8 bytes
        byte[] text = Part(Apply(ProfileEditsTests.Edits(28100).Original, $$$""" "macros":{"Q":{"text":"{{{new string('x', 200)}}}"}} """), Actions).Files.Single().Bytes;
        Assert.Equal((216, 200, 0), (text.Length, text[6], text[7]));
        Assert.Throws<InvalidDataException>(() => Apply(ProfileEditsTests.Edits(28100).Original, $$$""" "macros":{"Q":{"steps":[{{{steps}}},"1 ms"]}} """));
        Assert.Throws<InvalidDataException>(() => Apply(ProfileEditsTests.Edits(28100).Original, $$$""" "macros":{"Q":{"text":"{{{new string('x', 201)}}}"}} """));
    }

    [Fact]
    public void AMacroThatStaysTheSameKeepsItsBytes()
    {
        StoredProfile one = Apply(ProfileEditsTests.Edits(28100).Original, """ "macros":{"Q":{"steps":["A down","A up"]}} """);
        StoredProfile two = Apply(one, """ "remap":{"Z":"X"} """);
        Assert.Contains(Convert.ToHexStringLower(Part(one, Actions).Files.Single().Bytes), Part(two, Actions).Files.Select(file => Convert.ToHexStringLower(file.Bytes)));
    }

    private static StoredProfile Apply(StoredProfile profile, string section) =>
        ProfileEditor.Apply(profile, ProfileDocument.Parse($$"""{"format":"clipper-profile","version":1,{{section}}}"""));

    private static StoredPart Part(StoredProfile profile, int at) => profile.Parts.Single(part => part.At == at);

    private static string Plain(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
}
