using Memoria.FF8.GameUi;

namespace Memoria.FF8.App.Tests;

public sealed class BattleTurnOrderLayoutTests
{
    [Theory]
    [InlineData(BattleTurnOrderPosition.TopLeft, 12, 12)]
    [InlineData(BattleTurnOrderPosition.TopRight, 732, 12)]
    [InlineData(BattleTurnOrderPosition.BottomLeft, 12, 304)]
    [InlineData(BattleTurnOrderPosition.BottomRight, 732, 304)]
    public void Each_corner_keeps_a_margin_and_bottom_corners_grow_upward(BattleTurnOrderPosition position, float x, float top)
    {
        (float actualX, float actualTop) = BattleTurnOrderLayout.Origin(position, 200);
        Assert.Equal(x, actualX);
        Assert.Equal(top, actualTop);
    }

    [Theory]
    [InlineData(BattleTurnOrderPosition.BottomLeft)]
    [InlineData(BattleTurnOrderPosition.BottomRight)]
    public void Bottom_corners_stay_above_the_command_menu_and_party_list(BattleTurnOrderPosition position)
    {
        foreach (float height in new[] { 60f, 200f, 300f })
        {
            (_, float top) = BattleTurnOrderLayout.Origin(position, height);
            Assert.True(top + height <= 516, "The panel must end above the Command menu at y 516.");
        }
        // A panel taller than the space above them stops at the top margin instead of leaving the screen.
        Assert.Equal(12, BattleTurnOrderLayout.Origin(position, 600).Top);
    }

    [Fact]
    public void Right_corners_end_inside_the_layout()
    {
        (float x, _) = BattleTurnOrderLayout.Origin(BattleTurnOrderPosition.TopRight, 100);
        Assert.Equal(BattleTurnOrderLayout.LayoutWidth - BattleTurnOrderLayout.Margin, x + BattleTurnOrderLayout.Width);
    }
}
