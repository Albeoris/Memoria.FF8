using static Memoria.FF8.Tests.NativeBattleTypedFixture;
using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleDuel274HierarchyTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(4096, 4096)]
    public void NativeSkipGuardsDoNotReadSourceContextOrProjection(short scale, short fade)
    {
        NativeBattleGfAnimationNode node = Node(scale, fade, 0, 0);
        NativeBattleDuel274Frame frame = Frame();
        NativeBattleDuel274HierarchyStep step = NativeBattleDuel274Hierarchy.Draw68A400(frame, null!, null!, node, null!, null!, null!);
        Assert.Same(frame, step.Frame);
        Assert.Empty(step.Batch.Attempts);
    }

    [Fact]
    public void AnimationWorkspaceReadsTheCurrentBoundedResourceAtItsRetainedAddress()
    {
        const uint source = 0x10EA030;
        const uint address = NativeBattleEffectNodeMemory.ArenaAddress + 116;
        const int offset = (int)(source - NativeBattleDuel274Resources.Address);
        byte[] image = new byte[NativeBattleDuel274Resources.EndAddress - NativeBattleDuel274Resources.Address];
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 4), 12);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(offset + 16), 3);
        NativeBattleDuel274Resources resources = new(image.ToImmutableArray(), []);
        NativeBattleDuel274Frame frame = NativeBattleDuel274Workspaces.Initialize7016B0(Frame(), resources, address, source, 332);
        Assert.Equal(source, frame.Memory.Arena!.ReadUInt32(116));
        Advance(resources);
        Assert.Equal(1, frame.Memory.Arena.ReadInt32(120));

        NativeBattleDuel274Resources ended = resources with { StaticData = resources.StaticData.SetItem(offset + 16, (byte)1) };
        Advance(ended);
        Assert.Equal(1, frame.Memory.Arena.ReadInt32(120));
        long before = GC.GetAllocatedBytesForCurrentThread();
        Advance(resources);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(2, frame.Memory.Arena.ReadInt32(120));
        Assert.True(allocated < 65536, $"Advancing an empty Duel hierarchy allocated {allocated} bytes.");

        void Advance(NativeBattleDuel274Resources current)
        {
            frame = NativeBattleDuel274Workspaces.Advance701970(frame, current, address, null!, null!, null!, (_, _) => throw new InvalidOperationException("The empty animation must not draw."));
        }
    }

    [Theory]
    [InlineData(0, 32, 60)]
    [InlineData(1, 32, 52)]
    [InlineData(2, 36, 40)]
    public void MeshViewsRetainRelativeGroupCursorsWithoutCopyingTheRemainingCatalog(short mode, uint cursorOffset, uint expected)
    {
        NativeBattleDuel274Resources resources = Resources();
        NativeBattleGfAnimationSource source = resources.Hierarchy(NativeBattleDuel274Resources.Address + 0x80);
        NativeBattleDuel274HierarchyContext context = new(Identity(), null, 0, mode, 0, null);
        NativeBattleGfAnimationNode node = Node(4096, 0, 1, 0);
        NativeBattleDuel274Frame frame = NativeBattleDuel274Hierarchy.Draw68A400(Frame(), resources, source, node, context, null!, null!).Frame;
        long before = GC.GetAllocatedBytesForCurrentThread();
        NativeBattleDuel274HierarchyStep result = NativeBattleDuel274Hierarchy.Draw68A400(frame, resources, source, node, context, null!, null!);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Empty(result.Batch.Attempts);
        Assert.Equal(NativeBattleDuel274Resources.Address + 0x100 + expected, result.Frame.Staging.ReadUInt32(NativeBattleTemporaryMemory.Address + cursorOffset));
        Assert.Equal(NativeBattleTemporaryMemory.Address, result.Frame.Staging.ReadUInt32(NativeBattleTemporaryMemory.Cursor));
        Assert.True(allocated < 65536, $"Duel draw mode {mode} allocated {allocated} bytes for an empty mesh.");
    }

    [Fact]
    public void IntermediateShapePublishesOnlyActualXyzAndRetainsDestinationPadding()
    {
        NativeBattleDuel274Resources resources = Resources();
        NativeBattleEffectArena arena = NativeBattleEffectArena.Clear().Write(116, Enumerable.Repeat((byte)0x77, 8).ToArray());
        NativeBattleDuel274Frame frame = Frame() with { Memory = Frame().Memory with { Arena = arena } };
        NativeBattleDuel274HierarchyContext context = new(Identity(), null, null, 1, null, NativeBattleEffectNodeMemory.ArenaAddress + 116);
        NativeBattleDuel274HierarchyStep step = NativeBattleDuel274Hierarchy.Draw68A400(frame, resources, resources.Hierarchy(NativeBattleDuel274Resources.Address + 0x80), Node(4096, 0, 1, 2048), context, null!, null!);
        byte[] stored = step.Frame.Memory.Arena!.Read(116, 8);
        Assert.Equal(new short[] { 20, 30, 40 }, Enumerable.Range(0, 3).Select(index => BinaryPrimitives.ReadInt16LittleEndian(stored.AsSpan(index * 2))));
        Assert.Equal(new byte[] { 0x77, 0x77 }, stored.AsSpan(6, 2).ToArray());
        Assert.Empty(step.Batch.Attempts);
        Assert.Throws<NotSupportedException>(() => NativeBattleDuel274Hierarchy.Draw68A400(frame, resources, resources.Hierarchy(NativeBattleDuel274Resources.Address + 0x80), Node(4096, 0, 1, 2048), context with { MorphAddress = null }, null!, null!));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4096)]
    public void EndpointShapesDoNotConsumeUnwrittenMorphOrModeOneContextFields(short ratio)
    {
        NativeBattleDuel274Resources resources = Resources();
        NativeBattleDuel274HierarchyStep step = NativeBattleDuel274Hierarchy.Draw68A400(Frame(), resources, resources.Hierarchy(NativeBattleDuel274Resources.Address + 0x80), Node(4096, 0, 1, ratio), new(Identity(), null, null, 1, null, null), null!, null!);
        Assert.Empty(step.Batch.Attempts);
    }

    private static NativeBattleActionMatrix Identity() => new([4096, 0, 0, 0, 4096, 0, 0, 0, 4096], 0, 0, 0, 4096);

    private static NativeBattleDuel274Frame Frame() => new(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear() }, new(274, 273, new(274, 0x6897E0, 0x6897F0), new(OriginalOwner(0), 0, BattleModelTargets.From([OriginalOwner(3)]), new BattleActionHeaderReference(0), 0, 0), 0), NativeBattleTemporaryMemory.Reset5082F0(NativeBattleFileStaging.Unknown()), new(1));

    private static NativeBattleGfAnimationNode Node(short scale, short fade, short secondShape, short ratio)
    {
        byte[] data = new byte[44];
        for (int offset = 24; offset <= 28; offset += 2)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(offset), scale);
        }
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(36), fade);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(38), ratio);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(42), secondShape);
        return new(0, 0, data.ToImmutableArray());
    }

    private static NativeBattleDuel274Resources Resources()
    {
        byte[] data = new byte[checked((int)(NativeBattleDuel274Resources.EndAddress - NativeBattleDuel274Resources.Address))];
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(0x88), 0x80);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x100), 28);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0x104), 1);
        for (int component = 0; component < 3; component++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x10C + component * 2), (short)(10 + component * 10));
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(0x114 + component * 2), (short)(30 + component * 10));
        }
        return new(data.ToImmutableArray(), []);
    }
}
