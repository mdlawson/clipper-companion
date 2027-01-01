using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class SampleProfilesTests
{
    [Fact]
    public void ReadingProfilesFindsEverythingTheyUse()
    {
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles());
        KeyboardInfo info = KeyboardInfo.Read(session);
        IReadOnlyList<ProfileEntry> profiles = ProfileReader.ReadAll(info.Files, info.Model);

        Assert.Equal(new KeyboardSettings(0, true), info.Settings);
        Assert.Equal(["Everyday", "Café 日本", "Games"], profiles.Select(p => p.Profile!.Name));

        Profile everyday = profiles[0].Profile!;
        string?[] problems =
        [
            everyday.Lighting.Problem, everyday.Assignments.Problem, everyday.KeySwitches.Problem, everyday.Press.Problem, everyday.SecondPress.Problem,
            everyday.Release.Problem, everyday.SecondRelease.Problem, everyday.RapidTrigger.Problem, everyday.Properties.Problem,
        ];
        Assert.All(problems, Assert.Null);
        Assert.Equal(
            [typeof(TapHoldBinding), typeof(RemapBinding), typeof(MacroBinding), typeof(TextBinding), typeof(TapLockBinding), typeof(MultiActionBinding), typeof(OffBinding), typeof(UnknownBinding)],
            ((byte[])[57, 8, 10, 11, 106, 13, 105, 14]).Select(key => everyday.Assignments.Value!.Keys[key].Own!.GetType()));

        Profile games = profiles[2].Profile!;
        Assert.Contains("another kind of file", games.Press.Problem);
        Assert.NotNull(games.Lighting.Value);
        Assert.Single(games.UnknownParts);
    }

    [Fact]
    public void ReadingProfilesOnlyOpensFilesTheyUse()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        KeyboardInfo info = KeyboardInfo.Read(session);

        Assert.DoesNotContain((ushort)29500, info.Files.Keys);
        Assert.Equal(info.Files.Count, keyboard.Requests.Count(r => r[3] == 0x0d));
    }

    [Fact]
    public void ABackupReadsBackTheSame()
    {
        Backup backup;
        using (KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleProfiles()))
        {
            backup = BackupReader.Read(session);
        }

        Backup parsed = Backup.Parse(backup.ToJson());
        Assert.Equal(backup.ToJson(), parsed.ToJson());
    }

    [Theory]
    [InlineData("", "damaged")]
    [InlineData("[]", "not a Clipper backup")]
    [InlineData("{\"format\":\"clipper-profile\",\"version\":1}", "not a Clipper backup")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":2}", "newer version")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":1}", "damaged")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":1,\"createdAt\":\"2026-01-01T00:00:00Z\",\"device\":{\"name\":\"x\"},\"problems\":[],\"properties\":{},\"files\":{\"70000\":\"00\"}}", "damaged")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":1,\"createdAt\":\"2026-01-01T00:00:00Z\",\"device\":{\"name\":\"x\"},\"problems\":[],\"properties\":{},\"files\":{\"15\":\"0g\"}}", "damaged")]
    [InlineData("{\"format\":\"clipper-backup\",\"version\":1,\"createdAt\":\"2026-01-01T00:00:00Z\",\"device\":{\"name\":\"x\"},\"problems\":[],\"properties\":{\"19\":\"00\"},\"files\":{}}", "damaged")]
    public void OtherFilesAreRefused(string text, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => Backup.Parse(text)).Message);
}
