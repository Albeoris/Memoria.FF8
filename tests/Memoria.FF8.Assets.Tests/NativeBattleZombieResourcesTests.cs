using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleZombieResourcesTests
{
    [Fact]
    public void Original_Zombie_layout_retains_all_nineteen_records_and_its_midpoint_continuation()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([114])[113];
        Assert.NotEmpty(Assert.Single(NativeBattleEffectInitializerPolicy.Assets(binding)).Data);
        NativeBattleZombieResources resources = Assert.IsType<NativeBattleZombieResources>(binding.ZombieResources);
        Assert.Same(resources, game.ReadNativeZombieResources());
        Assert.Equal(4096, resources.Wave.Length);
        Assert.Equal(0x12BA30Cu, resources.Layout.Address);
        Assert.Equal(0x49430u, resources.Sound);
        int table = BinaryPrimitives.ReadInt32LittleEndian(resources.Layout.Data.AsSpan().Slice(4));
        Assert.Equal(19, BinaryPrimitives.ReadInt32LittleEndian(resources.Layout.Data.AsSpan().Slice(table)));
        Assert.Equal(48, BinaryPrimitives.ReadInt32LittleEndian(resources.Layout.Data.AsSpan().Slice(table + 4)));
        NativeBattleGfAnimationWorkspace live = new NativeBattleGfAnimationWorkspace(new byte[0x6F4].ToImmutableArray()).Initialize7016B0(resources.Layout, 0x6F4);
        for (int callback = 0; callback < 20; callback++)
        {
            live = live.Advance701970(resources.Layout, 0, (owner, _) => owner).Workspace;
        }
        NativeBattleGfAnimationWorkspace restored = NativeBattleSnapshotJson.Deserialize<NativeBattleGfAnimationWorkspace>(NativeBattleSnapshotJson.Serialize(live))!;
        for (int callback = 20; callback < 49; callback++)
        {
            List<string> first = [];
            List<string> second = [];
            NativeBattleGfAnimationAdvance a = live.Advance701970(resources.Layout, 0, (owner, node) =>
            {
                first.Add(NativeBattleSnapshotJson.Serialize(node));
                return owner;
            });
            NativeBattleGfAnimationAdvance b = restored.Advance701970(resources.Layout, 0, (owner, node) =>
            {
                second.Add(NativeBattleSnapshotJson.Serialize(node));
                return owner;
            });
            Assert.Equal(first, second);
            Assert.Equal(a.Remaining, b.Remaining);
            Assert.Equal(NativeBattleSnapshotJson.Serialize(a.Workspace), NativeBattleSnapshotJson.Serialize(b.Workspace));
            live = a.Workspace;
            restored = b.Workspace;
        }
    }
}
