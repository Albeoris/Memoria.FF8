using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleEffect79ComponentSourceTests
{
    [Fact]
    public void Selected_loose_component_draws_its_mounted_griever_body()
    {
        string directory = TestResources.GameDirectory;
        using RemasteredGameDataSource source = ExpandedNativePresentationTests.OpenSelectedLooseBattleResources();
        ResourceService resources = new(source, "en");
        using GameAssets assets = new(directory, resources: resources);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: resources, sharedAssets: assets);
        BattleSession battle = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(79));
        BattleDiagnosticComponentAdmission admission = GameWorld.ValidateEffectComponentSource(battle, 79);
        Assert.Equal((byte)8, admission.Command);
        Assert.Equal((ushort)351, admission.Action);
        BattleCombatant caster = Assert.Single(battle.Combatants, actor => actor.NativeActorIndex == admission.OriginalActorIndex);
        Assert.Equal(122, caster.ModelId);
        NativeBattleGraphicsResource model = world.BattleResources.ReadNativeGraphicsResource(battle.GetCombatantDefinition(caster.Id));
        NativeBattleRawMesh mesh = Assert.Single(model.Geometry!.Value);
        Assert.True(mesh.Vertices.Length * 16 > NativeBattleEffect79Profile.TransformedLength, "Select a loose battle archive with the high-poly Griever body.");
        Assert.Contains(mesh.Polygons, face => face.Bytes.Length >= 6 && Enumerable.Range(0, 3).Any(corner => (System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(face.Bytes.AsSpan().Slice(corner * 2)) & 0xFFF) >= NativeBattleEffect79Profile.TransformedLength / 16));

        uint lastRetainedDepth = NativeBattleEffect79Profile.TransformedAddress + NativeBattleEffect79Profile.TransformedLength - 4;
        for (int callback = 0; callback < 1400; callback++)
        {
            battle.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
            if (battle.Presentation!.Memory.Effect79!.ReadDword(lastRetainedDepth) != 0)
            {
                return;
            }
        }
        Assert.Fail("The original effect did not draw the current Griever body.");
    }

    [Fact]
    public void Installed_component_retains_original_caster_and_hidden_companion_through_casting()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(game is not null, "Select installed original resources with MEMORIA_FF8_GAME_DIR.");
        GameSession session = GameWorld.CreateColdProcess(game!);
        session.StartNewGame();
        using GameWorld world = new(session, game!);
        BattleSession source = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(79));
        Assert.Equal(509, source.ReadDefinition().EncounterId);
        Assert.Equal(142, source.ReadDefinition().StageId);
        BattleDiagnosticComponentAdmission admission = GameWorld.ValidateEffectComponentSource(source, 79);
        Assert.Equal((byte)4, admission.OriginalActorIndex);
        Assert.Equal((byte)8, admission.Command);
        Assert.Equal((ushort)351, admission.Action);
        BattlePresentationProcess process = source.Presentation!;
        BattleCombatant caster = Assert.Single(source.Combatants, actor => actor.NativeActorIndex == 4);
        BattleCombatant target = Assert.Single(source.Combatants, actor => actor.NativeActorIndex == 3);
        Assert.Equal(122, caster.ModelId);
        Assert.Equal(123, target.ModelId);
        Assert.True(target.IsActive);
        Assert.True(target.Hidden);
        Assert.False(target.Suspended);
        Assert.True(target.Untargetable);
        BattleModelOwner recipient = process.FindOriginalActor(NativeBattleModelSlot.Decode(3))!;
        NativeBattlePoseSource pose = world.BattleResources.ReadNativeGraphicsResource(source.GetCombatantDefinition(caster.Id)).PoseSource!;
        Assert.Equal(70, pose.BoneCount);
        Assert.Equal(70, NativeBattleBodyBoneMatrices.Require(process.Graphics.ActorModels.Get(admission.Actor), pose).Length);
        BattleActionHeaderReference reference = new(admission.HeaderIndex);
        NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(reference);
        Assert.Equal((byte)15, header.Sequence);
        NativeBattleContactPacket contact = Assert.Single(process.ActionPackets.ReadHeaderContacts(reference));
        Assert.Equal(recipient, contact.Primary.Recipient);
        Assert.Equal(0, contact.Primary.Amount6);
        Assert.Equal(source.NativePresentationStatusMemory.Rows[3].Saved, contact.Primary.SavedStatuses4);
        Assert.Equal(source.NativePresentationStatusMemory.Rows[3].Battle, contact.Primary.BattleStatuses8);
        Assert.Null(contact.Secondary);
        NativeBattleGraphicsState graphics = process.Graphics;
        NativeBattleStageState stage = process.NativeStage!;
        long? callback = source.NativeHostCallbacks;
        var targetState = (target.IsActive, target.Hidden, target.Suspended, target.Untargetable, target.CurrentHp, target.NativeStatus0, target.NativeStatus1);
        BattleSession fork = source.ForkForContinuation();
        bool prepared = false;
        for (int frame = 0; frame < 120 && !prepared; frame++)
        {
            fork.AdvanceNativeGraphicsPresentation(PresentationTiming.SimulationStep);
            NativeBattleGraphicsState current = fork.Presentation!.Graphics;
            prepared = current.ActionContext is not null && current.ActionGraphics?.Header == reference && current.Descriptors.Tasks.Any(task => (task.Flags & 1) != 0 && task.Kind == NativeBattleDescriptorTaskKind.Action104 && task.Phase >= 3 && current.Descriptors.Packets[task.PacketSlot].Header == reference);
        }
        Assert.True(prepared);
        NativeBattleGraphicsState advanced = fork.Presentation!.Graphics;
        NativeBattleActionGeometry geometry = Assert.IsType<NativeBattleActionGeometry>(advanced.ActionContext);
        Assert.Equal(recipient, geometry.ResolveTarget(advanced.ActorModels, advanced.NativeBindings));
        Assert.Same(graphics, process.Graphics);
        Assert.Same(stage, process.NativeStage);
        Assert.Equal(callback, source.NativeHostCallbacks);
        Assert.Equal(header, process.ActionPackets.ReadHeader(reference));
        Assert.Equal(targetState, (target.IsActive, target.Hidden, target.Suspended, target.Untargetable, target.CurrentHp, target.NativeStatus0, target.NativeStatus1));
    }
}
