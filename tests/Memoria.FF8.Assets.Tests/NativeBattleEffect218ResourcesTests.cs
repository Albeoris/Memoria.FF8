using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF8.Runtime;
using static Memoria.FF8.Runtime.NativeBattleEffect218Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect218Profile;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect218ResourcesTests
{
    [Fact]
    public void Fresh_selected_entry_initializes_current_resource_and_texture_owners()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadBattleEffectBinding(218);
        NativeBattleEffect218Resources resources = binding.Effect218Resources!;
        BattleModelOwner owner = new BattlePartyActorModel(new("selected-entry-source"));
        BattleModelRoster roster = new([owner]);
        NativeBattleModelAliases aliases = new(roster, [(NativeBattleModelSlot.Decode(0), owner)]);
        NativeBattleActionPacketsState packets = NativeBattleActionPacketsState.Create(roster, NativeBattleRetainedActionPackets.Fresh(), aliases);
        (packets, BattleActionHeaderReference header) = packets.Prepare(new(owner, 8, 14, -1, 310, 218, null));
        (packets, _) = packets.AppendContact(new(new(owner, 0, 0, 0, 0, 7, 0), null));
        (packets, _) = packets.Publish(1);
        NativeBattleEffectParameters parameters = new(owner, 0, BattleModelTargets.From([owner]), header, 0, 0);
        NativeBattleOriginalEffectState effect = new(218, 217, binding, parameters, null);
        NativeBattleEffect218Frame frame = new(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear() }, effect, new(1), NativeBattleEffect218State.FromColdProcess());
        NativeBattleGraphicsModel model = new(0) { Rotation14 = 0, GeometryWorldMatrix = NativeBattleCuragaMatrices.Identity8DD770() };
        NativeBattleEffect218Frame initialized = Initialize6326D0(frame, resources, new(packets, _ => model, _ => new(0, 0, 0)));
        Assert.Equal(ArenaAddress, initialized.State.ReadDword(ArenaGlobal));
        Assert.Equal(owner, initialized.State.ReadModelOperand(TargetGlobal));
        Assert.Equal(RootDescriptor, initialized.Effect.ReturnedDescriptor);
        Assert.Equal(3, initialized.Effect.Pools.Length);
        Assert.False(initialized.State.ColdSourcePending);
        Assert.NotNull(initialized.Memory.Textures);
    }

    [Fact]
    public void Selected_resources_reject_unproved_stream_owners_and_incomplete_model_extents()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffect218Resources resources = game.ReadNativeEffect218Resources();
        NativeBattleEffect218Resources malformed = JsonSerializer.Deserialize<NativeBattleEffect218Resources>(JsonSerializer.Serialize(resources with { SelectedStreamedIoOffset = 0x20000 }))!;
        Assert.Throws<InvalidDataException>(malformed.Validate);
        IGameNativeMemorySource memory = GameDataResources.ReadNativeMemory(game.Resources);
        Assert.Throws<NotSupportedException>(() => NativeBattleEffect218ResourcesReader.Read(new UnknownProfile(memory), resources.Files));
        NativeBattleEffectFileAsset truncated = resources.Files[1] with { Data = resources.Files[1].Data.RemoveAt(resources.Files[1].Data.Length - 1) };
        Assert.Throws<InvalidDataException>(() => (resources with { Files = resources.Files.SetItem(1, truncated) }).Validate());
        Assert.True(resources.StreamedModel.Bytes.Length < resources.StreamedIoOffset);
        Assert.True(resources.StreamedIoOffset + resources.Files.Max(file => file.Data.Length) < NativeBattleEffectArena.Length);
    }

    [Theory]
    [InlineData(2, 705)]
    [InlineData(101, 707)]
    [InlineData(116, 708)]
    public void Selected_stream_files_preserve_model_bytes_and_the_next_pose_and_geometry_consumer(short age, short fileId)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        NativeBattleEffectBinding binding = game.ReadNativeEffectCatalogForEffects([218])[217];
        NativeBattleEffect218Resources resources = binding.Effect218Resources!;
        resources.Validate();
        int expectedOffset = game.Resources.Source.Edition == Memoria.FF8.Resources.GameDataEdition.Remastered ? RemasteredStreamedIoOffset : StreamedIoOffset;
        Assert.Equal(expectedOffset, resources.StreamedIoOffset);
        NativeBattleEffect218Resources older = JsonSerializer.Deserialize<NativeBattleEffect218Resources>(JsonSerializer.Serialize(resources with { SelectedStreamedIoOffset = null }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }))!;
        older.Validate();
        Assert.Equal(expectedOffset, older.StreamedIoOffset);

        BattleModelOwner owner = new BattlePartyActorModel(new("selected-effect-source"));
        NativeBattleModelAliases aliases = new(new BattleModelRoster([owner]), [(NativeBattleModelSlot.Decode(0), owner)]);
        NativeBattleCureFamilyPool profile = Pools[1];
        NativeBattleEffectTaskPool pool = NativeBattleEffectTaskPool.Initialize(profile.Descriptor, profile.Bank, profile.Stride, profile.Capacity);
        (pool, int slot) = pool.Append(MainCallback);
        pool = pool.WriteSlot(slot, pool.Slots[slot].WriteWord(12, unchecked((ushort)age)));
        uint taskAddress = pool.BankAddress + (uint)(slot * pool.Stride);
        NativeBattleActionMatrix identity = NativeBattleCuragaMatrices.Identity8DD770();
        NativeBattleEffectArena matrix = PackedArena(NativeBattlePackedMatrix32.FromMatrix(identity, null));
        NativeBattleEffect218State state = NativeBattleEffect218State.FromColdProcess().InitializeSource(resources).WriteDword(ArenaGlobal, ArenaAddress).WriteModelOperand(TargetGlobal, owner, aliases).WriteDword(0xE257E8, ArenaAddress + ProjectionOffset).WriteView(CameraBasis, matrix, 32).WriteView(CurrentView, matrix, 32);
        NativeBattleOriginalEffectState effect = new(218, 217, binding, new(owner, 0, BattleModelTargets.Empty, new BattleActionHeaderReference(0), 0, 0), RootDescriptor) { Pools = [pool] };
        NativeBattleEffect218Frame frame = new(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear() }, effect, new(1), state) { Staging = NativeBattleTemporaryMemory.Reset5082F0(NativeBattleFileStaging.Unknown()) };
        frame = SupplyFile508480(frame, resources, new(706, ArenaAddress));
        frame = InitializeOwned633FB0(frame, StreamedModelAddress, StreamedDescriptorAddress, resources.StreamedModel, 15);
        frame = frame with { State = frame.State.WriteView(StreamedModelAddress + 0x40, matrix, 32) };
        frame = SelectOwned634020(frame, StreamedModelAddress, resources.StreamedModel, 0);
        byte[] retained = ReadBytes(frame, ArenaAddress, resources.StreamedModel.Bytes.Length).Read(0, resources.StreamedModel.Bytes.Length);
        NativeBattleEffect218Frame checkpoint = NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(frame));
        NativeBattleEffect218Frame actual = Queue(frame);
        NativeBattleEffect218Frame restored = Queue(checkpoint);
        Assert.Equal(retained, ReadBytes(actual, ArenaAddress, retained.Length).Read(0, retained.Length));
        Assert.Equal(resources.Files.Single(file => file.FileId == fileId).Data.ToArray(), ReadBytes(actual, ArenaAddress + (uint)expectedOffset, resources.Files.Single(file => file.FileId == fileId).Data.Length).Read(0, resources.Files.Single(file => file.FileId == fileId).Data.Length));
        actual = actual with { Memory = actual.Memory with { Textures = actual.Memory.Textures!.EnqueueArenaTim505E30(actual.Memory.Arena!, expectedOffset).State } };
        restored = restored with { Memory = restored.Memory with { Textures = restored.Memory.Textures!.EnqueueArenaTim505E30(restored.Memory.Arena!, expectedOffset).State } };
        actual = Draw(actual);
        restored = Draw(restored);
        actual = AdvanceOwnedPose6373F0(actual, StreamedModelAddress, resources.StreamedModel);
        restored = AdvanceOwnedPose6373F0(restored, StreamedModelAddress, older.StreamedModel);
        Assert.Equal(NativeBattleSnapshotJson.Serialize(actual), NativeBattleSnapshotJson.Serialize(restored));
        NativeBattleDecodedPose pose = NativeBattleArenaPose.ReadCurrentPose(ReadBytes(actual, ArenaAddress + (uint)resources.StreamedModel.Section(0), resources.StreamedModel.PoseSource.Skeleton.Length), 0, resources.StreamedModel.PoseSource.BoneCount);
        Assert.Equal(resources.StreamedModel.PoseSource.BoneCount, pose.Bones.Length);
        Assert.Throws<InvalidDataException>(() => SupplyFile508480(actual, resources, new(fileId, ArenaAddress + (uint)expectedOffset + 4)));

        NativeBattleEffect218Frame Draw(NativeBattleEffect218Frame current)
        {
            current = current with { State = current.State.WriteView(CurrentView, PackedArena(NativeBattlePackedMatrix32.FromMatrix(identity with { Z = 10000 }, null)), 32) };
            int attempts = 0;
            current = DrawOwnedModel637430(current, StreamedModelAddress, resources.StreamedModel, new(identity, 256, 160, 108), game.ReadNativeBattleGraphicsRules().SummonColors!, false, NativeBattleEffectArena.Clear(), ArenaAddress, (value, batch) =>
            {
                attempts += batch.Attempts.Length;
                return value;
            });
            Assert.True(attempts > 0);
            return current;
        }

        NativeBattleEffect218Frame Queue(NativeBattleEffect218Frame current)
        {
            NativeBattleEffect218Inputs inputs = new(_ => NativeBattlePackedMatrix32.FromMatrix(identity, null), value => new(value, false), value => new(value, 0), (_, _) => false, (value, operation) => operation is NativeBattleEffect218QueueFile508480 file ? SupplyFile508480(value, resources, file) : value);
            NativeBattleEffect218RuntimeInputs runtime = new(inputs, NativeBattleGteColorInterpolation.CodeConstants45F270, false, _ => 0, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!);
            return AdvanceTask218(current, taskAddress, older, runtime).Frame;
        }
    }

    [Fact]
    public void Original_complete_camera_program_reaches_its_actual_terminator_and_restores_during_roll_interpolation()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null, "Select installed original effect218 resources.");
        using GameAssets game = new(directory!);
        NativeBattleEffect218Resources resources = game.ReadNativeEffect218Resources();
        resources.Validate();
        Assert.Equal(354, resources.Camera.Data.Length);
        Assert.Equal((ushort)0x8000, BinaryPrimitives.ReadUInt16LittleEndian(resources.Camera.Data.AsSpan().Slice(352, 2)));
        NativeBattleGuardianCameraTask task = NativeBattleGuardianCameraProgram.Begin63E960(NativeBattleGuardianCameraProgram.FromColdProcess(), resources.Camera.Data, 0);
        NativeBattleActionMatrix matrix = NativeBattleCuragaMatrices.Identity8DD770();
        NativeBattleCameraPose pose = new(new(1, 2, 3), new(4, 5, 6), 320, 0);
        bool restoredRoll = false;
        int callbacks = 0;
        while (!task.Complete && callbacks < 1024)
        {
            NativeBattleGuardianCameraStep step = NativeBattleGuardianCameraProgram.Advance63E9C0(task, matrix, pose, false);
            if (!restoredRoll && step.Task.Process.Target.Opcode == 9 && step.Task.Process.Target.Remaining > 0)
            {
                NativeBattleGuardianCameraTask restored = JsonSerializer.Deserialize<NativeBattleGuardianCameraTask>(JsonSerializer.Serialize(step.Task))!;
                NativeBattleGuardianCameraStep actual = NativeBattleGuardianCameraProgram.Advance63E9C0(restored, matrix, step.Pose, false);
                NativeBattleGuardianCameraStep expected = NativeBattleGuardianCameraProgram.Advance63E9C0(step.Task, matrix, step.Pose, false);
                Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));
                restoredRoll = true;
            }
            Assert.Equal(step.Task.Complete ? 2 : 0, step.Result);
            Assert.Equal(!step.Task.Complete, step.Published);
            task = step.Task;
            pose = step.Pose;
            callbacks++;
        }
        Assert.True(task.Complete);
        Assert.Equal(580, callbacks);
        Assert.True(restoredRoll);
        Assert.Equal(354, task.Offset);
        Assert.Equal((short)0, pose.Roll);
    }
    private sealed class UnknownProfile(IGameNativeMemorySource memory) : IGameNativeMemorySource
    {
        public string SourceHash => "unsupported-effect-profile";
        public byte[] Read(uint address, int count) => memory.Read(address, count);
        public byte[] ReadLoader(uint address, int count) => memory.ReadLoader(address, count);
    }

}
