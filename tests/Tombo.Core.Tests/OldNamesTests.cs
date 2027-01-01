using Tombo.Core.Simulation;
using Tombo.Formats;
using Xunit;

namespace Tombo.Core.Tests;

/// <summary>Files from before the app was called Tombo have other names in them. They open, and are written with the new names.</summary>
public class OldNamesTests
{
    [Fact]
    public void AnOldBackupOpens()
    {
        string json = Read().ToJson(), old = Old(json, "backup");

        Assert.Equal(json, Backup.Parse(old).ToJson());
        Assert.True(FileFormats.LooksLikeBackup(old));
        Assert.Equal(Backup.FileFormat, SettingsEdits.FormatOf(old));
    }

    [Theory]
    [InlineData("""{"format":"clipper-profile","version":1,"name":"Old","remap":{"Q":"A"}}""")]
    [InlineData("""{"format":"clipper-profile","version":2,"name":"Old","note":"Why"}""")]
    public void AnOldProfileOpens(string old)
    {
        ProfileDocument document = ProfileDocument.Parse(old);

        Assert.Equal("Old", document.Name);
        Assert.Contains("\"tombo-profile\"", document.ToJson());
        Assert.DoesNotContain("clipper", document.ToJson());
    }

    [Fact]
    public void OldSettingsAndGameModeOpen()
    {
        Backup backup = Read();
        var edits = new SettingsEdits(StoredSettings.Read(backup.Properties, backup.Files, backup.Model));

        edits.Open("""{"format":"clipper-keyboard","version":1,"brightness":40}""");
        Assert.Equal(40, edits.Board!.Brightness);
        Assert.Contains("\"tombo-keyboard\"", edits.Board.ToJson());

        string game = edits.Game!.ToJson();
        edits.Open(Old(game, "game-mode"));
        Assert.Equal(game, edits.Game.ToJson());
    }

    [Fact]
    public void AnOldListOfGamesOpens()
    {
        string json = GameRules.None.With(new GameRule(@"C:\Games\Racer\racer.exe", 28100)).ToJson();

        Assert.Equal(json, GameRules.Parse(Old(json, "game-rules")).ToJson());
    }

    [Theory]
    [InlineData("clipper-other")]
    [InlineData("Clipper-profile")]
    public void OnlyTheKnownNamesCount(string name) =>
        Assert.Throws<InvalidDataException>(() => ProfileDocument.Parse($$"""{"format":"{{name}}","version":1}"""));

    private static Backup Read()
    {
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles());
        return BackupReader.Read(session);
    }

    private static string Old(string json, string kind)
    {
        Assert.Contains($"\"tombo-{kind}\"", json);
        return json.Replace($"\"tombo-{kind}\"", $"\"clipper-{kind}\"");
    }
}
