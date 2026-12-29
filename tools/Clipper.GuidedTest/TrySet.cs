using Clipper.Formats;

namespace Clipper.GuidedTest;

/// <param name="Kind">As <see cref="UntriedChanges"/> calls it.</param>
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
    private const string NoFreeKey = "no key without an action of its own is left";

    // Not the letters that answer: Y, N, U, S, Q, and E for "yes". Nor K, I, P and T for "skip" and "stop", nor O.
    private static readonly string[] Letters = ["H", "J", "G", "F", "B", "V", "L", "M", "X", "C", "Z", "D", "A", "W"];

    // These do nothing with Fn before.
    private static readonly string[] FnLetters = ["V", "B", "F", "X", "C", "D", "A"];

    /// <summary>Every set of this session, made from the profile as it was. More sessions can add theirs here.</summary>
    public static IReadOnlyList<Func<StoredProfile, TrySet>> Session1 { get; } = [Simple, Timing];

    /// <summary>The kinds this session is about, apart from the repair.</summary>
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

    private static Queue<string> FreeLetters(ProfileDocument document, bool fn) => new((fn ? FnLetters : Letters).Where(key => !HasAction(document, key, fn)));

    private static bool HasAction(ProfileDocument document, string key, bool fn)
    {
        string name = fn ? "Fn+" + key : key;
        return document.Remap?.Contains(name) == true || document.Macros?.Contains(name) == true
            || (!fn && (document.TapHold?.Contains(key) == true || document.MultiAction?.Contains(key) == true || document.TapLock?.Contains(key) == true
                || document.FlashTap?.FirstKey == key || document.FlashTap?.SecondKey == key));
    }
}
