using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleHaste125ResourcesTests
{
    [Fact]
    public void Original_clock_and_lower_programs_keep_all_nodes_and_complete_their_actual_workspaces()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleHaste125Resources resources = game.ReadNativeHaste125Resources();
        Assert.Same(resources, game.ReadNativeHaste125Resources());
        IGameNativeMemorySource selected = game.ReadNativeMemory();
        Assert.Equal(selected.Read(0x1248A0C, 0x338C), resources.Clock.Data.ToArray());
        Assert.Equal(selected.Read(0x124BD98, 0x6050), resources.Lower.Data.ToArray());
        Assert.Equal(selected.Read(0x1251DE8, 0xDEC), resources.Camera.Data.ToArray());
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(selected.Read(0x1252BD4, 4)), resources.Sound);
        Assert.Equal(0x338C, resources.Clock.Data.Length);
        Assert.Equal(0x6050, resources.Lower.Data.Length);
        foreach (var item in new[] { (resources.Clock, 0x254, 6), (resources.Lower, 0x558, 18) })
        {
            int table = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(4));
            int count = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(table));
            int frames = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(table + 4));
            Assert.Equal(64, frames);
            Assert.Equal(item.Item3, count);
            NativeBattleGfAnimationWorkspace workspace = new(new byte[item.Item2].ToImmutableArray());
            workspace = workspace.Initialize7016B0(item.Item1, item.Item2);
            for (int frame = 0; frame < frames; frame++)
            {
                NativeBattleGfAnimationAdvance step = workspace.Advance701970(item.Item1, 0, (current, _) => current);
                Assert.Equal(frames - frame - 1, step.Remaining);
                workspace = step.Workspace;
            }
        }
    }
}
