using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>One callback's byte-faithful view of the two original cleared auxiliary ranges; unknown bytes stay unknown until a native store.</summary>
internal sealed record NativeBattleEffectNodeMemoryWrite(NativeBattleEffectMemory Memory, NativeBattleOriginalEffectState Effect);

internal partial class NativeBattleEffectNodeMemory : IDisposable
{
    internal const uint ArenaAddress = 0x20DFAB8;
    internal const int ContextOffset = 0x34;
    private NativeBattleEffectMemory memory;
    private readonly NativeBattleOriginalEffectState effect;
    private readonly uint taskAddress;
    private readonly NativeBattleModulePoolTask originalTask;
    private readonly BattleExecutionReference.NodeContext? originalNodeContext;
    private readonly int first;
    private readonly int length;
    private readonly uint arenaAddress;
    // Temporal borrows preserve constructor-time reads; only touched bytes enter the private publication journal.
    private NativeBattleReadWindow original;
    private readonly NativeBattleReadWindow originalContext;
    private Dictionary<int, BattleExecutionReference.TraversalPosition> originalTraversalPositions;
    private readonly Dictionary<int, NodeByte> cells = new();
    private readonly HashSet<int> dirtyCells = new();
    private readonly Dictionary<int, BattleExecutionReference.TraversalPosition> traversalPositions = new();
    private readonly record struct NodeByte(byte Value, bool Known);
    private bool disposed;
    private readonly Dictionary<int, byte> contextBytes = new();
    private readonly List<ContextStore> contextStores = new();
    private readonly record struct ContextStore(int Offset, uint Value, int Width);
    private NativeBattleEffectNodeScratch? scratch;

    internal NativeBattleEffectNodeMemory(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect, uint taskAddress, int first, int emitterBytes, int second, int geometryBytes, bool useSharedScratch = false, uint arenaAddress = ArenaAddress)
    {
        this.memory = memory;
        scratch = memory.NodeScratch2793E30;
        UseSharedScratch = useSharedScratch;
        this.effect = effect;
        this.taskAddress = taskAddress;
        this.first = first;
        this.arenaAddress = arenaAddress;
        NativeBattleEffectHierarchy hierarchy = new(effect.Pools);
        originalTask = hierarchy.Read(taskAddress);
        if (originalTask.PayloadLength != 676 - 12)
        {
            throw new InvalidDataException("Native effect node context requires its original676-byte task.");
        }
        originalNodeContext = originalTask.BorrowPayloadArena(12, originalTask.PayloadLength).EnumerateExecutionReferences()
            .FirstOrDefault(pair => pair.Key == NativeBattleEffectNodeContext.ReferenceOffset - 12 && pair.Value.Width == 4).Value?.Reference as BattleExecutionReference.NodeContext;
        NativeBattleEffectArena arena = memory.Arena ?? throw new NotSupportedException("Native effect nodes require the571870 arena.");
        if (emitterBytes <= 0 || geometryBytes <= 0 || second != first + emitterBytes || first < 0 || second > arena.LogicalLength - geometryBytes)
        {
            throw new InvalidDataException("Native effect node auxiliary ranges contradict their original contiguous allocations.");
        }
        arena.Validate();
        length = checked(emitterBytes + geometryBytes);
        originalTraversalPositions = CaptureTraversalPositions(arena);
        original = arena.OpenReadWindow(first, length);
        try
        {
            originalContext = originalTask.OpenPayloadReadWindow();
        }
        catch
        {
            original.Dispose();
            throw;
        }
    }

    internal void AllocatedPilotGeometry(int node) => NativeBattlePilotVisualLifetimes.Allocated(memory.Arena!, Pointer(node), 0);

    internal NativeBattlePilotVisualIdentity PilotGeometryIdentity(NativeBattlePilotVisualIdentity task, int node, int instance)
    {
        NativeBattlePilotVisualIdentity row = NativeBattlePilotVisualLifetimes.Identity(task.Effect, memory.Arena!, Pointer(node), 0);
        return task with { Primitive = unchecked(node * 65537 + instance), ResourceGeneration = row.Generation };
    }

    internal byte Byte(int offset) => unchecked((byte)ReadScalar(offset, 1));
    internal NativeBattleEffectMemory CaptureProcessMemory() => memory with { NodeScratch2793E30 = scratch };

    internal void PublishProcessMemory(NativeBattleEffectMemory updated)
    {
        memory = updated;
        scratch = updated.NodeScratch2793E30;
    }

    internal ushort Word(int offset) => unchecked((ushort)ReadScalar(offset, 2));
    internal uint Dword(int offset) => ReadScalar(offset, 4);
    internal BattleExecutionReference.NodeContext Context
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return originalNodeContext ?? throw new InvalidDataException("Effect node task has no captured context reference.");
        }
    }

    internal int ReadTraversalPosition(int offset)
    {
        Require(offset, 1);
        if (traversalPositions.TryGetValue(offset, out BattleExecutionReference.TraversalPosition? written))
        {
            return written.Value;
        }
        if (cells.ContainsKey(offset))
        {
            throw new InvalidDataException("Effect node traversal position was overwritten by a byte store.");
        }
        return originalTraversalPositions.TryGetValue(offset, out BattleExecutionReference.TraversalPosition? captured)
            ? captured.Value
            : throw new InvalidDataException("Effect node traversal position has no captured owner.");
    }

    private Dictionary<int, BattleExecutionReference.TraversalPosition> CaptureTraversalPositions(NativeBattleEffectArena arena)
    {
        bool routed = arena.TryEffectiveRoute(first, length, out NativeBattleEffectArenaTransaction? transaction, out int routedOffset);
        IEnumerable<KeyValuePair<int, BattleExecutionReferenceEntry>> entries = routed ? transaction!.EnumerateExecutionReferences() : arena.EnumerateCommittedExecutionReferences();
        int start = routed ? routedOffset : first;
        Dictionary<int, BattleExecutionReference.TraversalPosition> positions = new();
        foreach ((int offset, BattleExecutionReferenceEntry entry) in NativeBattleEffectArena.ProjectExecutionReferences(entries, start, length))
        {
            if (entry.Width == 1 && entry.Reference is BattleExecutionReference.TraversalPosition position)
            {
                positions.Add(checked(first + offset), position);
            }
        }
        return positions;
    }

    internal void WriteTraversalPosition(int offset, int value)
    {
        Require(offset, 1);
        BattleExecutionReference.TraversalPosition position = new(value);
        if (position.EncodeOriginalByte() is { } bytes)
        {
            Store(offset, new(bytes[0], true));
        }
        else
        {
            Store(offset, Cell(offset) with { Known = false });
        }
        traversalPositions[offset] = position;
    }

    internal NativeBattleEffectNodeVector ReadSourceAnchor(int selector)
    {
        if ((uint)selector > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(selector));
        }
        int offset = 0x1D4 + selector * 16;
        uint x = ContextDword(offset);
        uint y = ContextDword(offset + 4);
        uint z = ContextDword(offset + 8);
        Span<byte> data = stackalloc byte[4];
        Span<bool> known = stackalloc bool[4];
        ReadContextBytes(offset + 12, data, known);
        return new(x, y, z, BinaryPrimitives.ReadUInt32LittleEndian(data), KnownBytes(known));
    }

    internal void WriteAnchorPadding(int offset, NativeBattleEffectNodeVector anchor)
    {
        Require(offset, 4);
        for (int index = 0; index < 4; index++)
        {
            Store(offset + index, new(unchecked((byte)(anchor.Padding >> (8 * index))), anchor.IsPaddingByteKnown(index)));
        }
    }

    internal static byte KnownBytes(ReadOnlySpan<bool> known)
    {
        byte mask = 0;
        for (int index = 0; index < known.Length; index++)
        {
            if (known[index])
            {
                mask |= (byte)(1 << index);
            }
        }
        return mask;
    }

    internal ushort ContextWord(int offset) => unchecked((ushort)ReadContext(offset, 2));
    internal uint ContextDword(int offset) => ReadContext(offset, 4);
    internal void ContextWord(int offset, ushort value) => WriteContext(offset, value, 2);
    internal void ContextDword(int offset, uint value) => WriteContext(offset, value, 4);

    private uint ReadContext(int offset, int width)
    {
        Span<byte> data = stackalloc byte[4];
        Span<bool> known = stackalloc bool[4];
        ReadContextBytes(offset, data[..width], known[..width]);
        return width == 2 ? BinaryPrimitives.ReadUInt16LittleEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data);
    }

    private void ReadContextBytes(int offset, Span<byte> data, Span<bool> known)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        int address = checked(ContextOffset + offset);
        originalContext.ReadWithKnownness(address - 12, data, known);
        for (int index = 0; index < data.Length; index++)
        {
            if (contextBytes.TryGetValue(address + index, out byte value))
            {
                data[index] = value;
                known[index] = true;
            }
        }
    }

    private void WriteContext(int offset, uint value, int width)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        int address = checked(ContextOffset + offset);
        originalTask.RequirePayloadRange(address, width);
        contextStores.Add(new(address, value, width));
        for (int index = 0; index < width; index++)
        {
            contextBytes[address + index] = unchecked((byte)(value >> (index * 8)));
        }
    }

    internal void Byte(int offset, byte value) => WriteScalar(offset, value, 1);
    internal void Word(int offset, ushort value) => WriteScalar(offset, value, 2);
    internal void Dword(int offset, uint value) => WriteScalar(offset, value, 4);
    internal void Clear(int offset, int count)
    {
        Require(offset, count);
        for (int index = 0; index < count; index++)
        {
            Store(offset + index, new(0, true));
        }
    }
    internal bool UseSharedScratch { get; }
    internal NativeBattleTheEnd85SpawnScratchObserver? SpawnScratchObserver { get; init; }
    internal NativeBattleVector ReadPlacementEuler() => (scratch ?? NativeBattleEffectNodeScratch.Unknown()).ReadEuler();
    internal void WritePlacementEuler(NativeBattleVector angles)
    {
        if (UseSharedScratch)
        {
            scratch = (scratch ?? NativeBattleEffectNodeScratch.Unknown()).WritePlacement(angles);
        }
    }
    internal void WriteProjectionFlags(uint flags)
    {
        if (UseSharedScratch)
        {
            scratch = (scratch ?? NativeBattleEffectNodeScratch.Unknown()).WriteFlags(flags);
        }
    }
    internal void WriteQuadMatrix(NativeBattleActionMatrix matrix)
    {
        if (UseSharedScratch)
        {
            scratch = (scratch ?? NativeBattleEffectNodeScratch.Unknown()).WriteQuadMatrix(matrix);
        }
    }

    internal void WriteScratchPrefix(int offset, ReadOnlySpan<byte> bytes)
    {
        if (!UseSharedScratch)
        {
            throw new InvalidOperationException("Native scratch publication requires its shared physical owner.");
        }
        scratch = (scratch ?? NativeBattleEffectNodeScratch.Unknown()).WritePrefix(offset, bytes);
    }

    internal byte[] ReadScratchPrefix(int offset, int count) => (scratch ?? NativeBattleEffectNodeScratch.Unknown()).ReadPrefix(offset, count);

    internal void WriteSpriteMatrix(NativeBattleActionMatrix matrix)
    {
        if (UseSharedScratch)
        {
            scratch = (scratch ?? NativeBattleEffectNodeScratch.Unknown()).WriteSpriteMatrix(matrix);
            byte[] rotation = new byte[8];
            for (int index = 0; index < 4; index++)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteInt16LittleEndian(rotation.AsSpan(index * 2), matrix.Rotation[index]);
            }
            scratch = scratch.WritePrefix(32, rotation);
        }
    }

    internal INativeBattleCuragaSpriteGeometry ProjectedSpriteGeometry(int node, uint resourceAddress, ImmutableArray<byte> resource, ushort phase, NativeBattleCameraProjection projection) => ProjectedSpriteGeometry(node, resourceAddress, new NativeBattleGfSourceReader(resource), phase, projection);

    internal INativeBattleCuragaSpriteGeometry ProjectedSpriteGeometry(int node, uint resourceAddress, NativeBattleGfSourceReader resource, ushort phase, NativeBattleCameraProjection projection)
    {
        int offset = node + 0xAC + 18;
        NodeByte low = Cell(offset);
        NodeByte high = Cell(offset + 1);
        short? padding = low.Known && high.Known ? unchecked((short)(low.Value | high.Value << 8)) : null;
        return new ProjectedSpriteRegisters(this, resourceAddress, resource, phase, projection, padding);
    }

    private sealed class ProjectedSpriteRegisters(NativeBattleEffectNodeMemory owner, uint resourceAddress, NativeBattleGfSourceReader resource, ushort phase, NativeBattleCameraProjection projection, short? sourcePadding) : INativeBattleCuragaSpriteGeometry, INativeBattleCuragaSpriteSourceGeometry
    {
        private NativeBattleEffectArena context = NativeBattleEffectArena.Clear().MarkUnknown(0, 180);
        private NativeBattleGeometryRegisterStep registers = null!;
        private NativeBattleScriptedGraphicsMemory controls = null!;
        private NativeBattleActionMatrix main = null!;
        public NativeBattleActionMatrix PilotMatrix { get; private set; } = null!;

        public void Begin(NativeBattleActionMatrix source, NativeBattleActionMatrix rolled)
        {
            NativeBattleEffectMemory memory = owner.CaptureProcessMemory();
            controls = memory.ScriptedGraphics ?? throw new NotSupportedException("Native projected sprites require their actual projection controls.");
            registers = new(memory.GeometryRegisters ?? throw new NotSupportedException("Native projected sprites require their canonical geometry controls."), memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native projected sprites require their canonical data registers."));
            registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, source, true, true, sourcePadding) };
            context = NativeBattleEffectNodeContextMemory.Capture(memory);
            context = Dword(context, 0, resourceAddress);
            context = Word(context, 4, phase);
            context = Word(context, 0x24, 0);
            context = Word(context, 0x26, resource.UShort(8));
            int frame = resource.UShort(10 + phase * 2);
            context = Word(context, 0x28, resource.UShort(12 + phase * 2));
            uint descriptor = resource.UInt(frame);
            context = Dword(context, 0x2C, checked(resourceAddress + (uint)frame + 4));
            context = Dword(context, 0x30, descriptor & 0x7FFFFFFF);
            context = Word(context, 0x24, (descriptor & 0x80000000) == 0 ? (ushort)0 : (ushort)0x100);
            for (int index = 0; index < 4; index++)
            {
                context = Word(context, 0x48 + index * 8, 0);
            }
            main = rolled;
            context = Matrix(context, 0x84, rolled).MarkUnknown(0x96, 2);
            context = Dword(context, 0x1C, 0x808080);
            context = Dword(context, 0x20, resource.UInt(4));
            context = Dword(Dword(Dword(Dword(Dword(context, 0xB0, 0), 0xAC, 0), 0xA4, 4096), 0xA8, 0), 0x3C, uint.MaxValue);
            Publish();
        }

        public NativeBattleCuragaSpriteTriple ProjectQuad(ReadOnlySpan<byte> quad)
        {
            NativeBattleActionMatrix local = NativeBattlePoseMatrices.ModuleSpriteQuadCamera(NativeBattleCuragaMatrices.Identity8DD770(), quad);
            for (int index = 0; index < 9; index++)
            {
                context = Word(context, 0x64 + index * 2, unchecked((ushort)local.Rotation[index]));
            }
            ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(quad.Slice(14));
            if ((flags & 0xC00) != 0)
            {
                short angle = BinaryPrimitives.ReadInt16LittleEndian(quad.Slice(12));
                if (angle == 0 || unchecked((int)ReadDword(0xAC)) != angle)
                {
                    context = Dword(Dword(Dword(context, 0xA4, unchecked((uint)NativeBattleCameraMath.Cosine(angle))), 0xA8, unchecked((uint)NativeBattleCameraMath.Sine(angle))), 0xAC, unchecked((uint)(int)angle));
                }
            }
            short width = (short)(8 * quad[0]);
            short height = (short)(8 * quad[2]);
            NativeBattleVector[] corners = [new(unchecked((short)-width), unchecked((short)-height), 0), new(width, unchecked((short)-height), 0), new(unchecked((short)-width), height, 0), new(width, height, 0)];
            for (int index = 0; index < 4; index++)
            {
                context = Word(Word(context, 0x44 + index * 8, unchecked((ushort)corners[index].X)), 0x46 + index * 8, unchecked((ushort)corners[index].Y));
            }
            int dx = unchecked(8 * quad[0] + 16 * BinaryPrimitives.ReadInt16LittleEndian(quad.Slice(8)));
            int dy = unchecked(8 * quad[2] + 16 * BinaryPrimitives.ReadInt16LittleEndian(quad.Slice(10)));
            context = Dword(Dword(Dword(context, 0x78, unchecked((uint)dx)), 0x7C, unchecked((uint)dy)), 0x80, 0);
            registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, main, true, false, null) };
            for (int column = 0; column < 3; column++)
            {
                registers = NativeBattleGeometry.LoadIrColumn(registers, ReadWord(0x64 + column * 2), ReadWord(0x6A + column * 2), ReadWord(0x70 + column * 2));
                registers = NativeBattleGeometry.Transform(registers, false, true);
                for (int row = 0; row < 3; row++)
                {
                    context = Word(context, 0x64 + row * 6 + column * 2, unchecked((ushort)registers.Colors.Ir[row]!.Value));
                }
            }
            registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, main, false, true, null) };
            registers = NativeBattleGeometry.LoadVector(registers, 0, new(unchecked((short)dx), unchecked((short)dy), 0), 0);
            registers = NativeBattleGeometry.Transform(registers);
            for (int axis = 0; axis < 3; axis++)
            {
                context = Dword(context, 0x78 + axis * 4, unchecked((uint)registers.Colors.Mac[axis]!.Value));
            }
            NativeBattleActionMatrix current = new(Enumerable.Range(0, 9).Select(index => unchecked((short)ReadWord(0x64 + index * 2))).ToImmutableArray(), unchecked((int)ReadDword(0x78)), unchecked((int)ReadDword(0x7C)), unchecked((int)ReadDword(0x80)), 4096);
            PilotMatrix = current;
            registers = registers with { Geometry = NativeBattleGeometry.LoadMatrix(registers.Geometry, current, true, true, Padding(0x76)) };
            for (int index = 0; index < 3; index++)
            {
                registers = NativeBattleGeometry.LoadVector(registers, index, corners[index], Padding(0x4A + index * 8));
            }
            registers = NativeBattleGeometry.ProjectTriple(registers, projection, controls.Dqa, controls.Dqb);
            uint projectedFlags = registers.Colors.Flags!.Value;
            context = Dword(context, 0x40, projectedFlags);
            ImmutableArray<NativeBattleModuleProjectedVertex> projected = Enumerable.Range(0, 3).Select(index => new NativeBattleModuleProjectedVertex(registers.Geometry.Sxy[index]!.Value, unchecked((ushort)registers.Geometry.Sz[index + 1]!.Value), projectedFlags)).ToImmutableArray();
            Publish();
            return new(projected, projectedFlags);
        }

        public NativeBattleModuleProjectedVertex ProjectFourth()
        {
            registers = NativeBattleGeometry.LoadVector(registers, 0, new(unchecked((short)ReadWord(0x5C)), unchecked((short)ReadWord(0x5E)), unchecked((short)ReadWord(0x60))), Padding(0x62));
            registers = NativeBattleGeometry.ProjectSingle(registers, projection, controls.Dqa, controls.Dqb);
            NativeBattleModuleProjectedVertex projected = new(registers.Geometry.Sxy[2]!.Value, unchecked((ushort)registers.Geometry.Sz[3]!.Value), registers.Colors.Flags!.Value);
            Publish();
            return projected;
        }

        public int AverageDepth()
        {
            registers = NativeBattleGeometry.Average45E610(registers, controls.Zsf4 ?? throw new NotSupportedException("Native projected sprites require their actual four-depth scale."));
            int depth = unchecked((int)registers.Geometry.Otz!.Value);
            context = Dword(context, 0x3C, unchecked((uint)depth));
            Publish();
            return depth;
        }

        private void Publish()
        {
            NativeBattleEffectMemory memory = owner.CaptureProcessMemory() with { GeometryRegisters = registers.Geometry, ScriptedColorRegisters = registers.Colors };
            owner.PublishProcessMemory(NativeBattleEffectNodeContextMemory.Publish(memory, context));
        }

        private ushort ReadWord(int offset) => BinaryPrimitives.ReadUInt16LittleEndian(context.Read(offset, 2));
        private uint ReadDword(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(context.Read(offset, 4));
        private short? Padding(int offset)
        {
            (byte[] bytes, bool[] known) = context.ReadSnapshot(offset, 2);
            return known.All(value => value) ? BinaryPrimitives.ReadInt16LittleEndian(bytes) : null;
        }
        private static NativeBattleEffectArena Matrix(NativeBattleEffectArena view, int offset, NativeBattleActionMatrix matrix)
        {
            for (int index = 0; index < 9; index++)
            {
                view = Word(view, offset + index * 2, unchecked((ushort)matrix.Rotation[index]));
            }
            return Dword(Dword(Dword(view, offset + 20, unchecked((uint)matrix.X)), offset + 24, unchecked((uint)matrix.Y)), offset + 28, unchecked((uint)matrix.Z));
        }
        private static NativeBattleEffectArena Word(NativeBattleEffectArena view, int offset, ushort value)
        {
            Span<byte> bytes = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
            return view.Write(offset, bytes);
        }
        private static NativeBattleEffectArena Dword(NativeBattleEffectArena view, int offset, uint value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            return view.Write(offset, bytes);
        }
    }

    internal void MarkUnknown(int offset, int count)
    {
        Require(offset, count);
        for (int index = 0; index < count; index++)
        {
            NodeByte current = Cell(offset + index);
            Store(offset + index, current with { Known = false });
        }
    }

    internal void Copy(int source, int destination, int count)
    {
        Require(source, count);
        Require(destination, count);
        if ((count & 3) != 0)
        {
            throw new InvalidDataException("Native effect forward copy requires its original DWORD count.");
        }
        Span<NodeByte> word = stackalloc NodeByte[4];
        for (int offset = 0; offset < count; offset += 4)
        {
            for (int lane = 0; lane < 4; lane++)
            {
                word[lane] = Cell(source + offset + lane);
            }
            for (int lane = 0; lane < 4; lane++)
            {
                Store(destination + offset + lane, word[lane]);
            }
        }
    }

    internal uint Pointer(int offset)
    {
        Require(offset, 1);
        return checked(arenaAddress + (uint)offset);
    }

    internal int Offset(uint pointer)
    {
        if (pointer < arenaAddress)
        {
            throw new InvalidDataException("Native effect node link is not an effect-arena pointer.");
        }
        int offset = checked((int)(pointer - arenaAddress));
        Require(offset, 1);
        return offset;
    }

    internal void Link882930(int node, ushort kind)
    {
        Word(node + 8, kind);
        uint pointer = Pointer(node);
        if (ContextDword(0x2C) == 0)
        {
            ContextDword(0x2C, pointer);
            ContextDword(0x30, pointer);
        }
        else
        {
            uint previous = ContextDword(0x30);
            Dword(node, previous);
            Dword(Offset(previous) + 4, pointer);
            ContextDword(0x30, pointer);
        }
    }

    internal void Unlink882960(int node)
    {
        uint previous = Dword(node);
        uint next = Dword(node + 4);
        if (previous == 0)
        {
            ContextDword(0x2C, next);
        }
        else
        {
            Dword(Offset(previous) + 4, next);
        }
        if (next == 0)
        {
            ContextDword(0x30, previous);
        }
        else
        {
            Dword(Offset(next), previous);
        }
    }

    internal NativeBattleEffectNodeMemoryWrite FlushStorage()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        NativeBattleEffectArena arena = memory.Arena!;
        if (dirtyCells.Count != 0)
        {
            using NativeBattleEffectArenaTransaction publication = NativeBattleEffectArenaTransaction.CreatePrivateChild(arena);
            Span<byte> values = stackalloc byte[256];
            Span<bool> known = stackalloc bool[256];
            foreach (int offset in dirtyCells)
            {
                if (dirtyCells.Contains(offset - 1))
                {
                    continue;
                }
                int start = offset;
                do
                {
                    int count = 0;
                    do
                    {
                        NodeByte cell = cells[start + count];
                        values[count] = cell.Value;
                        known[count] = cell.Known;
                        count++;
                    }
                    while (count < values.Length && dirtyCells.Contains(start + count));
                    publication.WriteWithKnownness(start, values[..count], known[..count]);
                    start += count;
                }
                while (dirtyCells.Contains(start));
            }
            foreach ((int offset, BattleExecutionReference.TraversalPosition position) in traversalPositions)
            {
                if (dirtyCells.Contains(offset))
                {
                    publication.WriteExecutionReference(offset, 1, position, position.EncodeOriginalByte());
                }
            }
            arena = publication.Freeze();
            dirtyCells.Clear();
        }
        NativeBattleEffectHierarchy hierarchy = new(effect.Pools);
        NativeBattleModulePoolTask task = hierarchy.Read(taskAddress);
        Span<byte> contextStore = stackalloc byte[4];
        foreach (ContextStore store in contextStores)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(contextStore, store.Value);
            task.WriteRetainedBytes(store.Offset, contextStore[..store.Width]);
        }
        contextStores.Clear();
        return new(memory with { Arena = arena, NodeScratch2793E30 = scratch }, effect with { Pools = hierarchy.Pools });
    }

    private NodeByte Cell(int offset)
    {
        Require(offset, 1);
        if (cells.TryGetValue(offset, out NodeByte cell))
        {
            return cell;
        }
        Span<byte> data = stackalloc byte[1];
        Span<bool> known = stackalloc bool[1];
        original.ReadWithKnownness(offset - first, data, known);
        return new(data[0], known[0]);
    }

    private uint ReadScalar(int offset, int width)
    {
        Require(offset, width);
        uint value = 0;
        for (int index = 0; index < width; index++)
        {
            NodeByte cell = Cell(offset + index);
            if (!cell.Known)
            {
                throw new NotSupportedException("Native effect node read requires its actual prior bytes at the selected pointer.");
            }
            value |= (uint)cell.Value << (index * 8);
        }
        return value;
    }

    private void WriteScalar(int offset, uint value, int width)
    {
        Require(offset, width);
        for (int index = 0; index < width; index++)
        {
            Store(offset + index, new(unchecked((byte)(value >> (index * 8))), true));
        }
    }

    private void Store(int offset, NodeByte value)
    {
        traversalPositions.Remove(offset);
        cells[offset] = value;
        dirtyCells.Add(offset);
        NativeBattleTelemetry.Record(1005, NativeBattleTrafficKind.CpuCopyPayload, 1);
    }

    private void Require(int offset, int count)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (count < 0 || offset < first || offset - first > length - count)
        {
            throw new InvalidDataException("Native effect node access leaves its two original auxiliary ranges.");
        }
    }

    public void Dispose()
    {
        if (!disposed)
        {
            original.Dispose();
            originalContext.Dispose();
            disposed = true;
        }
    }
}
