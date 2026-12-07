using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleLogicalOrderingTransactionTests
{
    [Fact]
    public void OutOfOrderRangeRetainsItsExactInvalidationAcrossSuspendAndReplay()
    {
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear();
        ImmutableArray<uint> words = [0x04000000, 0x20010203, 1, 2, 3];
        NativeBattlePrimitiveReference first = new("20DFAB8", 0, 0);
        NativeBattlePrimitiveReference last = first with { ByteOffset = 40 };
        NativeBattlePrimitiveReference middle = first with { ByteOffset = 20 };
        ordering.Prepend(20, first, words, 0, []);
        ordering.Prepend(21, last, words, 0, []);
        using NativeBattleLogicalOrderingTransaction transaction = new(ordering);
        transaction.BeginCheckpoint();
        using (NativeBattleLogicalOrdering.Builder producer = new(transaction.View))
        {
            producer.Prepend(22, middle, words, 0, []);
            producer.InvalidatePacketRange(middle with { ByteOffset = 28 }, 4);
            producer.ToImmutable();
        }
        Assert.Equal(middle, Assert.Single(transaction.View.Packets, packet => packet.RequiresPhysicalRead).Reference);

        NativeBattleLogicalOrdering.Delta suspended = transaction.SuspendCheckpointDelta();
        Assert.Equal(new[] { first, last }, transaction.View.Packets.Select(packet => packet.Reference));
        Assert.All(transaction.View.Packets, packet => Assert.False(packet.RequiresPhysicalRead));

        transaction.ResumeDelta(suspended);
        Assert.Equal(middle, Assert.Single(transaction.Freeze().Packets, packet => packet.RequiresPhysicalRead).Reference);
    }

    [Fact]
    public void ModelProducerBatchesShareOneIndexAndCaptureIndependentSerializablePackets()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        using (NativeBattleLogicalOrdering.Builder seed = new(source))
        {
            for (int index = 0; index < 512; index++)
            {
                seed.Prepend(20, new("20DFAB8", 0, index * 20), [0x04000000, 0x20010203, 1, 2, 3], 0, []);
            }
            seed.ToImmutable();
        }
        NativeBattleLogicalOrdering original = NativeBattleStorageSnapshots.Capture(source);
        string originalJson = JsonSerializer.Serialize(original);
        NativeBattleLogicalOrdering expected = AppendProducers(NativeBattleStorageSnapshots.Restore(original));
        NativeBattleLogicalOrdering expectedSnapshot = NativeBattleStorageSnapshots.Capture(expected);
        using (NativeBattleLogicalOrderingTransaction transaction = new(source))
        {
            _ = AppendProducers(transaction.View);
            Assert.Same(source, transaction.Freeze());
            Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(transaction.View));
            Assert.Throws<InvalidOperationException>(() => JsonSerializer.Serialize(source));
        }
        NativeBattleLogicalOrdering frozen = NativeBattleStorageSnapshots.Capture(source);
        Assert.Equal(JsonSerializer.Serialize(expectedSnapshot), JsonSerializer.Serialize(frozen));
        Assert.Equal(originalJson, JsonSerializer.Serialize(original));
        string completed = JsonSerializer.Serialize(frozen);
        using (NativeBattleLogicalOrderingTransaction transaction = new(source))
        {
            transaction.View.Prepend(21, new("20DFAB8", 0, 0), [0x04000000, 0x20030201, 4, 5, 6], 0, []);
            transaction.Freeze();
        }
        Assert.Equal(completed, JsonSerializer.Serialize(frozen));
        Assert.NotEqual(completed, JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(source)));

        static NativeBattleLogicalOrdering AppendProducers(NativeBattleLogicalOrdering ordering)
        {
            for (int producer = 0; producer < 16; producer++)
            {
                using NativeBattleLogicalOrdering.Builder builder = new(ordering);
                for (int packet = 0; packet < 4; packet++)
                {
                    builder.Prepend(20, new("20DFAB8", 0, (512 + producer * 4 + packet) * 20), [0x04000000, 0x20010203, 1, 2, 3], 0, []);
                }
                ordering = builder.ToImmutable();
            }
            return ordering;
        }
    }

    [Fact]
    public void Ordered_alias_invalidations_and_replacements_match_independent_producers_across_callback_commit_and_rollback()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        for (int index = 0; index < 8; index++)
        {
            source.Prepend(20 + index, new("20DFAB8", 0, index * 20), [0x04000000, 0x20010203, 1, 2, 3], 0, []);
        }
        source.UpdateMetadata(2, source.TableBuffer);
        NativeBattleLogicalOrdering original = NativeBattleStorageSnapshots.Capture(source);
        string originalJson = JsonSerializer.Serialize(original);
        NativeBattleLogicalOrdering expected = NativeBattleStorageSnapshots.Restore(original);
        using (NativeBattleLogicalOrderingTransaction transaction = new(source))
        {
            Random random = new(1947);
            for (int callback = 0; callback < 100; callback++)
            {
                NativeBattleLogicalOrdering before = NativeBattleStorageSnapshots.Capture(expected);
                transaction.BeginCheckpoint();
                for (int store = 0; store < 4; store++)
                {
                    NativeBattlePrimitiveReference reference = new(store % 2 == 0 ? "20DFAB8" : "off_B6D070", (byte)(store % 2), random.Next(32) * 4);
                    int bucket = random.Next(16, 40);
                    using NativeBattleLogicalOrdering.Builder scalar = new(expected);
                    using NativeBattleLogicalOrdering.Builder borrowed = new(transaction.View);
                    scalar.InvalidatePacketRange(reference, 16);
                    borrowed.InvalidatePacketRange(reference, 16);
                    scalar.Prepend(bucket, reference, [0x04000000, 0x20010203, (uint)callback, (uint)store, 3], (ushort)store, []);
                    borrowed.Prepend(bucket, reference, [0x04000000, 0x20010203, (uint)callback, (uint)store, 3], (ushort)store, []);
                    Assert.Equal(scalar.ProxyCount, borrowed.ProxyCount);
                    Assert.Equal(scalar.LastHeaderLink, borrowed.LastHeaderLink);
                    expected = scalar.ToImmutable();
                    Assert.Same(transaction.View, borrowed.ToImmutable());
                }
                if (callback % 3 == 0)
                {
                    transaction.RollbackCheckpoint();
                    expected = NativeBattleStorageSnapshots.Restore(before);
                }
                else
                {
                    transaction.CommitCheckpoint();
                }
                Assert.Equal(Receipt(expected), Receipt(transaction.Freeze()));
            }
        }
        Assert.Equal(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(expected)), JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(source)));
        Assert.Equal(originalJson, JsonSerializer.Serialize(original));
    }

    [Fact]
    public void Invalid_callback_rollback_preserves_completed_prefix_and_previously_captured_snapshots()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        NativeBattleLogicalOrdering original = NativeBattleStorageSnapshots.Capture(source);
        using (NativeBattleLogicalOrderingTransaction transaction = new(source))
        {
            transaction.BeginCheckpoint();
            transaction.View.Prepend(20, new("20DFAB8", 0, 100), [0x04000000, 0x20010203, 1, 2, 3], 0, []);
            transaction.CommitCheckpoint();
            transaction.Freeze();
        }
        NativeBattleLogicalOrdering first = NativeBattleStorageSnapshots.Capture(source);
        string prefix = JsonSerializer.Serialize(first);
        NativeBattleLogicalOrderingTransaction next = new(source);
        using (next)
        {
            next.BeginCheckpoint();
            next.View.Prepend(20, new("20DFAB8", 0, 100), [0x04000000, 0x200A0B0C, 4, 5, 6], 1, []);
            next.View.Prepend(21, new("20DFAB8", 0, 120), [0x04000000, 0x200D0E0F, 7, 8, 9], 2, []);
            Assert.Throws<InvalidDataException>(() => next.View.Prepend(-1, new("20DFAB8", 0, 140), [0x04000000, 0x20010203, 1, 2, 3], 0, []));
            next.RollbackCheckpoint();
            Assert.Equal(Receipt(first), Receipt(next.Freeze()));
            next.BeginCheckpoint();
            next.View.Prepend(20, new("20DFAB8", 0, 100), [0x04000000, 0x200A0B0C, 4, 5, 6], 1, []);
            next.CommitCheckpoint();
            Assert.Equal(prefix, JsonSerializer.Serialize(first));
            next.Freeze();
        }
        NativeBattleLogicalOrdering published = NativeBattleStorageSnapshots.Capture(source);
        Assert.DoesNotContain("Transaction", JsonSerializer.Serialize(published));
        Assert.Throws<ObjectDisposedException>(() => new NativeBattleLogicalOrdering.Builder(next.View));
        Assert.Empty(original.Proxies);
        Assert.NotEmpty(source.Proxies);
        Assert.Equal(prefix, JsonSerializer.Serialize(first));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Draw_reset_and_clear_preserve_the_other_bank_and_roll_back_together(bool otherBankLinked)
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        ImmutableArray<uint> words = [0x04000000, 0x20010203, 1, 2, 3];
        if (otherBankLinked)
        {
            source.SelectTable(1).Prepend(20, new("20DFAB8", 1, 100), words, 0, []);
        }
        source.SelectTable(0).Prepend(20, new("20DFAB8", 0, 100), words, 0, []);
        NativeBattleLogicalOrdering before = NativeBattleStorageSnapshots.Capture(source);
        NativeBattleLogicalOrdering sequential = NativeBattleStorageSnapshots.Fork(before);
        sequential.ResetAfterDraw45D080().ClearRoots45D550();

        using NativeBattleLogicalOrderingTransaction transaction = new(source);
        transaction.BeginCheckpoint();
        transaction.View.ResetAfterDraw45D080(clearRoots: true);
        Assert.Equal(Receipt(sequential), Receipt(transaction.View));
        Assert.Equal(0, transaction.View.ProxyCursor);
        if (otherBankLinked)
        {
            Assert.All(transaction.View.Packets, packet => Assert.True(packet.RequiresPhysicalRead));
        }
        else
        {
            Assert.Empty(transaction.View.Packets);
        }
        transaction.RollbackCheckpoint();
        Assert.Equal(Receipt(before), Receipt(transaction.Freeze()));
        Assert.All(before.Packets, packet => Assert.False(packet.RequiresPhysicalRead));
    }

    [Fact]
    public void Hosted_model_edits_resume_with_generic_edits_and_rollback_in_original_order()
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        NativeBattleLogicalOrdering expected = NativeBattleLogicalOrdering.Clear();
        NativeBattleGeometryPrimitive body = new(20, [0x04000000, 0x20010203, 1, 2, 3], [8, 9, 10, 0])
        {
            ModelTextureOwner = new("party-10"),
            PresentationActorId = "party-10",
            ProjectedCoordinates = [new(1, 2), new(3, 4), new(5, 6)]
        };
        NativeBattlePrimitiveReference first = new("hosted-model-070", 0, 0);
        NativeBattlePrimitiveReference second = new("hosted-model-070", 0, 20);
        NativeBattlePrimitiveReference other = new("20DFAB8", 0, 120);
        void Append(NativeBattleLogicalOrdering.Builder writer, bool hosted)
        {
            Insert(first);
            writer.Prepend(body.Bucket, other, body.Words, 1, []);
            Insert(second);

            void Insert(NativeBattlePrimitiveReference reference)
            {
                if (hosted)
                {
                    writer.PrependModel(reference, body, 0, 19, "replacement");
                    return;
                }

                writer.Prepend(body.Bucket, reference, body.Words, 0, body.VertexPayload4, 19, body.ProjectedCoordinates, "replacement", presentationActorId: body.PresentationActorId, modelTextureOwner: body.ModelTextureOwner);
            }
        }

        using (NativeBattleLogicalOrdering.Builder writer = new(expected))
        {
            Append(writer, false);
            writer.ToImmutable();
        }

        using NativeBattleLogicalOrderingTransaction transaction = new(source);
        string prefix = Receipt(transaction.View);
        transaction.BeginCheckpoint();
        Append(transaction.Writer, true);
        NativeBattleLogicalOrdering.Delta suspended = transaction.SuspendCheckpointDelta();
        Assert.Equal(prefix, Receipt(transaction.View));

        transaction.BeginCheckpoint();
        transaction.ResumeDelta(suspended);
        Assert.Equal(Receipt(expected), Receipt(transaction.View));
        Assert.Throws<InvalidOperationException>(() => transaction.ResumeDelta(suspended));
        transaction.RollbackCheckpoint();
        Assert.Equal(prefix, Receipt(transaction.View));

        transaction.BeginCheckpoint();
        Append(transaction.Writer, true);
        transaction.CommitCheckpoint();
        Assert.Equal(Receipt(expected), Receipt(transaction.Freeze()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(32)]
    public void Hosted_batch_replays_per_row_links_and_aliases_after_suspend(int start)
    {
        NativeBattleLogicalOrdering source = NativeBattleLogicalOrdering.Clear();
        NativeBattlePrimitiveReference first = new("hosted-model-070", 0, start);
        ImmutableArray<uint> words = [0x07000000, 0x24010203, 1, 2, 3, 4, 5, 6];
        source.Prepend(20, first with { ByteOffset = 0 }, words, 0, []);
        NativeBattleLogicalOrdering expected = NativeBattleStorageSnapshots.Fork(source);
        NativeBattleModelPrimitiveBatch.Builder batch = new();
        int emission = batch.BeginEmission(new("party-10", new("party-10"), null, default, false, false));
        batch.AddRaw(20, words.AsSpan(), [8, 9, 10, 0], [], NativeBattleGeometryPackets.RawPhysicalWriteMask(false), default, emission);
        batch.AddRaw(20, words.AsSpan(), [9, 10, 11, 0], [], NativeBattleGeometryPackets.RawPhysicalWriteMask(false), default, emission);
        NativeBattlePlacedModelPrimitives placed = new(batch.Freeze(), [first, first with { ByteOffset = start + 32 }], 2, null);
        uint[] expectedHeaders = new uint[2];
        using (NativeBattleLogicalOrdering.Builder writer = new(expected))
        {
            for (int index = 0; index < expectedHeaders.Length; index++)
            {
                writer.PrependPlacedModel(placed, index);
                expectedHeaders[index] = writer.LastHeaderLink;
            }
            writer.ToImmutable();
        }

        using NativeBattleLogicalOrderingTransaction transaction = new(source);
        string prefix = Receipt(transaction.View);
        transaction.BeginCheckpoint();
        uint[] headers = new uint[2];
        transaction.Writer.PrependHostedModelBatch(placed, headers);
        Assert.Equal(expectedHeaders, headers);
        Assert.Equal(Receipt(expected), Receipt(transaction.View));
        NativeBattleLogicalOrdering.Delta suspended = transaction.SuspendCheckpointDelta();
        Assert.Equal(prefix, Receipt(transaction.View));

        transaction.BeginCheckpoint();
        transaction.ResumeDelta(suspended);
        Assert.Equal(Receipt(expected), Receipt(transaction.View));
        transaction.RollbackCheckpoint();
        Assert.Equal(prefix, Receipt(transaction.Freeze()));
    }

    private static string Receipt(NativeBattleLogicalOrdering value) => JsonSerializer.Serialize(new { Table = value.Table.ToArray(), Proxies = value.Proxies.ToArray(), HostedProxies = value.HostedProxies.ToArray(), Packets = value.Packets.ToArray(), value.ProxyCursor, value.HostedProxyCursor, value.TableBuffer, OtherTable = value.OtherTable?.ToArray() });
}
