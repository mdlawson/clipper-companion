namespace Tombo.Formats;

public enum ProfileView
{
    Lighting,
    Assignments,
    Press,

    /// <summary>The press distances, to try others.</summary>
    Live,
    Controller,

    /// <summary>The key assignments with Fn held.</summary>
    FnLayer,
}

/// <summary>A small symbol on a key, always with words for it in the description.</summary>
public enum KeyMark
{
    None,
    OwnAction,
    Off,
    Fixed,
}

/// <summary>One key as drawn on the keyboard.</summary>
/// <param name="Caption">Short text under the label. Never only a colour.</param>
/// <param name="Description">What a screen reader says.</param>
public sealed record KeyPicture(string Label, string Caption, Rgba? Colour, string Description, KeyMark Mark = KeyMark.None);

/// <summary>One line in the list of details.</summary>
public sealed record Detail(string Name, string Value, Rgba? Colour = null);

/// <summary>The words the app shows for a profile. Has no UI, so it can be tested.</summary>
public static class ProfileDescriptions
{
    private const string Unreadable = "Can't be read";

    /// <summary>The parts of the profile that this view can't show, one per line, or null.</summary>
    public static string? Problem(Profile profile, ProfileView view)
    {
        List<string> problems = view switch
        {
            ProfileView.Lighting =>
            [
                .. ProblemOf("lighting", profile.Lighting),
                .. (profile.Lighting.Value?.Layers ?? []).SelectMany((layer, i) => ProblemOf($"lighting layer {i + 1}", layer)),
                .. ProblemOf("indicator lights", profile.Properties),
            ],
            ProfileView.Assignments or ProfileView.FnLayer or ProfileView.Controller => [.. ProblemOf("key assignments", profile.Assignments), .. ProblemOf("list of keys that are off", profile.KeySwitches)],
            _ =>
            [
                .. ProblemOf("press distances", profile.Press), .. ProblemOf("release distances", profile.Release),
                .. ProblemOf("second press distances", profile.SecondPress), .. ProblemOf("second release distances", profile.SecondRelease),
                .. ProblemOf("Rapid Trigger settings", profile.RapidTrigger), .. ProblemOf("FlashTap settings", profile.Properties),
            ],
        };
        return problems.Count == 0 ? null : string.Join("\n", problems);
    }

    public static KeyPicture Key(Profile profile, ProfileView view, byte key)
    {
        if (view == ProfileView.FnLayer)
        {
            return FnPicture(profile, key);
        }

        (string caption, Rgba? colour) = view switch
        {
            ProfileView.Lighting => LightingCaption(profile, key),
            ProfileView.Assignments => (AssignmentCaption(profile, key), null),
            ProfileView.Controller => (ControllerCaption(profile, key), null),
            _ => (PressCaption(profile, key), (Rgba?)null),
        };
        string spoken = caption.Length == 0 ? "" : ", " + caption.Replace("\n", ", ");
        return new KeyPicture(Keys.Label(key), caption, colour, Keys.SpokenName(key) + spoken);
    }

    public static IReadOnlyList<Detail> KeyDetails(Profile profile, ProfileView view, byte key) => view switch
    {
        ProfileView.Lighting => LightingDetails(profile, key),
        ProfileView.Assignments => AssignmentDetails(profile, key),
        ProfileView.FnLayer => FnDetails(profile, key),
        ProfileView.Controller => ControllerDetails(profile, key),
        _ => PressDetails(profile, key),
    };

    /// <summary>What to show when no key is selected.</summary>
    public static IReadOnlyList<Detail> Summary(Profile profile, ProfileView view, KeyLayout layout)
    {
        IReadOnlySet<byte> board = layout.Keys;
        return view switch
        {
            ProfileView.Lighting => LightingSummary(profile, board),
            ProfileView.Assignments => AssignmentSummary(profile, board),
            ProfileView.FnLayer => FnSummary(profile, board),
            ProfileView.Controller => ControllerSummary(profile, board),
            _ => PressSummary(profile, board),
        };
    }

    /// <summary>What each macro and typed text says in full. Other lists leave it out, because it can be private.</summary>
    public static IReadOnlyList<Detail> Macros(ProfileDocument document) =>
        [.. (document.Macros ?? []).Select(macro => macro.Value.Text is { } text
            ? new Detail($"{macro.Key} types", $"“{text}”")
            : new Detail(macro.Value.IsWhileHeld ? $"{macro.Key} repeats while held" : $"{macro.Key} plays", string.Join(", ", macro.Value.Steps ?? [])))];

    /// <summary>The name shown for an indicator light's name in a profile file.</summary>
    public static string IndicatorName(string name) => name switch
    {
        "winLock" => "Win lock",
        "capsLock" => "Caps Lock",
        "scrollLock" => "Scroll Lock",
        "rapidTrigger" => "Rapid Trigger",
        "fn" => "Fn keys",
        _ => name,
    };

    private static IEnumerable<string> ProblemOf<T>(string what, Part<T> part)
        where T : class =>
        part.Problem is null ? [] : [$"The {what}: {part.Problem}"];

    private static string Millimetres(double value) => $"{value:0.0} mm";

    internal static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // Lighting

    /// <summary>The key's layers, the one that shows first, with their numbers counted from 1.</summary>
    private static IEnumerable<(int Number, Effect Effect)> LayersOf(Profile profile, byte key) =>
        (profile.Lighting.Value?.Layers ?? [])
            .Select((layer, i) => (Number: i + 1, Effect: layer.Value))
            .Where(layer => layer.Effect?.Keys.Contains(key) == true)
            .Select(layer => (layer.Number, layer.Effect!));

    private static (string Caption, Rgba? Colour) LightingCaption(Profile profile, byte key)
    {
        if (profile.Lighting.Value is null)
        {
            return ("?", null);
        }

        Effect? top = LayersOf(profile, key).Select(layer => layer.Effect).FirstOrDefault();
        return top switch
        {
            null => ("No light", null),
            { SingleColour: { } colour } => (colour.ToString(), colour),
            { KnownName: null } => ($"Unknown {top.Type:x4}", null),
            _ => (Capital(top.Name), null),
        };
    }

    private static List<Detail> LightingDetails(Profile profile, byte key)
    {
        if (profile.Lighting.Value is null)
        {
            return [new("Lighting", Unreadable)];
        }

        var layers = LayersOf(profile, key).ToList();
        List<Detail> details = [.. layers.SelectMany((layer, i) => EffectDetails($"Layer {layer.Number}{(i == 0 && layers.Count > 1 ? " (on top)" : "")}", layer.Effect))];
        return details.Count > 0 ? details : [new("Lighting", "No light on this key")];
    }

    private static IEnumerable<Detail> EffectDetails(string title, Effect effect)
    {
        string[] parts =
        [
            Capital(effect.Name),
            .. effect.SpeedName is { } speed ? [$"speed {speed}"] : (string[])[],
            .. effect.DirectionName is { } direction ? [$"direction {direction}"] : (string[])[],
        ];
        yield return new Detail(title, string.Join(", ", parts));
        for (int i = 0; i < effect.Colours.Count; i++)
        {
            Rgba colour = effect.Colours[i];
            string opacity = colour.Opacity == 255 ? "" : $", {colour.Opacity / 255.0:0%} opaque";
            yield return new Detail(effect.Colours.Count == 1 ? "Colour" : $"Colour {i + 1}", colour + opacity, colour);
        }
    }

    private static List<Detail> LightingSummary(Profile profile, IReadOnlySet<byte> board)
    {
        var details = new List<Detail>();
        IReadOnlyList<Part<Effect>> layers = profile.Lighting.Value?.Layers ?? [];
        for (int i = 0; i < layers.Count; i++)
        {
            string title = $"Layer {i + 1}{(i == 0 && layers.Count > 1 ? " (on top)" : "")}";
            if (layers[i].Value is not { } effect)
            {
                details.Add(new(title, Unreadable));
                continue;
            }

            int keys = effect.Keys.Where(board.Contains).Distinct().Count();
            string where = keys == board.Count ? "all keys" : keys == 1 ? "1 key" : $"{keys} keys";
            List<Detail> lines = [.. EffectDetails(title, effect)];
            details.Add(lines[0] with { Value = $"{lines[0].Value}, {where}" });
            details.AddRange(lines[1..]);
        }

        if (layers.Count == 0)
        {
            details.Add(new("Lighting", profile.Lighting.Value is null ? Unreadable : "No layers"));
        }

        details.AddRange((profile.Properties.Value?.Indicators ?? []).Select(i => new Detail($"{i.Name} indicator", i.Colour.ToString(), i.Colour)));
        return details;
    }

    // Key assignments

    private static KeyBindings? BindingsOf(Profile profile, byte key) => profile.Assignments.Value?.Keys.GetValueOrDefault(key);

    private static string AssignmentCaption(Profile profile, byte key) =>
        profile.Assignments.Value is null ? "?" : BindingsOf(profile, key)?.Own is { } own ? ShortBinding(own) : "";

    private static string ShortBinding(Binding binding) => binding switch
    {
        RemapBinding remap => remap.Sends,
        TapHoldBinding tapHold => $"{tapHold.Tap} / {tapHold.Hold}",
        TapLockBinding => "Tap lock",
        MacroBinding => "Macro",
        TextBinding => "Text",
        MultiActionBinding multi => multi.Actions.Count == 1 ? "1 action" : $"{multi.Actions.Count} actions",
        OffBinding => "Off",
        _ => "Unknown",
    };

    private static List<Detail> AssignmentDetails(Profile profile, byte key) =>
        profile.Assignments.Value is null
            ? [new("On its own", Unreadable), new("With Fn", Unreadable)]
            : [.. BindingDetails("On its own", BindingsOf(profile, key)?.Own), .. key == Keys.Fn ? [] : BindingDetails("With Fn", BindingsOf(profile, key)?.WithFn)];

    private static IEnumerable<Detail> BindingDetails(string title, Binding? binding) => binding switch
    {
        null => [new(title, "Normal")],
        RemapBinding remap => [new(title, $"Sends {remap.Sends}")],
        TapHoldBinding tapHold =>
        [
            new(title, "Tap and hold"),
            new("Tap", tapHold.Tap),
            new("Hold", tapHold.Hold),
            new("Hold starts after", $"{tapHold.HoldMs} ms{(tapHold.IsHeldByOtherKey ? ", or when another key is pressed" : "")}"),
        ],
        TapLockBinding => [new(title, "Tap lock: a quick tap keeps the key held until the next tap")],
        MacroBinding macro =>
        [
            new(title, macro.IsWhileHeld ? "Macro, repeats while held" : "Macro"),
            new("Steps", string.Join(", ", macro.Steps)),
        ],
        TextBinding text => [new(title, "Types text"), new("Text", text.Text)],
        MultiActionBinding multi =>
        [
            new(title, "Several actions"),
            .. multi.Actions.Select(action => new Detail(action.Sends, Capital(action.When))),
            .. multi.DeepPress is { } deep ? [new Detail("Deep press at", Millimetres(deep))] : (Detail[])[],
        ],
        OffBinding => [new(title, "Off: does nothing")],
        UnknownBinding unknown => [new(title, "Unknown action"), new("Codes", string.Join("; ", unknown.Codes))],
        _ => [new(title, "Unknown action")],
    };

    private static List<Detail> AssignmentSummary(Profile profile, IReadOnlySet<byte> board)
    {
        if (profile.Assignments.Value is not { } assignments)
        {
            return [new("Key assignments", Unreadable)];
        }

        var changed = assignments.Keys.Where(k => k.Value.Own is not null || k.Value.WithFn is not null).ToList();
        var details = new List<Detail>
        {
            new("Changed on their own", Count(changed.Count(k => board.Contains(k.Key) && k.Value.Own is not null))),
            new("Changed with Fn", Count(changed.Count(k => board.Contains(k.Key) && k.Value.WithFn is not null))),
        };
        // The keyboard's own files switch off some codes it has no keys for. That changes nothing, so it isn't listed.
        string[] elsewhere =
        [
            .. changed.Where(k => !board.Contains(k.Key) && (k.Value.Own is not (null or OffBinding) || k.Value.WithFn is not (null or OffBinding)))
                .Select(k => Keys.SpokenName(k.Key)),
        ];
        if (elsewhere.Length > 0)
        {
            details.Add(new("Not on this layout", string.Join(", ", elsewhere)));
        }

        return details;

        static string Count(int keys) => keys switch { 0 => "No keys", 1 => "1 key", _ => $"{keys} keys" };
    }

    // The controller

    private static string? ControllerPart(Profile profile, byte key) => BindingsOf(profile, key)?.Own is RemapBinding { Sends: var sends } && ControllerTargets.IsTarget(sends) ? sends : null;

    private static string ControllerCaption(Profile profile, byte key) =>
        profile.Assignments.Value is null ? "?" : ControllerPart(profile, key)?.Replace("Controller ", "", StringComparison.Ordinal) ?? "";

    private static List<Detail> ControllerDetails(Profile profile, byte key) =>
        profile.Assignments.Value is null ? [new("On the controller", Unreadable)]
        : ControllerPart(profile, key) is not { } part ? [new("On the controller", "No")]
        : [new("On the controller", part), new("Sends", ControllerTargets.IsAnalog(part) ? "How far the key is pressed, from its press distance to the bottom" : "Only whether the key is pressed")];

    private static List<Detail> ControllerSummary(Profile profile, IReadOnlySet<byte> board)
    {
        if (profile.Assignments.Value is null)
        {
            return [new("On the controller", Unreadable)];
        }

        ILookup<string?, byte> keys = board.Order().ToLookup(key => ControllerPart(profile, key));
        Detail[] parts = [.. ControllerTargets.Names.Where(keys.Contains).Select(name => new Detail(name, string.Join(", ", keys[name].Select(Keys.SpokenName))))];
        return parts.Length > 0 ? [.. parts] : [new("On the controller", "No keys")];
    }

    // Key assignments with Fn

    private static KeyPicture FnPicture(Profile profile, byte key)
    {
        string label = Keys.Label(key), name = $"{Keys.SpokenName(key)} with Fn";
        if (key == Keys.Fn)
        {
            return new KeyPicture(label, "", null, "Fn, can't be changed", KeyMark.Fixed);
        }

        if (FnLayer.Of(profile, key) is not { } fn)
        {
            return new KeyPicture(label, "?", null, $"{name}, ?");
        }

        (string caption, string words, KeyMark mark) = fn.State switch
        {
            FnState.Own => (ShortBinding(fn.Binding!), $"{ShortBinding(fn.Binding!)}, your own action", KeyMark.OwnAction),
            FnState.Off => ("Off", "turned off", KeyMark.Off),
            FnState.Nothing => ("\u2013", "nothing", KeyMark.None),
            _ => (fn.BuiltIn!.Caption, $"{fn.BuiltIn.Caption}, built in", KeyMark.None),
        };
        return new KeyPicture(label, caption, null, $"{name}, {words}{(fn.IsFixed ? ", can't be changed" : "")}", fn.IsFixed ? KeyMark.Fixed : mark);
    }

    private static List<Detail> FnDetails(Profile profile, byte key)
    {
        if (key == Keys.Fn)
        {
            return [new("With other keys", "Hold it for what this view shows"), new("Can't be changed", "This key belongs to the keyboard")];
        }

        if (FnLayer.Of(profile, key) is not { } fn)
        {
            return [new("With Fn", Unreadable)];
        }

        IEnumerable<Detail> now = fn.State switch
        {
            FnState.Own => BindingDetails("With Fn", fn.Binding),
            FnState.Off => [new("With Fn", "Turned off: does nothing")],
            FnState.Nothing => [new("With Fn", "Nothing")],
            _ => [new("With Fn", "Its built-in function")],
        };
        return
        [
            .. now,
            new("Built-in function", fn.BuiltIn is { } builtIn ? Capital(builtIn.Action) : "None"),
            .. fn.IsFixed ? [new("Can't be changed", "This app leaves this key as it is")] : (Detail[])[],
        ];
    }

    private static List<Detail> FnSummary(Profile profile, IReadOnlySet<byte> board)
    {
        if (profile.Assignments.Value is null)
        {
            return [new("Keys with Fn", Unreadable)];
        }

        ILookup<FnState, byte> keys = board.Order().Where(key => key != Keys.Fn).ToLookup(key => FnLayer.Of(profile, key)!.State);
        return
        [
            new("Your own actions", Names(keys[FnState.Own])),
            new("Turned off", Names(keys[FnState.Off])),
            new("Can't be changed", Names(board.Order().Where(profile.Model.Fn.IsFixed))),
        ];

        static string Names(IEnumerable<byte> keys) => string.Join(", ", keys.Select(Keys.SpokenName)) is { Length: > 0 } names ? names : "No keys";
    }

    // Press distances

    private static FlashTap? FlashTapOf(Profile profile, byte key) =>
        profile.Properties.Value?.FlashTap is { } tap && (tap.FirstKey == key || tap.SecondKey == key) ? tap : null;

    private static RapidTrigger? ActiveRapidTrigger(Profile profile, byte key) =>
        profile.RapidTrigger.Value?.Keys.GetValueOrDefault(key) is { } rapid && (rapid.IsOn || rapid.IsContinuous) ? rapid : null;

    private static string PressCaption(Profile profile, byte key)
    {
        string press = profile.Press.Value is null ? "?" : profile.Press.Value.Keys.GetValueOrDefault(key) is { } distance ? $"{distance.Millimetres:0.0} mm" : "";
        string[] extras =
        [
            .. ActiveRapidTrigger(profile, key) is { } rapid ? [$"RT {rapid.Press:0.0}"] : (string[])[],
            .. FlashTapOf(profile, key) is { IsOn: true } ? ["FlashTap"] : (string[])[],
        ];
        return string.Join("\n", (string[])[.. press.Length > 0 ? [press] : (string[])[], .. extras]);
    }

    private static List<Detail> PressDetails(Profile profile, byte key)
    {
        List<Detail> details =
        [
            DistanceDetail("Press", profile.Press, key),
            DistanceDetail("Release", profile.Release, key),
            DistanceDetail("Second press", profile.SecondPress, key),
            DistanceDetail("Second release", profile.SecondRelease, key),
        ];
        if (profile.RapidTrigger.Value is null)
        {
            details.Add(new("Rapid Trigger", Unreadable));
        }
        else if (ActiveRapidTrigger(profile, key) is { } rapid)
        {
            details.Add(new("Rapid Trigger", rapid.IsContinuous ? "On, continuous" : "On"));
            details.Add(new("Rapid Trigger press", Millimetres(rapid.Press)));
            details.Add(new("Rapid Trigger release", Millimetres(rapid.Release)));
            details.Add(new("Rapid Trigger starts at", Millimetres(rapid.Start)));
        }
        else
        {
            details.Add(new("Rapid Trigger", "Off"));
        }

        if (profile.Properties.Value is null)
        {
            details.Add(new("FlashTap", Unreadable));
        }
        else if (FlashTapOf(profile, key) is { } tap)
        {
            byte other = tap.FirstKey == key ? tap.SecondKey : tap.FirstKey;
            details.Add(new("FlashTap", $"{(tap.IsOn ? "On" : "Off")}, paired with {Keys.SpokenName(other)}, {tap.ModeName}"));
        }

        return details;
    }

    private static Detail DistanceDetail(string name, Part<Distances> part, byte key) =>
        new(name, part.Value is null ? Unreadable : part.Value.Keys.GetValueOrDefault(key) is not { } distance ? "Not set"
            : Millimetres(distance.Millimetres) + (distance.IsOn ? "" : " (off)"));

    private static List<Detail> PressSummary(Profile profile, IReadOnlySet<byte> board)
    {
        var details = new List<Detail>();
        if (profile.Press.Value is not { } press)
        {
            details.Add(new("Press", Unreadable));
        }
        else
        {
            var groups = press.Keys.Where(k => board.Contains(k.Key)).GroupBy(k => k.Value.Millimetres).OrderByDescending(g => g.Count()).ToList();
            for (int i = 0; i < groups.Count; i++)
            {
                string where = i == 0 ? (groups.Count == 1 ? "all keys" : "most keys") : string.Join(", ", groups[i].Select(k => Keys.SpokenName(k.Key)));
                details.Add(new(i == 0 ? "Press" : "", $"{Millimetres(groups[i].Key)}: {where}"));
            }
        }

        string[] rapid = [.. board.Order().Where(key => ActiveRapidTrigger(profile, key) is not null).Select(Keys.SpokenName)];
        details.Add(new("Rapid Trigger", profile.RapidTrigger.Value is null ? Unreadable : rapid.Length == 0 ? "Off" : string.Join(", ", rapid)));
        FlashTap? tap = profile.Properties.Value?.FlashTap;
        details.Add(tap is null
            ? new("FlashTap", profile.Properties.Value is null ? Unreadable : "Not set")
            : new("FlashTap", $"{(tap.IsOn ? "On" : "Off")}, {Keys.SpokenName(tap.FirstKey)} and {Keys.SpokenName(tap.SecondKey)}, {tap.ModeName}"));
        if (tap is not null)
        {
            details.Add(new("FlashTap colour", tap.Colour.ToString(), tap.Colour));
        }

        return details;
    }
}
