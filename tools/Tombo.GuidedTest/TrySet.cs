using Tombo.Formats;

namespace Tombo.GuidedTest;

/// <param name="Kind">What it tries, as the results call it.</param>
/// <param name="Instruction">What to do, or null when only the program can check it.</param>
public sealed record TryStep(string Kind, string? Instruction, string Expected, int? VirtualKey = null, string? KeyName = null)
{
    public string Name => KeyName is null ? Kind : $"{Kind} ({KeyName})";
}

/// <summary>One group of changes that is saved together, and what to try afterwards.</summary>
/// <param name="Missing">Kinds that this profile leaves no room for, with the reason.</param>
public sealed record TrySet(string Title, ProfileDocument Document, IReadOnlyList<TryStep> Steps, IReadOnlyList<(string Kind, string Why)> Missing)
{
    private const int ForwardButton = 0x06, Mute = 0xad, RightShift = 0xa1;
    private const string Button = "Controller A";
    private const string NoFreeKey = "no key without an action of its own is left";

    // Not the letters that answer: Y, N, U, S, Q, and E for "yes". Nor K, I, P and T for "skip" and "stop", nor O.
    private static readonly string[] Letters = ["H", "J", "G", "F", "B", "V", "L", "M", "X", "C", "Z", "D", "A", "W"];

    // These do nothing with Fn before.
    private static readonly string[] FnLetters = ["V", "B", "F", "X", "C", "D", "A"];

    public static TrySet Simple(StoredProfile original)
    {
        ProfileDocument document = original.Document.Copy();
        var steps = new List<TryStep>();
        var missing = new List<(string, string)>();
        document.Name = original.Name == "Guided test" ? "Guided test 2" : "Guided test";
        steps.Add(new("renaming", null, "The new name reads back."));

        if (document.Indicators is { } indicators)
        {
            indicators["capsLock"] = indicators.TryGet("capsLock", out string? now) && now == "#ff00ff" ? "#00ff00" : "#ff00ff";
            string colour = indicators["capsLock"] == "#ff00ff" ? "pink" : "green";
            steps.Add(new("indicator colours", "Press Caps, look at its light, then press Caps again.", $"The Caps light is {colour} while Caps Lock is on. (If you have switched that light off, choose skip.)"));
        }
        else
        {
            missing.Add(("indicator colours", "this profile's lights can't be read"));
        }

        Queue<string> free = FreeLetters(document, fn: false), freeFn = FreeLetters(document, fn: true);
        Add("mouse or media keys", free, "Forward button", key => new(
            "mouse or media keys", $"Leave the mouse pointer over this window. Press {key} once.", "\"Forward mouse button\" shows here, and nothing else happens.", ForwardButton, "Forward mouse button"));
        Add("mouse or media keys", free, "Mute", key => new(
            "mouse or media keys", $"Press {key}, wait a second, then press {key} again.", "The sound goes off and on again. Windows may show its volume bar.", Mute, "Mute"));
        Add("key combinations", free, "L Shift + 1", key => new("key combinations", $"Press {key} once.", "An exclamation mark ! shows here."));
        Add("keys that do nothing", free, ProfileDocument.Nothing, key => new("keys that do nothing", $"Press {key} a few times.", "Nothing shows here."));
        Add("Fn keys", freeFn, "7", key => new("Fn keys", $"Hold Fn and press {key}. Then press {key} without Fn.", $"First a 7, then {key.ToLowerInvariant()}."), "Fn+");
        return new TrySet("Part 1: name, light colour, mouse, media and other keys", document, steps, missing);

        void Add(string kind, Queue<string> keys, string sends, Func<string, TryStep> step, string prefix = "")
        {
            if (document.CanChangeActions && document.Remap is not null && keys.TryDequeue(out string? key))
            {
                document.Remap[prefix + key] = sends;
                steps.Add(step(key));
            }
            else
            {
                missing.Add((kind, NoFreeKey));
            }
        }
    }

    public static TrySet Timing(StoredProfile original)
    {
        ProfileDocument document = original.Document.Copy();
        var steps = new List<TryStep>();
        var missing = new List<(string, string)>();
        Queue<string> free = FreeLetters(document, fn: false);

        if (document.TapHold is not null && free.TryDequeue(out string? both))
        {
            document.TapHold[both] = new TapHoldSettings(both, "8", 300, false);
            steps.Add(new("tap and hold", $"Tap {both} quickly. Then hold {both} for about a second.", $"The tap gives {both.ToLowerInvariant()}. Holding gives one or more 8."));
        }
        else
        {
            missing.Add(("tap and hold", NoFreeKey));
        }

        if (document.TapLock is not null && !HasAction(document, "R Shift", fn: false))
        {
            document.TapLock = [.. document.TapLock, "R Shift"];
            steps.Add(new("Tap Lock", "Tap the right Shift key once, type n, tap the right Shift key again, and type n.", "First N, then n: one tap holds Shift, the next lets it go.", RightShift, "Right Shift"));
        }
        else
        {
            missing.Add(("Tap Lock", "the right Shift key has an action of its own"));
        }

        if (document.RapidTrigger is not null && free.TryDequeue(out string? rapid))
        {
            bool isSame = document.RapidTrigger.TryGet(rapid, out RapidTriggerSettings? old) && old == new RapidTriggerSettings(0.5, 0.5, false);
            document.RapidTrigger[rapid] = new RapidTriggerSettings(isSame ? 0.6 : 0.5, 0.5, false);
            steps.Add(new("Rapid Trigger", $"Press {rapid} all the way down. Without letting go, lift it a little and press again, a few times, quickly.", $"Each small press gives another {rapid.ToLowerInvariant()}."));
        }
        else
        {
            missing.Add(("Rapid Trigger", "this profile's Rapid Trigger can't be read, or no key is free"));
        }

        if (document.FlashTap is { } tap && free.TryDequeue(out string? first) && free.TryDequeue(out string? second))
        {
            document.FlashTap = new FlashTapSettings(true, first, second, "last", tap.Colour);
            steps.Add(new("FlashTap", $"Hold {first}. While holding it, also hold {second} for a second. Then let go of {second} only, wait, and let go of {first}.",
                $"First {first.ToLowerInvariant()} repeats, then {second.ToLowerInvariant()}. After letting go of {second}, {first.ToLowerInvariant()} is pressed again."));
        }
        else
        {
            missing.Add(("FlashTap", "this profile's FlashTap can't be read, or no two keys are free"));
        }

        return new TrySet("Part 2: tap and hold, Tap Lock, Rapid Trigger, FlashTap", document, steps, missing);
    }

    /// <summary>Nothing here can press Enter or a letter that answers one of the questions, apart from the letters of "Clipper".</summary>
    public static TrySet Macros(StoredProfile original) => Macros(original, "Macros and typed text",
    [
        ("macro", new MacroSettings(["1 down", "50 ms", "1 up", "600 ms", "2 down", "50 ms", "2 up"], null, false), "Press {0} once and let go.", "A 1, a short pause, and a 2 show here."),
        ("typed text", new MacroSettings(null, "Clipper 123", false), "Press {0} once.", "The text Clipper 123 shows here."),
    ]);

    public static TrySet RepeatingMacro(StoredProfile original) => Macros(original, "A macro that repeats",
    [
        ("macro while the key is held", new MacroSettings(["3 down", "50 ms", "3 up", "200 ms"], null, true), "Hold {0} for about two seconds, then let go.",
            "Several 3 show here, one after the other. They stop when you let go."),
    ]);

    private static TrySet Macros(StoredProfile original, string title, IReadOnlyList<(string Kind, MacroSettings Macro, string Do, string Expected)> all)
    {
        ProfileDocument document = original.Document.Copy();
        var steps = new List<TryStep>();
        var missing = new List<(string, string)>();
        Queue<string> free = FreeLetters(document, fn: false);
        foreach ((string kind, MacroSettings macro, string instruction, string expected) in all)
        {
            if (document.CanChangeActions && document.Macros is not null && free.TryDequeue(out string? key))
            {
                document.Macros[key] = macro;
                steps.Add(new(kind, string.Format(System.Globalization.CultureInfo.InvariantCulture, instruction, key), expected));
            }
            else
            {
                missing.Add((kind, NoFreeKey));
            }
        }

        return new TrySet(title, document, steps, missing);
    }

    /// <summary>Four layers: three effects on different keys, and a still colour on the others.</summary>
    public static TrySet KeyEffects(StoredProfile original)
    {
        ProfileDocument document = original.Document.Copy();
        var lights = new KeyLights();
        foreach (string key in original.Layout.Keys.Order().Select(Keys.Label))
        {
            lights.SetColour(key, "#0000ff");
        }

        Give("rainbow wave", ["W", "A", "S", "D"]);
        Give("colour pulse", ["1", "2", "3", "4", "5"], "#ff0000", "#00ff00");
        Give("type gradient", ["H", "J", "K", "L"], "#ff0000", "#ffffff");
        document.Lighting = lights.ToSettings(original.Layout);
        return new TrySet("Effects on chosen keys", document,
        [
            new("effects on chosen keys", "Look at W, A, S and D, at the numbers 1 to 5, and at the other keys.", "A rainbow moves over W, A, S and D. 1 to 5 pulse in red and green. All others are blue, apart from H, J, K and L."),
            new("typing effect on chosen keys", "Press H, J, K and L, one after the other. Then press F and G.", "H, J, K and L light up in red or white when pressed. F and G stay blue."),
        ], []);

        void Give(string effect, string[] keys, params string[] colours)
        {
            LayerSettings look = AnimatedEffect.Named(effect)!.With(colours: colours);
            Array.ForEach(keys, key => lights.SetEffect(key, look));
        }
    }

    /// <summary>
    /// Three keys as the app prepares them for watching how far they are pressed, and one button. The right trigger has a curve that jumps,
    /// so that the file with custom curves is tried as well.
    /// </summary>
    public static TrySet ControllerKeys(StoredProfile original)
    {
        const string Title = "Keys for the controller, which is still off";
        Queue<string> free = FreeLetters(original.Document, fn: false);
        if (original.Document is not { CanChangeActions: true, Remap: not null, Press: not null, RapidTrigger: not null } || free.Count < 4)
        {
            return new TrySet(Title, original.Document.Copy(), [], [(NewKinds.Controller, "this profile's keys can't be changed, or no four keys are free")]);
        }

        string[] keys = [.. Enumerable.Range(0, 4).Select(_ => free.Dequeue())];
        byte[] codes = [.. keys.Select(key => original.Layout.CodeOf(key)!.Value)];
        var edits = new ProfileEdits(original);
        edits.Watch(codes[..3]);
        edits.SetControllerKeys([codes[3]], Button);
        edits.SetController(now => now with { RightTrigger = new ControllerCurve(ControllerCurve.Custom, [(0, 0), (50, 0), (51, 100), (100, 100)]) });
        return new TrySet(Title, edits.Document,
            [new("controller keys while it is off", $"Press {string.Join(", ", keys)} one after the other. Three of them now react to a very light touch.", "They type their letters as usual.")], []);
    }

    /// <summary>The keys of <see cref="ControllerKeys"/> in this profile: the left trigger, the right one, the left stick to the right, and A. Null when it has others.</summary>
    internal static string[]? ControllerKeysOf(ProfileDocument? profile)
    {
        string?[] keys = [.. ((string[])[.. ControllerTargets.Independent.Take(3), Button]).Select(part => (profile?.Remap ?? []).Where(entry => entry.Value == part).Select(entry => entry.Key).FirstOrDefault())];
        return keys.Contains(null) ? null : [.. keys.Select(key => key!)];
    }

    public static TrySet SeveralActions(StoredProfile original)
    {
        const string Kind = "several actions on one key";
        ProfileDocument document = original.Document.Copy();
        if (!document.CanChangeActions || document.MultiAction is null || !FreeLetters(document, fn: false).TryDequeue(out string? key))
        {
            return new TrySet("Several actions on one key", document, [], [(Kind, NoFreeKey)]);
        }

        document.MultiAction[key] = new MultiActionSettings(3, [("5", "press to release"), ("8", "deep press to deep release")]);
        return new TrySet("Several actions on one key", document,
            [new(Kind, $"Press {key} lightly, only until something shows, and let go. Then press it all the way down and let go.", "The light press gives a 5. The full press gives a 5 and an 8.")], []);
    }

    internal static Queue<string> FreeLetters(ProfileDocument document, bool fn) => new((fn ? FnLetters : Letters).Where(key => !HasAction(document, key, fn)));

    private static bool HasAction(ProfileDocument document, string key, bool fn)
    {
        string name = fn ? "Fn+" + key : key;
        return document.Remap?.Contains(name) == true || document.Macros?.Contains(name) == true
            || (!fn && (document.TapHold?.Contains(key) == true || document.MultiAction?.Contains(key) == true || document.TapLock?.Contains(key) == true
                || document.FlashTap?.FirstKey == key || document.FlashTap?.SecondKey == key));
    }
}
