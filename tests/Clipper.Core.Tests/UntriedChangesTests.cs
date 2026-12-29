using Clipper.Core.Simulation;
using Clipper.Formats;

namespace Clipper.Core.Tests;

public sealed class UntriedChangesTests
{
    private static readonly SimulatedKeyboard Keyboard = SimulatedKeyboard.WithSampleProfiles();
    private static readonly StoredSettings Stored = StoredSettings.Read(Keyboard.Properties, Keyboard.Files);

    [Fact]
    public void SettingsNotSavedOnARealKeyboardAreNamed()
    {
        BoardSettings board = Stored.Board!;
        GameMode game = Stored.Game!;
        Assert.Empty(Find(board with { Brightness = board.Brightness == 20 ? 80 : 20, WinLock = !board.WinLock, PollingRate = board.PollingRate == 500 ? 1000 : 500 }, game));
        Assert.Empty(Find(board, game with { WinLock = !game.WinLock, Light = game.Light! with { Colour = "#123456" }, FlashTap = game.FlashTap! with { IsOn = !game.FlashTap.IsOn } }));
        Assert.Empty(Find(board, game with { PollingRate = game.PollingRate! with { IsOn = !game.PollingRate.IsOn } }));

        GamePress press = game.PressDistance!;
        const string Distance = "the press distance of Game Mode", Animation = "the animation when Game Mode is switched";
        Assert.Equal([Distance], Find(board, game with { PressDistance = press with { IsOn = !press.IsOn } }));
        Assert.Equal([Distance], Find(board, game with { PressDistance = press with { Millimetres = press.Millimetres == 3 ? 2 : 3 } }));
        Assert.Equal([Distance], Find(board, game with { PressDistance = press with { RapidTrigger = press.RapidTrigger with { IsOn = !press.RapidTrigger.IsOn } } }));
        Assert.Equal([Animation], Find(board, game with { SwitchAnimation = game.SwitchAnimation != true }));
    }

    private static IReadOnlyList<string> Find(BoardSettings board, GameMode game)
    {
        SettingsPlan plan = SettingsPlan.Make(Stored, board, game);
        Assert.False(plan.IsEmpty);
        return UntriedChanges.Find(plan);
    }
}
