using Clipper.Formats;
using ClipperCompanion.ViewModels;

namespace Clipper.ViewModels.Tests;

public class VanguardTests
{
    [Fact]
    public void TheAppShowsAndSavesIt() => AppUnderTest.Run(
        async app =>
        {
            MainViewModel view = app.View;
            Assert.Contains("never tried on a real Vanguard Pro 96", view.StatusDetail);
            Assert.Contains("firmware 2.8.171", view.UntriedModel);
            Assert.Equal("Everyday, Active|Café 日本|Games", app.Shown);
            Assert.Equal((true, false, false), (view.Settings.HasBoard, view.Settings.HasCapsLockLight, view.Settings.HasScrollLockLight));
            Assert.Contains("the Game Mode key", view.Settings.GameModeHelp);

            view.Viewer.Change(edits => edits.SetName("Renamed"));
            Assert.True(view.CanSaveToKeyboard, view.SaveNote);
            await app.SaveAsync();
            Assert.StartsWith("Renamed", app.Shown, StringComparison.Ordinal);
        },
        model: KeyboardModel.VanguardPro96);

    [Fact]
    public void KeysDoNotOverlap() => AppUnderTest.Run(
        app =>
        {
            IReadOnlyList<PlacedKey> keys = app.View.Viewer.PlacedKeys;
            Assert.Equal(103, keys.Count);
            foreach (PlacedKey key in keys)
            {
                Assert.DoesNotContain(keys, other => other != key && other.X < key.X + key.Width && key.X < other.X + other.Width
                    && other.Row < key.Row + key.Height && key.Row < other.Row + other.Height);
            }

            return Task.CompletedTask;
        },
        model: KeyboardModel.VanguardPro96);

    [Fact]
    public void TheClipperHasNoWarning() => AppUnderTest.Run(app =>
    {
        Assert.Empty(app.View.UntriedModel);
        Assert.DoesNotContain("never", app.View.StatusDetail, StringComparison.Ordinal);
        return Task.CompletedTask;
    });
}
