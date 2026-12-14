using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public static class NativeBattleDuelEchoDrawing
{
    internal static TFrame Draw7EE0<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, NativeBattleModelGeometrySource section, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, bool frozen, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null, Func<TFrame, uint, ReadOnlySpan<byte>, TFrame>? writeCpu = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, section, null, readSection, scratchMaximum, view, projection, writeCpu, null, submitCommon, zsf3, zsf4, readStaging, writeStaging, 64, 32, !frozen, pilotIdentity, pilotHistoryGeneration);
    }

    public static TFrame Draw6A2760<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, uint sectionAddress, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, uint, ImmutableArray<byte>, TFrame> writeCpu, Func<TFrame, uint, int, (byte[] Data, bool[] Known)> readCpu, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, null, sectionAddress, readSection, scratchMaximum, view, projection, (current, address, bytes) => writeCpu(current, address, ImmutableArray.Create(bytes)), (current, address) => NativeBattleDuelEchoWalker.Decode(readCpu(current, address, 8)), submitCommon, zsf3, zsf4, readStaging, writeStaging, 512, 256, true, pilotIdentity, pilotHistoryGeneration);
    }

    public static TFrame Draw697520<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, uint sectionAddress, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, uint, ImmutableArray<byte>, TFrame> writeCpu, Func<TFrame, uint, int, (byte[] Data, bool[] Known)> readCpu, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, null, sectionAddress, readSection, scratchMaximum, view, projection, (current, address, bytes) => writeCpu(current, address, ImmutableArray.Create(bytes)), (current, address) => NativeBattleDuelEchoWalker.Decode(readCpu(current, address, 8)), submitCommon, zsf3, zsf4, readStaging, writeStaging, 1152, 576, true, pilotIdentity, pilotHistoryGeneration);
    }

    public static TFrame Draw7EE0<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, uint sectionAddress, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, uint, ImmutableArray<byte>, TFrame> writeCpu, Func<TFrame, uint, int, (byte[] Data, bool[] Known)> readCpu, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, bool frozen, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, null, sectionAddress, readSection, scratchMaximum, view, projection, (current, address, bytes) => writeCpu(current, address, ImmutableArray.Create(bytes)), (current, address) => NativeBattleDuelEchoWalker.Decode(readCpu(current, address, 8)), submitCommon, zsf3, zsf4, readStaging, writeStaging, 64, 32, !frozen, pilotIdentity, pilotHistoryGeneration);
    }

    internal static TFrame Draw6A2760<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, NativeBattleModelGeometrySource section, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null, Func<TFrame, uint, ReadOnlySpan<byte>, TFrame>? writeCpu = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, section, null, readSection, scratchMaximum, view, projection, writeCpu, null, submitCommon, zsf3, zsf4, readStaging, writeStaging, 512, 256, true, pilotIdentity, pilotHistoryGeneration);
    }

    internal static TFrame Draw697520<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, NativeBattleModelGeometrySource section, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null, Func<TFrame, uint, ReadOnlySpan<byte>, TFrame>? writeCpu = null)
    {
        return Draw(frame, model, echoAddress, echoOffset, readEcho, storeEcho, section, null, readSection, scratchMaximum, view, projection, writeCpu, null, submitCommon, zsf3, zsf4, readStaging, writeStaging, 1152, 576, true, pilotIdentity, pilotHistoryGeneration);
    }

    private static TFrame Draw<TFrame>(TFrame frame, NativeBattleGraphicsModel model, uint echoAddress, int echoOffset, Func<TFrame, NativeBattleModulePoolTask> readEcho, Func<TFrame, NativeBattleModulePoolTask, IReadOnlyList<(int Offset, int Length)>, TFrame> storeEcho, NativeBattleModelGeometrySource? section, uint? sectionAddress, Func<TFrame, int, int, byte[]> readSection, ushort scratchMaximum, NativeBattleActionMatrix view, NativeBattleCameraProjection projection, Func<TFrame, uint, ReadOnlySpan<byte>, TFrame>? writeCpu, Func<TFrame, uint, NativeBattleDuelEchoProjectedVertex>? readCpu, Func<TFrame, NativeBattleGfGeometryBatch, TFrame> submitCommon, short zsf3, short zsf4, Func<TFrame, NativeBattleFileStaging> readStaging, Func<TFrame, NativeBattleFileStaging, TFrame> writeStaging, int historyStride, int preparedOffset, bool completeHistory = true, NativeBattlePilotVisualIdentity? pilotIdentity = null, Func<int, long>? pilotHistoryGeneration = null)
    {
        const int meshCursor = 44;
        NativeBattleTemporaryAllocation temporary = NativeBattleTemporaryMemory.Allocate5082B0(readStaging(frame), 116);
        frame = writeStaging(frame, temporary.Staging);
        uint vertices = checked(0x196B018u - (uint)scratchMaximum * 8);
        NativeBattleActionMatrix world = model.GeometryWorldMatrix ?? throw new NotSupportedException("Native Duel echo requires its current model matrix64.");
        NativeBattleActionMatrix basis = NativeBattleGfMatrices.Compose56C2F0(view, world);
        uint mask = model.SequenceState?.MeshMask124 ?? throw new NotSupportedException("Native Duel echo requires its current model mesh mask124.");
        (byte[] data, bool[] known) = readStaging(frame).ReadSnapshot(temporary.Address, 116);
        NativeBattleModulePoolTask context = new(0, 0, null, 0, data.ToImmutableArray());
        for (int index = 0; index < known.Length; index++)
        {
            if (!known[index])
            {
                context = context.MarkPayloadUnknown(index + 12, 1);
            }
        }
        context = Matrix(context, 12, basis).WriteDword(48, vertices).WriteWord(56, 0).WriteWord(58, 0).WriteWord(60, 320).WriteWord(62, 216).WriteDword(68, mask).WriteDword(120, echoAddress);
        foreach ((int offset, int length) in new (int, int)[] { (12, 18), (32, 12), (48, 4), (56, 8), (68, 4), (120, 4) })
        {
            StoreContext(context, offset, length);
        }
        NativeBattleModulePoolTask echo = readEcho(frame);
        int histories = echo.ReadByte(echoOffset + 1);
        int amount = 2048;
        NativeBattleModelGeometrySource? liveSection = null;
        for (int history = 0; history < histories; history++, amount -= 1024)
        {
            uint color = model.Color40 ?? throw new NotSupportedException("Native Duel echo requires its actual model color40.");
            context = context.WriteDword(64, Scale45E9D0(color, amount + (amount >> 1)));
            StoreContext(context, 64, 4);
            int bank = NativeBattleDuelEcho.ReadHistoryOffset(echo, echoOffset, history, historyStride);
            context = context.WriteDword(124, checked(echoAddress + (uint)(bank - echoOffset)));
            StoreContext(context, 124, 4);
            int count = echo.ReadByte(echoOffset + 4);
            List<(int Offset, int Length)> writes = [];
            for (int bone = 0; bone < count; bone++)
            {
                int source = checked(bank + bone * 32);
                NativeBattleActionMatrix prepared = NativeBattleDuelEchoProjection.ComposeHistory460820(basis, NativeBattleDuelEchoWalker.Matrix(echo, source));
                int destination = checked(source + preparedOffset);
                echo = Matrix(echo, destination, prepared);
                writes.Add((destination - echoOffset, 18));
                writes.Add((destination + 20 - echoOffset, 12));
            }
            frame = storeEcho(frame, echo, writes);
            liveSection ??= section is { } selected ? selected.Owner.Cpu is { IsOwnedResource: true } ? selected : NativeBattleModelGeometrySource.OpenShared(selected.Owner, (offset, length) => readSection(frame, offset, length)) : NativeBattleModelGeometrySource.FromNumeric(sectionAddress ?? throw new InvalidDataException("Native Duel echo requires its selected geometry source."), (offset, length) => readSection(frame, offset, length));
            context = NativeBattleDuelEchoWalker.DrawProjected(context, meshCursor, liveSection.Value, echo, echoOffset, history, projection, (offset, bytes) =>
            {
                if (offset < 0 || bytes.Length > scratchMaximum * 8 - offset)
                {
                    throw new InvalidDataException("Native Duel echo projected write leaves its actual507010 CPU allocation.");
                }
                uint address = checked(vertices + (uint)offset);
                if (writeCpu is null)
                {
                    readStaging(frame).Write(address, bytes);
                }
                else
                {
                    frame = writeCpu(frame, address, bytes);
                }
            }, offset =>
            {
                if (offset < 0 || offset > scratchMaximum * 8 - 8)
                {
                    throw new InvalidDataException("Native Duel echo projected read leaves its actual507010 CPU allocation.");
                }
                uint address = checked(vertices + (uint)offset);
                return readCpu is null ? NativeBattleDuelEchoWalker.ReadProjected(readStaging(frame), address) : readCpu(frame, address);
            }, batch => frame = submitCommon(frame, batch), 17, 0, zsf3, zsf4, StoreContext, historyStride, preparedOffset, pilotIdentity: pilotIdentity is { } identity ? identity with { Primitive = unchecked(identity.Primitive * 397 + bank), ResourceGeneration = pilotHistoryGeneration?.Invoke(bank) ?? identity.ResourceGeneration } : null);
        }
        frame = writeStaging(frame, NativeBattleTemporaryMemory.Release5082D0(readStaging(frame), 116));
        if (!completeHistory)
        {
            return frame;
        }
        bool decrement = echo.ReadByte(echoOffset) == 0 && echo.ReadByte(echoOffset + 1) != 0;
        echo = NativeBattleDuelEcho.CompleteDraw6A2760(echo, echoOffset);
        return storeEcho(frame, echo, decrement ? [(0, 2)] : [(0, 1)]);

        void StoreContext(NativeBattleModulePoolTask current, int offset, int length)
        {
            // The temporary task is bounded to 116 bytes. Copy just this store, including partial
            // projected rows, without materializing a snapshot of every unknown range per corner.
            Span<byte> bytes = stackalloc byte[length];
            Span<bool> known = stackalloc bool[length];
            current.ReadWithKnownness(offset, bytes, known);
            NativeBattleFileStaging staging = readStaging(frame);
            uint address = checked(temporary.Address + (uint)(offset - 12));
            int start = 0;
            while (start < length)
            {
                bool resolved = known[start];
                int end = start + 1;
                while (end < length && known[end] == resolved)
                {
                    end++;
                }
                if (resolved)
                {
                    staging.Write(checked(address + (uint)start), bytes[start..end]);
                }
                else
                {
                    staging.MarkUnknown(checked(address + (uint)start), end - start);
                }
                start = end;
            }

            // Only the mesh cursor is written as a resource pointer by the walker. Numeric
            // stores above already invalidate any previous pointer at the same address.
            if (offset == meshCursor)
            {
                foreach ((int field, NativeBattleResourcePointer pointer) in current.EnumerateResourcePointers())
                {
                    if (field == meshCursor)
                    {
                        staging.SetResourcePointerMetadata(address, pointer);
                        break;
                    }
                }
            }
            if (section is null)
            {
                // External drivers may observe each store. The hosted path already owns this staging instance.
                frame = writeStaging(frame, staging);
            }
        }
    }

    private static NativeBattleModulePoolTask Matrix(NativeBattleModulePoolTask task, int offset, NativeBattleActionMatrix matrix)
    {
        for (int index = 0; index < 9; index++)
        {
            task = task.WriteWord(offset + index * 2, unchecked((ushort)matrix.Rotation[index]));
        }
        return task.WriteDword(offset + 20, unchecked((uint)matrix.X)).WriteDword(offset + 24, unchecked((uint)matrix.Y)).WriteDword(offset + 28, unchecked((uint)matrix.Z));
    }

    private static uint Scale45E9D0(uint color, int factor)
    {
        uint result = 0;
        for (int index = 0; index < 3; index++)
        {
            int value = NativePrecision53.RoundInteger((byte)(color >> (index * 8)) * (factor / 4096d));
            result |= (uint)unchecked((byte)Math.Clamp(value, short.MinValue, short.MaxValue)) << (index * 8);
        }
        return result;
    }
}
