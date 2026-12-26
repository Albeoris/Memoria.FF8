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
            return Ff9Scene.PlaceDialog(bounds, 180, 90, 12, DialogPage.Parse(source)[0], speaker, bounds.Bottom - 12).Panel;
        }

        Assert.Equal(new Point(72, 60), Locate("[MPOS=30,26]").Location);
        Assert.True(Locate("[TAIL=LOL]").Top > bounds.Center.Y);
        Assert.True(Locate("[TAIL=UPR]").Bottom < bounds.Center.Y);
        Point speaker = new(300, 200);
        Assert.True(Locate("[TAIL=UPLF]", speaker).Bottom < speaker.Y);
        Assert.True(Locate("[TAIL=LOR]", speaker).Top > speaker.Y);
        Assert.True(Locate("[TAIL=UPL]", new Point(400, 30)).Top > 30);
        Assert.True(Locate("[TAIL=UPLF]", new Point(400, 30)).Top < 30);
        Assert.True(bounds.Contains(Locate("[MPOS=320,224]")));
    }

    [Fact]
    public void Dialogue_avoids_the_listener_and_active_windows_then_follows_the_speaker()
    {
        Rectangle bounds = new(0, 0, 640, 448);
        Point actor = new(220, 180);
        Point listener = new(300, 225);
        DialogPage page = DialogPage.Parse("Text")[0];
        Ff9Scene.DialogPlacement original = Ff9Scene.PlaceDialog(bounds, 180, 70, 12, page, actor, 436, listener);
        Assert.True(original.Panel.Bottom < actor.Y);
        Assert.True(original.Panel.Center.X < actor.X);
        Ff9Scene.DialogPlacement second = Ff9Scene.PlaceDialog(bounds, 180, 70, 12, page, actor, 436, listener, occupied: [original.Panel]);
        Assert.True(second.Panel.Top > actor.Y);
        Assert.False(original.Panel.Intersects(second.Panel));
        Ff9Scene.DialogPlacement moving = Ff9Scene.PlaceDialog(bounds, 180, 70, 12, page, new Point(360, 270), 436, listener, original.Side);
        Assert.Equal(original.Side, moving.Side);
        Assert.Equal(new Point(140, 90), moving.Panel.Location - original.Panel.Location);
        Ff9Scene.DialogPlacement forced = Ff9Scene.PlaceDialog(bounds, 180, 70, 12, DialogPage.Parse("[TAIL=UPLF]")[0], actor, 436, listener, occupied: [original.Panel]);
        Assert.Equal(original, forced);
    }
}
