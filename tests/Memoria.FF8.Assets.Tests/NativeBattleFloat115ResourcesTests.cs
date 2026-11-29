using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleFloat115ResourcesTests
{
    [Fact]
    public void Original_clock_and_lower_programs_keep_all_nodes_and_complete_their_actual_workspaces()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([115])[114];
        NativeBattleFloat115Resources resources = Assert.IsType<NativeBattleFloat115Resources>(binding.Float115Resources);
        Assert.Same(resources, game.ReadNativeFloat115Resources());
        NativeBattleEffectInitializerAsset initializer = Assert.IsType<NativeBattleEffectInitializerAsset>(binding.InitializerAsset);
        Assert.Equal("mag114.tim", initializer.Name);
        Assert.NotEmpty(initializer.Data);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Equal(memory.Read(0x12B9928, 0x9CC), resources.Camera.Data.ToArray());
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(memory.Read(0x12BA2F4, 4)), resources.Sound);
        ReadOnlySpan<byte> point = memory.Read(0x12BA2F8, 6);
        Assert.Equal(new NativeBattleVector(BinaryPrimitives.ReadInt16LittleEndian(point), BinaryPrimitives.ReadInt16LittleEndian(point[2..]), BinaryPrimitives.ReadInt16LittleEndian(point[4..])), resources.DepthPoint);
        Assert.Equal(0x1FE8, resources.Glyph.Data.Length);
        Assert.Equal(0x21C0, resources.Upper.Data.Length);
        foreach (var item in new[] { (resources.Glyph, 0x2E8, 8), (resources.Upper, 0x26C, 7) })
        {
            int table = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(4));
            int count = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(table));
            int frames = BinaryPrimitives.ReadInt32LittleEndian(item.Item1.Data.AsSpan().Slice(table + 4));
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
