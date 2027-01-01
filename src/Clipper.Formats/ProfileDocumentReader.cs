namespace Clipper.Formats;

/// <summary>Turns a profile that was read completely into its editable form.</summary>
internal static class ProfileDocumentReader
{
    private static readonly string[] FlashTapModes = ["neutral", "last", "first"];
    private static readonly string[] IndicatorNames = ["winLock", "capsLock", "scrollLock", "rapidTrigger", "fn"];

    public static ProfileDocument Read(Profile profile, KeyLayout layout)
    {
        byte[] order = [.. layout.InFileOrder];
        var board = order.ToHashSet();
        var document = new ProfileDocument
        {
            Name = profile.Name,
            Lighting = ReadLighting(Whole(profile.Lighting), board),
            Press = ReadPress(Whole(profile.Press), order),
            RapidTrigger = ReadRapidTrigger(Whole(profile.RapidTrigger), board),
        };
        ProfileProperties properties = Whole(profile.Properties);
        if (properties.FlashTap is { } tap && tap.Mode < FlashTapModes.Length && board.Contains(tap.FirstKey) && board.Contains(tap.SecondKey))
        {
            document.FlashTap = new FlashTapSettings(tap.IsOn, Keys.Label(tap.FirstKey), Keys.Label(tap.SecondKey), FlashTapModes[tap.Mode], Hex(tap.Colour));
        }

        document.Indicators = [];
        foreach ((string name, Rgba colour) in properties.Indicators)
        {
            document.Indicators[IndicatorNames[Array.FindIndex(ProfileProperties.IndicatorIds, i => i.Name == name)]] = Hex(colour);
        }

        Whole(profile.KeySwitches);
        ReadActions(document, Whole(profile.Assignments), order, board);
        return document;
    }

    internal static string Hex(Rgba colour) => colour.ToString().ToLowerInvariant() + (colour.Opacity == 255 ? "" : colour.Opacity.ToString("x2"));

    private static T Whole<T>(Part<T> part)
        where T : class => part.Value ?? throw new InvalidDataException(part.Problem);

    private static LightingSettings ReadLighting(Lighting lighting, HashSet<byte> board)
    {
        Effect[] layers = [.. lighting.Layers.Select(Whole)];
        var seen = new HashSet<byte>();
        bool isPlain = layers.All(layer => layer is { KnownName: "static", Colours: [{ Opacity: 255 }] } && layer.Keys.All(seen.Add));
        if (!isPlain)
        {
            return new LightingSettings(null, [.. layers.Select(layer => new LayerSettings(
                layer.Name, layer.Flags, layer.Speed, layer.Direction, [.. layer.Colours.Select(Hex)],
                board.All(layer.Keys.Contains) ? null : [.. layer.Keys.Where(board.Contains).Select(Keys.Label)]))]);
        }

        var keys = new KeyMap<string>();
        foreach (Effect layer in layers)
        {
            foreach (byte key in layer.Keys.Where(board.Contains))
            {
                keys[Keys.Label(key)] = Hex(layer.Colours[0]);
            }
        }

        return new LightingSettings(keys, null);
    }

    private static PressSettings ReadPress(Distances press, byte[] order)
    {
        var counts = new KeyMap<int>();
        foreach (byte key in order)
        {
            if (press.Keys.TryGetValue(key, out Distance? distance))
            {
                string text = Text(distance.Millimetres);
                counts[text] = (counts.TryGet(text, out int count) ? count : 0) + 1;
            }
        }

        // Ties go to whole millimetres and then to the first key, so that the result is always the same.
        string usual = counts.OrderByDescending(entry => entry.Value).Select(entry => entry.Key).FirstOrDefault()
            ?? throw new InvalidDataException("The profile has no press distances for this layout.");
        var others = new KeyMap<double>();
        foreach (byte key in order)
        {
            if (press.Keys.TryGetValue(key, out Distance? distance) && Text(distance.Millimetres) != usual)
            {
                others[Keys.Label(key)] = distance.Millimetres;
            }
        }

        return new PressSettings(double.Parse(usual, System.Globalization.CultureInfo.InvariantCulture), others);

        static string Text(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static KeyMap<RapidTriggerSettings> ReadRapidTrigger(RapidTriggers triggers, HashSet<byte> board)
    {
        var result = new KeyMap<RapidTriggerSettings>();
        foreach ((byte key, RapidTrigger rapid) in triggers.Keys)
        {
            if ((rapid.IsOn || rapid.IsContinuous) && board.Contains(key))
            {
                result[Keys.Label(key)] = new RapidTriggerSettings(rapid.Press, rapid.Release, rapid.IsContinuous);
            }
        }

        return result;
    }

    private static void ReadActions(ProfileDocument document, Assignments assignments, byte[] order, HashSet<byte> board)
    {
        var tapHold = new KeyMap<TapHoldSettings>();
        var remap = new KeyMap<string>();
        var macros = new KeyMap<MacroSettings>();
        var tapLock = new List<string>();
        var multiAction = new KeyMap<MultiActionSettings>();

        // The order of the bindings is the order in the keyboard's file.
        foreach ((byte key, KeyBindings bindings) in assignments.Keys)
        {
            if (!board.Contains(key))
            {
                if (bindings is { Own: null or OffBinding, WithFn: null or OffBinding })
                {
                    continue;
                }

                return;
            }

            foreach ((string name, Binding? binding) in (ReadOnlySpan<(string, Binding?)>)[("Fn+" + Keys.Label(key), bindings.WithFn), (Keys.Label(key), bindings.Own)])
            {
                switch (binding)
                {
                    case null or OffBinding: break;
                    case RemapBinding to: remap[name] = to.Sends; break;
                    case MacroBinding macro: macros[name] = new MacroSettings(macro.Steps, null, macro.IsWhileHeld); break;
                    case TextBinding text: macros[name] = new MacroSettings(null, text.Text, false); break;
                    case TapHoldBinding both: tapHold[name] = new TapHoldSettings(both.Tap, both.Hold, both.HoldMs, both.IsHeldByOtherKey); break;
                    case TapLockBinding: tapLock.Add(name); break;
                    case MultiActionBinding { DeepPress: { } deep } multi: multiAction[name] = new MultiActionSettings(deep, multi.Actions); break;
                    default: return; // unknown: leave every action section out, so that none of them can be changed
                }
            }
        }

        foreach (byte key in order)
        {
            KeyBindings? bindings = assignments.Keys.GetValueOrDefault(key);
            if (bindings?.Own is OffBinding)
            {
                remap[Keys.Label(key)] = ProfileDocument.Nothing;
            }

            if (bindings?.WithFn is OffBinding)
            {
                remap["Fn+" + Keys.Label(key)] = ProfileDocument.Nothing;
            }
        }

        (document.TapHold, document.Remap, document.Macros, document.TapLock, document.MultiAction) = (tapHold, remap, macros, tapLock, multiAction);
    }
}
