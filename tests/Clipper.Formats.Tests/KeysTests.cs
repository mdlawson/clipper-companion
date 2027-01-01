namespace Clipper.Formats.Tests;

public class KeysTests
{
    [Theory]
    [InlineData(true, 62)]
    [InlineData(false, 61)]
    public void EveryRowIsFifteenUnitsWide(bool isIso, int keys)
    {
        IReadOnlyList<IReadOnlyList<BoardKey>> rows = KeyboardModel.Clipper.Layout(isIso).Rows;
        Assert.Equal(5, rows.Count);
        Assert.All(rows, row => Assert.Equal(15, row.Sum(key => key.Width)));
        Assert.Equal(keys, KeyboardModel.Clipper.Layout(isIso).Keys.Count);
        Assert.Equal(keys, rows.SelectMany(row => row).Count(key => key.Code != 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FnIsBetweenSpaceAndTheRightAltKey(bool isIso)
    {
        IReadOnlyList<BoardKey> bottom = KeyboardModel.Clipper.Layout(isIso).Rows[^1];
        Assert.Equal(["L Ctrl", "Win", "L Alt", "Space", "Fn", "R Alt", "Menu", "R Ctrl"], bottom.Select(key => Keys.Label(key.Code)));
        Assert.Equal([105, 108, 107, 44, 122, 111, 101, 109], bottom.Select(key => (int)key.Code));
    }

    [Fact]
    public void EveryKeyHasANameAndSpokenNamesDiffer()
    {
        foreach (bool isIso in (bool[])[true, false])
        {
            string[] names = [.. KeyboardModel.Clipper.Layout(isIso).Keys.Select(Keys.SpokenName)];
            Assert.DoesNotContain(names, name => name.StartsWith("Key ", StringComparison.Ordinal));
            Assert.Equal(names.Length, names.Distinct().Count());
        }
    }

    [Theory]
    [InlineData(true, 103)]
    [InlineData(false, 102)]
    public void TheKeysOfTheVanguardHaveNamesAndLights(bool isIso, int keys)
    {
        KeyLayout layout = KeyboardModel.VanguardPro96.Layout(isIso);
        Assert.Equal(keys, layout.Keys.Count);
        Assert.All(layout.Rows, row => Assert.InRange(row.Sum(key => key.Width), 15, 20.5));
        string[] names = [.. layout.Keys.Select(Keys.SpokenName)];
        Assert.DoesNotContain(names, name => name.StartsWith("Key ", StringComparison.Ordinal));
        Assert.Equal(names.Length, names.Distinct().Count());
        Assert.Empty(layout.Keys.Except(KeyboardModel.VanguardPro96.AllLights));
    }

    [Fact]
    public void ModifiersSendTheirHidUsage()
    {
        Assert.Equal("L Ctrl", Keys.OwnUsageName(105));
        Assert.Equal("R Alt", Keys.OwnUsageName(111));
        Assert.Null(Keys.UsageName(105));
        Assert.Equal("Num Point", Keys.UsageName(99));
        Assert.Equal("F12", Keys.UsageName(69));
    }
}
