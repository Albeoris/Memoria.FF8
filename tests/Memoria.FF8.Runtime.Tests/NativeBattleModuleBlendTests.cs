namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleModuleBlendTests
{
    [Theory]
    [InlineData(5)]
    [InlineData(300)]
    public void Returns_only_the_uniform_blend_of_normal_passes_for_each_admitted_module(int count)
    {
        NativeBattleResolvedCommandList commands =
        [
            Command(0, 1, 0x40), Command(0, 2, 0x40),
            Command(1, 1, 0x40), Command(1, 2, 0x60), Command(1, 1, 0x40),
            Command(2, 1, null), Command(2, 2, 0x40), Command(2, 1, 0x40),
            Command(3, 0, 0x40), Command(3, 1, 0x60),
            Command(null, 1, 0x60), Command(-1, 1, 0x60), Command(count, 1, 0x60)
        ];
        var modes = BattlePresentationProcess.ResolveNativeModuleBlends(commands, count);
        Assert.Equal(count, modes.Length);
        Assert.Equal(new int?[] { 2, null, null, 3 }, modes.AsSpan()[..4].ToArray());
        Assert.All(modes.Skip(4), mode => Assert.Null(mode));
        Assert.Empty(BattlePresentationProcess.ResolveNativeModuleBlends(commands, 0));
    }

    private static NativeBattleLogicalResolvedCommand Command(int? module, byte pass, ushort? page)
    {
        NativeBattleLogicalCommand command = new(new("COMMON", 0, 0), 1, 0x24, [0x24000000], 0, [], module);
        return new(command, new NativeBattlePrimitiveDrawMode(page), pass);
    }
}
