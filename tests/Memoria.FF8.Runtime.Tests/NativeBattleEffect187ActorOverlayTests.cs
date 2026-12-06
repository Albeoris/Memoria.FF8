using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect187Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect187Profile;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEffect187ActorOverlayTests
{
    [Fact]
    public void ClippedBodyBatchKeepsPhysicalLinksAndOverlappingRejectedStores()
    {
        NativeBattlePrimitiveProcess cold = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400();
        int start = cold.CommonPacketNominalCapacity - 32;
        NativeBattlePrimitiveProcess process = cold with { ByteCursor = start };
        NativeBattleGfPacketByteState[] rejectedMask = Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 40).ToArray();
        rejectedMask[33] = NativeBattleGfPacketByteState.Unknown;
        byte[] rejectedData = new byte[40];
        rejectedData[4] = 0x7F;
        rejectedData[34] = 0x53;
        NativeBattleGfGeometryAttempt rejected = new(32, rejectedData.ToImmutableArray(), rejectedMask.ToImmutableArray(), null);
        NativeBattleGfGeometryAttempt first = Triangle(0, 0x24ABCDEF);
        NativeBattleGfGeometryAttempt second = Triangle(32, 0x24561234);
        second = second with { WriteMask = second.WriteMask.SetItem(4, NativeBattleGfPacketByteState.Untouched) };
        NativeBattleGfGeometryBatch batch = new([first, rejected, second], 64);

        NativeBattleCommonPacketWrite scalar = new(process, NativeBattleLogicalOrdering.Clear());
        foreach (NativeBattleGfGeometryAttempt attempt in batch.Attempts)
        {
            scalar = NativeBattleCommonPacketDelivery.Deliver(scalar.Process, scalar.Ordering, new([attempt with { ByteOffsetRelative = 0 }], attempt.Primitive is null ? 0 : attempt.PacketLength));
        }
        NativeBattleCommonPacketWrite combined = NativeBattleCommonPacketDelivery.Deliver(process, NativeBattleLogicalOrdering.Clear(), batch);

        Assert.Equal(start + 64, combined.Process.ByteCursor);
        Assert.Equal(0x2456127Fu, combined.Ordering.Packets.Last().Words[1]);
        Assert.Equal(NativeBattleTestSnapshots.Json(scalar.Ordering), NativeBattleTestSnapshots.Json(combined.Ordering));
        (byte[] bytes, bool[] known) = combined.Process.ReadCommonPacketSnapshot(start, 72);
        (byte[] scalarBytes, bool[] scalarKnown) = scalar.Process.ReadCommonPacketSnapshot(start, 72);
        Assert.Equal(scalarBytes, bytes);
        Assert.Equal(scalarKnown, known);
        Assert.False(known[65]);
        Assert.Equal(0x53, bytes[66]);

        static NativeBattleGfGeometryAttempt Triangle(int offset, uint color)
        {
            ImmutableArray<uint> words = [0x07000000u, color, 0u, 0u, 0u, 0u, 0u, 0u];
            byte[] data = new byte[32];
            for (int index = 0; index < words.Length; index++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(index * 4), words[index]);
            }
            return new(offset, data.ToImmutableArray(), Enumerable.Repeat(NativeBattleGfPacketByteState.Known, data.Length).ToImmutableArray(), new(17, words, []));
        }
    }

    [Fact]
    public void PausedWarmupPublishesOnlyTheNativeByteFlagAndKeepsItsClock()
    {
        NativeBattleEffect187Frame frame = Frame(29);
        List<NativeBattleEffect187Operation> operations = [];
        NativeBattleEffect187Step step = AdvanceActorOverlay648AF0(frame, ChildBank, Inputs(operations, 0x201));
        NativeBattleEffect187WriteModelBytes write = Assert.IsType<NativeBattleEffect187WriteModelBytes>(Assert.Single(operations));
        Assert.Equal(0, write.Offset);
        Assert.Equal(1, write.Length);
        Assert.Equal((byte)10, write.Data.Read(0, 1)[0]);
        Assert.Equal((ushort)29, Read(step.Frame, ChildBank).ReadWord(12));
        Assert.Equal((ushort)10, Read(step.Frame, ChildBank).ReadWord(0x1C));
    }

    [Fact]
    public void PlaneOffsetUsesTheTargetWorldTimesTheActualPlaneRotation()
    {
        NativeBattleEffect187Frame frame = Frame(30);
        frame = Write(frame, ChildBank, Read(frame, ChildBank).WriteWord(0x18, 1024));
        List<NativeBattleEffect187Operation> operations = [];
        NativeBattleEffect187Step step = AdvanceActorOverlay648AF0(frame, ChildBank, Inputs(operations, 0));
        NativeBattleEffect187DrawBody464 body = Assert.Single(operations.OfType<NativeBattleEffect187DrawBody464>());
        NativeBattleActionMatrix offset = body.OffsetWorld.ReadMatrix();
        Assert.Equal(0, offset.X);
        Assert.Equal(10, offset.Y);
        Assert.Equal(0, offset.Z);
        Assert.Equal((ushort)22, Read(step.Frame, ChildBank).ReadWord(0x1C));
        Assert.Equal((ushort)4, Read(step.Frame, ChildBank).ReadWord(0x1E));
        Assert.Equal(NativeBattleTemporaryMemory.Address, BinaryPrimitives.ReadUInt32LittleEndian(step.Frame.Staging!.Read(NativeBattleTemporaryMemory.Cursor, 4)));
    }

    [Theory]
    [InlineData(80, 0)]
    [InlineData(81, 2)]
    public void FinalCallbacksAdvanceWithoutDrawingAndRetainMinimumVelocity(int age, int result)
    {
        NativeBattleEffect187Frame frame = Frame(age);
        frame = Write(frame, ChildBank, Read(frame, ChildBank).WriteWord(0x1E, 1));
        List<NativeBattleEffect187Operation> operations = [];
        NativeBattleEffect187Step step = AdvanceActorOverlay648AF0(frame, ChildBank, Inputs(operations, 0));
        Assert.Empty(operations);
        Assert.Equal(result, step.Result);
        Assert.Equal((ushort)11, Read(step.Frame, ChildBank).ReadWord(0x1C));
        Assert.Equal((ushort)2, Read(step.Frame, ChildBank).ReadWord(0x1E));
    }

    private static NativeBattleEffect187Inputs Inputs(List<NativeBattleEffect187Operation> operations, uint flags) => new(Colors: null!, ReadPackets: null!, ReadFlags: _ => flags, ReadStep508500: null!, ReadView: null!, ReadProjection: null!, ReadCameraRoll: null!, ReadCameraPose: null!, ReadEyePadding: null!, ReadTargetPadding: null!, ReadModel: (_, actor) => new(2), ReadWorld: (_, _) => NativeBattlePackedMatrix32.FromMatrix(NativeBattleGfMatrices.Euler56CE30(new(0, 0, 0)), null), ReadTargetCenter5020A0: null!, ReadBone502170: null!, ReadVibrationPlaying4A2900: null!, Execute: (frame, operation) =>
    {
        operations.Add(operation);
        return frame;
    });

    private static NativeBattleEffect187Frame Frame(int age)
    {
        NativeBattleEffectTaskPool root = NativeBattleEffectTaskPool.Initialize(RootDescriptor, RootBank, 16, 2);
        NativeBattleEffectTaskPool children = NativeBattleEffectTaskPool.Initialize(ChildDescriptor, ChildBank, 36, 100);
        (children, int slot) = children.Append(0x648AF0);
        BattleModelOwner target = OriginalOwner(3);
        NativeBattleModulePoolTask task = children.Slots[slot].WriteWord(12, checked((ushort)age)).WriteWord(0x10, 0).WriteWord(0x12, 0).WriteWord(0x14, 0).WriteWord(0x18, 0).WriteWord(0x1C, 10).WriteWord(0x1E, 4);
        task.WriteExecutionReference(14, 2, new BattleExecutionReference.Model(target), OriginalAliases.EncodeOperand(target, 2));
        children = children.WriteSlot(slot, task);
        NativeBattleOriginalEffectState effect = new(Effect, 186, new(Effect, Entry, Initializer), new(OriginalOwner(0), 0, BattleModelTargets.From([OriginalOwner(3)]), new BattleActionHeaderReference(0), 0, 0), RootDescriptor) { Pools = [root, children] };
        return new(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear() }, effect, NativeCrtRandomState.FromColdProcess(), NativeBattleEffect187State.FromColdProcess().DetachBank(0).DetachBank(1)) { Staging = NativeBattleTemporaryMemory.Reset5082F0(NativeBattleFileStaging.Unknown()) };
    }
}
