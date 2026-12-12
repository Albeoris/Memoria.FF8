using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleGfPacketPublicationTests(ITestOutputHelper output)
{
    [Fact]
    public void HeldAttemptsRemainIndependentAcrossAllGroupsRejectionsAndConcurrentEmissions()
    {
        NativeBattleGfGeometryAttempt[] held = Cases().Select(Emit).ToArray();
        string before = JsonSerializer.Serialize(held);
        Parallel.For(0, 64, worker =>
        {
            foreach (Case item in Cases())
            {
                _ = Emit(item);
            }
        });
        Assert.Equal(before, JsonSerializer.Serialize(held));
        Assert.Equal(before, JsonSerializer.Serialize(Cases().Select(Emit).ToArray()));
        output.WriteLine($"Retained attempts SHA256 {Hash(before)}.");
        NativeBattleEffectMemory initial = NativeBattleStorageSnapshots.CapturePrivate(NativeBattleEffectMemory.FromColdProcess() with { Arena = NativeBattleEffectArena.Clear().Write(0, Enumerable.Repeat((byte)0xA5, 4096).ToArray()) });
        NativeBattleEffectMemory memory = NativeBattleStorageSnapshots.Restore(initial);
        NativeBattleLogicalOrdering ordering = NativeBattleLogicalOrdering.Clear();
        int cursor = 64;
        foreach (NativeBattleGfGeometryAttempt attempt in held)
        {
            NativeBattleGfGeometryBatch batch = new([attempt], attempt.Primitive is null ? 0 : attempt.PacketLength);
            NativeBattleEffectPacketWrite next = NativeBattleEffectPacketArena.Append(memory, cursor, ordering, batch);
            memory = next.Memory;
            ordering = next.Ordering;
            cursor = next.Cursor;
        }
        Assert.Equal(before, JsonSerializer.Serialize(held));
        Assert.All(initial.Arena!.Read(0, 4096), value => Assert.Equal((byte)0xA5, value));
        Assert.True(cursor > 64);
        string consumed = JsonSerializer.Serialize(new { Cursor = cursor, Bytes = memory.Arena!.Read(0, 4096), Ordering = NativeBattleStorageSnapshots.CapturePrivate(ordering) });
        output.WriteLine($"Consumed attempts SHA256 {Hash(consumed)}; cursor {cursor}.");
    }

    [Fact]
    public void FixedMixedAttemptPublicationAvoidsRedundantFinalArrays()
    {
        Case[] cases = Cases().ToArray();
        for (int repeat = 0; repeat < 16; repeat++)
        {
            foreach (Case item in cases)
            {
                _ = Emit(item);
            }
        }
        int accepted = 0;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int repeat = 0; repeat < 128; repeat++)
        {
            foreach (Case item in cases)
            {
                if (Emit(item).Primitive is not null)
                {
                    accepted++;
                }
            }
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        output.WriteLine($"Mixed publication: {bytes} bytes for {128 * cases.Length} attempts; accepted {accepted}.");
        Assert.Equal(128 * 8, accepted);
        Assert.True(bytes <= 2_400_000, $"Mixed packet publication allocated {bytes} bytes.");
    }

    private static NativeBattleGfGeometryAttempt Emit(Case item)
    {
        return NativeBattleGfGeometryPackets.EmitAttempt7043B0(item.Face, item.Vertices, item.Group, new(0, 0, 0, null, null, 0, 17, 2));
    }

    private static IEnumerable<Case> Cases()
    {
        int[] lengths = [12, 12, 20, 24, 20, 24, 28, 36];
        uint[] commands = [0x20, 0x28, 0x24, 0x2C, 0x30, 0x38, 0x34, 0x3C];
        for (int group = 0; group < 8; group++)
        {
            bool quad = (group & 1) != 0;
            bool textured = (group & 2) != 0;
            byte[] face = new byte[lengths[group]];
            BinaryPrimitives.WriteUInt32LittleEndian(face, commands[group] << 24 | 0x404040);
            if (textured)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(12), 0x10000201);
                BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(16), 0x00040302);
                if (quad)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(20), 0x08070605);
                }
                else
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(face.AsSpan(10), 0x0605);
                }
            }
            if ((group & 4) != 0)
            {
                int offset = textured ? (quad ? 24 : 20) : 12;
                BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(offset), 0x11402010);
                BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(offset + 4), 0x22804020);
                if (quad)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(face.AsSpan(offset + 8), 0x33C06030);
                }
            }
            NativeBattleModuleProjectedVertex[] corners = quad
                ? [new(XY(100, 100), 4096, 0), new(XY(200, 100), 4096, 0), new(XY(100, 200), 4096, 0), new(XY(200, 200), 4096, 0)]
                : [new(XY(100, 100), 4096, 0), new(XY(200, 100), 4096, 0), new(XY(100, 200), 4096, 0)];
            yield return new(group, face, corners);
            NativeBattleModuleProjectedVertex[] near = corners.ToArray();
            near[0] = near[0] with { Flags = 0x20000 };
            yield return new(group, face, near);
            NativeBattleModuleProjectedVertex[] back = corners.ToArray();
            (back[1], back[2]) = (back[2], back[1]);
            yield return new(group, face, back);
            yield return new(group, face, corners.Select(vertex => vertex with { Screen = XY(30000, 30000) }).ToArray());
        }
    }

    private static uint XY(short x, short y) => unchecked((ushort)x) | unchecked((uint)y << 16);
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
    private sealed record Case(int Group, byte[] Face, NativeBattleModuleProjectedVertex[] Vertices);
}
