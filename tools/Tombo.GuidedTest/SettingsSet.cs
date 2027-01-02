using Tombo.Formats;

namespace Tombo.GuidedTest;

/// <summary>One group of settings that is saved together, and what to try afterwards.</summary>
/// <param name="LeftOut">What this choice does without, or null.</param>
/// <param name="Before">What the person has to know before they say yes, or null.</param>
public sealed record SettingsSet(string Title, BoardSettings? Board, GameMode? Game, IReadOnlyList<TryStep> Steps, string? LeftOut = null, IReadOnlyList<string>? Before = null)
{
    private const int WindowsKey = 0x5b, CapsLock = 0x14;
    private const string Pink = "#ff00ff", Green = "#00ff00";

    /// <summary>The best first. The others leave out what some keyboards couldn't get back exactly.</summary>
    /// <param name="active">The profile in use, whose own actions stay out of the way.</param>
    public static IReadOnlyList<SettingsSet> Choices(string kind, StoredSettings original, ProfileDocument? active) => (kind, original.Board, original.Game) switch
    {
        (NewKinds.Board, { } board, _) => [Whole(board, true), Whole(board, false)],
        (NewKinds.GameMode, _, { } game) => [InGameMode(game, active, true), InGameMode(game, active, false)],
        (NewKinds.GamePollingRate, _, { PollingRate: { } rate } game) => [GameRate(game, rate)],
        (NewKinds.PollingRate, { PollingRate: { } rate } board, _) => [Rate(board, rate)],
        (NewKinds.ControllerSwitch, { Controller.IsOn: false } board, _) => [AsController(board, TrySet.ControllerKeysOf(active))],
        _ => [],
    };

    private static SettingsSet Whole(BoardSettings board, bool hasBrightness)
    {
        bool isDimmer = board.Brightness >= 50, isLocked = board.WinLock != true, isLit = board.Lights?.CapsLock != true;
        var steps = new List<TryStep>();
        if (hasBrightness)
        {
            steps.Add(new("brightness", "Look at the keyboard's lights.", $"They are clearly {(isDimmer ? "dimmer" : "brighter")} than before."));
        }

        steps.Add(new("Win lock", "Press the Windows key once. If the Start menu opens, press it again.", isLocked ? "Nothing opens." : "The Start menu opens.", WindowsKey, "Windows key"));
        steps.Add(new("indicator lights", "Press Caps, look at its light, then press Caps again.", isLit ? "The light comes on with Caps Lock." : "The Caps light stays as it is with Caps Lock.", CapsLock, "Caps Lock"));
        return new SettingsSet(
            "Brightness, Win lock and indicator lights",
            board with { Brightness = hasBrightness ? isDimmer ? 20 : 80 : board.Brightness, WinLock = isLocked, Lights = (board.Lights ?? new()) with { CapsLock = isLit } },
            null,
            steps,
            hasBrightness ? null : "brightness");
    }

    private static SettingsSet InGameMode(GameMode game, ProfileDocument? active, bool hasDistance)
    {
        var steps = new List<TryStep> { new("switching to Game Mode", "Press Fn+G to turn Game Mode on. Leave it on for the next steps.", "Game Mode comes on.") };
        GameMode wanted = game;
        if (game.Light is { } light)
        {
            string colour = string.Equals(light.Colour, Pink, StringComparison.OrdinalIgnoreCase) ? Green : Pink;
            wanted = wanted with { Light = new GameLight(true, colour, light.Brightness < 50 ? 50 : light.Brightness) };
            steps.Add(new("Game Mode light", "Look at the keyboard's lights.", $"There is {(colour == Pink ? "pink" : "green")} light that wasn't there before."));
        }

        if (game.SwitchAnimation is { } isAnimated)
        {
            wanted = wanted with { SwitchAnimation = !isAnimated };
            steps.Add(new("Game Mode animation", "Press Fn+G once to turn Game Mode off, and again to turn Game Mode on. Watch the lights.",
                isAnimated ? "The lights change without the animation that was there before this test." : "There is a short animation that wasn't there before this test."));
        }

        bool isLocked = game.WinLock != true;
        wanted = wanted with { WinLock = isLocked };
        steps.Add(new("Win lock in Game Mode", "Press the Windows key once. If the Start menu opens, press it again.", isLocked ? "Nothing opens." : "The Start menu opens.", WindowsKey, "Windows key"));

        if (game.FlashTap is { } tap && active is not null && TrySet.FreeLetters(active, fn: false) is { Count: >= 2 } free)
        {
            (string first, string second) = (free.Dequeue(), free.Dequeue());
            wanted = wanted with { FlashTap = new GameFlashTap(true, [first, second], "last", tap.Colour) };
            steps.Add(new("FlashTap in Game Mode", $"Hold {first}. While holding it, also hold {second} for a second. Then let go of {second} only, wait, and let go of {first}.",
                $"First {first.ToLowerInvariant()} repeats, then {second.ToLowerInvariant()}. After letting go of {second}, {first.ToLowerInvariant()} is pressed again."));
        }

        if (hasDistance && game.PressDistance is { } press)
        {
            wanted = wanted with { PressDistance = press with { IsOn = true, Millimetres = 3 } };
            steps.Add(new("press distance in Game Mode", "Press a letter only halfway down, and then all the way.", "Halfway gives nothing. All the way gives the letter."));
        }

        steps.Add(new("leaving Game Mode", "Press Fn+G to turn Game Mode off. Type a few letters.", "The lights are as before, and the letters show here."));
        return new SettingsSet("Game Mode", null, wanted, steps, hasDistance ? null : "press distance in Game Mode");
    }

    private static SettingsSet GameRate(GameMode game, GameRate rate) => new(
        "A polling rate of its own for Game Mode",
        null,
        game with { PollingRate = new GameRate(true, Other(rate.Hertz)) },
        [
            new("polling rate in Game Mode", "Press Fn+G to turn Game Mode on. The keyboard may go dark for a few seconds. Then type a few letters.", "The letters show here as usual."),
            new("leaving the polling rate of Game Mode", "Press Fn+G to turn Game Mode off. Wait a few seconds, then type a few letters.", "The letters show here as usual."),
        ]);

    private static SettingsSet Rate(BoardSettings board, int hertz) => new(
        "The keyboard's polling rate",
        board with { PollingRate = Other(hertz) },
        null,
        [new("polling rate", "Type a few letters.", "The letters show here as usual.")]);

    /// <summary>All keys still type, because the person has to answer with them.</summary>
    /// <param name="keys">For the left trigger, the right one, the left stick to the right, and A. Null when the profile has no such keys.</param>
    private static SettingsSet AsController(BoardSettings board, string[]? keys) => new(
        keys is null ? "The keyboard as an Xbox controller, without any keys for it" : "The keyboard as an Xbox controller, with the keys from before",
        board with { Controller = new ControllerMode(ControllerMode.Xbox, KeysAlsoType: true, OthersType: true) },
        null,
        keys is not null ? WithKeys(keys) :
        [
            new("typing with the controller on", "Type a few letters, also with Shift.", "The letters show here as usual."),
            new("lights with the controller on", "Look at the keyboard's lights.", "They are as before."),
            new("a controller in Windows", "Open the Start menu, type joy.cpl and press Enter.", "A list opens, and it has one controller more than usual."),
            new("a controller at rest", "In that list choose the new controller, then Properties. Click that window, then press a few letters.", "Nothing moves or lights up there. Close both windows."),
            new("unplugging with the controller on", "Unplug the keyboard, wait five seconds, and plug it in again. When its lights are back, type a few letters.", "The letters show here as usual."),
        ],
        Before:
        [
            "This worked on one real keyboard so far. Before you go on:",
            "  1. Open the On-Screen Keyboard of Windows from the Start menu. If the keyboard stops typing, answer here with that and the mouse.",
            "  2. If the keyboard goes dead, first unplug it and plug it in again. Then start this session again, which offers to turn the controller off.",
            "  3. If Windows doesn't find it even then: unplug it, hold only Esc, plug it in, and hold Esc for 2 seconds more. Never hold C, L and R.",
            "     That should turn the controller off, but it ERASES ALL PROFILES. They are in the first backup above, to put back with Tombo.",
            "     That way back was only checked in an emulator.",
        ]);

    private static IReadOnlyList<TryStep> WithKeys(string[] keys) =>
    [
        new("typing with controller keys", $"Type a few letters, and also {string.Join(", ", keys)}.", "All of them show here as usual."),
        new("a controller button", $"Open the Start menu, type joy.cpl and press Enter. Choose the new controller, then Properties. Click that window, then press {keys[3]} a few times. Leave the window open, and come back here with the mouse.",
            "Button 1 lights up while the key is down."),
        new("a trigger that follows the key", $"Click that window again. Press {keys[0]} down as slowly as you can, and let it up slowly.", "The bar for the Z axis moves gradually to one side and back, not in one jump."),
        new("a trigger with its own curve", $"Click that window again. Press {keys[1]} down as slowly as you can.", "The same bar does nothing until about 3.5 mm, close to the bottom. Then it goes all the way to the other side at once."),
        new("a stick that follows the key", $"Click that window again. Press {keys[2]} down as slowly as you can, and let it up slowly.", "The cross in the square moves gradually to the right and back."),
        new("the other keys", "Click that window again and press a few other letters. Then close it.", "Nothing moves or lights up there."),
    ];

    // Never a high one, which other USB devices could suffer from.
    private static int Other(int hertz) => hertz == 1000 ? 500 : 1000;
}
