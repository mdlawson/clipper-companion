using Tombo.Formats;

namespace Tombo.Cli;

/// <summary>Everything an agent needs to make a good profile. Names and limits come from the app's own code, and a test checks the examples.</summary>
internal static class HelpTexts
{
    public const string Example = """
        {
          "format": "tombo-profile",
          "version": 2,
          "name": "Shooter",
          "note": "Movement keys react early and reset quickly. Keys that are bad to press by accident need a deeper press.",
          "sources": ["https://example.com/settings-guide"],
          "programs": ["C:\\Games\\Example\\game.exe"],
          "pressDistance": { "default": 2.0, "keys": { "W": 1.2, "A": 1.2, "S": 1.2, "D": 1.2, "G": 2.6 } },
          "rapidTrigger": {
            "W": { "press": 0.3, "release": 0.3 },
            "A": { "press": 0.3, "release": 0.3 },
            "S": { "press": 0.3, "release": 0.3 },
            "D": { "press": 0.3, "release": 0.3 }
          },
          "remap": { "Caps": "L Ctrl" },
          "lighting": { "keys": { "W": "#ff8000", "A": "#ff8000", "S": "#ff8000", "D": "#ff8000", "G": "#ff2020" } }
        }
        """;

    public static string Overview { get; } = $"""
        tombo: makes it easy to write profiles for the Corsair Clipper Pro Mini 60, a small keyboard with Hall effect keys,
        and for the larger Vanguard Pro 96. Nobody has tried the app on a real Vanguard yet: say so to somebody who has one.
        It is for people and for AI agents. It only works with files, and never with the keyboard. Only a person can save a profile, in the app Tombo.

        Commands
          tombo help format         Every setting, key name and limit. Read it before you write a file.
          tombo show <file>         Describes a profile file (.json or .cprofile) or each profile in a backup.
              --json                          Prints one profile as a file that you can change.
              --profile=<number>              Which one, counted from 1, when a backup has several.
              --macros                        Includes what macros and typed text say. It can be private, so ask the person first.
          tombo check <file>        Lists every mistake in a profile file.
          tombo open <file>         Checks it, then shows it in the app as a suggestion. The person decides there.
              --keyboard=<name>               For check, open and "help format": which keyboard the profile is for. {string.Join(" or ", KeyboardModel.All.Select(model => model.ShortName))}.
                                              Without it, the first one.

        Exit codes: 0 fine, 1 a problem with the file or the app, 2 wrong use. Problems are printed to standard error.

        How to make a profile for a game
          1. Ask the person which game and role, which keys they changed in the game, their keyboard layout if it matters, and what bothers them now.
             If they want to change a profile they have, ask them to save it in the app (More, "Save to a file"), and start from that file.
          2. Look for how good players set up Hall effect keyboards for this game: press distance (also called actuation), Rapid Trigger, and which keys.
             Prefer recent sources, and several that agree. Keep their addresses for "sources".
          3. Look up what the game and its anti-cheat allow now. Some forbid macros, or features like FlashTap (also called SOCD or Snap Tap), and breaking such
             a rule can get the person banned. Leave out what is forbidden or unclear, and say so. Ask before you add a macro.
          4. Don't copy numbers from other keyboards blindly. Keys travel differently, and very short distances cause presses by accident. This keyboard takes 0.2 to 3.8 mm.
             When sources differ, start in the middle and say what to try next.
          5. Write a file with only the sections that matter. "help format" says what happens to the others. Put the reasons in "note", in plain words.
          6. For automatic switching, add the game's own .exe to "programs", with its full path on this PC, not its launcher. Look for it where the game is installed.
          7. Run "check" until it says OK. Then run "open", and tell the person what you chose, why, and what you are unsure about.
             Stop there. Don't press anything in the app for them.

        Example
        {Indent(Example)}

        """;

    public static string Format(KeyboardModel model)
    {
        string[] iso = [.. model.Iso.Keys.Order().Select(Keys.Label)], ansi = [.. model.Ansi.Keys.Order().Select(Keys.Label)];
        return $$"""
            For the {{model.Name}}. "--keyboard" shows this for another keyboard.

            The profile file: JSON in UTF-8. Names are written exactly as here. Colours are like "#ff8000".

            Every section is optional, apart from "format" and "version". In a profile the person already has, a missing section stays as it is on the keyboard.
            A section that is there replaces the whole section, so list every key that should have such a setting. Exceptions: "pressDistance" without "default", and
            "indicators", change only what they name. In a new profile, a missing section is plain: standard keys, 2.0 mm, no Rapid Trigger, a moving rainbow.

            "format"          "tombo-profile"
            "version"         2. Use 1 only without "note", "sources" and "programs".{{(model.HasController ? " Use 3 with \"controller\" or a part of a controller in \"remap\"." : "")}}
            "name"            1 to {{model.MaxNameBytes}} letters. Accented letters and symbols count as two or more.

            About the suggestion. The person sees it, and it is never stored on the keyboard.
            "note"            Why the profile is like this. Up to {{ProfileDocument.MaxNoteLength}} characters.
            "sources"         Web addresses, up to {{ProfileDocument.MaxSources}}.
            "programs"        Full paths of .exe files, up to {{ProfileDocument.MaxPrograms}}. In JSON, write \\ for each \. The app offers to switch to this profile while one of them is in
                              front. A number in a folder's name may change with an update.

            How keys react
            "pressDistance"   { "default": 2.0, "keys": { "W": 1.2 } }
                              How far a key goes down before it counts, in mm: 0.2 to 3.8 in steps of 0.1. "default" is for all keys that "keys" doesn't name.
            "rapidTrigger"    { "W": { "press": 0.3, "release": 0.3, "continuous": false } }
                              The key is released as soon as it goes up by "release", and pressed again as soon as it goes down by "press". 0.1 to 3.8 mm.
                              It starts once the key is below its press distance. With "continuous" it then goes on until the key is fully up. Keys that aren't named don't use Rapid Trigger.
            "flashTap"        { "on": true, "keys": ["A", "D"], "mode": "last", "colour": "#ff8000" }
                              For one pair of keys that exclude each other. When both are down: "last" the last one wins, "first" the first one wins, "neutral" neither is
                              sent. SOCD and Snap Tap are other names for it. Some games forbid it.

            What keys do. Each key can be in only one of these, and a FlashTap key in none. "Fn+A" is A with Fn held, in "remap" and "macros" only.
            "remap"           { "Caps": "L Ctrl", "Fn+J": "Volume down", "Win": "Nothing" }
                              What the key sends: a name from the list below, two keys like "L Ctrl + C", or "Nothing".
            "tapHold"         { "Caps": { "tap": "Esc", "hold": "L Ctrl", "holdMs": 200, "holdOnOtherKey": true } }
                              "holdMs" is 50 to 1000. With "holdOnOtherKey", pressing another key meanwhile counts as holding.
            "tapLock"         ["W"]
                              A quick tap keeps the key held until the next tap.
            "multiAction"     { "W": { "deepAt": 3.2, "actions": [ { "key": "W", "when": "press to release" }, { "key": "L Shift", "when": "deep press to deep release" } ] } }
                              Up to four different keys at four points: "press", "deep press", "deep release", "release". A point alone is a short press there. "deepAt" is 0.4 to 3.6 mm,
                              and deeper than the press distance. Not together with Rapid Trigger on the same key.
            "macros"          { "G": { "steps": ["L Ctrl down", "50 ms", "L Ctrl up"], "whileHeld": false }, "H": { "text": "Hello" } }
                              Steps: a key with "down" or "up", or a wait of 1 to 60000 ms. Each key that goes down must go up. Up to 400 steps, or about 60 with "whileHeld", which
                              repeats them. Or "text": up to 200 plain letters and signs. Many games forbid macros.

            {{Controller(model)}}Lighting. At most {{LightingLimits.MaxLayers}} different looks (colours and effects) in one profile.
            "lighting"        { "keys": { "W": "#ff8000" } }
                              One still colour for each key. Keys that aren't named have no light.
                              Or { "layers": [ ... ] } for effects that move. The first layer with a key is the one that shows there. Each layer needs all of these:
                              { "effect": "rainbow wave", "flags": 0, "speed": 4, "direction": 4, "colours": [], "keys": "all" }
                              "keys" is "all" or a list. "speed" is 3 slow, 4 medium or 5 fast. Directions: 1 down, 2 up, 4 right, 5 left, 6 clockwise, 7 anticlockwise, 0 none.
                              A still colour is "static" with "flags" 1, "speed" 0, "direction" 0 and one colour. The effects:
            {{string.Join("\n", AnimatedEffect.All.Select(EffectLine))}}
            "indicators"      { "capsLock": "#ff2800" }
                              Colours of the lights "winLock", "capsLock", "scrollLock", "rapidTrigger" and "fn".

            Keys of the keyboard, ISO layout (UK and most of Europe)
              {{List(iso)}}
            ANSI layout (US): the same, but without {{List(iso.Except(ansi))}}. "\" is above Enter there, and left of Z on ISO.
            These keys have a fixed function with Fn: {{List(model.Iso.Keys.Where(model.Fn.IsFixed).Order().Select(Keys.Label))}}.{{WithoutDistance(model)}}
            What a key can send
              {{Wrap(Keys.SendNames)}}
            {{(model.HasController ? $"Parts of a controller, in \"remap\" without Fn only\n  {Wrap(ControllerTargets.Names)}\n" : "")}}

            """.ReplaceLineEndings("\n");
    }

    private static string Controller(KeyboardModel model) => !model.HasController ? "" : $$"""
        The keyboard as a game controller. It only works after the person has turned the controller on in the app, under "Keyboard and Game Mode settings". Say so.
        "controller"      { "leftStick": { "curve": "linear", "square": true }, "rightTrigger": { "curve": "custom", "points": [[0, 0], [40, 80], [100, 100]] } }
                          How "leftStick", "rightStick", "leftTrigger" and "rightTrigger" follow their keys. "remap" says which keys those are: { "W": "Left stick up" }.
                          "curve" is {{string.Join(", ", ControllerCurve.Names.Select(name => $"\"{name}\""))}}. Only "custom" has "points": {{ControllerCurve.MinPoints}} to {{ControllerCurve.MaxPoints}} pairs of how far
                          the key is pressed and what is sent, in percent. The first follows the sensor and not the distance: with a press distance of 0.2 mm, 14 is about 2 mm down and 50 about 3.5 mm. A stick also has "square": true to reach the corners, "deeperWins": true when only the deeper of two opposite
                          keys should count, and "diagonal", 0 to 90 degrees, for one angle in all diagonals.


        """;

    private static string WithoutDistance(KeyboardModel model) => model.KeysWithoutDistance.Count == 0 ? ""
        : $"\nThese keys have no press distance, Rapid Trigger or FlashTap: {List(model.KeysWithoutDistance.Order().Select(Keys.Label))}.";

    private static string EffectLine(AnimatedEffect effect)
    {
        string directions = effect.Directions.Count == 0 ? "0" : string.Join(" or ", effect.Directions);
        string colours = effect.Colours == 0 ? "\"flags\" 0, no colours"
            : $"\"flags\" 1 with {effect.Colours} colours, or {effect.With(isRandom: true).Flags} with {(effect.RandomColours == 0 ? "none" : $"{effect.RandomColours}")} for random ones";
        return $"                    {$"\"{effect.Name}\"",-18} \"direction\" {directions}; {colours}";
    }

    private static string List(IEnumerable<string> names) => string.Join("  ", names);

    private static string Wrap(IEnumerable<string> names) => string.Join("\n  ", names.Chunk(12).Select(line => string.Join(" | ", line)));

    private static string Indent(string text) => string.Join("\n", text.ReplaceLineEndings("\n").Split('\n').Select((line, i) => i == 0 ? "  " + line : "  " + line));
}
