using System.Text;
using Tombo.Formats;

namespace Tombo.Core.Simulation;

/// <summary>Made-up profiles that use every kind of setting, including parts that can't be read.</summary>
internal static class SampleProfiles
{
    private const byte A = 4, D = 7, E = 8, F = 9, G = 10, H = 11, J = 13, K = 14, S = 22, W = 26;
    private const byte Escape = 41, Backspace = 42, CapsLock = 57, LeftCtrl = 105, LeftShift = 106;

    public static void AddTo(SimulatedKeyboard keyboard)
    {
        Dictionary<ushort, byte[]> files = keyboard.Files;
        KeyboardModel model = keyboard.Model;
        byte[] allKeys = [.. model.Keys];
        files[15] = [0, 0, 3, 0, .. U16(28000), .. U16(28100), .. U16(28200)];
        files[72] = [0x63, 0, 1, 15, 1, 14, 0, 0, 0, 0, 1, 15, 3, 3];
        AddSettings(keyboard);
        keyboard.Properties[0x0003] = [1, 0, 0, 0];
        keyboard.Properties[0x0013] = [.. model.Firmware.Split('.').Select(byte.Parse), 0];
        keyboard.Properties[0x0041] = [2, 0, 0, 0];
        keyboard.Properties[0x006e] = [0, 0, 0, 0];

        AddCommonParts(files, 28000, model, "Everyday", 1_790_000_000);
        AddLighting(
            files,
            28000,
            Effect(0x7e20, 0, 0, [(0xff, 0x80, 0x00)], [W, A, S, D]),
            Effect(0x7e20, 0, 0, [(0xf0, 0xf0, 0xf0)], [Escape, 40, 44]),
            Effect(0x7e20, 0, 0, [(0x20, 0x60, 0xff)], allKeys));
        AddActions(
            files,
            28000,
            (CapsLock, 0x200, 0x7000, 0, Sends(Escape)),
            (CapsLock, 0x40, 0x88004, 180, Sends(224)),
            (E, 0, 0x41, 0, Sends(224, 6)),
            (F, 1, 0x41, 0, [0x6e, 7, 3, 0, 0, 0, 0, 0, 233, 0]),
            (G, 0, 0x71, 0, [0xac, 0x30, 2, 0, .. new byte[12], 1, 224, 12, 50, 1, 25, 2, 25, 2, 224, 0, 0, 0, 0, 0, 2]),
            (H, 0, 0x31, 0, [0xac, 3, 0, 0, 0, 0, 11, 0, .. new byte[8], .. "Hello world"u8]),
            (LeftShift, 0, 0x8009, 150, Sends(225)),
            (J, 0x200, 0x40001, 0, Sends(J)),
            (J, 0x40, 0x500, 0, Sends(58)),
            (K, 0, 0x99, 0, Sends(K)));
        files[28003][2 + LeftCtrl] &= 0xfe; // off by itself

        AddCommonParts(files, 28100, model, "Café 日本", 1_795_000_000);
        AddLighting(
            files,
            28100,
            Effect(0xff7b, 5, 5, [(0xff, 0x26, 0x00), (0x3c, 0x4b, 0xff)], [30, 31, 32, 33, 34, 35, 36, 37, 38, 39]),
            Effect(0x7e20, 0, 0, [(0x00, 0xc0, 0x40)], [Backspace]),
            Effect(0x4cb9, 4, 4, [], allKeys));

        // Parts that can't be read: the press distances point at another kind of file, and one layer is unknown.
        AddCommonParts(files, 28200, model, "Games", 0);
        AddLighting(files, 28200, Effect(0x1234, 3, 9, [], [W, A, S, D]), Effect(0x7e20, 0, 0, [(0x80, 0x00, 0xff)], allKeys));
        U16(28202).CopyTo(files[28200], 24);
        U16(28201).CopyTo(files[28200], 16);
    }

    private static void AddSettings(SimulatedKeyboard keyboard)
    {
        Dictionary<ushort, byte[]> properties = keyboard.Properties;
        foreach ((ushort id, ushort value) in (ReadOnlySpan<(ushort, ushort)>)
        [
            (1, 4), (2, 700), (69, 0), (99, 2), (155, 2), (156, 0), (278, 2), // the whole keyboard
            (225, 0), (227, 1), (229, 7), (234, 1000), (235, 1), (236, 1), (238, 1), (239, 0), (250, 1), (256, 0), (257, 1), (259, A), (260, D), // Game Mode
        ])
        {
            properties[id] = [.. U16(value), 0, 0];
        }

        if (!keyboard.Model.IndicatorSwitches.Contains((ushort)278))
        {
            properties[155] = [0, 0, 0, 0];
            properties.Remove(278);
        }

        if (keyboard.Model.HasController)
        {
            properties[282] = [0, 0, 0, 0];
        }

        properties[228] = [0, 0, 0xff, 0];
        properties[258] = [0xff, 0xa0, 0, 0];
    }

    private static void AddCommonParts(Dictionary<ushort, byte[]> files, ushort id, KeyboardModel model, string name, uint changedAt)
    {
        byte[] allKeys = [.. model.Keys], measured = [.. allKeys.Where(key => !model.KeysWithoutDistance.Contains(key))];
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        byte[] profile = [0x1e, 0xf1, .. BitConverter.GetBytes(changedAt), .. new byte[24], (byte)nameBytes.Length, 0, .. nameBytes, 0, .. new byte[model.HasDialAndScreen ? 8 : 6]];
        int end = 33 + nameBytes.Length;
        int[] pointers = [8, 14, 24, 26, end, end + 2, end + 4];
        for (int i = 0; i < pointers.Length; i++)
        {
            U16((ushort)(id + 2 + i)).CopyTo(profile, pointers[i]);
        }

        files[id] = profile;
        files[(ushort)(id + 1)] = [0x99, 0x99];
        files[(ushort)(id + 2)] = Properties(
            (0xfb, 1, 0, 0), (0xfc, 1, 0, 0), (0xfd, 0, 0xa0, 0xff), (0xfe, A, 0, 0), (0xff, D, 0, 0),
            (93, 0, 0, 0xff), (158, 0xff, 0xff, 0xff), (159, 0xff, 0x80, 0), (279, 0, 0xff, 0), (207, 0, 0xc0, 0xff));
        files[(ushort)(id + 3)] = [0xaf, 0x0b, .. Enumerable.Range(0, allKeys.Max() + 1).Select(key => allKeys.Contains((byte)key) ? SwitchesOf(model, (byte)key) : (byte)0)];
        files[(ushort)(id + 4)] = Distances(measured, 20, (W, 8), (A, 8), (S, 8), (D, 8), (Escape, 30));
        files[(ushort)(id + 5)] = Distances(measured, 32);
        files[(ushort)(id + 6)] = Distances(measured, 19, (W, 7), (A, 7), (S, 7), (D, 7), (Escape, 29));
        files[(ushort)(id + 7)] = Distances(measured, 31);
        files[(ushort)(id + 8)] =
        [
            0x36, 0, (byte)measured.Length,
            .. measured.SelectMany(key => (byte[])[key, key is W or S ? (byte)1 : key is A or D ? (byte)3 : (byte)0, 8, 2, 3]),
        ];
        if (model.HasDialAndScreen)
        {
            files[(ushort)(id + 30)] = [0x16, 0, 1, 0, 13, 0xff, 0xff, 0xff, 0xff];
            files[(ushort)(id + 31)] = [0x37, 0, 1, 1, .. U16((ushort)(id + 32))];
            files[(ushort)(id + 32)] = [0x38, 0, 0, 0];
            U16((ushort)(id + 30)).CopyTo(profile, 18);
            U16((ushort)(id + 31)).CopyTo(profile, end + 6);
        }
    }

    // The Vanguard comes with the Fn bit off for every key that does nothing with Fn.
    private static byte SwitchesOf(KeyboardModel model, byte key) =>
        model == KeyboardModel.Clipper ? (byte)0x23 : key == Keys.Fn || model.Fn.BuiltIn(key) is not null ? (byte)0x3b : (byte)0x39;

    private static void AddLighting(Dictionary<ushort, byte[]> files, ushort id, params byte[][] effects)
    {
        AddPart(files, id, 12, (ushort)(id + 10), [0x69, 0x6c, (byte)effects.Length, 0, .. effects.SelectMany((_, i) => (byte[])[8, 0, .. U16((ushort)(id + 11 + i))])]);
        for (int i = 0; i < effects.Length; i++)
        {
            files[(ushort)(id + 11 + i)] = effects[i];
        }
    }

    private static void AddActions(Dictionary<ushort, byte[]> files, ushort id, params (byte Key, ushort Flags, uint Options, ushort Delay, byte[] File)[] actions)
    {
        var map = new List<byte> { 0x75, 0, 0, 0 };
        ushort next = (ushort)(id + 20);
        foreach (var key in actions.GroupBy(action => action.Key))
        {
            map.AddRange([key.Key, (byte)key.Count()]);
            foreach (var action in key)
            {
                map.AddRange([.. U16(action.Flags), .. U16(next), .. BitConverter.GetBytes(action.Options), .. U16(action.Delay)]);
                files[next++] = action.File;
            }
        }

        AddPart(files, id, 6, (ushort)(id + 9), [.. map]);
    }

    private static void AddPart(Dictionary<ushort, byte[]> files, ushort profile, int offset, ushort id, byte[] contents)
    {
        U16(id).CopyTo(files[profile], offset);
        files[id] = contents;
    }

    private static byte[] Effect(ushort type, byte speed, byte direction, (byte R, byte G, byte B)[] colours, byte[] keys) =>
        [(byte)(type >> 8), (byte)type, 1, speed, direction, 0, (byte)colours.Length, .. colours.SelectMany(c => (byte[])[255, c.B, c.G, c.R]), (byte)keys.Length, .. keys];

    private static byte[] Distances(byte[] keys, byte normal, params (byte Key, byte Tenths)[] others) =>
    [
        0x30, 0, (byte)keys.Length,
        .. keys.SelectMany(key => (byte[])[key, 1, others.Where(o => o.Key == key).Select(o => o.Tenths).DefaultIfEmpty(normal).First()]),
    ];

    private static byte[] Properties(params (ushort Id, byte V0, byte V1, byte V2)[] values) =>
        [0x3d, 0xd4, (byte)values.Length, 0, .. values.SelectMany(v => (byte[])[.. U16(v.Id), v.V0, v.V1, v.V2, 0])];

    private static byte[] Sends(params byte[] usages) => [0x6e, 7, 1, 0, 0, 0, 0, 0, (byte)usages.Length, .. usages];

    private static byte[] U16(ushort value) => BitConverter.GetBytes(value);
}
