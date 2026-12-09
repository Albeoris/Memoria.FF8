using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleQuezacotlPathStep(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect, NativeBattleEffectTaskPool Pool, NativeBattleLogicalOrdering Ordering, int Returned, ImmutableArray<int?> DepthFifo4)
{
    public uint? FinalOutlineDirectionDword { get; init; }
}

/// <summary>6C7800's four source steps, same-pass recursive producers, row decay, draw and head trimming.</summary>
public static class NativeBattleQuezacotlPathCallbacks
{
    public static uint ResolveInitialOutlineDirection(NativeBattleExecutionStack stack, byte entryLifecycle)
    {
        //67AB70 saves its local vector pointer before6C3940 and the secondary pool passes.
        //Its saved argument aliases6C79A0's direction scratch;6C8850 enters12 bytes below that vector.
        return NativeBattleQuezacotlRibbon.ResolveEntryStack6C8850(stack, entryLifecycle).AddressAtOffset(12);
    }

    public static NativeBattleQuezacotlPathStep Advance6C7800(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect, NativeBattleEffectTaskPool pool, int index, NativeBattleLogicalOrdering ordering, NativeBattleCameraProjection projection, ImmutableArray<int?> incomingDepthFifo4 = default, uint? incomingOutlineDirectionDword = null, NativeBattleRibbonProjectionPolicy projectionPolicy = NativeBattleRibbonProjectionPolicy.NativeCallerScratch)
    {
        NativeBattleQuezacotlPathResources? resources = effect.Binding.NativeQuezacotlResources?.Paths;
        NativeBattleEffectArena arena = memory.Arena ?? throw new NotSupportedException("Native6C7800 requires its retained row and task memory.");
        NativeBattleQuezacotlWorkspaceLayout layout = NativeBattleQuezacotlWorkspaceLayout.Resolve(arena);
        int RowOffset(uint pointer) => NativeBattleQuezacotlPathProducer.RowOffset(pointer, arena);
        int address = checked((int)(pool.BankAddress - NativeBattleQuezacotlPathProducer.ArenaAddress) + index * pool.Stride);
        byte[] task = arena.Read(address + 12, 20);
        List<(int Offset, int Length)> taskWrites = [];
        uint? outlineDirection = incomingOutlineDirectionDword;
        bool paused = (memory.QuezacotlPause ?? throw new NotSupportedException("Native6C7800 requires its retained pause DWORD.")) != 0;
        if (!paused)
        {
            for (int division = 0; division < 4; division++)
            {
                uint source = T32(0x14);
                if (source == 0)
                {
                    continue;
                }
                NativeBattleQuezacotlPathResources paths = resources ?? throw new NotSupportedException("Native6C7800 requires its authenticated12AFE58 path source bank.");
                short vertex = paths.ReadWord(source);
                Set32(0x14, checked(source + 2));
                HashSet<uint> branches = [];
                while (vertex < 0)
                {
                    if (!branches.Add(source))
                    {
                        throw new InvalidDataException("Native6C7800 path branch source contains a cycle.");
                    }
                    SyncPool();
                    //6C76E0 saves the caller's EBX=2 into the future6C79A0 direction DWORD (entryESP-36).
                    outlineDirection = 2;
                    NativeBattleQuezacotlPathSpawn spawned = NativeBattleQuezacotlPathProducer.Spawn6C76E0(memory with { Arena = arena }, effect, paths, T32(0x14), T16(0xE));
                    memory = spawned.Memory;
                    arena = memory.Arena!;
                    effect = spawned.Effect;
                    pool = effect.Pools.Single(existing => existing.DescriptorAddress == pool.DescriptorAddress);
                    source = unchecked(T32(0x14) + (uint)((-1 - vertex) * 2));
                    Set32(0x14, source);
                    vertex = paths.ReadWord(source);
                    Set32(0x14, checked(source + 2));
                }
                uint following = T32(0x14);
                short nextVertex = paths.ReadWord(following);
                if (nextVertex < 0)
                {
                    nextVertex = paths.ReadWord(unchecked(following - (uint)(nextVertex * 2)));
                }
                if (nextVertex == short.MaxValue)
                {
                    if (T16(0xC) <= 3)
                    {
                        return ReleaseAll();
                    }
                    Set32(0x14, 0);
                }
                int width = T16(0xE);
                short variedWidth = unchecked((short)(((Next() * width) >> 15) + width));
                //CALL6C7790 at6C78B3 stores this full return DWORD in the same stack slot, even when allocation fails.
                outlineDirection = 0x006C78B8;
                NativeBattleQuezacotlParticleRow allocated = NativeBattleQuezacotlPathProducer.Allocate6C7790(memory with { Arena = arena }, vertex, variedWidth, T16(0x10), T16(0x12));
                memory = allocated.Memory;
                arena = memory.Arena!;
                if (allocated.Row is not int row)
                {
                    return ReleaseAll();
                }
                uint pointer = checked(NativeBattleQuezacotlPathProducer.ArenaAddress + (uint)row);
                int previous = RowOffset(T32(0x1C));
                arena = NativeBattleQuezacotlParticleProducer.Dword(arena, previous + 0x18, pointer);
                Set16(0xC, unchecked((short)(T16(0xC) + 1)));
                Set32(0x1C, pointer);
            }
            using NativeBattleEffectArenaWriter rowUpdates = new(arena);
            foreach (int row in Chain())
            {
                short intensity = R16(row + 0x14);
                if (intensity > 0)
                {
                    intensity = unchecked((short)(intensity + R16(row + 0x16)));
                    NativeBattleQuezacotlParticleProducer.Word(rowUpdates, row + 0x14, intensity > 0 ? intensity : (short)0);
                }
            }
            arena = rowUpdates.Freeze();
        }
        ImmutableArray<int?> fifo = incomingDepthFifo4;
        int count = T16(0xC);
        if (count >= 2)
        {
            NativeBattleActionMatrix captured = memory.QuezacotlCapturedMatrix1780 ?? throw new NotSupportedException("Native6C38C4/6C79A0 requires its retained captured2521780 matrix.");
            ImmutableArray<byte> distance = effect.Binding.NativeQuezacotlResources?.Ribbon?.DistanceBytes16384 ?? throw new NotSupportedException("Native6C7B30 requires its original distance lookup bytes.");
            NativeBattleQuezacotlPathBatch drawn;
            try
            {
                // World-space interpolation also needs the view. Native path packets use the captured matrix.
                NativeBattlePilotVisualIdentity? visual = projection.View is not null ? NativeBattlePilotVisualLifetimes.Identity(116, pool.Slots[index]) : null;
                drawn = NativeBattleQuezacotlPathPackets.Emit6C79A0(T32(0x18), count, (pointer, offset, length) => arena.Read(checked(RowOffset(pointer) + offset), length).ToImmutableArray(), ReadVertex, captured, projection, distance, incomingDepthFifo4, outlineDirection, visual, (first, second) => NativeBattleQuezacotlVisualGeometry.RowIdentity(arena, NativeBattleQuezacotlPathProducer.ArenaAddress + (uint)layout.PathRows, (RowOffset(first) - layout.PathRows) / NativeBattleQuezacotlPathProducer.RowSize, (RowOffset(second) - layout.PathRows) / NativeBattleQuezacotlPathProducer.RowSize), projectionPolicy);
            }
            catch (NotSupportedException error)
            {
                throw new NotSupportedException($"Native6C7800 task{index}, head0x{T32(0x18):X8}, count{count}, direction{(outlineDirection is uint value ? $"0x{value:X8}" : "unknown")}: {error.Message}", error);
            }
            NativeBattleGfGeometryBatch writes = new(drawn.RowWrites.Select(write => write.Attempt with { ByteOffsetRelative = RowOffset(write.Address) }).ToImmutableArray(), 0);
            NativeBattleEffectPacketWrite stored = NativeBattleEffectPacketArena.Append(memory with { Arena = arena }, 0, ordering, writes);
            NativeBattleQuezacotlPacketWrite emitted = NativeBattleQuezacotlPacketArena.Append(stored.Memory, effect, stored.Ordering, drawn.EffectPackets);
            memory = emitted.Memory;
            arena = memory.Arena!;
            effect = emitted.Effect;
            ordering = emitted.Ordering;
            fifo = drawn.FinalDepthFifo4;
            outlineDirection = drawn.FinalOutlineDirectionDword;
        }
        int returned = 0;
        if (!paused)
        {
            while (true)
            {
                int head = RowOffset(T32(0x18));
                if (R16(head + 0x14) > 32)
                {
                    break;
                }
                uint next = R32(head + 0x18);
                int following = RowOffset(next);
                if (R16(following + 0x14) > 32)
                {
                    break;
                }
                arena = NativeBattleQuezacotlParticleProducer.Dword(arena, layout.PathCache, T32(0x18));
                arena = NativeBattleQuezacotlParticleProducer.Word(arena, head, -1);
                Set16(0xC, unchecked((short)(T16(0xC) - 1)));
                Set32(0x18, next);
                if (T16(0xC) < 2)
                {
                    returned = 2;
                    break;
                }
            }
        }
        SyncPool();
        return new(memory with { Arena = arena }, effect, pool, ordering, returned, fifo) { FinalOutlineDirectionDword = outlineDirection };

        NativeBattleQuezacotlPathStep ReleaseAll()
        {
            arena = NativeBattleQuezacotlParticleProducer.Dword(arena, layout.PathCache, T32(0x18));
            foreach (int row in Chain())
            {
                arena = NativeBattleQuezacotlParticleProducer.Word(arena, row, -1);
            }
            SyncPool();
            return new(memory with { Arena = arena }, effect, pool, ordering, 2, incomingDepthFifo4) { FinalOutlineDirectionDword = outlineDirection };
        }

        NativeBattleVector ReadVertex(short selector)
        {
            NativeBattleQuezacotlExecutableMemory source = memory.QuezacotlExecutableMemory ?? throw new NotSupportedException("Native6C79A0 requires its current primary executable vertex bytes.");
            int offset = checked(8 + selector * 8);
            if (offset < 0 || offset > NativeBattleQuezacotlExecutableMemory.Length - 6)
            {
                throw new NotSupportedException("Native6C79A0 signed vertex index leaves its current executable region.");
            }
            Span<byte> bytes = stackalloc byte[6];
            source.ReadInto(NativeBattleQuezacotlExecutableMemory.Address + (uint)offset, bytes);
            return new(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]));
        }

        ushort Next()
        {
            ushort random = effect.Quezacotl!.Random17A0;
            ushort result = NativeBattleQuezacotlPrivateRandom.Draw6C7CF0(ref random);
            effect = effect with { Quezacotl = effect.Quezacotl! with { Random17A0 = random } };
            return result;
        }

        short T16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(task.AsSpan(offset - 12));
        uint T32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(task.AsSpan(offset - 12));
        short R16(int offset) => BinaryPrimitives.ReadInt16LittleEndian(arena.Read(offset, 2));
        uint R32(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(arena.Read(offset, 4));

        void Set16(int offset, short value)
        {
            BinaryPrimitives.WriteInt16LittleEndian(task.AsSpan(offset - 12), value);
            taskWrites.Add((offset, 2));
        }

        void Set32(int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(task.AsSpan(offset - 12), value);
            taskWrites.Add((offset, 4));
        }

        List<int> Chain()
        {
            List<int> rows = [];
            HashSet<uint> visited = [];
            for (uint pointer = T32(0x18); pointer != 0;)
            {
                if (!visited.Add(pointer))
                {
                    throw new InvalidDataException("Native6C7800 retained row chain contains a cycle.");
                }
                int row = RowOffset(pointer);
                rows.Add(row);
                pointer = R32(row + 0x18);
            }
            return rows;
        }

        void SyncPool()
        {
            foreach ((int offset, int length) in taskWrites)
            {
                ReadOnlySpan<byte> bytes = task.AsSpan(offset - 12, length);
                arena = arena.Write(address + offset, bytes);
                pool.Slots[index].WriteRetainedBytes(offset, bytes);
            }
            taskWrites.Clear();
            memory = memory with { Arena = arena };
            effect = effect with { Pools = effect.Pools.Select(existing => existing.DescriptorAddress == pool.DescriptorAddress ? pool : existing).ToImmutableArray() };
        }
    }
}
