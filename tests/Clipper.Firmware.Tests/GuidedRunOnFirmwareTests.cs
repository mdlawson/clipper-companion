using Clipper.Core;
using Clipper.Formats;
using Clipper.GuidedTest;

namespace Clipper.Firmware.Tests;

public sealed class GuidedRunOnFirmwareTests : IDisposable
{
    private const byte G = 10, F = 9, V = 25;
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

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
        var saver = new ProfileSaver(keyboard, Path.Combine(_folder, "Saves"), Path.Combine(_folder, "Unfinished"), () => []) { Wait = _ => { } };
        bool isPutBack = new GuidedRun(keyboard, saver, _folder, screen, () => [], position => Switch(keyboard, position)).Run();

        Assert.True(isPutBack, screen.Text);
        Assert.Equal(10, screen.Watched);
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
