using System.Text.Json.Nodes;

namespace Tombo.Formats;

public enum AssignmentKind
{
    Normal,
    Remap,
    TapHold,
    TapLock,
    Macro,
    Text,
    MultiAction,
}

/// <summary>
/// The unsaved changes to one profile, with undo. Every method that changes something throws <see cref="InvalidDataException"/>
/// with a plain message, and changes nothing, when the keyboard could not store the result. The one exception is the number of
/// colours or layers, which may be too high while choosing: see <see cref="LightingProblem"/>.
/// </summary>
public sealed class ProfileEdits
{
    public const int MaxActions = 8;
    private const double StandardRapidTrigger = 0.3;
    private const double StandardDeepPress = 3.2;
    private const double DeepestPress = 3.6;
    public const double ShortestPress = 0.2;
    private readonly List<ProfileDocument> _undo = [];
    private readonly List<ProfileDocument> _redo = [];
    private string? _savedToFile;
    private Profile? _preview;

    public ProfileEdits(StoredProfile original)
    {
        Original = original;
        Document = original.Document;
    }

    /// <summary>The profile as it was read.</summary>
    public StoredProfile Original { get; }

    /// <summary>The settings as they are now. Don't change them directly.</summary>
    public ProfileDocument Document { get; private set; }

    public KeyboardModel Model => Original.Layout.Model;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    public bool IsChanged => Document.ToJson() != Original.Document.ToJson();

    /// <summary>True when quitting would lose something.</summary>
    public bool IsUnsaved => IsChanged && Document.ToJson() != _savedToFile;

    /// <summary>The number of different colours when every key has a fixed one, or null for other lighting.</summary>
    public int? ColourCount => Document.Lighting?.VisibleColours(Original.Layout) is { } keys ? keys.Select(key => key.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count() : null;

    /// <summary>The look of each key, or null for lighting that this app can't edit key by key.</summary>
    public KeyLights? Lights => KeyLights.Of(Document.Lighting, Original.Layout);

    /// <summary>Why the lighting can't be saved yet, or null.</summary>
    public string? LightingProblem => (ColourCount, LayerCount) switch
    {
        (0, _) => "No key has a colour. Give at least one key a colour before saving.",
        (_, <= LightingLimits.MaxLayers) => null,
        ({ } colours, var layers) when colours == layers => $"{colours} colours are in use, and more than {LightingLimits.MaxLayers} can freeze the keyboard. Use fewer before saving.",
        (null, var layers) when Lights is { } lights && lights.Count == layers =>
            $"{layers} different colours and effects are in use, and more than {LightingLimits.MaxLayers} can freeze the keyboard. Use fewer before saving.",
        (_, var layers) => $"The lighting has {layers} layers, and more than {LightingLimits.MaxLayers} can freeze the keyboard. Choose other lighting before saving.",
    };

    /// <summary>How many layers the lighting would be stored as.</summary>
    public int LayerCount => Document.Lighting is not { } lighting || Document.SectionText("lighting") == Original.Document.SectionText("lighting")
        ? Original.LayerCount
        : lighting.Layers?.Count ?? ColourCount ?? 0;

    /// <summary>The profile as it would be, for showing.</summary>
    public Profile Preview => _preview ??= MakePreview();

    /// <summary>What would be stored.</summary>
    /// <exception cref="InvalidDataException">There are too many colours, or none.</exception>
    public StoredProfile Build() => ProfileEditor.Apply(Original, Document);

    /// <summary>The text of a profile file.</summary>
    /// <exception cref="InvalidDataException">There are too many colours or layers to use it later.</exception>
    public string ToFile() => LayerCount <= LightingLimits.MaxLayers ? Document.ToJson() : throw new InvalidDataException(LightingProblem);

    /// <summary>The profile as one of Corsair's own files.</summary>
    /// <exception cref="InvalidDataException">There are too many lighting layers.</exception>
    public string ToCorsairFile(string firmware) => CorsairProfile.Write(ProfileEditor.Apply(Original, Document), firmware);

    public void Undo() => Move(_undo, _redo);

    public void Redo() => Move(_redo, _undo);

    /// <summary>Goes back to the profile as it was read. Can be undone.</summary>
    public void Discard() => Change(document => CopySections(Original.Document, document));

    /// <summary>Takes over the settings in a profile file. Sections the file doesn't have become as they were read.</summary>
    public void Open(ProfileDocument file)
    {
        LightingSettings? colours = file.Lighting?.Keys is { } keys ? new LightingSettings(CheckColours(keys), null) : null;
        ProfileDocument rest = file.Copy();
        rest.Lighting = colours is null ? rest.Lighting : null;
        ProfileDocument all = ProfileEditor.Preview(Original, rest).Document;
        Change(document =>
        {
            CopySections(all, document);
            document.Lighting = colours ?? document.Lighting;
        });
    }

    public void MarkSavedToFile() => _savedToFile = Document.ToJson();

    public void SetName(string name) => Change(document => document.Name = name.Trim());

    /// <param name="colour">Like "#ff8000", or null for no light. Other keys keep their colour or effect.</param>
    public void SetColour(IEnumerable<byte> keys, string? colour) => ChangeLights(lights =>
    {
        foreach (string key in keys.Select(Keys.Label))
        {
            lights.SetColour(key, colour);
        }
    });

    /// <summary>Gives these keys an effect. Other keys keep their colour or effect.</summary>
    public void SetKeyEffect(IEnumerable<byte> keys, AnimatedEffect effect, int speed = 4, int direction = 0, bool isRandom = false, IReadOnlyList<string>? colours = null) =>
        ChangeLights(lights =>
        {
            foreach (string key in keys.Select(Keys.Label))
            {
                lights.SetEffect(key, effect.With(speed, direction, isRandom, colours));
            }
        });

    /// <summary>A look for each key again after one effect on all: the last looks there were, or else one colour for every key.</summary>
    public void UseKeyColours(string colour)
    {
        KeyLights? last = _undo.Prepend(Original.Document).Append(Document).Where(document => AnimatedEffect.Of(document.Lighting) is null)
            .Select(document => KeyLights.Of(document.Lighting, Original.Layout)).LastOrDefault(lights => lights?.IsEmpty == false);
        ChangeLights(lights =>
        {
            foreach (string key in last is null ? Board().Select(Keys.Label) : [])
            {
                lights.SetColour(key, colour);
            }
        }, last ?? new KeyLights());
    }

    public void SetEffect(AnimatedEffect effect, int speed = 4, int direction = 0, bool isRandom = false, IReadOnlyList<string>? colours = null) =>
        Change(document => document.Lighting = new LightingSettings(null, [effect.With(speed, direction, isRandom, colours)]));

    public void SetIndicator(string name, string colour) => Change(document => document.Indicators![name] = colour.ToLowerInvariant());

    public void SetPress(IReadOnlyCollection<byte> keys, double millimetres) => Change(document => SetPress(document, keys, millimetres));

    /// <summary>Changes all that decides when these keys are pressed, as one change.</summary>
    /// <param name="rapid">Null for none.</param>
    /// <param name="flashTap">Null to leave it as it is.</param>
    public void SetKeyPress(IReadOnlyCollection<byte> keys, double millimetres, RapidTriggerSettings? rapid, FlashTapSettings? flashTap = null) => Change(document =>
    {
        SetPress(document, keys, millimetres);
        KeyMap<RapidTriggerSettings> settings = document.RapidTrigger ?? throw new InvalidDataException("This profile's Rapid Trigger settings can't be changed.");
        foreach (string key in WithDistance(keys).Select(Keys.Label))
        {
            if (rapid is null)
            {
                settings.Remove(key);
            }
            else
            {
                settings[key] = new RapidTriggerSettings(Rounded(rapid.Press), Rounded(rapid.Release), rapid.IsContinuous);
            }
        }

        document.FlashTap = flashTap ?? document.FlashTap;
    });

    private void SetPress(ProfileDocument document, IReadOnlyCollection<byte> keys, double millimetres)
    {
        double distance = Rounded(millimetres);
        PressSettings press = document.Press ?? throw new InvalidDataException("This profile's press distances can't be changed.");
        if (Board().All(keys.Contains))
        {
            document.Press = new PressSettings(distance, []);
            return;
        }

        foreach (string key in WithDistance(keys).Select(Keys.Label))
        {
            if (distance == press.Default)
            {
                press.Keys.Remove(key);
            }
            else
            {
                press.Keys[key] = distance;
            }
        }
    }

    public void SetRapidTrigger(IEnumerable<byte> keys, bool isOn) => ChangeRapidTrigger((settings, key) =>
    {
        if (!isOn)
        {
            settings.Remove(key);
        }
        else if (!settings.Contains(key))
        {
            settings[key] = new RapidTriggerSettings(StandardRapidTrigger, StandardRapidTrigger, false);
        }
    }, keys);

    /// <summary>Changes only the keys that have Rapid Trigger on, and only the values given.</summary>
    public void SetRapidTrigger(IEnumerable<byte> keys, double? press = null, double? release = null, bool? isContinuous = null) => ChangeRapidTrigger((settings, key) =>
    {
        if (settings.TryGet(key, out RapidTriggerSettings? now))
        {
            settings[key] = new RapidTriggerSettings(Rounded(press ?? now!.Press), Rounded(release ?? now!.Release), isContinuous ?? now!.IsContinuous);
        }
    }, keys);

    /// <summary>Changes the controller's settings. A profile without any starts from what the keyboard does then.</summary>
    public void SetController(Func<ControllerSettings, ControllerSettings> change) => Change(document =>
    {
        ControllerSettings now = document.Controller ?? ControllerSettings.Standard, changed = change(now);
        document.Controller = changed == now ? document.Controller : changed;
    });

    /// <summary>Makes each key this part of a controller, or what it usually is again.</summary>
    public void SetControllerKeys(IReadOnlyCollection<byte> keys, string? target) => Change(document =>
    {
        if (target is not null && !ControllerTargets.IsTarget(target))
        {
            throw new InvalidDataException($"\"{target}\" is not a part of a controller.");
        }

        foreach (byte key in keys)
        {
            SetControllerKey(document, key, target);
        }
    });

    /// <summary>
    /// Makes these keys send how far they are pressed: each gets a part of the controller of its own, the shortest press distance and no Rapid Trigger.
    /// The keyboard only sends the depth of a key that is down, counted from its press distance.
    /// </summary>
    public void Watch(IReadOnlyList<byte> keys) => Change(document =>
    {
        byte[] watched = WithDistance(keys);
        if (watched.Length > ControllerTargets.Independent.Count)
        {
            throw new InvalidDataException($"At most {ControllerTargets.Independent.Count} keys can be watched at a time.");
        }

        if (document.Press is null || document.RapidTrigger is null)
        {
            throw new InvalidDataException("This profile's press distances can't be changed.");
        }

        foreach ((string other, string sends) in document.Remap is { } remap ? remap.ToArray() : [])
        {
            if (ControllerTargets.Independent.Contains(sends))
            {
                document.Remap!.Remove(other);
            }
        }

        foreach ((int i, byte key) in watched.Index())
        {
            SetControllerKey(document, key, ControllerTargets.Independent[i]);
            document.Press.Keys[Keys.Label(key)] = ShortestPress;
            document.RapidTrigger.Remove(Keys.Label(key));
        }

        document.FlashTap = document.FlashTap is { IsOn: true } tap ? tap with { IsOn = false } : document.FlashTap;

        // In a circle, one direction of a stick would change the other.
        StickSettings square = StickSettings.Standard with { IsSquare = true };
        document.Controller = ControllerSettings.Standard with { LeftStick = square, RightStick = square };
    });

    public void SetFlashTap(FlashTapSettings settings) => Change(document => document.FlashTap = settings);

    public AssignmentKind KindOf(byte key)
    {
        string name = Keys.Label(key);
        return Document.TapHold?.Contains(name) == true ? AssignmentKind.TapHold
            : Document.Remap?.Contains(name) == true ? AssignmentKind.Remap
            : Document.TapLock?.Contains(name) == true ? AssignmentKind.TapLock
            : Document.MultiAction?.Contains(name) == true ? AssignmentKind.MultiAction
            : Document.Macros?.TryGet(name, out MacroSettings? macro) != true ? AssignmentKind.Normal
            : macro!.Text is null ? AssignmentKind.Macro : AssignmentKind.Text;
    }

    /// <summary>Starts another kind of action, at first with the key's own output.</summary>
    public void SetKind(byte key, AssignmentKind kind) => Change(document =>
    {
        CheckActions(key);
        if (kind == KindOf(key))
        {
            return;
        }

        string name = Keys.Label(key), self = Keys.OwnUsageName(key) ?? "A"; // the G keys send nothing that the app could name
        document.TapHold!.Remove(name);
        document.Remap!.Remove(name);
        document.Macros!.Remove(name);
        document.MultiAction!.Remove(name);
        document.TapLock = [.. document.TapLock!.Where(other => other != name)];
        switch (kind)
        {
            case AssignmentKind.Remap: document.Remap[name] = self; break;
            case AssignmentKind.TapHold: document.TapHold[name] = new TapHoldSettings(self, self, 200, false); break;
            case AssignmentKind.TapLock: document.TapLock = [.. document.TapLock, name]; break;
            case AssignmentKind.Macro: document.Macros[name] = new MacroSettings([$"{self} down", "50 ms", $"{self} up"], null, false); break;
            case AssignmentKind.Text: document.Macros[name] = new MacroSettings(null, "Hello", false); break;
            case AssignmentKind.MultiAction:
                double press = document.Press?.Of(name) ?? 0;
                document.MultiAction[name] = new MultiActionSettings(press < StandardDeepPress ? StandardDeepPress : Math.Min(DeepestPress, Rounded(press + 0.1)), [(self, "press to release")]);
                document.RapidTrigger?.Remove(name); // the keyboard can't do both
                break;
        }
    });

    public void SetRemap(byte key, string sends) => Change(document =>
    {
        CheckKind(key, AssignmentKind.Remap);
        document.Remap![Keys.Label(key)] = sends;
    });

    public void SetTapHold(byte key, TapHoldSettings settings) => Change(document =>
    {
        CheckKind(key, AssignmentKind.TapHold);
        document.TapHold![Keys.Label(key)] = settings with { HoldMs = Math.Clamp(settings.HoldMs, 50, 1000) };
    });

    /// <param name="steps">Like "A down", "50 ms", "A up". Empty ones are left out.</param>
    public void SetMacro(byte key, IEnumerable<string> steps, bool isWhileHeld) => Change(document =>
    {
        CheckKind(key, AssignmentKind.Macro);
        var macro = new MacroSettings([.. steps.Select(step => step.Trim()).Where(step => step.Length > 0)], null, isWhileHeld);
        KeyAction action = ActionWriter.Macro(AssignmentReader.OwnFlags, Keys.Label(key), macro);
        document.Macros![Keys.Label(key)] = macro with { Steps = AssignmentReader.ReadMacro(action.File) }; // the usual way of writing them
    });

    public void SetText(byte key, string text) => Change(document =>
    {
        CheckKind(key, AssignmentKind.Text);
        document.Macros![Keys.Label(key)] = new MacroSettings(null, text, false);
    });

    public void SetMultiAction(byte key, MultiActionSettings settings) => Change(document =>
    {
        CheckKind(key, AssignmentKind.MultiAction);
        if (settings.Actions.Count > MaxActions)
        {
            throw new InvalidDataException($"A key can have at most {MaxActions} actions here.");
        }

        document.MultiAction![Keys.Label(key)] = settings with { DeepAt = Rounded(settings.DeepAt) };
    });

    /// <summary>Adds the key's own output at the first point where it isn't used yet.</summary>
    public void AddAction(byte key)
    {
        CheckKind(key, AssignmentKind.MultiAction);
        string self = Keys.OwnUsageName(key) ?? "A";
        MultiActionSettings now = Document.MultiAction![Keys.Label(key)];
        IEnumerable<string> used = now.Actions.Where(action => action.Key == self).Select(action => action.When.Split(" to ")[0]);
        string point = new[] { "deep press", "deep release", "release", "press" }.Except(used).FirstOrDefault()
            ?? throw new InvalidDataException($"{self} is used at every point already. Change what one of the actions sends first.");
        SetMultiAction(key, now with { Actions = [.. now.Actions, (self, point)] });
    }

    /// <summary>True when the key has a macro with Fn. The app doesn't make these, but keeps them.</summary>
    public bool HasFnMacro(byte key) => Document.Macros?.Contains(FnName(key)) == true;

    /// <param name="sends">Null for the keyboard's own function. A key that has none does nothing then.</param>
    public void SetWithFn(byte key, string? sends) => Change(document =>
    {
        CheckActions(key);
        if (Fn.IsFixed(key))
        {
            throw new InvalidDataException(FixedProblem(Fn, key));
        }

        if (sends == ProfileDocument.Nothing && Fn.BuiltIn(key) is null)
        {
            sends = null; // that is what it does anyway
        }

        document.Macros!.Remove(FnName(key));
        if (sends is null)
        {
            document.Remap!.Remove(FnName(key));
        }
        else
        {
            document.Remap![FnName(key)] = sends;
        }
    });

    public string? WithFn(byte key) => Document.Remap?.TryGet(FnName(key), out string? sends) == true ? sends : null;

    internal static string FixedProblem(FnTable table, byte key) => $"What {Keys.Label(key)} does with Fn can't be changed: {(table.BuiltIn(key) is { } fn ? $"the keyboard uses it to {fn.Action}" : "it belongs to the keyboard")}.";

    private static string FnName(byte key) => "Fn+" + Keys.Label(key);

    private static double Rounded(double millimetres) => double.IsFinite(millimetres)
        ? Math.Round(millimetres, 1, MidpointRounding.AwayFromZero)
        : throw new InvalidDataException("Type a distance in millimetres.");

    private KeyMap<string> CheckColours(KeyMap<string> keys)
    {
        var result = new KeyMap<string>();
        foreach ((string key, string colour) in keys)
        {
            byte code = Original.Layout.CodeOf(key) ?? throw new InvalidDataException($"\"{key}\" is not a key on this keyboard.");
            result[Keys.Label(code)] = colour.Length == 7 && colour[0] == '#' && colour.Skip(1).All(char.IsAsciiHexDigit)
                ? colour.ToLowerInvariant()
                : throw new InvalidDataException($"\"{colour}\" for {key} is not a colour like #ff2800.");
        }

        return result;
    }

    private static void CopySections(ProfileDocument from, ProfileDocument to)
    {
        ProfileDocument copy = from.Copy();
        (to.Name, to.Lighting, to.Press, to.RapidTrigger, to.FlashTap, to.Indicators) = (copy.Name, copy.Lighting, copy.Press, copy.RapidTrigger, copy.FlashTap, copy.Indicators);
        (to.TapHold, to.Remap, to.Macros, to.TapLock, to.MultiAction) = (copy.TapHold, copy.Remap, copy.Macros, copy.TapLock, copy.MultiAction);
        to.Controller = copy.Controller;
    }

    private void SetControllerKey(ProfileDocument document, byte key, string? target)
    {
        CheckActions(key);
        string name = Keys.Label(key);
        document.TapHold!.Remove(name);
        document.Macros!.Remove(name);
        document.MultiAction!.Remove(name);
        document.TapLock = [.. document.TapLock!.Where(other => other != name)];
        if (target is null)
        {
            document.Remap!.Remove(name);
        }
        else
        {
            document.Remap![name] = target;
        }
    }

    private FnTable Fn => Model.Fn;

    private IReadOnlySet<byte> Board() => Original.Layout.Keys;

    /// <summary>The keys among these that measure how far they are pressed.</summary>
    private byte[] WithDistance(IEnumerable<byte> keys) => keys.Where(key => !Model.KeysWithoutDistance.Contains(key)).ToArray() is { Length: > 0 } found
        ? found
        : throw new InvalidDataException("This key only switches, so it has no press distance.");

    private void CheckKind(byte key, AssignmentKind kind)
    {
        CheckActions(key);
        if (KindOf(key) != kind)
        {
            throw new InvalidDataException($"{Keys.Label(key)} has another kind of action now.");
        }
    }

    private void CheckActions(byte key)
    {
        string? problem = !Document.CanChangeActions ? "This profile has key actions this app does not know, so it can't change them."
            : Model.KeysWithoutActions.Contains(key) ? $"The {Keys.Label(key)} key can't be changed."
            : null;
        if (problem is not null)
        {
            throw new InvalidDataException(problem);
        }
    }

    private void ChangeRapidTrigger(Action<KeyMap<RapidTriggerSettings>, string> change, IEnumerable<byte> keys) => Change(document =>
    {
        KeyMap<RapidTriggerSettings> settings = document.RapidTrigger ?? throw new InvalidDataException("This profile's Rapid Trigger settings can't be changed.");
        foreach (byte key in WithDistance(keys))
        {
            change(settings, Keys.Label(key));
        }
    });

    private void Change(Action<ProfileDocument> change)
    {
        ProfileDocument document = Document.Copy();
        change(document);
        RestoreOrder(document);
        if (document.ToJson() == Document.ToJson())
        {
            return;
        }

        Check(document);
        _undo.Add(Document);
        _redo.Clear();
        Show(document);
    }

    private void ChangeLights(Action<KeyLights> change, KeyLights? start = null) => Change(document =>
    {
        KeyLights lights = start ?? KeyLights.Of(document.Lighting, Original.Layout) ?? new KeyLights();
        change(lights);
        document.Lighting = lights.ToSettings(Original.Layout);
    });

    // Anything but the number of colours or layers has to fit the keyboard at every step.
    private void Check(ProfileDocument document)
    {
        ProfileDocument rest = document;
        if (document.Lighting?.Keys is not null)
        {
            rest = document.Copy();
            rest.Lighting = null;
        }

        ProfileEditor.Preview(Original, rest);
    }

    // Changing a setting back may leave the keys in another order. Then the original order returns, and with it the original bytes.
    private void RestoreOrder(ProfileDocument document)
    {
        ProfileDocument original = Original.Document.Copy();
        document.Lighting = IsBack("lighting") || (Original.LayerCount <= LightingLimits.MaxLayers && KeyLights.Of(document.Lighting, Original.Layout) is { } now && KeyLights.Of(original.Lighting, Original.Layout) is { } then && now.LooksLike(then)) ? original.Lighting : document.Lighting;
        document.Press = IsBack("pressDistance") ? original.Press : document.Press;
        document.RapidTrigger = IsBack("rapidTrigger") ? original.RapidTrigger : document.RapidTrigger;
        document.TapHold = IsBack("tapHold") ? original.TapHold : document.TapHold;
        document.Remap = IsBack("remap") ? original.Remap : document.Remap;
        document.Macros = IsBack("macros") ? original.Macros : document.Macros;
        document.MultiAction = IsBack("multiAction") ? original.MultiAction : document.MultiAction;
        document.TapLock = document.TapLock is not null && original.TapLock is not null && document.TapLock.Order().SequenceEqual(original.TapLock.Order())
            ? original.TapLock : document.TapLock;

        document.Controller = original.Controller is null && document.Controller == ControllerSettings.Standard ? null : document.Controller;

        // Comparing as JSON ignores the order of an object's properties.
        bool IsBack(string section) => document.SectionText(section) is { } now && original.SectionText(section) is { } then
            && JsonNode.DeepEquals(JsonNode.Parse(now), JsonNode.Parse(then));
    }

    private void Move(List<ProfileDocument> from, List<ProfileDocument> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        to.Add(Document);
        ProfileDocument document = from[^1];
        from.RemoveAt(from.Count - 1);
        Show(document);
    }

    private void Show(ProfileDocument document)
    {
        Document = document;
        _preview = null;
    }

    private Profile MakePreview()
    {
        if (ColourCount != 0)
        {
            return ProfileEditor.Preview(Original, Document).ToProfile();
        }

        ProfileDocument rest = Document.Copy();
        rest.Lighting = null;
        return ProfileEditor.Preview(Original, rest).ToProfile() with { Lighting = new Part<Lighting>(new Lighting([]), null) };
    }
}
