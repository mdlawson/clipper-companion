using Clipper.Core;
using Clipper.Core.Tests;
using Clipper.Formats;

namespace Clipper.Firmware.Tests;

public sealed class FnLayerOnFirmwareTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("clipper-tests-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>What the app says about the keys, in every profile as delivered. Expected are the HID usages of the names in docs/fn-layer.md.</summary>
    [FirmwareTheory]
    [InlineData(0)]
    [InlineData(3)]
    public void TheKeysSendWhatTheTableSays(int position)
    {
        using var keyboard = new FirmwareKeyboard();
        FirmwareEmulator emulator = keyboard.Emulator;
        emulator.Press(Keys.Fn);
        emulator.Press((byte)(position == 0 ? 20 : 21)); // Fn+Q or Fn+R
        emulator.Release((byte)(position == 0 ? 20 : 21));
        emulator.Release(Keys.Fn);
        emulator.Draw(frames: 60);
        Assert.Equal(FileReferences.ProfileIds(emulator.Files()[15])[position], emulator.LoadedProfile);

        (byte Key, string What, int Usage)[] sending =
        [
            (41, "down", 53), .. Enumerable.Range(0, 10).Select(i => ((byte)(30 + i), "down", 58 + i)), (45, "down", 68), (46, "down", 69), (42, "down", 76),
            (12, "down", 73), (18, "down", 71), (19, "down", 70), (47, "down", 74), (48, "down", 77), (50, "down", 75), (40, "down", 78),
            (110, "down", 82), (111, "down", 80), (101, "down", 81), (109, "down", 79),
            (15, "media down", 205), (51, "media down", 182), (52, "media down", 181), (54, "media down", 226), (55, "media down", 234), (56, "media down", 233),
        ];
        var wrong = new List<string>();
        emulator.Press(Keys.Fn);
        foreach ((byte key, string what, int usage) in sending)
        {
            var sent = emulator.Press(key);
            emulator.Release(key);
            if (sent is not [var only] || only.What != what || only.Usage != usage)
            {
                wrong.Add($"{Keys.Label(key)}: {string.Join(", ", sent)}");
            }
        }

        foreach (byte key in KeyboardModel.Clipper.Iso.Keys.Where(key => KeyboardModel.Clipper.Fn.BuiltIn(key) is null && key != Keys.Fn))
        {
            var sent = emulator.Press(key);
            emulator.Release(key);
            if (sent.Any())
            {
                wrong.Add($"{Keys.Label(key)}: {string.Join(", ", sent)}, not nothing");
            }
        }

        Assert.Empty(wrong);
    }

    /// <summary>The rule that a reset follows: these keys have the same bit for Fn as the Fn key itself, and all others have it on.</summary>
    [FirmwareFact]
    public void TheDeliveredProfilesFollowTheRuleForReset()
    {
        using var keyboard = new FirmwareKeyboard();
        Dictionary<ushort, byte[]> files = keyboard.Emulator.Files();
        byte[] usuallyOff = [4, 22, 7, 9, 5, 6, 25, 28, 24, 14, 27, 44, 106, 105, 100, 107];
        IReadOnlyList<ushort> ids = FileReferences.ProfileIds(files[15]);
        Assert.Equal(5, ids.Count);
        foreach (ushort id in ids)
        {
            byte[] switches = files[BitConverter.ToUInt16(files[id], 14)];
            Assert.All(KeyboardModel.Clipper.Iso.Keys.Where(key => key != Keys.Fn), key =>
                Assert.Equal(usuallyOff.Contains(key) ? switches[2 + Keys.Fn] & 2 : 2, switches[2 + key] & 2));
        }
    }

    [FirmwareFact]
    public void AnActionReplacesTheFunctionAndResetGivesItBack()
    {
        using var keyboard = new FirmwareKeyboard();
        Assert.Equal("down 58", WithFn(keyboard, 30));
        Save(keyboard, edits => edits.SetWithFn(30, "A"));
        Assert.Equal("down 4", WithFn(keyboard, 30));
        Save(keyboard, edits => edits.SetWithFn(30, ProfileDocument.Nothing));
        Assert.Equal("", WithFn(keyboard, 30));
        Save(keyboard, edits => edits.SetWithFn(30, null));
        Assert.Equal("down 58", WithFn(keyboard, 30));
        Assert.Empty(keyboard.Emulator.TakeWarnings());
    }

    private void Save(FirmwareKeyboard keyboard, Action<ProfileEdits> change)
    {
        Backup backup;
        using (KeyboardSession session = KeyboardSession.Start(keyboard))
        {
            backup = BackupReader.ReadInUse(session);
        }

        ushort id = FileReferences.ProfileIds(backup.Files[15])[0];
        var edits = new ProfileEdits(StoredProfile.ReadAll(backup.Files, KeyboardModel.Clipper.Iso)[0].Profile!);
        change(edits);
        SaveResult result = new ProfileSaver(keyboard, _folder, Path.Combine(_folder, "state"), () => []) { Wait = _ => { } }.Save(id, edits.Original, edits.Build());
        Assert.Equal((SaveOutcome.Saved, null), (result.Outcome, result.Problem));
        keyboard.Emulator.Draw(frames: 30);
    }

    private static string WithFn(FirmwareKeyboard keyboard, byte key)
    {
        keyboard.Emulator.Press(Keys.Fn);
        string sent = string.Join(", ", keyboard.Emulator.Press(key).Select(report => $"{report.What} {report.Usage}"));
        keyboard.Emulator.Release(key);
        keyboard.Emulator.Release(Keys.Fn);
        return sent;
    }
}
