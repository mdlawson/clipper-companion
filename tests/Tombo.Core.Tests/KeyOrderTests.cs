using System.Security.Cryptography;
using System.Text;
using Tombo.Core.Simulation;
using Tombo.Formats;

namespace Tombo.Core.Tests;

/// <summary>Fn and the right Alt key were once drawn in each other's place. Moving them in the picture must not change what is written.</summary>
public class KeyOrderTests
{
    private const byte Fn = 122, RightAlt = 111, Space = 44, Menu = 101;

    [Theory]
    [InlineData(true, "ffcaf81bfc2cb3841f1f26751f4c9bb540f51366")]
    [InlineData(false, "66cca37fea8d1513cbef03973311eb9e403fab32")]
    public void EditsGiveTheSameBytesAsBeforeTheKeysWereMoved(bool isIso, string expected)
    {
        StoredProfile original = StoredProfile.ReadAll(SimulatedKeyboard.WithSampleProfiles().Files, KeyboardModel.Clipper.Layout(isIso)).Single(profile => profile.Id == 28100).Profile!;
        var result = new StringBuilder();
        foreach (Action<ProfileEdits> edit in (Action<ProfileEdits>[])
        [
            e => e.SetColour([Fn], "#ff0000"),
            e => e.SetColour([RightAlt], "#00ff00"),
            e => e.SetColour([Space, RightAlt, Fn, Menu], "#0000ff"),
            e => e.SetColour(KeyboardModel.Clipper.Layout(isIso).SortForFile([.. KeyboardModel.Clipper.Layout(isIso).Rows.SelectMany(row => row).Select(key => key.Code)]), "#123456"), // Ctrl+A,
            e => e.SetPress([RightAlt], 1.2),
            e => e.SetPress([Space, RightAlt, Menu], 0.8),
            e => e.SetWithFn(RightAlt, "F5"),
        ])
        {
            var edits = new ProfileEdits(original);
            edits.SetColour(KeyboardModel.Clipper.Layout(isIso).Keys, null); // the lighting of the sample, and the order of its keys, are not what this is about
            edits.SetColour(KeyboardModel.Clipper.Layout(isIso).Keys, "#654321");
            edit(edits);
            StoredProfile built = edits.Build();
            result.Append(edits.ToFile().Replace("\"tombo-profile\"", "\"clipper-profile\"")).Append(Convert.ToHexString(built.Raw)); // the name from when these were made
            foreach (StoredPart part in built.Parts)
            {
                result.Append(part.At).Append(Convert.ToHexString(part.Bytes)).AppendJoin(' ', part.Files.Select(file => Convert.ToHexString(file.Bytes)));
            }
        }

        Assert.Equal(expected, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(result.ToString())))[..40]);
    }
}
