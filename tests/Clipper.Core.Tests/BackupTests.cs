using System.Text.Json;
using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public class BackupTests
{
    [Fact]
    public void FindsEveryFileAndProperty()
    {
        Backup backup = Read(SimulatedKeyboard.WithSampleData());

        Assert.Equal(
            [15, 72, 28001, 28002, 28003, 28101, 28102, 28103, 29500, 31200, 31201, 31300, 31301],
            backup.Files.Keys.Order().Select(id => (int)id));
        Assert.Equal([0x0001, 0x0003, 0x0013, 0x003e, 0x0180], backup.Properties.Keys.Order().Select(id => (int)id));
        Assert.Empty(backup.Problems);
    }

    [Fact]
    public void ReadsTheProfilesFirst()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        Read(keyboard);

        int[] opened = [.. keyboard.Requests.Where(r => r[3] == 0x0d).Select(r => r[5] | (r[6] << 8))];
        int[] referenced = [72, 15, 28001, 28101, 28102, 28103, 31300, 31301, 31200, 31201, 28002, 28003];
        int[] scanned = [.. Ids(28000, 28399).Concat(Ids(29000, 30499)).Concat(Ids(30990, 31129)).Except(referenced)];
        Assert.Equal([.. referenced, .. scanned, .. referenced], opened);
        Assert.Equal(Ids(0, 0x180), keyboard.Requests.Where(r => r[3] == 0x02).Select(r => r[4] | (r[5] << 8)));
    }

    [Fact]
    public void ReportsAFileThatChangedDuringTheBackup()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.ChangesReply = (request, _) =>
        {
            if (request[3] == 0x02)
            {
                keyboard.Files[72] = [9, 9, 9, 9];
            }
        };

        Backup backup = Read(keyboard);

        Assert.Equal([1, 2, 3, 4], backup.Files[72]);
        Assert.Contains("72", Assert.Single(backup.Problems));
    }

    [Fact]
    public void OneUnreadableFileIsAProblemNotAFailure()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        bool isBadFileOpen = false;
        keyboard.ChangesReply = (request, reply) =>
        {
            if (request[3] == 0x0d)
            {
                isBadFileOpen = (request[5] | (request[6] << 8)) == 29500;
            }
            else if (request[3] == 0x09 && isBadFileOpen)
            {
                reply[4] = 5;
            }
        };

        Backup backup = Read(keyboard);

        Assert.DoesNotContain((ushort)29500, backup.Files.Keys);
        Assert.Contains("29500", Assert.Single(backup.Problems));
        Assert.Equal(12, backup.Files.Count);
    }

    [Fact]
    public void ReportsAMissingProfile()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        keyboard.Files.Remove(28003);
        Assert.Contains("28003", Assert.Single(Read(keyboard).Problems));
    }

    [Fact]
    public void CancellingEndsTheSession()
    {
        var keyboard = SimulatedKeyboard.WithSampleData();
        using var cancellation = new CancellationTokenSource();
        keyboard.ChangesReply = (request, _) =>
        {
            if (request[3] == 0x02)
            {
                cancellation.Cancel();
            }
        };

        Assert.Throws<OperationCanceledException>(() =>
        {
            using KeyboardSession session = KeyboardSession.Start(keyboard);
            BackupReader.Read(session, null, cancellation.Token);
        });
        Assert.Null(keyboard.ActiveSession);
    }

    [Fact]
    public void ProgressOnlyGoesForwardAndFinishes()
    {
        var progress = new RecordedProgress();
        using KeyboardSession session = KeyboardSession.Start(SimulatedKeyboard.WithSampleData());
        BackupReader.Read(session, progress);

        Assert.Equal(progress.Values.Order(), progress.Values);
        Assert.Equal(1, progress.Values[^1], 6);
    }

    [Fact]
    public void JsonHasTheDescribedForm()
    {
        var backup = new Backup(
            new DateTimeOffset(2026, 1, 2, 3, 4, 5, 6, TimeSpan.FromHours(1)),
            "Made-up “keyboard”",
            ["Something & more"],
            new Dictionary<ushort, byte[]> { [0x1a] = [0xab, 0, 0, 1], [1] = [0, 0, 0, 0xff] },
            new Dictionary<ushort, byte[]> { [28000] = [], [9] = [1, 0xef], [15] = [0x0a] });

        string json = backup.ToJson();
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        Assert.Equal(["format", "version", "createdAt", "device", "problems", "properties", "files"], Names(root));
        Assert.Equal("clipper-backup", root.GetProperty("format").GetString());
        Assert.Equal(1, root.GetProperty("version").GetInt32());
        Assert.Equal("2026-01-02T02:04:05.006Z", root.GetProperty("createdAt").GetString());
        Assert.Equal(["name", "usb"], Names(root.GetProperty("device")));
        Assert.Equal("1b1c:2b31", root.GetProperty("device").GetProperty("usb").GetString());
        Assert.Equal("Something & more", root.GetProperty("problems")[0].GetString());
        Assert.Equal(["0x0001", "0x001a"], Names(root.GetProperty("properties")));
        Assert.Equal("ab000001", root.GetProperty("properties").GetProperty("0x001a").GetString());
        Assert.Equal(["9", "15", "28000"], Names(root.GetProperty("files")));
        Assert.Equal("01ef", root.GetProperty("files").GetProperty("9").GetString());
        Assert.Contains("“keyboard”", json);
    }

    [Fact]
    public void SavingNeverReplacesAnExistingFile()
    {
        string folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;
        try
        {
            Backup backup = Read(SimulatedKeyboard.WithSampleData());
            string first = backup.Save(folder);
            File.WriteAllText(first, "keep me");
            string second = backup.Save(folder);

            Assert.NotEqual(first, second);
            Assert.Equal("keep me", File.ReadAllText(first));
            Assert.Equal(backup.ToJson(), File.ReadAllText(second));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void DamagedFilesNeverCrashTheReader()
    {
        var random = new Random(1234);
        for (int i = 0; i < 2000; i++)
        {
            byte[] data = new byte[random.Next(0, 80)];
            random.NextBytes(data);
            if (data.Length >= 2 && i % 2 == 0)
            {
                (data[0], data[1]) = i % 4 == 0 ? ((byte)0x69, (byte)0x6c) : ((byte)0x75, (byte)0);
            }

            FileReferences.ProfileIds(data);
            FileReferences.ProfileName(data);
            FileReferences.ProfileReferences(data);
            FileReferences.LightingEffectIds(data);
            FileReferences.ActionFileIds(data);
        }
    }

    private static Backup Read(SimulatedKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return BackupReader.Read(session);
    }

    private static IEnumerable<int> Ids(int first, int last) => Enumerable.Range(first, last - first + 1);

    private static IEnumerable<string> Names(JsonElement element) => element.EnumerateObject().Select(p => p.Name);

    private sealed class RecordedProgress : IProgress<BackupProgress>
    {
        public List<double> Values { get; } = [];

        public void Report(BackupProgress value) => Values.Add(value.Fraction);
    }
}
