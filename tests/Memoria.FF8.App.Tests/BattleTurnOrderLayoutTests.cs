using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleTurnOrderLayoutTests
{
    [Theory]
    [InlineData(BattleTurnOrderPosition.TopLeft, 12, 12)]
    [InlineData(BattleTurnOrderPosition.TopRight, 732, 12)]
    [InlineData(BattleTurnOrderPosition.BottomLeft, 12, 304)]
    [InlineData(BattleTurnOrderPosition.BottomRight, 732, 304)]
    public void Legacy_corners_remain_inside_the_viewport(BattleTurnOrderPosition position, float x, float y)
    {
        UiRect panel = BattleTurnOrderLayout.Place(new(0, 0, 960, 672), new(216, 200), position, null, null, [])!.Value;
        Assert.Equal(new UiRect(x, y, 216, 200), panel);
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(1, 1, 1504, 880)]
    [InlineData(0.5, 0.5, 752, 440)]
    public void Coordinates_use_the_complete_widescreen_viewport(double x, double y, float expectedX, float expectedY)
    {
        UiRect panel = BattleTurnOrderLayout.Place(new(0, 0, 1720, 1080), new(216, 200), BattleTurnOrderPosition.TopLeft, x, y, [])!.Value;
        Assert.Equal(new UiRect(expectedX, expectedY, 216, 200), panel);
    }

    [Fact]
    public void Placement_searches_both_axes_and_never_clamps_back_into_controls()
    {
        UiRect screen = new(0, 0, 960, 672);
        UiRect[] windows = [new(0, 0, 300, 400), new(0, 516, 960, 156)];
        UiRect panel = BattleTurnOrderLayout.Place(screen, new(216, 240), BattleTurnOrderPosition.TopLeft, 0, 0, windows)!.Value;
        Assert.True(panel.X >= 306);
        Assert.All(windows, window => Assert.False(Intersects(window, panel)));
        Assert.Null(BattleTurnOrderLayout.Place(screen, new(216, 240), BattleTurnOrderPosition.TopLeft, 0, 0, [screen]));
    }

    internal static bool Intersects(UiRect a, UiRect b) => !a.IsEmpty && !b.IsEmpty && a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
}
