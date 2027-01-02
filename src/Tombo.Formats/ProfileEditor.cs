using System.Globalization;
using System.Text.RegularExpressions;
using System.Text;
using static Tombo.Formats.ProfileReader;

namespace Tombo.Formats;

/// <summary>Applies an edited document to what a profile holds now. Sections that didn't change keep their exact bytes.</summary>
public sealed partial class ProfileEditor
{
    private const int StandardDeepPress = 30;
    private const byte StandardKeySwitch = 0x20;
    private static readonly ushort[] FlashTapIds = [0xfb, 0xfc, 0xfd, 0xfe, 0xff]; // on, mode, colour, first key, second key
    private static readonly string[] FlashTapModes = ["neutral", "last", "first"];
    private static readonly Dictionary<string, ushort> IndicatorIds =
        new() { ["winLock"] = 93, ["capsLock"] = 158, ["scrollLock"] = 159, ["rapidTrigger"] = 279, ["fn"] = 207 };

    private readonly StoredProfile _old;
    private readonly ProfileDocument _document;
    private readonly byte[] _board;
    private byte[] _raw;
    private List<StoredPart> _parts;

    private ProfileEditor(StoredProfile old, ProfileDocument document)
    {
        _old = old;
        _document = document;
        _board = [.. old.Layout.Keys];
        _raw = [.. old.Raw];
        _parts = [.. old.Parts.Select(part => part with { Bytes = [.. part.Bytes] })];
    }

    private KeyboardModel Model => _old.Layout.Model;

    private int End => StoredProfile.EndOf(_raw);

    /// <summary>Returns everything the profile should hold. Neither argument is changed.</summary>
    /// <exception cref="InvalidDataException">The document has a setting the keyboard can't store. The message says which.</exception>
    public static StoredProfile Apply(StoredProfile profile, ProfileDocument document)
    {
        StoredProfile result = Preview(profile, document);
        return result.LayerCount <= LightingLimits.MaxLayers
            ? result
            : throw new InvalidDataException($"There are {result.LayerCount} colours or layers, and the keyboard can only have {LightingLimits.MaxLayers}.");
    }

    /// <summary>The same, but with any number of lighting layers. Only for showing, never for storing.</summary>
    internal static StoredProfile Preview(StoredProfile profile, ProfileDocument document) => new ProfileEditor(profile, document).Apply();

    private StoredProfile Apply()
    {
        if (_document.Name is not null)
        {
            ApplyName(_document.Name.Trim());
        }

        if (HasChanged("lighting"))
        {
            _parts[_parts.FindIndex(part => part.At == StoredProfile.LightingList)] = BuildLighting(_document.Lighting!);
        }

        if (_document.Press is not null)
        {
            ApplyPress(_document.Press);
        }

        if (_document.RapidTrigger is not null && (HasChanged("rapidTrigger") || HasChanged("pressDistance")))
        {
            ApplyRapidTrigger(_document.RapidTrigger);
        }

        if (HasChanged("flashTap"))
        {
            ApplyFlashTap(_document.FlashTap!);
        }

        if (HasChanged("indicators"))
        {
            ApplyIndicators(_document.Indicators!);
        }

        if (HasChanged("controller"))
        {
            ApplyController(_document.Controller!);
        }

        CheckConflicts();
        CheckFixedKeys();
        CheckControllerKeys();
        bool isDeepAffected = HasChanged("pressDistance") && MultiAction.Count > 0;
        if (((string[])["tapHold", "remap", "macros", "tapLock", "multiAction"]).Any(HasChanged) || isDeepAffected)
        {
            ApplyActions();
        }

        return _old.With(_raw, _parts);
    }

    // Sections missing from the document keep what the profile has.
    private KeyMap<TapHoldSettings> TapHold => _document.TapHold ?? _old.Document.TapHold ?? [];

    private KeyMap<string> Remap => _document.Remap ?? _old.Document.Remap ?? [];

    private KeyMap<MacroSettings> Macros => _document.Macros ?? _old.Document.Macros ?? [];

    private IReadOnlyList<string> TapLock => _document.TapLock ?? _old.Document.TapLock ?? [];

    private KeyMap<MultiActionSettings> MultiAction => _document.MultiAction ?? _old.Document.MultiAction ?? [];

    private bool HasChanged(string section) =>
        _document.SectionText(section) is { } text && text != _old.Document.SectionText(section);

    private byte[] Part(int at) => _parts.First(part => part.At == at).Bytes;

    private byte Code(string key) =>
        _old.Layout.CodeOf(key) ?? throw new InvalidDataException($"\"{key}\" is not a key on this keyboard.");

    private void ApplyName(string name)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length is 0 || bytes.Length > Model.MaxNameBytes)
        {
            throw new InvalidDataException($"The name must be 1 to {Model.MaxNameBytes} letters. Accented letters and symbols count as two or more.");
        }

        int oldEnd = End;
        int shift = bytes.Length - U16(_raw, 30);
        _raw = [.. _raw[..30], (byte)bytes.Length, 0, .. bytes, .. _raw[(oldEnd - 1)..]];
        _parts = [.. _parts.Select(part => part.At >= oldEnd ? part with { At = part.At + shift } : part)];
    }

    private StoredPart BuildLighting(LightingSettings lighting)
    {
        (LayerSettings Layer, byte[] Codes)[] layers;
        if (lighting.Layers is not null)
        {
            layers = [.. lighting.Layers.Select(layer => (layer, layer.Keys is null ? (byte[])[.. Model.AllLights] : [.. layer.Keys.Select(Code)]))];
        }
        else
        {
            var byColour = new OrderedDictionary<string, List<byte>>();
            foreach ((string key, string colour) in lighting.Keys ?? [])
            {
                if (!ColourPattern().IsMatch(colour))
                {
                    throw new InvalidDataException($"\"{colour}\" for {key} is not a colour like #ff2800.");
                }

                string name = colour.ToLowerInvariant();
                if (!byColour.TryGetValue(name, out List<byte>? codes))
                {
                    byColour[name] = codes = [];
                }

                codes.Add(Code(key));
            }

            layers = [.. byColour.Select(entry => (new LayerSettings("static", 1, 0, 0, [entry.Key], null), entry.Value.ToArray()))];
        }

        if (layers.Length == 0)
        {
            throw new InvalidDataException("Give at least one key a colour.");
        }

        SubFile[] files = [.. layers.Select((layer, i) => new SubFile(6 + (4 * i), BuildLayer(layer.Layer, layer.Codes, Model)))];
        byte[] list = [0x69, 0x6c, (byte)files.Length, (byte)(files.Length >> 8), .. files.SelectMany(_ => (byte[])[8, 0, 0, 0])];
        return new StoredPart(StoredProfile.LightingList, "lighting list", list, files);
    }

    private static byte[] BuildLayer(LayerSettings layer, byte[] codes, KeyboardModel model)
    {
        ushort type = Effect.Names.Where(effect => effect.Value == layer.Effect).Select(effect => (ushort?)effect.Key).FirstOrDefault()
            ?? throw new InvalidDataException($"\"{layer.Effect}\" is not a known effect.");
        if (layer.Colours.Count > 8 || !layer.Colours.All(ColourWithOpacityPattern().IsMatch))
        {
            throw new InvalidDataException($"The colours of {layer.Effect} are not valid.");
        }

        if (LightingLimits.LayerProblem(layer.Effect, layer.Flags, layer.Speed, layer.Direction, layer.Colours.Count, codes, model) is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        return
        [
            (byte)(type >> 8), (byte)type, Small(layer.Flags, 3, "flags"), Small(layer.Speed, 5, "speed"), Small(layer.Direction, 9, "direction"), 0,
            (byte)layer.Colours.Count, .. layer.Colours.SelectMany(ColourBytes), (byte)codes.Length, .. codes,
        ];

        static byte Small(int value, int max, string what) =>
            value >= 0 && value <= max ? (byte)value : throw new InvalidDataException($"The {what} {value} is out of range.");

        static byte[] ColourBytes(string colour) => [colour.Length == 9 ? Hex(colour, 7) : (byte)255, .. BlueGreenRed(colour)];
    }

    private void ApplyPress(PressSettings press)
    {
        var wanted = new Dictionary<byte, int>();
        if (press.Default is { } usual)
        {
            foreach (byte key in _board.Where(key => !Model.KeysWithoutDistance.Contains(key)))
            {
                wanted[key] = Tenths(usual);
            }
        }

        foreach ((string key, double distance) in press.Keys)
        {
            wanted[Code(key)] = Tenths(distance);
        }

        byte[] presses = Part(StoredProfile.Press), releases = Part(End);
        foreach ((byte key, int tenths) in wanted)
        {
            int at = FindDistance(presses, key, "press distance");
            presses[at + 1] = 1;
            presses[at + 2] = (byte)tenths;

            at = FindDistance(releases, key, "press distance");
            if (releases[at + 2] != tenths - 1)
            {
                releases[at + 1] = 1;
                releases[at + 2] = (byte)(tenths - 1);
            }
        }

        static int Tenths(double distance) => ToTenths(distance, 2, 38)
            ?? throw new InvalidDataException(string.Create(CultureInfo.InvariantCulture, $"The press distance {distance} must be 0.2 to 3.8 mm in steps of 0.1."));
    }

    private void ApplyRapidTrigger(KeyMap<RapidTriggerSettings> settings)
    {
        Dictionary<byte, byte> presses = DistancesByKey(Part(StoredProfile.Press));
        var wanted = new Dictionary<byte, (byte Flags, byte Press, byte Release)>();
        foreach ((string key, RapidTriggerSettings rapid) in settings)
        {
            wanted[Code(key)] = (rapid.IsContinuous ? (byte)3 : (byte)1, Tenths(rapid.Press, "press"), Tenths(rapid.Release, "release"));

            byte Tenths(double distance, string what) => (byte)(ToTenths(distance, 1, 38)
                ?? throw new InvalidDataException($"The Rapid Trigger {what} for {key} must be 0.1 to 3.8 mm in steps of 0.1."));
        }

        byte[] bytes = Part(End + 4);
        for (int i = 3; i + 4 < bytes.Length; i += 5)
        {
            if (wanted.Remove(bytes[i], out (byte Flags, byte Press, byte Release) rapid))
            {
                (bytes[i + 1], bytes[i + 2], bytes[i + 3], bytes[i + 4]) = (rapid.Flags, presses.GetValueOrDefault(bytes[i]), rapid.Press, rapid.Release);
            }
            else if (_board.Contains(bytes[i]))
            {
                bytes[i + 1] = 0;
            }
        }

        if (wanted.Count > 0)
        {
            throw new InvalidDataException($"The keyboard keeps no Rapid Trigger setting for {Keys.Label(wanted.Keys.First())}.");
        }
    }

    private void ApplyFlashTap(FlashTapSettings settings)
    {
        byte[] bytes = Part(StoredProfile.Properties);
        int[] positions = [.. FlashTapIds.Select(id => FindProperty(bytes, id) ?? throw new InvalidDataException("This profile has no FlashTap settings."))];
        int mode = Array.IndexOf(FlashTapModes, settings.Mode);
        if (mode < 0 || !ColourPattern().IsMatch(settings.Colour))
        {
            throw new InvalidDataException("FlashTap needs a known mode and a colour.");
        }

        byte first = Code(settings.FirstKey), second = Code(settings.SecondKey);
        if (first == second || Model.KeysWithoutFlashTap.Contains(first) || Model.KeysWithoutFlashTap.Contains(second))
        {
            throw new InvalidDataException(SettingsPlan.FlashTapProblem(Model));
        }

        byte[][] values = [[settings.IsOn ? (byte)1 : (byte)0, 0, 0], [(byte)mode, 0, 0], BlueGreenRed(settings.Colour), [first, 0, 0], [second, 0, 0]];
        for (int i = 0; i < values.Length; i++)
        {
            values[i].CopyTo(bytes, positions[i]);
            bytes[positions[i] + 3] = 0;
        }
    }

    private void ApplyIndicators(KeyMap<string> indicators)
    {
        byte[] bytes = Part(StoredProfile.Properties);
        foreach ((string name, string colour) in indicators)
        {
            if (!IndicatorIds.TryGetValue(name, out ushort id) || !ColourPattern().IsMatch(colour))
            {
                throw new InvalidDataException($"\"{name}\": \"{colour}\" is not an indicator light and a colour like #ff2800.");
            }

            int at = FindProperty(bytes, id) ?? throw new InvalidDataException($"This profile keeps no colour for the {name} light.");
            BlueGreenRed(colour).CopyTo(bytes, at);
        }
    }

    private void ApplyController(ControllerSettings settings)
    {
        if (!Model.HasController)
        {
            if (settings == ControllerSettings.Standard)
            {
                return; // in a file from another keyboard
            }

            throw new InvalidDataException($"This app does not know how the {Model.Name} is a controller.");
        }

        if (settings.Problem is { } problem)
        {
            throw new InvalidDataException(problem);
        }

        int index = _parts.FindIndex(part => part.At == StoredProfile.Properties);
        var bytes = new List<byte>(_parts[index].Bytes);
        foreach ((ushort id, byte value) in settings.Options)
        {
            if (FindProperty([.. bytes], id) is { } at)
            {
                (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]) = (value, 0, 0, 0);
            }
            else
            {
                bytes.AddRange([(byte)id, (byte)(id >> 8), value, 0, 0, 0]);
            }
        }

        int count = (bytes.Count - 4) / 6;
        (bytes[2], bytes[3]) = ((byte)count, (byte)(count >> 8));
        _parts[index] = _parts[index] with { Bytes = [.. bytes] };

        _parts.RemoveAll(part => part.At == StoredProfile.ControllerCurves);
        StoredProfile.PutU16(_raw, StoredProfile.ControllerCurves, 0);
        if (settings.CurveFile() is { } curves)
        {
            _parts.Insert(0, new StoredPart(StoredProfile.ControllerCurves, "controller curves", curves, []));
        }
    }

    private void CheckControllerKeys()
    {
        if (!Model.HasController && Remap.Where(entry => ControllerTargets.IsTarget(entry.Value) && (_old.Document.Remap?.TryGet(entry.Key, out string? before) != true || before != entry.Value)).Any())
        {
            throw new InvalidDataException($"This app does not know how the {Model.Name} is a controller.");
        }
    }

    /// <summary>Some keys never get a new action with Fn. One that the profile already has stays.</summary>
    private void CheckFixedKeys()
    {
        IEnumerable<string> changed =
        [
            .. Remap.Where(entry => _old.Document.Remap?.TryGet(entry.Key, out string? before) != true || before != entry.Value).Select(entry => entry.Key),
            .. Macros.Where(entry => !IsUnchanged(_old.Document.Macros, entry.Key, entry.Value)).Select(entry => entry.Key),
        ];
        foreach (string name in changed.Where(name => FnPattern().IsMatch(name)))
        {
            if (Spot(name).Key is var key && Model.Fn.IsFixed(key))
            {
                throw new InvalidDataException(ProfileEdits.FixedProblem(Model.Fn, key));
            }
        }
    }

    private void CheckConflicts()
    {
        var taken = new Dictionary<byte, string>();
        IEnumerable<(string Key, string What)> all =
        [
            .. TapHold.Names.Select(key => (key, "tap and hold")), .. Remap.Names.Select(key => (key, "remap")), .. Macros.Names.Select(key => (key, "macros")),
            .. TapLock.Select(key => (key, "Tap Lock")), .. MultiAction.Names.Select(key => (key, "multi-action")),
        ];
        foreach ((string key, string what) in all.Where(entry => !FnPattern().IsMatch(entry.Key)))
        {
            byte code = CodeToChange(key);
            if (!taken.TryAdd(code, what))
            {
                throw new InvalidDataException($"{Keys.Label(code)} is in both {taken[code]} and {what}.");
            }
        }

        if ((_document.FlashTap ?? _old.Document.FlashTap) is { IsOn: true } tap)
        {
            foreach (string key in (string[])[tap.FirstKey, tap.SecondKey])
            {
                if (taken.ContainsKey(Code(key)))
                {
                    throw new InvalidDataException($"{key} is used by FlashTap, so it can't also have its own action.");
                }
            }
        }

        foreach (string key in (_document.RapidTrigger ?? _old.Document.RapidTrigger ?? []).Names)
        {
            if (taken.GetValueOrDefault(Code(key)) == "multi-action")
            {
                throw new InvalidDataException($"{key} has several actions, so it can't also use Rapid Trigger.");
            }
        }
    }

    private void ApplyActions()
    {
        if (!_old.Document.CanChangeActions)
        {
            throw new InvalidDataException("This profile has key actions this app does not know, so it can't change them.");
        }

        var actions = new OrderedDictionary<byte, List<KeyAction>>();
        var off = new HashSet<(byte Key, ushort Flags)>();
        Dictionary<byte, List<KeyAction>> before = ActionsBefore();
        foreach ((string key, TapHoldSettings settings) in TapHold)
        {
            Add(Code(key), ActionWriter.TapHold(key, settings));
        }

        foreach ((string name, string to) in Remap)
        {
            (byte key, ushort flags) = Spot(name);
            if (to.Equals(ProfileDocument.Nothing, StringComparison.OrdinalIgnoreCase))
            {
                off.Add((key, flags));
            }
            else
            {
                Add(key, ActionWriter.Remap(flags, to));
            }
        }

        foreach ((string name, MacroSettings macro) in Macros)
        {
            (byte key, ushort flags) = Spot(name);
            if (actions.TryGetValue(key, out List<KeyAction>? current) && current.Any(action => action.Flags == flags))
            {
                throw new InvalidDataException($"{name} is in both remap and macros.");
            }

            KeyAction? same = IsUnchanged(_old.Document.Macros, name, macro) ? before.GetValueOrDefault(key)?.Find(action => action.Flags == flags) : null;
            Add(key, same ?? ActionWriter.Macro(flags, name, macro));
        }

        foreach (string name in TapLock)
        {
            byte key = Code(name);
            Add(key, ActionWriter.TapLock(key));
        }

        var deep = new Dictionary<byte, int>();
        Dictionary<byte, byte> presses = DistancesByKey(Part(StoredProfile.Press));
        foreach ((string name, MultiActionSettings settings) in MultiAction)
        {
            byte key = Code(name);
            deep[key] = DeepPress(name, settings.DeepAt, presses.GetValueOrDefault(key));
            KeyAction[]? same = IsUnchanged(_old.Document.MultiAction, name, settings)
                ? before.GetValueOrDefault(key)?.Where(action => action.Flags != AssignmentReader.FnFlags).ToArray()
                : null;
            Add(key, same ?? ActionWriter.MultiAction(name, settings));
        }

        HashSet<byte> wasDeep = [.. (_old.Document.MultiAction ?? []).Names.Select(Code)];
        IEnumerable<byte> wasOff = (_old.Document.Remap ?? []).Where(entry => entry.Value == ProfileDocument.Nothing).Select(entry => Spot(entry.Key).Key);
        HashSet<byte> hadFn =
        [
            .. before.Where(entry => entry.Value.Any(action => action.Flags == AssignmentReader.FnFlags)).Select(entry => entry.Key),
            .. (_old.Document.Remap ?? []).Where(entry => entry.Value == ProfileDocument.Nothing && FnPattern().IsMatch(entry.Key)).Select(entry => Spot(entry.Key).Key),
        ];
        SetKeySwitches([.. before.Keys, .. wasOff, .. actions.Keys, .. off.Select(entry => entry.Key)], actions, off, deep, wasDeep, hadFn);
        SetDeepPresses(deep, wasDeep);
        BuildActionMap(actions);

        void Add(byte key, params ReadOnlySpan<KeyAction> added)
        {
            if (!actions.TryGetValue(key, out List<KeyAction>? list))
            {
                actions[key] = list = [];
            }

            list.AddRange(added);
        }
    }

    /// <summary>The actions as they are now, so that macros and the like can keep their exact bytes.</summary>
    private Dictionary<byte, List<KeyAction>> ActionsBefore()
    {
        var result = new Dictionary<byte, List<KeyAction>>();
        if (_old.Part(StoredProfile.Actions) is not { } part)
        {
            return result;
        }

        Dictionary<int, byte[]> files = part.Files.ToDictionary(file => file.At, file => file.Bytes);
        byte[] map = part.Bytes;
        for (int at = 4; at < map.Length;)
        {
            byte key = map[at];
            int count = map[at + 1];
            at += 2;
            if (!result.TryGetValue(key, out List<KeyAction>? list))
            {
                result[key] = list = [];
            }

            for (int i = 0; i < count; i++, at += 10)
            {
                list.Add(new KeyAction(U16(map, at), BitConverter.ToUInt32(map, at + 4), U16(map, at + 8), files[at + 2]));
            }
        }

        return result;
    }

    private void SetKeySwitches(
        IEnumerable<byte> keys, OrderedDictionary<byte, List<KeyAction>> actions, HashSet<(byte Key, ushort Flags)> off, Dictionary<byte, int> deep, HashSet<byte> wasDeep, HashSet<byte> hadFn)
    {
        byte[] switches = Part(StoredProfile.Switches);
        bool isFnFree = 2 + Keys.Fn < switches.Length && (switches[2 + Keys.Fn] & 2) != 0;
        foreach (byte key in keys.Distinct())
        {
            int at = 2 + key;
            if (at >= switches.Length || (switches[at] == 0 && !wasDeep.Contains(key)))
            {
                throw new InvalidDataException($"The keyboard does not know {Keys.Label(key)}.");
            }

            List<KeyAction> list = actions.GetValueOrDefault(key) ?? [];

            // While the controller is off, its keys type. So they stay on.
            bool isOwnReplaced = list.Any(action => action.Flags != AssignmentReader.FnFlags && action.File is not [0x6e, 7, 5, ..]) || off.Contains((key, AssignmentReader.OwnFlags));
            bool hasFn = list.Any(action => action.Flags == AssignmentReader.FnFlags) || off.Contains((key, AssignmentReader.FnFlags));
            bool isFnReplaced = hasFn || (hadFn.Contains(key)
                ? Model.Fn.IsUsuallyOff(key) && !isFnFree // as the profile was delivered
                : (switches[at] & 2) == 0); // nothing about Fn changes
            int bits = (switches[at] & ~3) | (isOwnReplaced ? 0 : 1) | (isFnReplaced ? 0 : 2);
            if (deep.ContainsKey(key))
            {
                bits &= ~StandardKeySwitch;
            }
            else if (wasDeep.Contains(key))
            {
                bits |= StandardKeySwitch;
            }

            switches[at] = (byte)bits;
        }
    }

    private void SetDeepPresses(Dictionary<byte, int> deep, HashSet<byte> wasDeep)
    {
        foreach ((int part, int less) in ((int, int)[])[(StoredProfile.SecondPress, 0), (End + 2, 1)])
        {
            byte[] bytes = Part(part);
            foreach (byte key in deep.Keys.Union(wasDeep))
            {
                int at = FindDistance(bytes, key, "second press distance");
                bytes[at + 1] = deep.ContainsKey(key) ? (byte)1 : (byte)0;
                bytes[at + 2] = (byte)(deep.GetValueOrDefault(key, StandardDeepPress) - less);
            }
        }
    }

    private void BuildActionMap(OrderedDictionary<byte, List<KeyAction>> actions)
    {
        _parts.RemoveAll(part => part.At == StoredProfile.Actions);
        StoredProfile.PutU16(_raw, StoredProfile.Actions, 0);
        if (actions.Count == 0)
        {
            return;
        }

        var map = new List<byte> { 0x75, 0, 0, 0 };
        var files = new List<SubFile>();
        foreach ((byte key, List<KeyAction> list) in actions)
        {
            if (key > Model.LastActionKey || list.DistinctBy(action => action.Flags).Count() != list.Count)
            {
                throw new InvalidDataException($"{Keys.Label(key)} can only have one action for each way of pressing it.");
            }

            map.AddRange([key, (byte)list.Count]);
            foreach (KeyAction action in list)
            {
                files.Add(new SubFile(map.Count + 2, action.File));
                map.AddRange([.. BitConverter.GetBytes(action.Flags), 0, 0, .. BitConverter.GetBytes(action.Options), .. BitConverter.GetBytes(action.Delay)]);
            }
        }

        _parts.Insert(0, new StoredPart(StoredProfile.Actions, "key actions", [.. map], files));
    }

    private (byte Key, ushort Flags) Spot(string name)
    {
        bool isWithFn = FnPattern().IsMatch(name);
        return (CodeToChange(FnPattern().Replace(name, "")), isWithFn ? AssignmentReader.FnFlags : AssignmentReader.OwnFlags);
    }

    private byte CodeToChange(string key) =>
        Code(key) is var code && !Model.KeysWithoutActions.Contains(code) ? code : throw new InvalidDataException($"The {Keys.Label(code)} key can't be changed.");

    private static int DeepPress(string key, double distance, byte press)
    {
        int tenths = ToTenths(distance, 4, 36) ?? throw new InvalidDataException($"The deep press of {key} must be 0.4 to 3.6 mm in steps of 0.1.");
        return tenths > press ? tenths : throw new InvalidDataException($"The deep press of {key} must be below its press distance.");
    }

    private static bool IsUnchanged(KeyMap<MacroSettings>? old, string name, MacroSettings now) =>
        old is not null && old.TryGet(name, out MacroSettings? before) && before!.Text == now.Text && before.IsWhileHeld == now.IsWhileHeld
        && (before.Steps ?? []).SequenceEqual(now.Steps ?? []) && (before.Steps is null) == (now.Steps is null);

    private static bool IsUnchanged(KeyMap<MultiActionSettings>? old, string name, MultiActionSettings now) =>
        old is not null && old.TryGet(name, out MultiActionSettings? before) && before!.Actions.SequenceEqual(now.Actions);

    private static int? ToTenths(double distance, int min, int max)
    {
        double tenths = Math.Floor((distance * 10) + 0.5);
        return Math.Abs((distance * 10) - tenths) <= 1e-6 && tenths >= min && tenths <= max ? (int)tenths : null;
    }

    private static Dictionary<byte, byte> DistancesByKey(byte[] bytes)
    {
        var result = new Dictionary<byte, byte>();
        for (int i = 3; i + 2 < bytes.Length; i += 3)
        {
            result[bytes[i]] = bytes[i + 2];
        }

        return result;
    }

    private static int FindDistance(byte[] bytes, byte key, string what)
    {
        for (int i = 3; i + 2 < bytes.Length; i += 3)
        {
            if (bytes[i] == key)
            {
                return i;
            }
        }

        throw new InvalidDataException($"The keyboard keeps no {what} for {Keys.Label(key)}.");
    }

    internal static int? FindProperty(byte[] bytes, ushort id)
    {
        for (int i = 4; i + 5 < bytes.Length; i += 6)
        {
            if (U16(bytes, i) == id)
            {
                return i + 2;
            }
        }

        return null;
    }

    private static byte[] BlueGreenRed(string colour) => [Hex(colour, 5), Hex(colour, 3), Hex(colour, 1)];

    private static byte Hex(string colour, int at) => byte.Parse(colour.AsSpan(at, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);

    [GeneratedRegex("^#[0-9a-fA-F]{6}\\z")]
    private static partial Regex ColourPattern();

    [GeneratedRegex("^#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?\\z")]
    private static partial Regex ColourWithOpacityPattern();

    [GeneratedRegex(@"^fn\s*\+\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FnPattern();
}
