using Memoria.FF9.Formats;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9DialogTests
{
    [Fact]
    public void Dialogue_uses_camera_relative_placement_and_keeps_fixed_positions_in_the_viewport()
    {
        Rectangle bounds = new(12, 8, 640, 448);
        Rectangle Locate(string source, Point? speaker = null)
        {
            return Ff9Scene.PlaceDialog(bounds, 180, 90, 12, DialogPage.Parse(source)[0], speaker, bounds.Bottom - 12);
        }

        Assert.Equal(new Point(72, 60), Locate("[MPOS=30,26]").Location);
        Assert.Equal(new Point(24, 20), Locate("[TAIL=LOL]").Location);
        Assert.Equal(new Point(460, 354), Locate("[TAIL=UPR]").Location);
        Assert.Equal(new Point(264, 224), Locate("[TAIL=UPLF]", new Point(300, 200)).Location);
        Assert.Equal(new Point(156, 86), Locate("[TAIL=LOR]", new Point(300, 200)).Location);
        Assert.Equal(54, Locate("[TAIL=LOL]", new Point(400, 30)).Y);
        Assert.Equal(20, Locate("[TAIL=LOLF]", new Point(400, 30)).Y);
        Assert.True(bounds.Contains(Locate("[MPOS=320,224]")));
    }
}
