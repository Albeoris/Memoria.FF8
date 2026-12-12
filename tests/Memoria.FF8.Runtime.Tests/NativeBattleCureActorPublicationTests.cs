using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCureActorPublicationTests
{
    private delegate NativeBattleGraphicsState SubmitPrimitive(BattlePresentationProcess owner, NativeBattleGraphicsState graphics, NativeBattleModelPrimitiveBatch primitives, int? moduleDraw, string? textureSourceOwner);
    private delegate void SubmitActor(BattlePresentationProcess owner, ref NativeBattleGraphicsState graphics, ref NativeBattleCureFrame current, NativeBattleCureActorPacketBatch batch);
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo MemoryField = typeof(BattlePresentationProcess).GetField("nativeEffectMemory", PrivateInstance)!;
    private static readonly SubmitPrimitive Primitive = typeof(BattlePresentationProcess).GetMethod("AppendNativePrimitiveBatch", PrivateInstance)!.CreateDelegate<SubmitPrimitive>();
    private static readonly SubmitActor? Actor = typeof(BattlePresentationProcess).GetMethod("AppendNativeCureActorBatch", PrivateInstance)?.CreateDelegate<SubmitActor>();
    private static readonly ImmutableArray<byte> WordLengths = new byte[256].ToImmutableArray().SetItem(0x28, 5);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedActorDrawMatchesScalarSubmissionAndBorrowedCommonOwner(bool borrowed)
    {
        Assert.Equal(Execute(Batch(24), false, borrowed), Execute(Batch(24), true, borrowed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void MalformedLaterPacketPreservesTheSameSuccessfulPrefix(int malformed)
    {
        NativeBattleCureActorPacketBatch batch = Batch(3);
        NativeBattleCureAllocatedPrimitive row = batch.Primitives[4];
        row = malformed switch
        {
            0 => row with { Primitive = row.Primitive with { PhysicalWriteMask = [NativeBattleGfPacketByteState.Known] } },
            1 => row with { Primitive = row.Primitive with { Bucket = -1 } },
            _ => row with { Bank = NativeBattleCurePacketBank.EffectPrimary, Primitive = row.Primitive with { Words = row.Primitive.Words.SetItem(1, 0xFF010203) } }
        };
        batch = batch with { Primitives = batch.Primitives.SetItem(4, row) };
        string expected = Execute(batch, false, false);
        Assert.DoesNotContain("\"Exception\":null", expected);
        Assert.Equal(expected, Execute(batch, true, false));
        Assert.Equal(Execute(batch, false, true), Execute(batch, true, true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyDrawDoesNotRequireAPrimitiveFrame(bool noProcess)
    {
        NativeBattleCureActorPacketBatch batch = new([], 0, 0);
        Assert.Equal(Execute(batch, false, false, noProcess, true), Execute(batch, true, false, noProcess, true));
    }

    [Fact]
    public void EffectOnlyDrawDoesNotRequireAProcessBank()
    {
        NativeBattleCureActorPacketBatch batch = Batch(4);
        batch = batch with { Primitives = [.. batch.Primitives.Where(row => row.Bank == NativeBattleCurePacketBank.EffectPrimary)] };
        Assert.Equal(Execute(batch, false, false, true), Execute(batch, true, false, true));
    }

    [Fact]
    public void RetainedAndRestoredConsumersSurviveLaterOverlappingDraws()
    {
        BattlePresentationProcess owner = Presentation();
        NativeBattleGraphicsState graphics = owner.Graphics;
        NativeBattleCureFrame current = new(owner.Memory, graphics.OriginalEffect!, new(0, 0, null, null));
        ApplyActor(owner, ref graphics, ref current, Batch(8));
        NativeBattleEffectMemory heldMemory = NativeBattleStorageSnapshots.Capture(owner.Memory);
        NativeBattleLogicalOrdering heldOrdering = NativeBattleStorageSnapshots.Capture(graphics.PrimitiveFrame!.Pending);
        NativeBattleGraphicsState heldGraphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame with { Pending = heldOrdering } };
        string held = Surface(heldMemory, heldGraphics, current.State);
        ImmutableArray<NativeBattleLogicalCommand> firstConsumer = heldOrdering.Traverse(WordLengths);
        string commands = JsonSerializer.Serialize(firstConsumer);
        MemoryField.SetValue(owner, owner.Memory with { PrimitiveProcess = owner.Memory.PrimitiveProcess! with { ByteCursor = 0 } });
        current = current with { State = current.State with { PrimaryDrawCursor = 0 } };
        ApplyActor(owner, ref graphics, ref current, Batch(8, 0x00223344));
        graphics.PrimitiveFrame!.Pending.ResetAfterDraw45D080();
        Assert.Equal(held, Surface(heldMemory, heldGraphics, new(0, 8 * 24, null, null)));
        Assert.Equal(commands, JsonSerializer.Serialize(firstConsumer));
        NativeBattleEffectMemory restoredMemory = NativeBattleStorageSnapshots.Restore(heldMemory);
        NativeBattleLogicalOrdering restoredOrdering = NativeBattleStorageSnapshots.Restore(heldOrdering);
        NativeBattleGraphicsState restoredGraphics = heldGraphics with { PrimitiveFrame = heldGraphics.PrimitiveFrame! with { Pending = restoredOrdering } };
        Assert.Equal(held, Surface(restoredMemory, restoredGraphics, new(0, 8 * 24, null, null)));
        Assert.Equal(commands, JsonSerializer.Serialize(restoredOrdering.Traverse(WordLengths)));
    }

    [Fact]
    public void ActorOwnedPublicationAvoidsPerPacketWrapperCopies()
    {
        NativeBattleCureActorPacketBatch batch = Batch(128);
        long scalar = Measure(batch, false);
        long actor = Measure(batch, true);
        TestContext.Current.TestOutputHelper?.WriteLine($"Scalar {scalar} bytes; actor publication {actor} bytes.");
        Assert.True(actor < scalar * 0.9, $"Actor publication allocated {actor} bytes versus {scalar} scalar bytes.");
    }

    private static long Measure(NativeBattleCureActorPacketBatch batch, bool actor)
    {
        long result = 0;
        for (int iteration = 0; iteration < 28; iteration++)
        {
            BattlePresentationProcess owner = Presentation();
            NativeBattleGraphicsState graphics = owner.Graphics;
            NativeBattleCureFrame current = new(owner.Memory, graphics.OriginalEffect!, new(0, 0, null, null));
            long before = GC.GetAllocatedBytesForCurrentThread();
            if (actor)
            {
                ApplyActor(owner, ref graphics, ref current, batch);
            }
            else
            {
                ApplyScalar(owner, ref graphics, ref current, batch);
            }
            if (iteration >= 8)
            {
                result += GC.GetAllocatedBytesForCurrentThread() - before;
            }
        }
        return result;
    }

    private static string Execute(NativeBattleCureActorPacketBatch batch, bool actor, bool borrowed, bool noProcess = false, bool noFrame = false)
    {
        BattlePresentationProcess owner = Presentation();
        NativeBattleGraphicsState graphics = noFrame ? owner.Graphics with { PrimitiveFrame = null } : owner.Graphics;
        if (noProcess)
        {
            MemoryField.SetValue(owner, owner.Memory with { PrimitiveProcess = null });
        }
        using NativeBattleCommonPacketTransaction? common = borrowed ? new(owner.Memory.PrimitiveProcess!) : null;
        if (common is not null)
        {
            MemoryField.SetValue(owner, owner.Memory with { PrimitiveProcess = common.View });
        }
        NativeBattleCureFrame current = new(owner.Memory, graphics.OriginalEffect!, new(0, 0, null, null));
        Exception? error = Record.Exception(() =>
        {
            if (actor)
            {
                ApplyActor(owner, ref graphics, ref current, batch);
            }
            else
            {
                ApplyScalar(owner, ref graphics, ref current, batch);
            }
        });
        if (common is not null)
        {
            MemoryField.SetValue(owner, owner.Memory with { PrimitiveProcess = common.Freeze(owner.Memory.PrimitiveProcess!) });
        }
        return JsonSerializer.Serialize(new { Exception = error is null ? null : new { Type = error.GetType().FullName, error.Message }, State = Surface(owner.Memory, graphics, current.State) });
    }

    private static string Surface(NativeBattleEffectMemory memory, NativeBattleGraphicsState graphics, NativeBattleCureState state)
    {
        var common = memory.PrimitiveProcess?.ReadCommonPacketSnapshot(0, 8192);
        var effect = memory.Arena!.ReadSnapshot(0, 8192);
        ImmutableArray<NativeBattleLogicalCommand> commands = graphics.PrimitiveFrame?.Pending.Traverse(WordLengths) ?? [];
        return JsonSerializer.Serialize(new
        {
            ProcessCursor = memory.PrimitiveProcess?.ByteCursor,
            EffectCursor = state.PrimaryDrawCursor,
            Common = common is { } bytes ? KnownSurface(bytes.Bytes, bytes.Known) : null,
            Effect = KnownSurface(effect.Data, effect.Known),
            Commands = commands
        });
    }

    private static object KnownSurface(byte[] bytes, bool[] known) => new { Bytes = bytes.Select((value, index) => known[index] ? value : (byte)0).ToArray(), Known = known };

    private static void ApplyActor(BattlePresentationProcess owner, ref NativeBattleGraphicsState graphics, ref NativeBattleCureFrame current, NativeBattleCureActorPacketBatch batch)
    {
        if (Actor is null)
        {
            ApplyScalar(owner, ref graphics, ref current, batch);
        }
        else
        {
            Actor(owner, ref graphics, ref current, batch);
        }
    }

    private static void ApplyScalar(BattlePresentationProcess owner, ref NativeBattleGraphicsState graphics, ref NativeBattleCureFrame current, NativeBattleCureActorPacketBatch batch)
    {
        NativeBattleEffectMemory beforeDraw = owner.Memory;
        using NativeBattleCommonPacketTransaction? common = beforeDraw.PrimitiveProcess is { CommonTransaction: null } process ? new(process) : null;
        if (common is not null)
        {
            MemoryField.SetValue(owner, beforeDraw with { PrimitiveProcess = common.View });
        }
        try
        {
            foreach (NativeBattleCureAllocatedPrimitive allocation in batch.Primitives)
            {
                if (allocation.Bank == NativeBattleCurePacketBank.Process)
                {
                    graphics = Primitive(owner, graphics, ImmutableArray.Create(allocation.Primitive), null, null);
                }
                else
                {
                    current = current with { Memory = owner.Memory };
                    NativeBattlePrimitiveFrame primitive = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native Cure requires its initialized original OT.");
                    NativeBattleCurePacketWrite write = NativeBattleCurePacketArena.AppendPrimary(current.Memory, current.State, primitive.Pending, new([new(allocation.Primitive, 0, 0)], allocation.Primitive.Words.Length * 4));
                    MemoryField.SetValue(owner, write.Memory);
                    graphics = graphics with { PrimitiveFrame = primitive with { Pending = write.Ordering } };
                    current = current with { Memory = write.Memory, State = write.State };
                }
            }
        }
        finally
        {
            if (common is not null && owner.Memory.PrimitiveProcess is { } published && ReferenceEquals(published.CommonTransaction, common))
            {
                MemoryField.SetValue(owner, owner.Memory with { PrimitiveProcess = common.Freeze(published) });
            }
        }
        current = current with { Memory = owner.Memory };
    }

    private static NativeBattleCureActorPacketBatch Batch(int count, uint rgb = 0x00010203)
    {
        ImmutableArray<NativeBattleCureAllocatedPrimitive>.Builder rows = ImmutableArray.CreateBuilder<NativeBattleCureAllocatedPrimitive>(count * 2);
        for (int index = 0; index < count; index++)
        {
            NativeBattleGeometryPrimitive body = new(20 + index % 3, [0x05000000u, 0x28000000u | rgb, 0x00010001u, 0x00020001u, 0x00010002u, 0x00020002u], [100, 110, 120, 130]);
            rows.Add(new(body, NativeBattleCurePacketBank.Process, index * 24));
            rows.Add(new(body with { Bucket = 21 + index % 3 }, NativeBattleCurePacketBank.EffectPrimary, index * 24));
        }
        return new(rows.MoveToImmutable(), count * 24, count * 24);
    }

    private static BattlePresentationProcess Presentation()
    {
        NativeBattleEffectPresentationInputs inputs = NativeBattleHostedPresentationInitializationTests.Inputs(0, 3, NativeBattleScriptedEffectMemory.FromColdProcess(), 1, hosted: false);
        return BattlePresentationProcess.CreateEffectPresentation(inputs);
    }
}
