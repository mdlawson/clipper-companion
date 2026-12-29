namespace Clipper.Formats;

public enum ProfileView
{
    Lighting,
    Assignments,
    Press,
}

/// <summary>One key as drawn on the keyboard.</summary>
/// <param name="Caption">Short text under the label. Never only a colour.</param>
/// <param name="Description">What a screen reader says.</param>
public sealed record KeyPicture(string Label, string Caption, Rgba? Colour, string Description);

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
            ProfileView.Assignments => [.. ProblemOf("key assignments", profile.Assignments), .. ProblemOf("list of keys that are off", profile.KeySwitches)],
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
        (string caption, Rgba? colour) = view switch
        {
            ProfileView.Lighting => LightingCaption(profile, key),
            ProfileView.Assignments => (AssignmentCaption(profile, key), null),
            _ => (PressCaption(profile, key), (Rgba?)null),
        };
        string spoken = caption.Length == 0 ? "" : ", " + caption.Replace("\n", ", ");
        return new KeyPicture(Keys.Label(key), caption, colour, Keys.SpokenName(key) + spoken);
    }

    public static IReadOnlyList<Detail> KeyDetails(Profile profile, ProfileView view, byte key) => view switch
    {
        ProfileView.Lighting => LightingDetails(profile, key),
        ProfileView.Assignments => AssignmentDetails(profile, key),
        _ => PressDetails(profile, key),
    };

    /// <summary>What to show when no key is selected.</summary>
    public static IReadOnlyList<Detail> Summary(Profile profile, ProfileView view, bool isIso)
    {
        IReadOnlySet<byte> board = Keys.OnBoard(isIso);
        return view switch
        {
            ProfileView.Lighting => LightingSummary(profile, board),
            ProfileView.Assignments => AssignmentSummary(profile, board),
            _ => PressSummary(profile, board),
        };
    }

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

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    // Lighting

    /// <summary>The key's layers, highest first, with their numbers counted from 1.</summary>
    private static IEnumerable<(int Number, Effect Effect)> LayersOf(Profile profile, byte key) =>
        (profile.Lighting.Value?.Layers ?? [])
            .Select((layer, i) => (Number: i + 1, Effect: layer.Value))
            .Where(layer => layer.Effect?.Keys.Contains(key) == true)
            .Select(layer => (layer.Number, layer.Effect!))
            .Reverse();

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
        for (int i = layers.Count - 1; i >= 0; i--)
        {
            string title = $"Layer {i + 1}{(i == layers.Count - 1 && i > 0 ? " (on top)" : "")}";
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

    private static string AssignmentCaption(Profile profile, byte key)
    {
        if (profile.Assignments.Value is null)
        {
            return "?";
        }

        KeyBindings? bindings = BindingsOf(profile, key);
        string[] lines =
        [
            .. bindings?.Own is { } own ? [ShortBinding(own)] : (string[])[],
            .. bindings?.WithFn is { } withFn ? [$"Fn: {ShortBinding(withFn)}"] : (string[])[],
        ];
        return string.Join("\n", lines);
    }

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
