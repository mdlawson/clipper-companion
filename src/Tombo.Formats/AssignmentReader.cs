using System.Buffers.Binary;
using System.Text;
using static Tombo.Formats.ProfileReader;

namespace Tombo.Formats;

/// <summary>Works out what each key does from its raw actions.</summary>
internal static class AssignmentReader
{
    private const int ActionLength = 10;

    internal const ushort OwnFlags = 0;
    internal const ushort FnFlags = 1;
    internal const ushort HoldFlags = 0x40;
    internal const ushort TapFlags = 0x200;

    internal const uint TapOptions = 0x7000;
    internal const uint HoldOptions = 0x8004;
    internal const uint OtherKeyOption = 0x80000;
    internal const uint SendOptions = 0x41;
    internal const uint PlayOptions = 0x31;
    internal const uint WhileHeldOption = 0x40; // stops a macro when the key is let go. What repeats it is the end of its file

    /// <summary>The last byte of a macro that starts again. The firmware takes 1 as well.</summary>
    internal const byte RepeatAtEnd = 2;

    /// <summary>In a longer macro that repeats, the firmware sends wrong keys.</summary>
    internal const int MaxRepeatedBlocks = 16;
    internal const uint TapLockOptions = 0x8009;
    internal const int TapLockDelay = 150;
    internal const int MaxTextLength = 200;

    // Several actions on one key: up to four, each at a point of the key's travel or held from one point to a later one.
    internal static readonly ushort[] MultiFlags = [0x200, 0x40, 0x80, 0x100];
    internal static readonly string[] Points = ["press", "deep press", "deep release", "release"];
    internal static readonly uint[] StartBits = [1, 0x100, 0x200, 2];
    internal static readonly uint[] OnceBits = [0x80, 0x400, 0x800, 0x40];
    internal static readonly uint[] UntilBits = [0, 0x10000, 0x20000, 0x40000];

    public static Assignments? Read(byte[] map, IReadOnlyDictionary<ushort, byte[]> files, KeySwitches? switches, Distances? secondPress, FnTable fn)
    {
        var actions = new Dictionary<byte, List<RawAction>>();
        int offset = 4;
        while (offset < map.Length)
        {
            if (offset + 2 > map.Length || offset + 2 + (ActionLength * map[offset + 1]) > map.Length)
            {
                return null;
            }

            byte key = map[offset];
            int count = map[offset + 1];
            offset += 2;
            if (!actions.TryGetValue(key, out List<RawAction>? list))
            {
                actions[key] = list = [];
            }

            for (int i = 0; i < count; i++, offset += ActionLength)
            {
                list.Add(RawAction.Read(map.AsSpan(offset, ActionLength), files));
            }
        }

        var bindings = new Dictionary<byte, KeyBindings>();
        foreach ((byte key, List<RawAction> list) in actions)
        {
            List<RawAction> withFn = [.. list.Where(a => a.Flags == FnFlags)];
            List<RawAction> own = [.. list.Where(a => a.Flags != FnFlags)];
            bindings[key] = new KeyBindings(
                own.Count == 0 ? null : ReadOwn(key, own, secondPress),
                withFn.Count switch { 0 => null, 1 => ReadSimple(withFn[0]), _ => Unknown(withFn) });
        }

        AddKeysSwitchedOff(bindings, switches, fn);
        return new Assignments(bindings);
    }

    private static void AddKeysSwitchedOff(Dictionary<byte, KeyBindings> bindings, KeySwitches? switches, FnTable fn)
    {
        // A deep press also switches the key's standard behaviour off. With nothing left on, the key looks like one the keyboard doesn't
        // have, but its actions show that it does.
        foreach ((byte key, KeyBindings deep) in bindings.Where(entry => entry.Value is { Own: MultiActionBinding, WithFn: null }).ToArray())
        {
            if (switches?.Keys.ContainsKey(key) == false && !fn.IsUsuallyOff(key))
            {
                bindings[key] = deep with { WithFn = new OffBinding() };
            }
        }

        foreach ((byte key, byte bits) in switches?.Keys ?? new Dictionary<byte, byte>())
        {
            if (key == Keys.Fn)
            {
                continue;
            }

            KeyBindings current = bindings.GetValueOrDefault(key, new KeyBindings(null, null));
            var updated = new KeyBindings(
                current.Own ?? ((bits & 1) == 0 ? new OffBinding() : null),
                current.WithFn ?? ((bits & 2) == 0 && !fn.IsUsuallyOff(key) ? new OffBinding() : null));
            if (updated != new KeyBindings(null, null))
            {
                bindings[key] = updated;
            }
        }
    }

    private static Binding ReadOwn(byte key, List<RawAction> actions, Distances? secondPress)
    {
        if (actions.Count == 2
            && actions.Find(a => a is { Flags: TapFlags, Options: TapOptions, Delay: 0, Sends: not null }) is { } tap
            && actions.Find(a => a.Flags == HoldFlags && (a.Options & ~OtherKeyOption) == HoldOptions && a.Sends is not null) is { } hold)
        {
            return new TapHoldBinding(tap.Sends!, hold.Sends!, hold.Delay, (hold.Options & OtherKeyOption) != 0);
        }

        if (actions is [{ Flags: OwnFlags } only])
        {
            return only is { Options: TapLockOptions, Delay: TapLockDelay, Sends: not null } && only.Sends == Keys.OwnUsageName(key)
                ? new TapLockBinding()
                : ReadSimple(only);
        }

        return ReadMultiAction(key, actions, secondPress) is { } several ? several : Unknown(actions);
    }

    private static Binding ReadSimple(RawAction action)
    {
        if (action.Delay == 0)
        {
            if (action is { Options: SendOptions, Sends: not null })
            {
                return new RemapBinding(action.Sends);
            }

            // Only what a key does on its own. With Fn, or as one of several actions, nobody has checked it.
            if (action is { Flags: OwnFlags, Options: SendOptions, ControllerTarget: not null })
            {
                return new RemapBinding(action.ControllerTarget);
            }

            // One that stops when the key is let go, but does not repeat, plays once like any other. Earlier versions of this app stored those.
            // One that repeats and does not stop then is not something this app knows.
            bool isWhileHeld = (action.Options & WhileHeldOption) != 0;
            if ((action.Options & ~WhileHeldOption) == PlayOptions && action.MacroSteps is not null && (isWhileHeld || !action.IsRepeated))
            {
                return new MacroBinding(action.MacroSteps, action.IsRepeated);
            }

            if (action is { Options: PlayOptions, Text: not null })
            {
                return new TextBinding(action.Text);
            }
        }

        return Unknown([action]);
    }

    private static MultiActionBinding? ReadMultiAction(byte key, List<RawAction> actions, Distances? secondPress)
    {
        if (actions.Count > MultiFlags.Length || actions.Select(a => a.Sends).Distinct().Count() != actions.Count)
        {
            return null;
        }

        var result = new List<(string Sends, string When)>();
        for (int i = 0; i < actions.Count; i++)
        {
            RawAction action = actions[i];
            if (action.Flags != MultiFlags[i] || action.Sends is null || action.Delay != 0 || ReadTimes(action.Options) is not { } times)
            {
                return null;
            }

            result.AddRange(times.Select(when => (action.Sends, when)));
        }

        return new MultiActionBinding(secondPress?.Keys.GetValueOrDefault(key)?.Millimetres, result);
    }

    /// <summary>Returns null when any bit isn't understood.</summary>
    internal static List<string>? ReadTimes(uint options)
    {
        var times = new List<string>();
        uint understood = 0;
        for (int start = 0; start < Points.Length; start++)
        {
            if ((options & StartBits[start]) == 0)
            {
                continue;
            }

            if ((options & OnceBits[start]) != 0)
            {
                times.Add(Points[start]);
                understood |= StartBits[start] | OnceBits[start];
                continue;
            }

            int until = Enumerable.Range(1, 3).FirstOrDefault(point => point > start && (options & UntilBits[point]) != 0);
            if (until == 0)
            {
                return null;
            }

            times.Add($"{Points[start]} to {Points[until]}");
            understood |= StartBits[start] | UntilBits[until];
        }

        return understood == options && times.Count > 0 ? times : null;
    }

    private static UnknownBinding Unknown(IEnumerable<RawAction> actions) => new([.. actions.Select(a => a.Code)]);

    /// <summary>The steps in a macro's file, or null when it has other kinds of steps.</summary>
    internal static IReadOnlyList<string>? ReadMacro(byte[] file) => RawAction.ReadMacro(file, out _);

    private sealed record RawAction(ushort Flags, uint Options, ushort Delay, string FileKind)
    {
        public string? Sends { get; private init; }

        public string? ControllerTarget { get; private init; }

        public IReadOnlyList<string>? MacroSteps { get; private init; }

        /// <summary>The macro starts again at its end.</summary>
        public bool IsRepeated { get; private init; }

        public string? Text { get; private init; }

        public string Code => $"flags {Flags:x4}, options {Options:x8}, delay {Delay}, {FileKind}";

        public static RawAction Read(ReadOnlySpan<byte> data, IReadOnlyDictionary<ushort, byte[]> files)
        {
            ushort id = U16(data, 2);
            byte[]? file = files.GetValueOrDefault(id);
            string kind = file switch
            {
                null => $"file {id} missing",
                [0x6e, 0x07, byte type, ..] => $"file {id} kind 6e07 type {type}",
                [byte first, byte second, ..] => $"file {id} kind {first:x2}{second:x2}",
                _ => $"file {id} too short",
            };
            bool isRepeated = false;
            return new RawAction(U16(data, 0), BinaryPrimitives.ReadUInt32LittleEndian(data[4..]), U16(data, 8), kind)
            {
                Sends = file is [0x6e, 0x07, ..] ? ReadRemap(file) : null,
                ControllerTarget = file is [0x6e, 0x07, 5, _, _, _, _, _, var low, 0] && low < ControllerTargets.Names.Count ? ControllerTargets.Names[low] : null,
                MacroSteps = file is [0xac, 0x30, ..] ? ReadMacro(file, out isRepeated) : null,
                IsRepeated = isRepeated,
                Text = file is [0xac, 0x03, ..] ? ReadText(file) : null,
            };
        }

        private static string? ReadRemap(byte[] data)
        {
            if (data.Length < 9)
            {
                return null;
            }

            switch (data[2])
            {
                case 1:
                    int count = data[8];
                    if (count is < 1 or > 2 || data.Length != 9 + count)
                    {
                        return null;
                    }

                    string?[] names = [.. data[9..].Select(usage => Keys.UsageName(usage))];
                    return names.Contains(null) ? null : string.Join(" + ", names);
                case 2:
                    return Keys.MouseButtonName(data[8]);
                case 3 when data.Length >= 10:
                    return Keys.MediaKeyName(U16(data, 8));
                default:
                    return null;
            }
        }

        internal static List<string>? ReadMacro(byte[] data, out bool isRepeated)
        {
            isRepeated = false;
            var steps = new List<string>();
            for (int i = 16; i < data.Length;)
            {
                switch (data[i])
                {
                    case var end when i % 8 == 7 && i == data.Length - 1: // no step fits here
                        isRepeated = end is 1 or RepeatAtEnd;
                        i++;
                        break;
                    case 0:
                        i += 8 - (i % 8); // steps are padded to blocks of eight
                        isRepeated = i == data.Length && data[^1] is 1 or RepeatAtEnd;
                        break;
                    case 1 or 2 when i + 1 < data.Length && Keys.UsageName(data[i + 1]) is { } name:
                        steps.Add(name + (data[i] == 1 ? " down" : " up"));
                        i += 2;
                        break;
                    case 12 when i + 1 < data.Length:
                        steps.Add($"{data[i + 1]} ms");
                        i += 2;
                        break;
                    case 7 when i + 2 < data.Length:
                        steps.Add($"{U16(data, i + 1)} ms");
                        i += 3;
                        break;
                    default:
                        return null;
                }
            }

            return steps.Count > 0 ? steps : null;
        }

        private static string? ReadText(byte[] data)
        {
            if (data.Length < 17 || data.Length != 16 + U16(data, 6) || data.Length > 16 + MaxTextLength || U16(data, 2) != 0 || U16(data, 4) != 0 || U16(data, 8) != 0)
            {
                return null;
            }

            byte[] text = data[16..];
            return text.All(c => c is >= 0x20 and <= 0x7e) ? Encoding.ASCII.GetString(text) : null;
        }
    }
}
