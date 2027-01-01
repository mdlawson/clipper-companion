namespace Clipper.Formats.Tests;

public sealed class LightingRulesTests
{
    private static readonly byte[] SomeKeys = [4, 5, 123];

    [Fact]
    public void EveryChoiceTheAppOffersIsShown()
    {
        foreach (AnimatedEffect effect in AnimatedEffect.All)
        {
            foreach (int direction in effect.Directions.DefaultIfEmpty(0))
            {
                foreach (bool isRandom in (bool[])[false, true])
                {
                    LayerSettings layer = effect.With(5, direction, isRandom);
                    Assert.Null(Problem(layer.Effect, layer.Flags, layer.Speed, layer.Direction, layer.Colours.Count));
                }
            }
        }
    }

    [Theory]
    [InlineData("static", 1, 0, 0, 1, true)]
    [InlineData("static", 1, 4, 0, 1, false)]
    [InlineData("static", 1, 0, 1, 1, false)]
    [InlineData("static", 0, 0, 0, 1, false)]
    [InlineData("static", 1, 0, 0, 0, false)]
    [InlineData("rainbow wave", 2, 4, 4, 0, true)] // as Corsair's software writes it
    [InlineData("rainbow wave", 0, 4, 6, 0, false)]
    [InlineData("rainbow wave", 0, 4, 4, 1, false)]
    [InlineData("rainbow wave", 0, 2, 4, 0, false)]
    [InlineData("horizon", 0, 3, 1, 0, true)]
    [InlineData("horizon", 0, 3, 0, 0, false)]
    [InlineData("spiral rainbow", 0, 5, 7, 0, true)]
    [InlineData("spiral rainbow", 0, 5, 4, 0, false)]
    [InlineData("watercolour", 3, 4, 0, 1, true)]
    [InlineData("watercolour", 1, 4, 0, 3, true)]
    [InlineData("watercolour", 1, 4, 0, 1, false)]
    [InlineData("colour wave", 1, 4, 5, 2, true)]
    [InlineData("colour wave", 2, 4, 5, 0, true)]
    [InlineData("colour wave", 2, 4, 5, 2, false)]
    [InlineData("visor", 1, 4, 0, 2, true)]
    [InlineData("visor", 1, 4, 5, 2, false)]
    [InlineData("rain", 1, 4, 1, 2, true)]
    [InlineData("rain", 1, 4, 4, 2, false)]
    [InlineData("type ripple", 1, 4, 0, 2, true)]
    [InlineData("type gradient", 1, 4, 1, 2, false)]
    [InlineData("colour shift", 2, 4, 0, 0, true)]
    [InlineData("colour pulse", 1, 4, 0, 1, false)]
    [InlineData("gradient", 1, 4, 0, 2, false)]
    public void OnlyWhatTheFirmwareAcceptsIsAllowed(string effect, int flags, int speed, int direction, int colours, bool isShown) =>
        Assert.Equal(isShown, Problem(effect, flags, speed, direction, colours) is null);

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 0 })]
    [InlineData(new byte[] { 4, 124 })]
    public void AStillColourNeedsKeysWithALight(byte[] keys) =>
        Assert.NotNull(LightingLimits.LayerProblem("static", 1, 0, 0, 1, keys, KeyboardModel.Clipper));

    private static string? Problem(string effect, int flags, int speed, int direction, int colours) =>
        LightingLimits.LayerProblem(effect, flags, speed, direction, colours, SomeKeys, KeyboardModel.Clipper);
}
