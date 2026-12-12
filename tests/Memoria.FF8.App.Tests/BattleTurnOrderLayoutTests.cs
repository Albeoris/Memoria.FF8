using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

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

    [Theory]
    [InlineData(BattleTurnOrderPosition.TopLeft)]
    [InlineData(BattleTurnOrderPosition.TopRight)]
    public void Top_corners_move_below_a_wide_battle_message(BattleTurnOrderPosition position)
    {
        UiRect message = new(40, 12, 880, 60);
        (float x, float top) = BattleTurnOrderLayout.Place(position, 200, [message]);
        Assert.Equal(message.Bottom + BattleTurnOrderLayout.Gap, top);
        Assert.Equal(BattleTurnOrderLayout.Origin(position, 200).X, x);
        // A short message in the middle leaves the corners where they are.
        Assert.Equal(BattleTurnOrderLayout.Origin(position, 200), BattleTurnOrderLayout.Place(position, 200, [new UiRect(300, 12, 360, 60)]));
    }

    [Fact]
    public void Bottom_corners_move_above_the_target_window()
    {
        // Target help panel at the left from y 453, target list at the right.
        UiRect help = new(54, 453, 440, 51);
        UiRect targets = new(560, 420, 374, 240);
        (_, float left) = BattleTurnOrderLayout.Place(BattleTurnOrderPosition.BottomLeft, 200, [help, targets]);
        Assert.Equal(help.Y - BattleTurnOrderLayout.Gap - 200, left);
        (_, float right) = BattleTurnOrderLayout.Place(BattleTurnOrderPosition.BottomRight, 200, [help, targets]);
        Assert.Equal(targets.Y - BattleTurnOrderLayout.Gap - 200, right);
        // Without a target window the corners stay put.
        Assert.Equal(BattleTurnOrderLayout.Origin(BattleTurnOrderPosition.BottomLeft, 200), BattleTurnOrderLayout.Place(BattleTurnOrderPosition.BottomLeft, 200, []));
    }

    [Fact]
    public void A_panel_without_room_stops_at_the_layout_edge()
    {
        (_, float top) = BattleTurnOrderLayout.Place(BattleTurnOrderPosition.BottomLeft, 300, [new UiRect(0, 100, 960, 404)]);
        Assert.Equal(BattleTurnOrderLayout.Margin, top);
        (_, float pushed) = BattleTurnOrderLayout.Place(BattleTurnOrderPosition.TopLeft, 300, [new UiRect(0, 0, 960, 400)]);
        Assert.Equal(BattleTurnOrderLayout.BottomEdge - 300, pushed);
    }

    [Fact]
    public void Right_corners_end_inside_the_layout()
    {
        (float x, _) = BattleTurnOrderLayout.Origin(BattleTurnOrderPosition.TopRight, 100);
        Assert.Equal(BattleTurnOrderLayout.LayoutWidth - BattleTurnOrderLayout.Margin, x + BattleTurnOrderLayout.Width);
    }
}
