using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleSandStorm176ResourcesTests
{
    [Fact]
    public void SelectedAdamantoiseActionBindsItsNativeSandStormResources()
    {
        string directory = TestResources.GameDirectory;
        string root = Path.Combine(directory, "DEMASTER_EXP");
        string[] paths = ["data/lang-en/battle.fl", "data/lang-en/battle.fi", "data/lang-en/battle.fs", "data/lang-en/main.fl", "data/lang-en/main.fi", "data/lang-en/main.fs"];
        Assert.SkipUnless(paths.All(path => File.Exists(Path.Combine(root, path))), "Select an installed Remastered game with loose English battle and main archives.");
        using RemasteredGameDataSource source = new(directory);
        source.PrepareLooseData(paths.Select(path => new RemasteredLooseDataFile(path, path, 1, () => File.OpenRead(Path.Combine(root, path)))));
        source.SealLooseData();
        ResourceService selected = new(source, "en");
        using BattleAssets battle = new(directory, selected);
        Assert.Equal(46, Assert.Single(battle.LoadEncounter(650).Enemies).ModelId);
        BattleNativeAction action = Assert.Single(battle.NativeActions, item => item.Command == 8 && item.ActionId == 80);
        Assert.Equal(176, action.MagicId);

        using GameAssets game = new(directory, resources: selected);
        NativeBattleEffectBinding binding = Assert.Single(game.ReadNativeEffectCatalogForEffects([176]), entry => entry.Effect == 176);
        NativeBattleSandStorm176Resources effect = Assert.IsType<NativeBattleSandStorm176Resources>(binding.SandStorm176Resources);
        Assert.Same(game.ReadNativeSandStorm176Resources(), effect);
        Assert.Equal(0xF0, effect.Camera.Data.Length);
        Assert.Equal(0xD44FA0u, effect.Sand.Address);
        Assert.Equal(9, effect.FunnelMatrix.Rotation.Length);
        Assert.NotEmpty(binding.InitializerAsset!.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Original_resources_drive_both_funnels_lift_restore_and_landing_contact(bool pauseFunnel)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleSandStorm176Resources resources = game.ReadNativeSandStorm176Resources();
        Assert.Same(resources, game.ReadNativeSandStorm176Resources());
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([176])[175];
        NativeBattleEffectInitializerAsset texture = binding.InitializerAsset!;
        NativeBattleActionPacketsState packets = NativeBattleActionPacketsState.Create(OriginalRoster, NativeBattleRetainedMemory.FromColdProcess().ActionPackets, OriginalAliases);
        (packets, _) = packets.Prepare(new(packets.ModelAliases.DecodeLiteral(3), 2, 4, 0, 1, 176, null));
        (packets, _) = packets.AppendContact(new(new(packets.ModelAliases.DecodeLiteral(0), 0, 0, 0, 0, 0, 0), null));
        (packets, _) = packets.Publish(1);
        NativeBattleOriginalEffectState effect = new(176, 175, binding, new(OriginalOwner(3), 0, BattleModelTargets.From([OriginalOwner(0)]), new BattleActionHeaderReference(0), 0, 0), null) { ResourcePointers = [new(0x2374554, 0)] };
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess().BeginLoad(175);
        memory = memory with { Arena = memory.Arena!.Write(0, texture.Data.AsSpan()), SandStorm176 = NativeBattleSandStorm176State.FromColdProcess() };
        Assert.Throws<NotSupportedException>(() => NativeBattleSandStorm176Controller.Initialize(memory with { SandStorm176 = null }, effect, resources, new(1)));
        NativeBattleSandStorm176Frame frame = NativeBattleSandStorm176Controller.Initialize(memory, effect, resources, new(1));
        NativeBattleActionMatrix identity = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
        NativeBattleCameraProjection projection = new(identity with { Z = 12000 }, 216, 160, 108);
        BattleActorModels actors = OriginalModels(Enumerable.Range(0, 7).Select(index => (index, new NativeBattleGraphicsModel(0) { Transform = new(new(0, 0, 0), new(unchecked((short)(index * 400)), 0, 0), 17, 0, 4096), Rotation12 = 100, Rotation14 = 200, Rotation16 = 300, RotationPadding18 = null, GeometryWorldMatrix = identity }))).Models;
        NativeBattleGraphicsModel before = actors.Get(OriginalOwner(0));
        NativeBattlePoseSource pose = new(new byte[64].ToImmutableArray(), [1]);
        int contacts = 0;
        int sounds = 0;
        int funnelPackets = 0;
        int spritePackets = 0;
        int writes = 0;
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear();
        NativeBattleSandStorm176Inputs inputs = new(packets, projection, 0, false, owner => actors.Get(owner), _ => pose, Execute);
        for (int tick = 0; tick < 300 && frame.Effect.ReturnedDescriptor != 0; tick++)
        {
            ordering = NativeBattleLogicalOrdering.Clear();
            frame = NativeBattleSandStorm176Controller.Advance(frame, resources, inputs);
            if (tick == 30)
            {
                frame = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(frame));
                if (pauseFunnel)
                {
                    NativeBattleEffectTaskPool active = frame.Effect.Pools[1];
                    int counter = frame.Effect.Pools[0].Slots[0].ReadWord(12);
                    uint random = frame.Random.Seed;
                    NativeBattleSandStorm176Frame held = NativeBattleSandStorm176Controller.Advance(frame, resources, inputs with { DrawOnly = true });
                    Assert.Equal(counter + 1, held.Effect.Pools[0].Slots[0].ReadWord(12));
                    Assert.Equal(active.Slots.Where(task => task.Callback == 0x5D0740).Select(task => task.ReadWord(12)), held.Effect.Pools[1].Slots.Where(task => task.Callback == 0x5D0740).Select(task => task.ReadWord(12)));
                    Assert.NotEqual(random, held.Random.Seed);
                    frame = held;
                }
            }
        }
        Assert.Equal(0u, frame.Effect.ReturnedDescriptor);
        Assert.All(frame.Effect.Pools, pool => Assert.Null(pool.Head));
        Assert.Equal(1, contacts);
        Assert.Equal(2, sounds);
        Assert.True(funnelPackets > 0);
        Assert.True(spritePackets > 0);
        Assert.True(writes > 0);
        Assert.Equal(before.Flags0, actors.Get(OriginalOwner(0)).Flags0);
        Assert.Equal(before.Rotation12, actors.Get(OriginalOwner(0)).Rotation12);
        Assert.Equal(before.Rotation14, actors.Get(OriginalOwner(0)).Rotation14);
        Assert.Equal(before.Rotation16, actors.Get(OriginalOwner(0)).Rotation16);
        Assert.Null(actors.Get(OriginalOwner(0)).RotationPadding18);
        Assert.Equal(before.Transform, actors.Get(OriginalOwner(0)).Transform);

        NativeBattleSandStorm176Frame Execute(NativeBattleSandStorm176Frame current, NativeBattleSandStorm176Operation operation)
        {
            switch (operation)
            {
                case NativeBattleSandStorm176Funnel funnel:
                    NativeBattleSandStorm176State state = current.Memory.SandStorm176!;
                    NativeBattleRegionalPacketWrite regional = NativeBattleSandStorm176Packets.WriteFunnel(state.Module, ordering, funnel.Batch);
                    ordering = regional.Ordering;
                    funnelPackets += funnel.Batch.Attempts.Count(attempt => attempt.Primitive is not null);
                    return current with { Memory = current.Memory with { SandStorm176 = state with { Module = regional.Arena } } };
                case NativeBattleSandStorm176Sprite sprite:
                    NativeBattleEffectPacketWrite written = NativeBattleEffectPacketArena.Append(current.Memory, current.Effect.DrawArenaOffset!.Value, ordering, NativeBattleMeltdownPacketConversion.FromSprite(sprite.Batch));
                    ordering = written.Ordering;
                    spritePackets += sprite.Batch.Primitives.Length;
                    return current with { Memory = written.Memory, Effect = current.Effect with { DrawArenaOffset = written.Cursor } };
                case NativeBattleSandStorm176Actor actor:
                    writes++;
                    actors = actors.Set(actor.Owner, actor.Model);
                    return current;
                case NativeBattleSandStorm176Contact:
                    contacts++;
                    return current;
                case NativeBattleSandStorm176Sound:
                    sounds++;
                    return current;
                default:
                    throw new InvalidOperationException();
            }
        }
    }
}
