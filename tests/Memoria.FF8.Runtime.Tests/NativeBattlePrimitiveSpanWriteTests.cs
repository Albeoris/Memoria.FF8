using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattlePrimitiveSpanWriteTests
{
    [Fact]
    public void RepeatedPrimitiveWritesReuseThePrivateTransactionWithoutMaterializingStoreObjects()
    {
        NativeBattlePrimitiveProcess source = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400();
        NativeBattleGeometryPrimitive primitive = new(0, [0x03020100u, 0x07060504u], []) { PhysicalWriteMask = Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 8).ToImmutableArray() };
        using NativeBattleCommonPacketTransaction transaction = new(source);
        NativeBattlePrimitiveProcess current = transaction.View;
        for (int index = 0; index < 32; index++)
        {
            current = NativeBattleCommonPacketArena.StorePrimitive(current, 16, primitive, true);
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 10000; index++)
        {
            current = NativeBattleCommonPacketArena.StorePrimitive(current, 16, primitive, true);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        TestContext.Current.TestOutputHelper?.WriteLine($"Repeated private packet writes allocated {allocated} bytes across 10000 writes.");
        Assert.True(allocated < 128 * 1024, $"Repeated private packet writes allocated {allocated} bytes.");
        (byte[] bytes, bool[] known) = current.ReadCommonPacketSnapshot(16, 8);
        Assert.Equal(new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 }, bytes);
        Assert.Equal(new[] { false, false, false, true, true, true, true, true }, known);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TransactionalPrimitiveWritesMatchOrderedStoresAcrossThePhysicalBankBoundary(bool linked)
    {
        int offset = 114684;
        NativeBattlePrimitiveProcess preserved = NativeBattleStorageSnapshots.Capture(NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400().ApplyCommonWrite(offset, Enumerable.Repeat((byte)0xA5, 16).ToImmutableArray(), Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 16).ToImmutableArray()));
        NativeBattlePrimitiveProcess source = NativeBattleStorageSnapshots.Restore(preserved);
        NativeBattleGeometryPrimitive primitive = new(0, [0x03020100u, 0x07060504u], []) { PhysicalWriteMask = [NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Untouched, NativeBattleGfPacketByteState.Unknown, NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Untouched, NativeBattleGfPacketByteState.Unknown, NativeBattleGfPacketByteState.Known] };
        NativeBattlePrimitiveProcess expected = NativeBattleStorageSnapshots.Restore(preserved).ApplyCommonWrites(NativeBattleCommonPacketArena.PrimitiveStores(offset, primitive, linked));
        using NativeBattleCommonPacketTransaction transaction = new(source);
        NativeBattlePrimitiveProcess actual = NativeBattleCommonPacketArena.StorePrimitive(transaction.View, offset, primitive, linked);
        (byte[] expectedBytes, bool[] expectedKnown) = expected.ReadCommonPacketSnapshot(offset, 16);
        (byte[] actualBytes, bool[] actualKnown) = actual.ReadCommonPacketSnapshot(offset, 16);
        Assert.Equal(expectedBytes, actualBytes);
        Assert.Equal(expectedKnown, actualKnown);
        NativeBattlePrimitiveProcess published = NativeBattleStorageSnapshots.Capture(transaction.Freeze(actual));
        NativeBattleCommonPacketArena.StorePrimitive(actual, offset, primitive with { Words = [0xFFFFFFFF, 0xFFFFFFFF] }, linked);
        Assert.Equal(expectedBytes, NativeBattleStorageSnapshots.Restore(published).ReadCommonPacketSnapshot(offset, 16).Bytes);
        Assert.Equal(Enumerable.Repeat((byte)0xA5, 16), NativeBattleStorageSnapshots.Restore(preserved).ReadCommonPacket(offset, 16));
    }
    [Theory]
    [InlineData(300, false)]
    [InlineData(300, true)]
    [InlineData(NativeBattlePrimitiveOrdering.ProxyCapacity + 1, false)]
    public void CompleteSubmissionMatchesScalarOrderingLinksMasksAndUnlinkedTail(int count, bool raw)
    {
        const int offset = 114684;
        NativeBattlePrimitiveProcess original = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400() with { ByteCursor = offset };
        NativeBattlePrimitiveProcess preserved = NativeBattleStorageSnapshots.Capture(original.ApplyCommonWrite(offset, Enumerable.Repeat((byte)0xA5, count * 4).ToImmutableArray(), Enumerable.Repeat(NativeBattleGfPacketByteState.Known, count * 4).ToImmutableArray()));
        ImmutableArray<NativeBattleGeometryPrimitive> primitives = Enumerable.Range(0, count).Select(index => new NativeBattleGeometryPrimitive(index % 7 + 20, [0x00020100u], []) { PhysicalWriteMask = index % 3 == 0 ? null : [NativeBattleGfPacketByteState.Known, NativeBattleGfPacketByteState.Untouched, NativeBattleGfPacketByteState.Unknown, NativeBattleGfPacketByteState.Known] }).ToImmutableArray();
        NativeBattleModelPrimitiveBatch batch = primitives;
        if (raw)
        {
            NativeBattleModelPrimitiveBatch.Builder builder = new();
            int emission = builder.BeginEmission(new("probe", null, null, default, false, false));
            foreach (NativeBattleGeometryPrimitive primitive in primitives)
            {
                builder.AddRaw(primitive.Bucket, primitive.Words.AsSpan(), [], [], primitive.PhysicalWriteMask ?? Enumerable.Repeat(NativeBattleGfPacketByteState.Unknown, 4).ToImmutableArray(), default, emission);
            }
            batch = builder.Freeze();
        }
        BattlePresentationProcess scalar = Presentation(NativeBattleStorageSnapshots.Restore(preserved));
        NativeBattleGraphicsState expected = SubmitBatch(scalar, batch);
        NativeBattlePrimitiveProcess source = NativeBattleStorageSnapshots.Restore(preserved);
        using NativeBattleCommonPacketTransaction transaction = new(source);
        BattlePresentationProcess borrowed = Presentation(transaction.View);
        NativeBattleGraphicsState actual = SubmitBatch(borrowed, batch);
        NativeBattlePrimitiveProcess published = NativeBattleStorageSnapshots.Capture(transaction.Freeze(borrowed.Memory.PrimitiveProcess!));
        (byte[] expectedBytes, bool[] expectedKnown) = scalar.Memory.PrimitiveProcess!.ReadCommonPacketSnapshot(offset, count * 4);
        (byte[] actualBytes, bool[] actualKnown) = NativeBattleStorageSnapshots.Restore(published).ReadCommonPacketSnapshot(offset, count * 4);
        Assert.Equal(expectedBytes, actualBytes);
        Assert.Equal(expectedKnown, actualKnown);
        Assert.Equal(scalar.Memory.PrimitiveProcess.ByteCursor, borrowed.Memory.PrimitiveProcess!.ByteCursor);
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(expected.PrimitiveFrame!.Pending)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(actual.PrimitiveFrame!.Pending)));
        Assert.Equal(Math.Min(count, NativeBattlePrimitiveOrdering.ProxyCapacity), actual.PrimitiveFrame.Pending.ProxyCursor);
        NativeBattleCommonPacketArena.StorePrimitive(borrowed.Memory.PrimitiveProcess, offset, primitives[0] with { Words = [0xFFFFFFFF] }, false);
        Assert.Equal(actualBytes, NativeBattleStorageSnapshots.Restore(published).ReadCommonPacketSnapshot(offset, count * 4).Bytes);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ARejectedLaterPrimitiveCannotPublishAPartialCommonWrite(int invalid)
    {
        NativeBattlePrimitiveProcess source = NativeBattlePrimitiveProcess.FromColdProcess().Initialize500400();
        int offset = invalid >= 2 ? source.CommonPacketWriteCapacity - 4 : 16;
        source = source with { ByteCursor = offset };
        source = source.ApplyCommonWrite(offset, [0xA5, 0xA5, 0xA5, 0xA5], Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 4).ToImmutableArray());
        using NativeBattleCommonPacketTransaction transaction = new(source);
        BattlePresentationProcess presentation = Presentation(transaction.View);
        NativeBattleGeometryPrimitive first = new(20, [0x00020100u], []) { PhysicalWriteMask = Enumerable.Repeat(NativeBattleGfPacketByteState.Known, 4).ToImmutableArray() };
        NativeBattleGeometryPrimitive second = invalid switch
        {
            0 => first with { PhysicalWriteMask = [NativeBattleGfPacketByteState.Known] },
            1 => first with { Bucket = -1 },
            3 => first with { Words = [], PhysicalWriteMask = null },
            _ => first
        };
        byte[] before = presentation.Memory.PrimitiveProcess!.ReadCommonPacket(offset, 4);
        Exception? error = Record.Exception(() => Submit(presentation, [first, second]));
        Assert.NotNull(error);
        Assert.IsType<TargetInvocationException>(error);
        Assert.Equal(before, presentation.Memory.PrimitiveProcess.ReadCommonPacket(offset, 4));
        Assert.Equal(offset, presentation.Memory.PrimitiveProcess.ByteCursor);
        Assert.Equal(0, presentation.Graphics.PrimitiveFrame!.Pending.ProxyCursor);
    }

    private static BattlePresentationProcess Presentation(NativeBattlePrimitiveProcess process)
    {
        NativeBattleEffectPresentationInputs inputs = NativeBattleHostedPresentationInitializationTests.Inputs(0, 3, NativeBattleScriptedEffectMemory.FromColdProcess(), 1, hosted: false);
        BattlePresentationProcess presentation = BattlePresentationProcess.CreateEffectPresentation(inputs);
        typeof(BattlePresentationProcess).GetField("nativeEffectMemory", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(presentation, presentation.Memory with { PrimitiveProcess = process });
        return presentation;
    }

    private static NativeBattleGraphicsState Submit(BattlePresentationProcess presentation, ImmutableArray<NativeBattleGeometryPrimitive> primitives)
    {
        return SubmitBatch(presentation, primitives);
    }

    private static NativeBattleGraphicsState SubmitBatch(BattlePresentationProcess presentation, NativeBattleModelPrimitiveBatch batch)
    {
        MethodInfo method = typeof(BattlePresentationProcess).GetMethod("AppendNativePrimitiveBatch", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (NativeBattleGraphicsState)method.Invoke(presentation, [presentation.Graphics, batch, null, null])!;
    }

}
