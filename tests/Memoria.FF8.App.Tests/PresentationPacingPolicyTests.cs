namespace Memoria.FF8.Tests;

public sealed class PresentationPacingPolicyTests
{
    [Theory]
    [InlineData(60, 60, true, false, true)]
    [InlineData(60, 30, true, false, false)]
    [InlineData(60, 60, false, false, false)]
    [InlineData(60, 60, true, true, false)]
    [InlineData(30, 30, true, false, false)]
    [InlineData(90, 90, true, false, false)]
    [InlineData(120, 120, true, false, true)]
    [InlineData(120, 120, false, false, false)]
    [InlineData(240, 240, true, false, true)]
    [InlineData(0, 0, true, false, false)]
    [InlineData(null, 60, true, false, false)]
    public void Immediate_presentation_uses_the_after_draw_wait_for_the_selected_limits(int? applied, int requested, bool immediate, bool offscreen, bool expected)
    {
        Assert.Equal(expected, PresentationPacingPolicy.WaitAfterDrawing(applied, requested, immediate, offscreen));
    }

    [Theory]
    [InlineData(60, true, 60, 0)]
    [InlineData(60, true, 59, 0)]
    [InlineData(120, true, 60, 0)]
    [InlineData(60, true, 144, 60)]
    [InlineData(30, true, 60, 30)]
    [InlineData(15, true, 60, 15)]
    [InlineData(60, false, 60, 60)]
    [InlineData(60, true, null, 60)]
    [InlineData(60, true, 0, 60)]
    [InlineData(60, true, 1, 60)]
    [InlineData(0, true, 60, 0)]
    [InlineData(0, false, null, 0)]
    public void Only_a_known_synchronized_display_rate_can_replace_the_software_cap(int requested, bool synchronized, int? refreshRate, int expected)
    {
        Assert.Equal(expected, PresentationPacingPolicy.SoftwareFrameLimit(requested, synchronized, refreshRate));
    }
}
