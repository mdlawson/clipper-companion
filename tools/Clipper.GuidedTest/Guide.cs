using Clipper.Core;
using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <summary>What every part of the guided test needs: reading, backups, questions and results. It can't write to the keyboard.</summary>
/// <param name="folder">Gets the backups, logs and results, and remembers what still has to be put back.</param>
/// <param name="switchProfile">Only for a simulated keyboard, where Fn does nothing.</param>
public sealed class Guide(
    KeyboardConnector keyboard, string folder, IGuideScreen screen, Func<IReadOnlyList<string>> findOtherPrograms, Action<int>? switchProfile = null, Action<TimeSpan>? wait = null)
{
    private const ushort ModeProperty = 3;
    private const int TriesAfterRestart = 20;

    private readonly List<string> _results = [];
    private readonly string _resultPath = Path.Combine(folder, $"result-{DateTime.Now:yyyyMMdd-HHmmss-fff}.txt");
    private readonly Action<TimeSpan> _wait = wait ?? Thread.Sleep;

    public static IReadOnlyList<string> SwitchKeys { get; } = ["Q", "W", "E", "R", "T"];

    public IGuideScreen Screen => screen;

    public string Folder => folder;

    public bool HasResults => _results.Count > 0;

    public bool IsRefused(string kind) => keyboard.RefusedKinds.Contains(kind);

    public static StoredProfile? Find(IReadOnlyDictionary<ushort, byte[]> files, KeyLayout layout, ushort id) =>
        StoredProfile.ReadAll(files, layout).FirstOrDefault(entry => entry.Id == id).Profile;

    /// <summary>The same apart from the change time and the file numbers, which every save changes.</summary>
    public static bool IsSame(StoredProfile one, StoredProfile other) => one.DifferencesFrom(other).Count == 0 && Essence(one).SequenceEqual(Essence(other));

    public static KeyLayout LayoutOf(KeyboardInfo info) =>
        KeyboardModel.Clipper.Layout(info.Settings.IsIso ?? throw new KeyboardException("The keyboard doesn't say which layout it has."));

    public void WaitForOtherPrograms()
    {
        while (findOtherPrograms() is { Count: > 0 } others)
        {
            screen.Say($"Please close: {string.Join(", ", others)}. (Clipper Companion also has to be closed with the right mouse button on its icon in the system tray.)");
            screen.Ask("Press Enter when it is closed.");
        }
    }

    public KeyboardInfo Read()
    {
        using KeyboardSession session = KeyboardSession.Start(keyboard);
        if (session.GetProperty(ModeProperty) is not [1, 0, 0, 0])
        {
            // After a save whose last answer was lost, or because of another program. It ignores its own settings then.
            throw new KeyboardException("The keyboard isn't in its normal mode. Unplug it and plug it in again.");
        }

        KeyboardInfo info = KeyboardInfo.Read(session);
        return info.IgnoredReplies == 0 ? info : throw new KeyboardException("Another program is using the keyboard. Close Web Hub and every page for the keyboard.");
    }

    /// <summary>Reads it again after a change that can make it restart. Only a keyboard that is away is waited for, not one that stopped answering.</summary>
    public KeyboardInfo ReadAfterRestart()
    {
        _wait(TimeSpan.FromSeconds(2));
        for (int i = 1; ; i++)
        {
            try
            {
                return Read();
            }
            catch (Exception e) when (i < TriesAfterRestart && e is (KeyboardNotFoundException or SessionLostException or IOException))
            {
                _wait(TimeSpan.FromSeconds(1));
            }
        }
    }

    /// <summary>Reads the keyboard, and refuses one that this test wasn't made for.</summary>
    public KeyboardInfo ReadSuitable()
    {
        screen.Say("Reading the keyboard. Nothing is written yet.");
        KeyboardInfo info = Read();
        if (info.Model != KeyboardModel.Clipper)
        {
            throw new KeyboardException($"This test is only for the {KeyboardModel.Clipper.Name}, and not for the {info.Model.Name}.");
        }

        if (info.FirmwareVersion != info.Model.Firmware)
        {
            throw new KeyboardException($"The keyboard has firmware {info.FirmwareVersion ?? "of an unknown version"}. This test is only for {info.Model.Firmware}.");
        }

        return ProfileReader.ReadAll(info.Files, info.Model).Any(entry => LightingLimits.HasTooManyLayers(entry.Profile))
            ? throw new KeyboardException($"A profile has more than {LightingLimits.MaxLayers} lighting layers, which can freeze the keyboard. Nothing was written.")
            : info;
    }

    /// <summary>Asks for a profile until the keyboard uses it.</summary>
    public KeyboardInfo SwitchTo(int position, KeyboardInfo info, string why)
    {
        while (info.Settings.ActiveProfile != position)
        {
            switchProfile?.Invoke(position);
            screen.Ask($"{why} Press Fn+{SwitchKeys[position]} on the keyboard to switch to Profile {position + 1}, then Enter.");
            info = Read();
        }

        return info;
    }

    /// <summary>Saves everything on the keyboard to this PC, and checks that the file holds it.</summary>
    /// <param name="isExpected">Whether it is still what was read before.</param>
    public (Backup Backup, string Path) MakeBackup(Func<Backup, bool> isExpected)
    {
        screen.Say("Making a backup of the whole keyboard. This takes about ten seconds.");
        Backup backup;
        using (KeyboardSession session = KeyboardSession.Start(keyboard))
        {
            backup = BackupReader.Read(session);
        }

        if (backup.Problems.Count > 0 || backup.Properties.GetValueOrDefault(ModeProperty) is not [1, 0, 0, 0] || !isExpected(backup))
        {
            throw new KeyboardException("The backup isn't complete, or something else is changing the keyboard. Nothing was written.");
        }

        string path = backup.Save(folder);
        if (Backup.Parse(File.ReadAllText(path)).ToJson() != backup.ToJson())
        {
            throw new IOException("The backup on this PC doesn't hold what was read. Nothing was written.");
        }

        screen.Say($"Backup saved: {Path.GetFileName(path)}");
        return (backup, path);
    }

    /// <summary>Has the person try each step.</summary>
    /// <exception cref="StopRequestedException">They want to stop. The rest is recorded as not reached.</exception>
    public void Try(IReadOnlyList<TryStep> steps)
    {
        int tried = 0;
        foreach (TryStep step in steps)
        {
            if (step.Instruction is null)
            {
                Record(step.Name, "worked (saved and read back)");
                continue;
            }

            screen.Say("");
            screen.Say($"[{++tried} of {steps.Count(s => s.Instruction is not null)}] {step.Name}");
            screen.Say($"  Do:     {step.Instruction}");
            screen.Say($"  Expect: {step.Expected}");
            try
            {
                screen.Watch(step.VirtualKey, step.KeyName);
                char answer = screen.Choose("Did that happen? Y = worked, N = didn't, U = not sure, S = skip, Q = stop and put back", "ynusq");
                if (answer == 'q')
                {
                    throw new StopRequestedException();
                }

                Record(step.Name, answer switch { 'y' => "worked", 'n' => "DIDN'T WORK", 'u' => "not sure", _ => "skipped" });
            }
            catch (StopRequestedException)
            {
                Record(steps.SkipWhile(s => s != step), "not reached");
                throw;
            }
        }
    }

    /// <summary>Results only: no names, keys or other contents of the profiles. Written at once, in case the window is closed.</summary>
    public void Record(string kind, string result)
    {
        _results.Add($"- {kind}: {result}");
        try
        {
            File.AppendAllLines(_resultPath, [_results[^1]]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It is on screen at the end.
        }
    }

    public void Record(IEnumerable<TryStep> steps, string result)
    {
        foreach (TryStep step in steps)
        {
            Record(step.Name, result);
        }
    }

    public void Report()
    {
        screen.Say("");
        screen.Say("Result, to copy into the chat:");
        _results.ForEach(screen.Say);
    }

    private static byte[] Essence(StoredProfile profile)
    {
        byte[] raw = [.. profile.Raw];
        raw.AsSpan(2, 4).Clear();
        foreach (StoredPart part in profile.Parts)
        {
            raw.AsSpan(part.At, 2).Clear();
        }

        return raw;
    }
}
