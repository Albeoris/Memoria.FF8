using Memoria.FF9.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class Ff9GameInputTests
{
    [Theory]
    [InlineData(0x01, 0x100)]
    [InlineData(0x02, 0x200)]
    [InlineData(0x04, 0x400)]
    [InlineData(0x08, 0x800)]
    [InlineData(0x100, Ff9Session.SelectButton)]
    [InlineData(0x4B, 0xB00 | Ff9Session.ConfirmButton)]
    public void Camera_and_select_input_preserve_short_taps_and_held_chords(int mask, int expected)
    {
        Ff9GameInput input = new();
        input.Sample(default, (ushort)mask);
        input.Sample(default, 0);
        Assert.Equal(expected, input.Take().Buttons);
        Assert.Equal(0, input.Take().Buttons);

        input.Sample(default, (ushort)mask);
        Assert.Equal(expected, input.Take().Buttons);
        Assert.Equal(expected, input.Take().Buttons);
        input.Clear();
        Assert.Equal(0, input.Take().Buttons);
    }
}
