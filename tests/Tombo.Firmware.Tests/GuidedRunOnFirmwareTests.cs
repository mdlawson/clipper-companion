using Tombo.Core;
using Tombo.Formats;
using Tombo.GuidedTest;

namespace Tombo.Firmware.Tests;

public sealed class GuidedRunOnFirmwareTests : IDisposable
{
    private const byte G = 10, F = 9, V = 25;
    private readonly string _folder = Directory.CreateTempSubdirectory("tombo-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>The whole guided test, with the keys pressed that a factory profile leaves for it. Assigned mouse and media keys, and anything with time, can't be seen here.</summary>
    [FirmwareFact]
    public void TheGuidedTestWorksOnTheFirmware()
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        var pressed = new List<string>();
        var screen = new Person(step =>
        {
            Assert.Equal((1, 1, false), (emulator.Mode, emulator.Layers, emulator.IsFileOpen));
            Assert.Empty(emulator.TakeWarnings());
            emulator.Draw(frames: 30);
            byte? key = step switch { 4 => G, 5 => F, 6 => V, _ => null };
            if (key is not { } code)
            {
                return;
            }

            if (step == 6)
            {
                emulator.Press(Keys.Fn);
            }

            pressed.Add($"{step}: {string.Join(", ", emulator.Press(code).Select(sent => $"{sent.What} {sent.Usage}"))}");
            emulator.Release(code);
            if (step == 6)
            {
                emulator.Release(Keys.Fn);
            }
        });
        Dictionary<ushort, byte[]> before = emulator.Files();
        bool isPutBack = Run(1, keyboard, screen);

        Assert.True(isPutBack, screen.Text);
        Assert.Equal(13, screen.Watched);
        Assert.Equal(["4: down 225, down 30", "5: ", "6: down 36"], pressed);
        ushort mine = FileReferences.ProfileIds(before[15])[3];
        Dictionary<ushort, byte[]> after = emulator.Files();
        Assert.All(FileReferences.ProfileIds(before[15]).Where(id => id != mine).Append((ushort)15), id => Assert.Equal(before[id], after[id]));
        Assert.Equal(4, emulator.Press(4) is [("down", var a)] ? a : 0);
        emulator.Replug();
        emulator.Draw(frames: 60);
        Assert.Equal((1, 1), (emulator.Mode, emulator.Layers));
        Assert.Empty(emulator.TakeWarnings());
    }

    /// <summary>What macros and several actions send depends on time, so only the rest can be seen here.</summary>
    [FirmwareFact]
    public void MacrosAndSettingsAreTriedAndPutBackOnTheFirmware()
    {
        using var keyboard = new FirmwareKeyboard();
        AppOnFirmwareTests.SetGameMode(keyboard);
        FirmwareEmulator emulator = keyboard.Emulator;
        Dictionary<ushort, byte[]> before = emulator.Files();
        StoredSettings settings = Settings(keyboard);
        var screen = new Person(_ => AssertHealthy(emulator));
        Assert.True(Run(2, keyboard, screen), screen.Text);
        Assert.True(screen.Watched == 14, screen.Text);
        Assert.DoesNotContain("FAILED", screen.Text);
        Assert.DoesNotContain("not possible", screen.Text); // also the factory's press distances, which the app itself would write differently
        Assert.True(Settings(keyboard).HasSameContents(settings));
        ushort mine = FileReferences.ProfileIds(before[15])[3];
        Dictionary<ushort, byte[]> after = emulator.Files();
        Assert.All(FileReferences.ProfileIds(before[15]).Where(id => id != mine).Append((ushort)15), id => Assert.Equal(before[id], after[id]));
        emulator.Replug();
        emulator.Draw(frames: 60);
        AssertHealthy(emulator);
    }

    [FirmwareFact]
    public void TheLastProfileIsDeletedAndCreatedAgainOnTheFirmware()
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        var refused = new Person(_ => { });
        Run(3, keyboard, refused);
        Assert.Contains("Session 1 offers to repair that", refused.Text); // as it comes from the factory
        RepairLast(keyboard);
        Dictionary<ushort, byte[]> before = emulator.Files();
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(before[15]);
        var screen = new Person(_ =>
        {
            AssertHealthy(emulator);
            Assert.Equal(ids.SkipLast(1), FileReferences.ProfileIds(emulator.Files()[15]));
        });
        Assert.True(Run(3, keyboard, screen), screen.Text);
        Assert.True(screen.Watched == 1, screen.Text);
        Dictionary<ushort, byte[]> after = emulator.Files();
        IReadOnlyList<ushort> now = FileReferences.ProfileIds(after[15]);
        Assert.Equal((ids.Count, 5), (now.Count, now.Count));
        Assert.Equal(ids.SkipLast(1), now.SkipLast(1));
        Assert.True(Guide.IsSame(Guide.Find(before, KeyboardModel.Clipper.Iso, ids[^1])!, Guide.Find(after, KeyboardModel.Clipper.Iso, now[^1])!));
        Switch(keyboard, 4);
        emulator.Draw(frames: 60);
        AssertHealthy(emulator);
        Assert.Equal(now[^1], emulator.LoadedProfile);
    }

    /// <summary>With the restarts in between, and unplugged once while it is a controller.</summary>
    [FirmwareFact]
    public void TheControllerIsTurnedOnAndOffOnTheFirmware()
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        emulator.PlugInHolding(); // reads its stored settings
        Dictionary<ushort, byte[]> before = emulator.Files();
        StoredSettings settings = Settings(keyboard);
        int usual = emulator.UsbInterfaces().Count;
        var screen = new Person(step =>
        {
            if (step is 1 or 5)
            {
                Assert.Equal(step == 1, emulator.RestartsByItself());
                emulator.PlugInHolding();
            }

            AssertHealthy(emulator);
            Assert.Equal(usual + 1, emulator.UsbInterfaces().Count);
            Assert.Equal([("down", 4)], emulator.Press(4));
            Assert.Equal([("up", 4)], emulator.Release(4));
            Assert.Equal((0, 0, 0, 0, 0, 0, 0), emulator.Controller());
        });
        Assert.True(Run(6, keyboard, screen), screen.Text);
        Assert.True(screen.Watched == 5, screen.Text);
        Assert.True(emulator.RestartsByItself());
        emulator.PlugInHolding();
        AssertHealthy(emulator);
        Assert.Equal(usual, emulator.UsbInterfaces().Count);
        Assert.True(Settings(keyboard).HasSameContents(settings));
        Assert.All(before, file => Assert.Equal(file.Value, emulator.Files()[file.Key]));
    }

    /// <summary>Each key does on the controller what the person is told to expect, and types as well.</summary>
    [FirmwareFact]
    public void ControllerKeysAreTriedOnTheFirmware()
    {
        const byte H = 11, J = 13;
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        emulator.PlugInHolding(); // reads its stored settings
        Dictionary<ushort, byte[]> before = emulator.Files();
        StoredSettings settings = Settings(keyboard);
        var screen = new Person(step =>
        {
            if (step == 2)
            {
                Assert.True(emulator.RestartsByItself());
                emulator.PlugInHolding();
            }

            AssertHealthy(emulator);
            emulator.Calibrate(); // in memory only, so it is gone after each restart
            foreach (byte key in (byte[])[H, J, G, F, 4])
            {
                emulator.SetDepth(key, 0.6);
                Assert.Equal([("down", key)], emulator.Press(key).Distinct());
                var half = emulator.Controller();
                emulator.SetDepth(key, 1);
                var full = emulator.Controller();
                Assert.Equal([("up", key)], emulator.Release(key).Distinct());
                Assert.Equal((0, 0, 0, 0, 0, 0, 0), emulator.Controller());
                if (step == 1 || key == 4)
                {
                    Assert.Equal((0, 0, 0, 0, 0, 0, 0), step == 1 ? default : full);
                    continue;
                }

                Assert.Equal(key switch { H => (0, 255, 0, 0), J => (0, 0, 255, 0), G => (0, 0, 0, 32767), _ => (0x1000, 0, 0, 0) }, (full.Buttons, full.LeftTrigger, full.RightTrigger, full.LeftX));
                Assert.True(key == H ? half.LeftTrigger is > 20 and < 235 : key == G ? half.LeftX is > 3000 and < 30000 : key == J ? half.RightTrigger is 0 or 255 : half.Buttons == 0x1000, $"{key}: {half}");
            }
        });
        Assert.True(Run(7, keyboard, screen), screen.Text);
        Assert.True(screen.Watched == 7, screen.Text);
        Assert.DoesNotContain("FAILED", screen.Text);
        Assert.True(emulator.RestartsByItself());
        emulator.PlugInHolding();
        AssertHealthy(emulator);
        Assert.True(Settings(keyboard).HasSameContents(settings));
        ushort mine = FileReferences.ProfileIds(before[15])[3];
        Dictionary<ushort, byte[]> after = emulator.Files();
        Assert.All(FileReferences.ProfileIds(before[15]).Where(id => id != mine).Append((ushort)15), id => Assert.Equal(before[id], after[id]));
        Assert.Equal([("down", H)], emulator.Press(H));
        Assert.Equal((0, 0, 0, 0, 0, 0, 0), emulator.Controller());
    }

    private void RepairLast(FirmwareKeyboard keyboard)
    {
        Dictionary<ushort, byte[]> files = keyboard.Emulator.Files();
        ushort id = FileReferences.ProfileIds(files[15])[^1];
        StoredProfile profile = Guide.Find(files, KeyboardModel.Clipper.Iso, id)!;
        var approval = new SaveApproval(id, files[id], profile, ProfileEditor.Apply(profile, profile.Document), isFreezeAccepted: false);
        Assert.True(new ProfileSaver(keyboard, _folder, Path.Combine(_folder, "Unfinished"), () => []) { Wait = _ => { } }.Save(approval).IsSaved);
    }

    private static StoredSettings Settings(FirmwareKeyboard keyboard)
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        return KeyboardInfo.Read(session).Stored;
    }

    private static void AssertHealthy(FirmwareEmulator emulator)
    {
        emulator.Draw(frames: 30);
        Assert.Equal((1, 1, false), (emulator.Mode, emulator.Layers, emulator.IsFileOpen));
        Assert.Empty(emulator.TakeWarnings());
    }

    private bool Run(int session, FirmwareKeyboard keyboard, Person screen)
    {
        string saves = Path.Combine(_folder, "Saves");
        var saver = new ProfileSaver(keyboard, saves, Path.Combine(_folder, "Unfinished"), () => []) { Wait = _ => { } };
        var settings = new SettingsSaver(keyboard, saves, () => []) { Wait = _ => { } };
        var list = new ProfileListSaver(keyboard, saves, saver.Unfinished, () => []) { Wait = _ => { } };
        var guide = new Guide(keyboard, _folder, screen, () => [], position => Switch(keyboard, position), _ => { });
        return Sessions.Make(session, guide, saver, settings, list).Run();
    }

    /// <summary>Fn+R does this on a real keyboard.</summary>
    private static void Switch(FirmwareKeyboard keyboard, int position)
    {
        IHidTransport transport = keyboard.Open();
        byte session = Send(0, Command.Session, 1, 1, 2, 3, 4, 0)[9];
        Send(session, Command.Set, 110, 0, (byte)position, 0, 0, 0);
        Send(session, Command.Set, 3, 0, 2, 0, 0, 0);
        Send(session, Command.Set, 3, 0, 1, 0, 0, 0);
        Send(session, Command.Session, 2, 0, 0, 0, 0, session);

        byte[] Send(byte number, byte command, params byte[] data)
        {
            transport.Write([0, 1, number, command, .. data, .. new byte[60 - data.Length]]);
            return transport.Read(TimeSpan.Zero)!;
        }
    }

    private sealed class Person(Action<int> watch) : IGuideScreen
    {
        private readonly List<string> _said = [];

        public int Watched { get; private set; }

        public string Text => string.Join("\n", _said);

        public void Say(string line) => _said.Add(line);

        public string Ask(string question)
        {
            _said.Add($"> {question}");
            return question.StartsWith("Type yes", StringComparison.Ordinal) ? "yes" : "";
        }

        public char Choose(string question, string letters) => 'y';

        public void Watch(int? virtualKey, string? name) => watch(++Watched);
    }
}
