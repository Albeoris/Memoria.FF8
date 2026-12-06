using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect187Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect187Profile;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEffect187ControllerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FallingRainPublishesTheSameTransformedAndSaturatedRegisters(bool knownPadding)
    {
        NativeBattleEffect187Frame frame = FallingRainFrame(knownTranslation: true);
        NativeBattleEffectArena row = FallingRainRow(knownWidth: true, knownPadding: knownPadding);
        NativeBattleEffectArena sprite = NativeBattleEffectArena.CreateUnknown(180);
        NativeBattleGeometryRegisterStep loaded = NativeBattleGeometry.LoadVector(Registers(frame), 0, new(-20, 200, -300), knownPadding ? (short)-32 : null);
        NativeBattleEffectMemory transformed = NativeBattleEffect315Gte.TransformAlternate4607E0(Publish(frame, loaded).Memory);
        NativeBattleGeometryRegisters expected = NativeBattleEffect315Gte.SetDiagonal64DE00(transformed, unchecked((ushort)-257)).GeometryRegisters! with { Translation = transformed.ScriptedColorRegisters!.Ir };

        NativeBattleEffect187Frame prepared = PrepareFallingRain(frame, row, sprite, out int width);

        Assert.Equal(-257, width);
        Assert.Equal(0xFFEu, sprite.ReadUInt32(0x10));
        Assert.Equal(NativeBattleTestSnapshots.Json(expected), NativeBattleTestSnapshots.Json(prepared.Memory.GeometryRegisters));
        Assert.Equal(NativeBattleTestSnapshots.Json(transformed.ScriptedColorRegisters), NativeBattleTestSnapshots.Json(prepared.Memory.ScriptedColorRegisters));
        Assert.Equal(new int?[] { short.MaxValue, short.MinValue, -100 }, prepared.Memory.GeometryRegisters!.Translation.ToArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FallingRainWritesSpriteScaleOnlyAfterReachingTheWidth(bool knownWidth)
    {
        NativeBattleEffect187Frame frame = FallingRainFrame(knownTranslation: false);
        NativeBattleEffectArena row = FallingRainRow(knownWidth, knownPadding: false);
        NativeBattleEffectArena sprite = NativeBattleEffectArena.Clear();
        sprite.WriteUInt32(0x10, 0x12345678);

        NotSupportedException failure = Assert.Throws<NotSupportedException>(() => PrepareFallingRain(frame, row, sprite, out _));

        if (knownWidth)
        {
            Assert.Equal("Effect187 cannot publish unobserved IR translation lanes.", failure.Message);
            Assert.Equal(0xFFEu, sprite.ReadUInt32(0x10));
        }
        else
        {
            Assert.Contains("Offset 0x6, length 2", failure.Message, StringComparison.Ordinal);
            Assert.Equal(0x12345678u, sprite.ReadUInt32(0x10));
        }
    }

    [Fact]
    public void CommonRowWritesPreserveOverlapAndKnownnessOnTheSameFrame()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectArena common = frame.Memory.Arena!;
        common.Write(0, Enumerable.Range(1, 24).Select(value => (byte)value).ToArray()).MarkUnknown(10, 3);
        var source = common.ReadSnapshot(0, 24);

        NativeBattleEffect187Frame written = WriteBytes(frame, CommonAddress + 8, common, 24);

        Assert.Same(frame, written);
        Assert.Equal(source.Data, common.ReadSnapshot(8, 24).Data);
        Assert.Equal(source.Known, common.ReadSnapshot(8, 24).Known);
    }

    [Fact]
    public void CommonRowWritesUseTheCurrentTransactionAndRollBack()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectArena common = frame.Memory.Arena!;
        common.WriteUInt32(8, 0x11223344);
        using NativeBattleEffectArenaTransaction transaction = new(common);
        transaction.BeginCheckpoint();
        frame = frame with { Memory = frame.Memory with { Arena = transaction.View } };
        NativeBattleEffectArena row = NativeBattleEffectArena.CreateUnknown(24);
        row.WriteUInt32(0, 0x55667788);

        NativeBattleEffect187Frame written = WriteBytes(frame, CommonAddress + 8, row, 24);

        Assert.Same(frame, written);
        Assert.Equal(0x55667788u, transaction.View.ReadUInt32(8));
        Assert.False(transaction.View.ReadSnapshot(12, 1).Known[0]);
        transaction.RollbackCheckpoint();
        Assert.Equal(0x11223344u, transaction.View.ReadUInt32(8));
        Assert.True(transaction.View.ReadSnapshot(12, 1).Known[0]);
    }

    private static NativeBattleEffect187Frame FallingRainFrame(bool knownTranslation)
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattlePackedMatrix32 camera = NativeBattlePackedMatrix32.FromMatrix(NativeBattleCuragaMatrices.Identity8DD770() with { X = 100000, Y = -100000, Z = 200 }, null);
        if (!knownTranslation)
        {
            camera = camera with { Known = camera.Known.SetItem(20, false) };
        }
        NativeBattleEffectMemory memory = frame.Memory with { GeometryRegisters = NativeBattleGeometryRegisters.Unknown(), ScriptedColorRegisters = NativeBattleScriptedColorRegisters.Unknown() };
        return frame with { Memory = NativeBattleEffect315Gte.LoadAlternateTranslation64DDA0(NativeBattleEffect315Gte.LoadRotation45DE50(memory, camera), camera) };
    }

    private static NativeBattleEffectArena FallingRainRow(bool knownWidth, bool knownPadding)
    {
        NativeBattleEffectArena row = NativeBattleEffectArena.CreateUnknown(24);
        if (knownWidth)
        {
            row.WriteUInt16(6, unchecked((ushort)-257));
        }
        row.WriteUInt16(8, unchecked((ushort)-20));
        row.WriteUInt16(10, 200);
        row.WriteUInt16(12, unchecked((ushort)-300));
        if (knownPadding)
        {
            row.WriteUInt16(14, unchecked((ushort)-32));
        }
        return row;
    }

    [Fact]
    public void FallingParticleRowCopyRetainsUnknownBytesAndReusesNoPriorPointer()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectArena common = frame.Memory.Arena!;
        const int offset = 0x30000;
        common.Write(offset, Enumerable.Range(1, 24).Select(value => (byte)value).ToArray());
        common.MarkUnknown(offset + 14, 2);
        NativeBattleResourcePointer resource = new(null, 0x12345678);
        common.WriteResourcePointer(offset + 16, resource);
        NativeBattleEffectArena detached = NativeBattleEffectArena.CreateUnknown(24);

        NativeBattleEffectArena row = ReadFallingParticleRow(frame, CommonAddress + offset, detached);
        Assert.Same(detached, row);
        Assert.Equal(common.ReadSnapshot(offset, 24).Data, row.ReadSnapshot(0, 24).Data);
        Assert.Equal(common.ReadSnapshot(offset, 24).Known, row.ReadSnapshot(0, 24).Known);
        Assert.True(row.TryGetResourcePointer(16, out NativeBattleResourcePointer? actual));
        Assert.Equal(resource, actual);
        row.WriteUInt16(8, 0xABCD);
        Assert.Equal((ushort)0x0A09, common.ReadUInt16(offset + 8));

        row = ReadFallingParticleRow(frame, CommonAddress + offset + 24, detached);
        Assert.Same(detached, row);
        Assert.False(row.TryGetResourcePointer(16, out _));
        Assert.Equal((ushort)0, row.ReadUInt16(14));
        Assert.Equal((ushort)0, row.ReadUInt16(8));
    }

    [Fact]
    public void FallingParticleRowCrossingTaskBankBoundaryUsesBothLiveOwners()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectArena common = frame.Memory.Arena!;
        uint address = CommonAddress + 0x30000;
        NativeBattleEffectTaskPool child = NativeBattleEffectTaskPool.Initialize(ChildDescriptor, address + 4, 36, 100);
        frame = frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(1, child) } };
        common.WriteUInt32(checked((int)(address - CommonAddress)), 0x12345678);
        (frame, uint task) = Spawn647900(frame, 0x647F80);
        Assert.Equal(address + 4, task);
        frame = Write(frame, task, Read(frame, task).WriteWord(12, 0xABCD));
        NativeBattleEffectArena detached = NativeBattleEffectArena.CreateUnknown(24);

        NativeBattleEffectArena row = ReadFallingParticleRow(frame, address, detached);

        Assert.Equal(0x12345678u, row.ReadUInt32(0));
        Assert.Equal((ushort)0xABCD, row.ReadUInt16(16));
        Assert.Equal(ReadBytes(frame, address, 24).ReadSnapshot(0, 24).Known, row.ReadSnapshot(0, 24).Known);
    }

    [Fact]
    public void FallingParticleFirstFreeUsesFullFlagWordAndLiveAliasedBanks()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectArena common = frame.Memory.Arena!;
        const int offset = 0x30000;
        const uint address = CommonAddress + offset;
        frame = frame with { State = frame.State.WriteDword(0xE41E50, address).WriteDword(0xE41E54, address) };
        common.WriteUInt32(offset, 2);
        common.WriteUInt32(offset + 24, 0x10000);
        common.MarkUnknown(offset + 72, 4);
        Assert.Equal(address + 48, FindFreeParticle(frame, 0xE41E50));

        common.WriteUInt32(offset + 48, 1);
        Assert.Throws<NotSupportedException>(() => FindFreeParticle(frame, 0xE41E54));

        common.WriteUInt32(offset + 24, 0);
        Assert.Equal(address + 24, FindFreeParticle(frame, 0xE41E54));
    }

    [Fact]
    public void FallingRippleMatrixRetainsNativeRotationTranslationAndUnknownPadding()
    {
        NativeBattleActionMatrix matrix = new([-13, 0, 0x1234, 278, -501, 87, 487, -1000, 1], -10, -129000, 70000, 4096);
        Span<byte> data = stackalloc byte[32];
        Span<bool> known = stackalloc bool[32];
        NativeBattlePackedMatrix32.WriteMatrix(matrix, 0xABCD, data, known);
        Assert.True(known[18] && known[19]);
        Assert.Equal((byte)0xCD, data[18]);
        Assert.Equal((byte)0xAB, data[19]);

        NativeBattlePackedMatrix32.WriteMatrix(matrix, null, data, known);

        Assert.False(known[18] || known[19]);
        Assert.Equal((byte)0, data[18]);
        Assert.Equal((byte)0, data[19]);
        Assert.Equal(matrix.Rotation.ToArray(), NativeBattlePackedMatrix32.ReadMatrix(data, known).Rotation.ToArray());
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleGeometryRegisters registers = NativeBattleGeometryRegisters.Unknown();
        frame = frame with { Memory = frame.Memory with { GeometryRegisters = registers, ScriptedColorRegisters = NativeBattleScriptedColorRegisters.Unknown() } };
        NativeBattleGeometryRegisters decoded = LoadMatrix(frame, new(data.ToArray().ToImmutableArray(), known.ToArray().ToImmutableArray())).Memory.GeometryRegisters!;
        NativeBattleGeometryRegisters direct = NativeBattleGeometry.LoadMatrix(registers, matrix, true, true, null);
        Assert.Equal(decoded.Rotation20.ToArray(), direct.Rotation20.ToArray());
        Assert.Equal(decoded.Translation.ToArray(), direct.Translation.ToArray());
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(10, false)]
    [InlineData(11, false)]
    [InlineData(1, true)]
    public void Authored_fullscreen_flash_capture_keeps_actual_tile_native_state_pause_and_expiration(int age, bool paused)
    {
        List<NativeBattleEffect187DeliverBatch> plainPackets = [];
        List<NativeBattleEffect187DeliverBatch> capturedPackets = [];
        NativeBattleEffect187Step Draw(bool capture, List<NativeBattleEffect187DeliverBatch> packets)
        {
            NativeBattleEffect187Frame frame = Frame();
            frame = frame with { Memory = frame.Memory with { GeometryRegisters = NativeBattleGeometry.LoadMatrix(NativeBattleGeometryRegisters.Unknown(), NativeBattleCuragaMatrices.Identity8DD770() with { Z = 2000 }, true, true, null) with { Otz = 40 }, ScriptedColorRegisters = NativeBattleScriptedColorRegisters.Unknown(), ScriptedGraphics = NativeBattleScriptedGraphicsMemory.FromColdProcess().InitializeGeom56BAA0() } };
            (frame, uint address) = Spawn647900(frame, 0x64B130);
            frame = Write(frame, address, Read(frame, address).WriteWord(12, unchecked((ushort)age)).WriteWord(14, 0xA10).WriteWord(0x1C, 255));
            NativeBattleEffect187Inputs inputs = new(Colors: null!, ReadPackets: null!, ReadFlags: _ => paused ? 0x201u : 0u, ReadStep508500: null!, ReadView: null!, ReadProjection: _ => new(NativeBattleCuragaMatrices.Identity8DD770(), 100, 160, 108), ReadCameraRoll: null!, ReadCameraPose: _ => new(new(0, 0, -1000), new(0, 0, 0), 100, 0), ReadEyePadding: null!, ReadTargetPadding: _ => 0, ReadModel: null!, ReadWorld: null!, ReadTargetCenter5020A0: null!, ReadBone502170: null!, ReadVibrationPlaying4A2900: null!, Execute: (current, operation) =>
            {
                packets.Add(Assert.IsType<NativeBattleEffect187DeliverBatch>(operation));
                return current;
            }) { CapturePresentation = capture };
            return AdvanceFlash64B130(frame, address, inputs);
        }
        NativeBattleEffect187Step plain = Draw(false, plainPackets);
        string frozen = NativeBattleTestSnapshots.Json(plain);
        NativeBattleEffect187Step captured = Draw(true, capturedPackets);
        Assert.Equal(frozen, NativeBattleTestSnapshots.Json(captured));
        Assert.Equal(plain.Frame.Random, captured.Frame.Random);
        Assert.Equal(plainPackets.Count, capturedPackets.Count);
        if (age == 11)
        {
            Assert.Empty(capturedPackets);
            Assert.Equal(2, captured.Result);
            return;
        }
        NativeBattleEffect187DeliverBatch expected = Assert.Single(plainPackets);
        NativeBattleEffect187DeliverBatch actual = Assert.Single(capturedPackets);
        Assert.Equal((ushort)1, actual.Flags);
        NativeBattleGfGeometryAttempt a = Assert.Single(expected.Batch.Attempts);
        NativeBattleGfGeometryAttempt b = Assert.Single(actual.Batch.Attempts);
        Assert.Equal(a.Data, b.Data);
        Assert.Equal(a.WriteMask, b.WriteMask);
        Assert.Equal(a.Primitive!.Words, b.Primitive!.Words);
        Assert.Equal(a.Primitive.VertexPayload4, b.Primitive.VertexPayload4);
        Assert.Null(a.Primitive.PilotGeometry);
        NativeBattlePilotVisualGeometry geometry = Assert.IsType<NativeBattlePilotVisualGeometry>(b.Primitive.PilotGeometry);
        Assert.Equal((ushort)187, geometry.Identity.Effect);
        Assert.True(geometry.Identity.Generation > 0);
        Assert.Equal(0x64B130, geometry.Identity.ResourceGeneration);
        Assert.True(geometry.ScreenSpace);
        Assert.False(geometry.Continuous);
        Assert.Equal(8, geometry.ScreenScale);
        Assert.Equal(new System.Numerics.Vector3(320, 216, 0), geometry.D);
        Assert.Equal(System.Numerics.Vector4.Zero, geometry.SourceDepths);
        Assert.True(geometry.UseSourceDepths);
        Assert.Equal(57, b.Primitive.Bucket);
        Assert.Equal(new NativeBattlePrimitiveReference("off_B6D070", 0, 12528), Assert.Single(NativeBattleEffectPresentationPackets.Record([], "off_B6D070", 0, 12528, actual.Batch)));
    }

    [Fact]
    public void ScrollBirthPreservesUnwrittenPayloadAndConsumesExactlyOneCrtDraw()
    {
        NativeBattleEffect187Frame frame = Frame();
        NativeBattleEffectTaskPool child = frame.Effect.Pools[1];
        foreach (NativeBattleModulePoolTask task in child.Slots)
        {
            task.WriteWord(0x14, 0xABCD);
        }
        frame = frame with { Effect = frame.Effect with { Pools = frame.Effect.Pools.SetItem(1, child) } };
        NativeCrtRandomState expected = frame.Random.Draw(out ushort phase);
        frame = InitializeScrollBurst6483B0(frame);
        Assert.Equal(expected, frame.Random);
        NativeBattleModulePoolTask warp = Assert.Single(frame.Effect.Pools[1].Slots, task => task.Callback == 0x648490);
        Assert.Equal((ushort)(phase & 0xFFF), warp.ReadWord(0x18));
        NativeBattleModulePoolTask scroll = Assert.Single(frame.Effect.Pools[1].Slots, task => task.Callback == 0x6485C0);
        Assert.Equal((ushort)0, scroll.ReadWord(0x14));
        NativeBattleModulePoolTask[] delayed = frame.Effect.Pools[1].Slots.Where(task => task.Callback == 0x6486F0).ToArray();
        Assert.Equal(2, delayed.Length);
        Assert.All(delayed, task => Assert.Equal((ushort)0xABCD, task.ReadWord(0x14)));
    }

    [Fact]
    public void PayloadWritesKeepTheNextLinkCreatedByAChildAppend()
    {
        NativeBattleEffect187Frame frame = Frame();
        (frame, uint first) = Spawn647900(frame, 0x647F80);
        NativeBattleModulePoolTask prior = Read(frame, first);
        (frame, _) = Spawn647900(frame, 0x649D00);
        int? next = Read(frame, first).Next;
        Assert.NotNull(next);
        frame = Write(frame, first, prior.WriteWord(12, 7));
        Assert.Equal(next, Read(frame, first).Next);
        Assert.Equal((ushort)7, Read(frame, first).ReadWord(12));
    }

    [Fact]
    public void PausedTintStillPublishesCurrentColorWithoutAdvancingItsClock()
    {
        NativeBattleEffect187Frame frame = InitializeBodyBurst64B040(Frame());
        int slot = Enumerable.Range(0, frame.Effect.Pools[1].Slots.Length).Single(index => frame.Effect.Pools[1].Slots[index].Callback == 0x64B0A0);
        uint address = checked(ChildBank + (uint)(slot * 36));
        frame = Write(frame, address, Read(frame, address).WriteWord(12, 4));
        NativeBattleEffect187Inputs inputs = new(Colors: null!, ReadPackets: null!, ReadFlags: _ => 0x201, ReadStep508500: null!, ReadView: null!, ReadProjection: null!, ReadCameraRoll: null!, ReadCameraPose: null!, ReadEyePadding: null!, ReadTargetPadding: null!, ReadModel: null!, ReadWorld: null!, ReadTargetCenter5020A0: null!, ReadBone502170: null!, ReadVibrationPlaying4A2900: null!, Execute: null!);
        NativeBattleEffect187Step step = AdvanceTint64B0A0(frame, address, inputs);
        Assert.Equal(0x242424u, step.Frame.State.ReadDword(0x24FD900));
        Assert.Equal((ushort)4, Read(step.Frame, address).ReadWord(12));
        Assert.Equal(0, step.Result);
    }

    [Fact]
    public void BoneParticleBirthClearsOnlyRecordHeadsAndKeepsRetainedBodies()
    {
        NativeBattleEffect187Frame frame = Frame();
        byte[] retained = Enumerable.Repeat((byte)0xA7, 60).ToArray();
        frame = WriteBytes(frame, 0x24FD510, NativeBattleEffectArena.Clear().Write(0, retained), retained.Length);
        frame = InitializeBoneParticles64B610(frame);
        byte[] current = ReadBytes(frame, 0x24FD510, 60).Read(0, 60);
        for (int offset = 0; offset < current.Length; offset++)
        {
            Assert.Equal(offset % 20 < 4 ? (byte)0 : (byte)0xA7, current[offset]);
        }
        NativeBattleModulePoolTask task = Assert.Single(frame.Effect.Pools[1].Slots, task => task.Callback == 0x64B640);
        Assert.Equal((ushort)0, task.ReadWord(12));
    }

    [Theory]
    [InlineData(0x14000)]
    [InlineData(0x60000)]
    public void TextureReleaseConsumesTheImmediateCompletionByteBeforeReturning(int textureArenaOffset)
    {
        NativeBattleEffect187Frame frame = Frame();
        frame = frame with { State = frame.State.WriteDword(ArenaGlobal, CommonAddress) };
        (frame, uint address) = Spawn647900(frame, 0x649CC0);
        frame = Write(frame, address, Read(frame, address).WriteWord(12, 1));
        NativeBattleEffect187Inputs inputs = new(Colors: null!, ReadPackets: null!, ReadFlags: null!, ReadStep508500: null!, ReadView: null!, ReadProjection: null!, ReadCameraRoll: null!, ReadCameraPose: null!, ReadEyePadding: null!, ReadTargetPadding: null!, ReadModel: null!, ReadWorld: null!, ReadTargetCenter5020A0: null!, ReadBone502170: null!, ReadVibrationPlaying4A2900: null!, Execute: (current, operation) =>
        {
            NativeBattleEffect187QueueTextureRelease508630 queued = Assert.IsType<NativeBattleEffect187QueueTextureRelease508630>(operation);
            Assert.Equal(CommonAddress + (uint)textureArenaOffset, queued.SourceAddress);
            Assert.Equal(address + 14, queued.CompletionAddress);
            return WriteCompletionByte(current, queued.CompletionAddress, 1);
        });
        NativeBattleEffect187Step step = AdvanceTextureRelease649CC0(frame, address, textureArenaOffset, inputs);
        Assert.Equal(2, step.Result);
        Assert.Equal((ushort)2, Read(step.Frame, address).ReadWord(12));
        Assert.Equal((ushort)1, Read(step.Frame, address).ReadWord(14));
    }

    private static NativeBattleEffect187Frame Frame()
    {
        NativeBattleOriginalEffectState effect = new(Effect, 186, new(Effect, Entry, Initializer), new(OriginalOwner(0), 0, BattleModelTargets.From([OriginalOwner(3)]), new BattleActionHeaderReference(0), 0, 0), null);
        ImmutableArray<NativeBattleEffectTaskPool> pools = Pools.Select(shape => NativeBattleEffectTaskPool.Initialize(shape.Descriptor, shape.Bank, shape.Stride, shape.Capacity)).ToImmutableArray();
        return new(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear() }, effect with { Pools = pools }, NativeCrtRandomState.FromColdProcess(), NativeBattleEffect187State.FromColdProcess().DetachBank(0).DetachBank(1));
    }
}
