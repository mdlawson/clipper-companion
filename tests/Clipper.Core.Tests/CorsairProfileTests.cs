using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Clipper.Formats;

namespace Clipper.Core.Tests;

/// <summary>
/// Corsair's files, made and read here by hand from docs/formats.md. The app was also compared with one file from Web Hub, which is not in the repository.
/// </summary>
public class CorsairProfileTests
{
    private const string Several = """
        {"format":"clipper-profile","version":1,"name":"Büro","rapidTrigger":{"A":{"press":0.2,"release":0.3}},"tapHold":{"Caps":{"tap":"Esc","hold":"L Ctrl"}},"remap":{"2":"3","Fn+W":"Nothing"},
         "macros":{"Q":{"steps":["Q down","50 ms","Q up"]},"Z":{"text":"Hello"}},"tapLock":["R Shift"],
         "multiAction":{"W":{"deepAt":3.2,"actions":[{"key":"W","when":"press to release"}]}}}
        """;

    // The name of each part, and where the profile file refers to it when its name has 5 bytes.
    private static readonly (string Name, int At)[] Parts =
        [("x7f2", 8), ("p3k9", 12), ("q5j1", 6), ("y9c3", 14), ("d4g8", 24), ("f1l7", 26), ("n6m2", 38), ("k3a9", 40), ("v8t5", 42)];

    [Fact]
    public void BytesAreDisguisedAsDescribed()
    {
        Assert.Equal([0x09, 0xc0, 0x85, 0x06], Convert.FromBase64String(Mask([0x00, 0x3d, 0xd4, 0xff])));
        JsonNode file = JsonNode.Parse(CorsairProfile.Write(With(Several), "2.0.70"))!;
        Assert.StartsWith("wIU", file["m8z1"]!["x7f2"]!.GetValue<string>(), StringComparison.Ordinal); // 3d d4
    }

    [Fact]
    public void AFileHasEveryPartAndAChecksum()
    {
        StoredProfile profile = With(Several);
        Assert.Equal(5, profile.Raw[30]);
        JsonObject file = JsonNode.Parse(CorsairProfile.Write(profile, "2.0.70"))!.AsObject();

        Assert.Equal(["schemaVersion", "pid", "deviceType", "firmwareVersion", "profileName", "color", "features", "m8z1", "z3x9"], file.Select(entry => entry.Key));
        Assert.Equal((1, "2b31", "keyboard", "2.0.70", "Büro", "111001110000"),
            (file["schemaVersion"]!.GetValue<int>(), Text(file["pid"]), Text(file["deviceType"]), Text(file["firmwareVersion"]), Text(file["profileName"]), Text(file["features"])));
        JsonObject contents = file["m8z1"]!.AsObject();
        Assert.Equal(["x7f2", "p3k9", "r8w4", "q5j1", "b2h6", "m4p8", "y9c3", "d4g8", "f1l7", "n6m2", "k3a9", "v8t5"], contents.Select(entry => entry.Key));
        Assert.Empty(contents["m4p8"]!.AsArray());
        foreach ((string name, int at) in Parts)
        {
            StoredPart part = profile.Parts.Single(part => part.At == at);
            Assert.Equal(part.Bytes, Unmask(contents[name]));
            if ((name switch { "p3k9" => "r8w4", "q5j1" => "b2h6", _ => null }) is { } list)
            {
                Assert.NotEmpty(part.Files);
                Assert.Equal(
                    part.Files.Select(sub => $"{sub.At}: {Convert.ToHexString(sub.Bytes)}"),
                    contents[list]!.AsArray().Select(entry => $"{BitConverter.ToInt32(Unmask(entry!["t9v3"]))}: {Convert.ToHexString(Unmask(entry["u2k7"]))}"));
            }
        }

        Assert.Equal(Checksum(file), Text(file["z3x9"]));
    }

    /// <summary>As in a file from Web Hub whose keys only send other keys.</summary>
    [Fact]
    public void AFileWithSimpleActionsHasNoEmptyList()
    {
        StoredProfile profile = With("""{"format":"clipper-profile","version":1,"name":"Büro","remap":{"Q":"A","Fn+W":"Mute"}}""");
        JsonObject contents = JsonNode.Parse(CorsairProfile.Write(profile, "2.0.70"))!["m8z1"]!.AsObject();
        Assert.Equal(["x7f2", "p3k9", "r8w4", "q5j1", "b2h6", "y9c3", "d4g8", "f1l7", "n6m2", "k3a9", "v8t5"], contents.Select(entry => entry.Key));
    }

    [Theory]
    [InlineData("""{"format":"clipper-profile","version":1}""")]
    [InlineData(Several)]
    public void AFileCanBeOpenedIntoAnyProfile(string document)
    {
        StoredProfile profile = With(document);
        string made = Make(profile);
        Assert.True(CorsairProfile.IsCorsairFile(made));
        Assert.Equal(profile.Document.ToJson(), CorsairProfile.Read(made, ProfileEditsTests.Edits(28100).Original).ToJson());
        Assert.Equal(profile.Document.ToJson(), CorsairProfile.Read(made, With("""{"format":"clipper-profile","version":1,"name":"Another","remap":{"Q":"A"}}""")).ToJson());
        Assert.Equal(profile.Document.ToJson(), CorsairProfile.Read(CorsairProfile.Write(profile, "2.0.70"), ProfileEditsTests.Edits(28100).Original).ToJson());
    }

    [Fact]
    public void AnOpenedFileCanBeUndoneAndSavedAgain()
    {
        ProfileEdits edits = ProfileEditsTests.Edits(28100);
        string file = CorsairProfile.Write(With(Several), "2.0.70");
        edits.Open(CorsairProfile.Read(file, edits.Original));
        Assert.True(edits.IsChanged);
        Assert.Equal(file, edits.ToCorsairFile("2.0.70"));
        edits.Undo();
        Assert.False(edits.IsChanged);
    }

    /// <summary>With a deep press and no Fn action, all switches of a key are off, like those of a key that doesn't exist.</summary>
    [Fact]
    public void AKeyWithNothingLeftOnCanStillBeChanged()
    {
        ProfileEdits edits = ProfileEditsTests.Edits(28100);
        StoredProfile saved = With(Several);
        Assert.Contains("\"Fn+W\": \"Nothing\"", saved.Document.ToJson(), StringComparison.Ordinal);

        ProfileDocument without = saved.Document.Copy();
        without.MultiAction!.Remove("W");
        without.Remap!.Remove("Fn+W");
        StoredProfile back = ProfileEditor.Apply(saved, without);
        Assert.Equal(edits.Original.Parts.Single(part => part.At == 14).Bytes[2 + 26], back.Parts.Single(part => part.At == 14).Bytes[2 + 26]);
    }

    [Fact]
    public void DamagedAndForeignFilesAreRefused()
    {
        StoredProfile open = ProfileEditsTests.Edits(28100).Original;
        string good = Make(open);
        Assert.False(CorsairProfile.IsCorsairFile(open.Document.ToJson()));
        Assert.Throws<InvalidDataException>(() => CorsairProfile.IsCorsairFile("{"));
        foreach (Action<JsonObject> damage in (Action<JsonObject>[])
        [
            file => file["schemaVersion"] = 2,
            file => file["schemaVersion"] = "1",
            file => file["pid"] = "2b32",
            file => file.Remove("pid"),
            file => file.Remove("z3x9"),
            file => file["z3x9"] = 5,
            file => file["features"] = "111111111111",
            file => file["m8z1"] = "text",
            file => file["m8z1"]!["x7f2"] = "AAAA",
            file => file["m8z1"]!.AsObject().Remove("d4g8"),
        ])
        {
            JsonObject file = JsonNode.Parse(good)!.AsObject();
            damage(file);
            Assert.Throws<InvalidDataException>(() => CorsairProfile.Read(file.ToJsonString(), open));
        }

        JsonObject renamed = JsonNode.Parse(good)!.AsObject();
        renamed["profileName"] = "😀😀😀😀"; // the checksum leaves out the name; a letter is never cut in half
        renamed["color"] = "#123456";
        Assert.Equal("😀😀😀", CorsairProfile.Read(renamed.ToJsonString(), open).Name);
        renamed["profileName"] = " ";
        Assert.Equal("Imported", CorsairProfile.Read(renamed.ToJsonString(), open).Name);
        Assert.Equal("CLIPPER PRO MINI 60 - Caf____.cprofile", CorsairProfile.SuggestedFileName("Café 日本", KeyboardModel.Clipper));
    }

    private static StoredProfile With(string document) => ProfileEditor.Apply(ProfileEditsTests.Edits(28100).Original, ProfileDocument.Parse(document));

    /// <summary>A file made without the app's own code for it.</summary>
    private static string Make(StoredProfile profile)
    {
        int moved = profile.Raw[30] - 5; // references after the name move with its length
        var contents = new JsonObject();
        foreach ((string name, int at) in Parts)
        {
            if (profile.Parts.SingleOrDefault(part => part.At == (at < 30 ? at : at + moved)) is not { } part)
            {
                continue;
            }

            contents[name] = Mask(part.Bytes);
            if ((name switch { "p3k9" => "r8w4", "q5j1" => "b2h6", _ => null }) is { } list)
            {
                contents[list] = new JsonArray([.. part.Files.Select(file => new JsonObject { ["t9v3"] = Mask(BitConverter.GetBytes(file.At)), ["u2k7"] = Mask(file.Bytes) })]);
            }
        }

        var root = new JsonObject
        {
            ["schemaVersion"] = 1, ["pid"] = "2b31", ["deviceType"] = "keyboard", ["firmwareVersion"] = "2.0.70",
            ["profileName"] = profile.Name, ["color"] = "#ffffff", ["features"] = "111001110000", ["m8z1"] = contents,
        };
        root["z3x9"] = Checksum(root);
        return root.ToJsonString();
    }

    private static string Checksum(JsonObject file)
    {
        JsonObject rest = file.DeepClone().AsObject();
        foreach (string name in (string[])["profileName", "color", "z3x9"])
        {
            rest.Remove(name);
        }

        string json = rest.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private static string Text(JsonNode? node) => node!.GetValue<string>();

    private static string Mask(byte[] bytes) => Convert.ToBase64String([.. bytes.Select(b => (byte)((b + 3) * 3))]);

    /// <summary>Finds each byte by trying, so that this doesn't repeat the app's calculation.</summary>
    private static byte[] Unmask(JsonNode? text) =>
        [.. Convert.FromBase64String(Text(text)).Select(hidden => (byte)Enumerable.Range(0, 256).Single(b => (byte)((b + 3) * 3) == hidden))];
}
