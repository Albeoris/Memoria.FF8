using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCinematicSessionPublicationTests
{
    [Theory]
    [InlineData(false, 24, false, false, false)]
    [InlineData(true, 104, false, false, false)]
    [InlineData(true, 52, true, false, false)]
    [InlineData(true, 104, false, true, false)]
    [InlineData(true, 52, true, true, false)]
    [InlineData(true, 0, false, true, true)]
    public void Actual_session_wrappers_publish_the_accepted_packet_prefix(bool grid, int expectedBytes, bool rejectLast, bool hosted, bool rejectProjection)
    {
        NativeBattleWaterExecutionFrame frame = WaterSchedulerFixture.Create().WriteTemporaryDword(0x14C, 0x1000);
        uint Address(int offset) => NativeBattleEffectNodeMemory.ArenaAddress + (uint)offset;
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2798A6C, Address(0x1000));
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x90, Address(0x2000));
        frame = WaterSchedulerFixture.CoreWord(frame, NativeBattleScriptedEffectMemory.Address + 0x38, 2);
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2797624, frame.TemporaryFrame.Address);
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x74, Address(rejectProjection ? frame.Arena.LogicalLength - 12 : 0x4000));
        frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x7C, 0);
        frame = WaterSchedulerFixture.SlotWord(frame, 0, 0x9C, ushort.MaxValue);
        byte[] matrix = new byte[32];
        for (int lane = 0; lane < 9; lane++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(matrix.AsSpan(lane * 2), lane % 4 == 0 ? (short)4096 : (short)0);
        }
        BinaryPrimitives.WriteInt32LittleEndian(matrix.AsSpan(28), 4096);
        frame = frame with { Core = frame.Core.Write(0x27979E8, matrix).Write(0x27971E4, new byte[6]) };
        NativeBattleCinematicResources resources = NativeBattleCinematicTextureMetadataTests.Resources();
        if (grid)
        {
            byte[] payload = new byte[12];
            short[] values = [-1, 22, 2, 1, -100, 1000];
            for (int index = 0; index < values.Length; index++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(payload.AsSpan(index * 2), values[index]);
            }
            frame = frame with { Arena = frame.Arena.Write(0x3000, payload) };
            frame = WaterSchedulerFixture.SlotDword(frame, 0, 0xB8, Address(0x3000));
            frame = WaterSchedulerFixture.SlotDword(frame, 0, 0xCC, 0x02030201);
            frame = WaterSchedulerFixture.SlotWord(frame, 0, 0x8C, 256);
            frame = WaterSchedulerFixture.SlotWord(frame, 0, 0x8E, 0x1000);
            frame = WaterSchedulerFixture.SlotWord(frame, 0, 0x90, 256);
            frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x98, resources.TextureProfile.PixelRectangleAddress);
            frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x9C, resources.TextureProfile.ClutRectangleAddress);
            frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0xA4, resources.TextureProfile.PixelSourceMapAddress);
        }
        else
        {
            byte[] points = new byte[36];
            BinaryPrimitives.WriteInt16LittleEndian(points.AsSpan(2), 2);
            for (int index = 0; index < 2; index++)
            {
                BinaryPrimitives.WriteInt16LittleEndian(points.AsSpan(8 + index * 16), 1000);
                BinaryPrimitives.WriteUInt32LittleEndian(points.AsSpan(12 + index * 16), 0x68030201);
            }
            frame = frame with { Arena = frame.Arena.Write(0x5000, points) };
            frame = WaterSchedulerFixture.SlotDword(frame, 0, 0xBC, Address(0x5000));
        }
        NativeBattlePrimitiveProcess process = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400().ApplyCommonWrite(0, Enumerable.Repeat((byte)0xA5, 128).ToImmutableArray(), Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 128).ToImmutableArray());
        int start = rejectLast ? process.CommonPacketWriteCapacity - expectedBytes : 0;
        if (rejectLast)
        {
            process = process with { ByteCursor = start };
            frame = WaterSchedulerFixture.CoreDword(frame, 0x2797690 + 0x7C, (uint)start);
        }
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with { Arena = frame.Arena, ScriptedEffects = frame.Core, PrimitiveProcess = process, ScriptedGraphics = NativeBattleScriptedGraphicsMemory.FromColdProcess().InitializeGeom56BAA0() };
        BattlePresentationProcess session = (BattlePresentationProcess)RuntimeHelpers.GetUninitializedObject(typeof(BattlePresentationProcess));
        PropertyInfo nativeMemory = typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeEffectMemory))!;
        nativeMemory.SetValue(session, memory);
        NativeBattleActionMatrix view = new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);
        typeof(BattlePresentationProcess).GetProperty(nameof(BattlePresentationProcess.NativeCamera))!.SetValue(session, NativeBattleCameraState.Initialize() with { Projection = new(view, 216, 160, 108) });
        NativeBattleOriginalEffectState effect = new(202, 201, new(202, 1, 0), null, null);
        NativeBattleGraphicsState graphics = new(new BattleActorModels([]), NativeBattleModelBoundary.FromRetainedMemory(null), 0, 0, Memoria.FF8.Tests.NativeBattleTypedFixture.OriginalEffects()) { PrimitiveFrame = NativeBattlePrimitiveFrame.Clear(), OriginalEffect = effect };
        using (NativeBattleTaskOperation operation = new(memory, effect))
        {
            using NativeBattleCommonPacketTransaction? common = hosted ? new(process) : null;
            using NativeBattleLogicalOrderingTransaction? ordering = hosted ? new(graphics.PrimitiveFrame!.Pending) : null;
            if (common is not null && ordering is not null)
            {
                // The live draw-slots pass supplies the owners that this wrapper must leave open.
                nativeMemory.SetValue(session, memory with { PrimitiveProcess = common.View });
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = ordering.View } };
            }
            string method = grid ? "DrawNativeCinematicGrid28" : "DrawNativeCinematicPointCloud27";
            object?[] args = grid ? [frame, 0x2000, resources, graphics, null] : [frame, 0x2000, graphics];
            MethodInfo draw = typeof(BattlePresentationProcess).GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!;
            if (rejectProjection)
            {
                TargetInvocationException error = Assert.Throws<TargetInvocationException>(() => draw.Invoke(session, args));
                Assert.Contains("leave its", Assert.IsType<NotSupportedException>(error.InnerException).Message);
                NativeBattleScriptedColorRegisters registers = Assert.IsType<NativeBattleScriptedColorRegisters>(session.Memory.ScriptedColorRegisters);
                Assert.NotNull(registers.NormalInput);
                Assert.NotNull(registers.Rgb[2]);
            }
            else if (rejectLast)
            {
                TargetInvocationException error = Assert.Throws<TargetInvocationException>(() => draw.Invoke(session, args));
                Assert.Contains("bounded aligned final allocation", Assert.IsType<InvalidDataException>(error.InnerException).Message);
            }
            else
            {
                var result = ((NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics))draw.Invoke(session, args)!;
                Assert.Equal(2, result.Graphics.PrimitiveFrame!.Pending.Packets.Length);
            }
            if (common is not null && ordering is not null)
            {
                Assert.Same(common, session.Memory.PrimitiveProcess!.CommonTransaction);
                NativeBattlePrimitiveProcess published = common.Freeze(session.Memory.PrimitiveProcess);
                nativeMemory.SetValue(session, session.Memory with { PrimitiveProcess = published });
                NativeBattleLogicalOrdering linked = ordering.Freeze();
                Assert.Equal(expectedBytes / 52, linked.Packets.Length);
                if (linked.Packets.Length != 0)
                {
                    Assert.Equal(start, linked.Packets[0].Reference.ByteOffset);
                }
            }
            Assert.Equal(start + expectedBytes, session.Memory.PrimitiveProcess!.ByteCursor);
            Assert.Null(session.Memory.PrimitiveProcess.CommonTransaction);
            NativeBattleEffectArenaTransaction.RequireCommittedForCapture(frame.Arena.Working);
            byte code = session.Memory.PrimitiveProcess.ReadCommonPacket(start + 3, 1)[0];
            if (rejectProjection)
            {
                Assert.Equal((byte)0xA5, code);
            }
            else
            {
                session.Memory.PrimitiveProcess.ApplyCommonWrite(start + 3, [9], [NativeBattleGfPacketByteState.Known]);
                Assert.NotEqual((byte)9, code);
            }
        }
        Assert.Equal(start + expectedBytes, session.Memory.PrimitiveProcess!.ByteCursor);
        Assert.NotEqual((byte)9, session.Memory.PrimitiveProcess.ReadCommonPacket(start + 3, 1)[0]);
    }

    [Theory]
    [InlineData((ushort)208, true)]
    [InlineData((ushort)211, true)]
    [InlineData((ushort)75, false)]
    public void Finished_capture_owner_does_not_claim_reused_common_addresses_on_the_next_poll(ushort effectId, bool clearsLedger)
    {
        NativeBattlePrimitiveReference reusedAddress = new("off_B6D070", 0, 52);
        NativeBattleOriginalEffectState selected = new(effectId, effectId - 1, new(effectId, 1, 0), null, 0) { PresentationPackets = [reusedAddress] };
        NativeBattleOriginalEffectState coldSelected = System.Text.Json.JsonSerializer.Deserialize<NativeBattleOriginalEffectState>(System.Text.Json.JsonSerializer.Serialize(selected))!;
        NativeBattleEffectMemory memory = NativeBattleEffectMemory.FromColdProcess() with { ReturnedTaskPointer1D96AAC = 0, DetachedReturnedTask = null };
        NativeBattleGraphicsState graphics = new(new BattleActorModels([]), NativeBattleModelBoundary.FromRetainedMemory(null), 28, 329, Memoria.FF8.Tests.NativeBattleTypedFixture.OriginalEffects()) { OriginalEffect = selected, PrimitiveFrame = NativeBattlePrimitiveFrame.Clear() };
        BattlePresentationProcess session = (BattlePresentationProcess)RuntimeHelpers.GetUninitializedObject(typeof(BattlePresentationProcess));
        typeof(BattlePresentationProcess).GetField("nativeEffectMemory", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(session, memory);
        MethodInfo poll = typeof(BattlePresentationProcess).GetMethod("AdvanceNativeOriginalEffect", BindingFlags.NonPublic | BindingFlags.Instance)!;
        NativeBattleGraphicsState direct = (NativeBattleGraphicsState)poll.Invoke(session, [graphics])!;
        NativeBattleGraphicsState cold = (NativeBattleGraphicsState)poll.Invoke(session, [graphics with { OriginalEffect = coldSelected }])!;
        Assert.Same(memory, session.Memory);
        Assert.Equal(NativeBattleTestSnapshots.Json(graphics), NativeBattleTestSnapshots.Json(direct));
        Assert.Equal(NativeBattleTestSnapshots.Json(direct), NativeBattleTestSnapshots.Json(cold));
        Assert.Contains(reusedAddress, selected.PresentationPackets);
        Assert.Empty(cold.OriginalEffect!.PresentationPackets);
        if (clearsLedger)
        {
            Assert.DoesNotContain(reusedAddress, direct.OriginalEffect!.PresentationPackets);
            Assert.Equal(cold.OriginalEffect.PresentationPackets, direct.OriginalEffect.PresentationPackets);
        }
        else
        {
            Assert.Same(selected, direct.OriginalEffect);
            Assert.Contains(reusedAddress, direct.OriginalEffect!.PresentationPackets);
        }
    }

}
