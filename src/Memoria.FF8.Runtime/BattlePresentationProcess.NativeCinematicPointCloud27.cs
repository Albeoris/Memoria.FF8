using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) DrawNativeCinematicScanlines37(NativeBattleWaterExecutionFrame frame, int resourceLength, NativeBattleGraphicsState graphics)
    {
        NativeBattleCinematicScanlines37Services services = new((current, command, factor) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic scanlines require their retained color registers.");
            NativeBattleCinematicColorScaleResult scaled = NativeBattleCinematicColorScale.ScaleB66A20(command, factor, registers);
            NativeEffectMemory = memory with { ScriptedColorRegisters = scaled.Registers };
            return new(current, scaled.Color);
        }, (current, output, ordering, batch) =>
        {
            var written = AppendNativeCinematicPackets(current, output, ordering, batch, graphics);
            graphics = written.Graphics;
            return written.Frame;
        });
        NativeBattleWaterSlotBank bank = NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength);
        NativeBattlePilotVisualIdentity identity = NativeBattleCinematicVisualIdentity.Identity(graphics.OriginalEffect!.Binding.Effect, frame, bank, NativeBattleWaterInstructionDispatcher.CurrentIndex(frame, bank));
        return (NativeBattleCinematicScanlines37.Draw(frame, services, identity), graphics);
    }

    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) DrawNativeCinematicPointCloud27(NativeBattleWaterExecutionFrame frame, int resourceLength, NativeBattleGraphicsState graphics)
    {
        using NativeBattleEffectArenaTransaction? arenaTransaction = frame.Arena.Transaction is null ? new(frame.Arena) : null;
        frame = frame with { Arena = arenaTransaction?.View ?? frame.Arena };
        NativeBattlePrimitiveFrame primitiveFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic points require their current ordering table.");
        using NativeBattleLogicalOrderingTransaction? orderingTransaction = primitiveFrame.Pending.Transaction is null ? new(primitiveFrame.Pending) : null;
        if (orderingTransaction is not null)
        {
            graphics = graphics with { PrimitiveFrame = primitiveFrame with { Pending = orderingTransaction.View } };
        }
        NativeBattleCommonPacketTransaction? commonTransaction = null;
        NativeBattleActionMatrix? matrix = null;
        NativeBattleCinematicPointCloud27Services services = new(current =>
        {
            matrix = NativeBattleCinematicAnchor.Prepare(current, NativeBattleWaterInstructionDispatcher.CurrentBank(current, resourceLength));
            return current;
        }, (current, address) =>
        {
            NativeBattleScriptedGraphicsMemory registers = RequireWaterMemory().ScriptedGraphics ?? throw new NotSupportedException("Native cinematic points require their retained depth-cue controls.");
            NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native cinematic points require their actual projection controls.");
            byte[] point = current.Arena.Read(ArenaOffset(address, 6), 6);
            NativeBattleModuleDepthCueVertex projected = NativeBattleModuleProjection.ProjectWithCue45FAA0(matrix ?? throw new InvalidOperationException("Native cinematic point basis has not been prepared."), NativeBattleScriptedMeshPreparation.Vector(point), projection, registers.Dqa, registers.Dqb);
            return new(current, projected.Projected.Screen, projected.Projected.Depth >> 2) { PilotWorld = NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix!, NativeBattleScriptedMeshPreparation.Vector(point)), projection) };
        }, (current, output, ordering, batch) =>
        {
            if (arenaTransaction is not null && ReferenceEquals(current.Arena.Transaction, arenaTransaction))
            {
                current = current with { Arena = arenaTransaction.Freeze() };
            }
            NativeBattleEffectMemory previousMemory = RequireWaterMemory();
            bool common = !(output >= NativeBattleEffectNodeMemory.ArenaAddress && output - NativeBattleEffectNodeMemory.ArenaAddress <= current.Arena.LogicalLength);
            NativeBattleEffectMemory appendMemory = previousMemory;
            if (common && previousMemory.PrimitiveProcess is { CommonTransaction: null } process)
            {
                commonTransaction ??= new(process);
                appendMemory = previousMemory with { PrimitiveProcess = process with { CommonTransaction = commonTransaction } };
            }
            if (common)
            {
                commonTransaction?.BeginCheckpoint();
            }
            if (orderingTransaction is not null)
            {
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.View } };
            }
            (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics, NativeBattleEffectMemory Memory) written;
            try
            {
                written = AppendNativeCinematicPacketsUnpublished(current, output, ordering, batch, graphics, appendMemory);
            }
            catch
            {
                if (common)
                {
                    commonTransaction?.RollbackCheckpoint();
                }
                throw;
            }
            if (common)
            {
                commonTransaction?.CommitCheckpoint();
            }
            NativeBattleEffectMemory acceptedMemory = written.Memory;
            if (commonTransaction is not null && common)
            {
                acceptedMemory = acceptedMemory with { PrimitiveProcess = commonTransaction.Freeze(acceptedMemory.PrimitiveProcess!) };
            }
            graphics = written.Graphics;
            if (orderingTransaction is not null)
            {
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.Freeze() } };
            }
            NativeEffectMemory = acceptedMemory;
            return written.Frame;
        });
        try
        {
            NativeBattleWaterExecutionFrame drawn = NativeBattleCinematicPointCloud27.Draw(frame, services, NativeBattleCinematicVisualIdentity.Identity(graphics.OriginalEffect!.Binding.Effect, frame, NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength), NativeBattleWaterInstructionDispatcher.CurrentIndex(frame, NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength))));
            if (arenaTransaction is not null && ReferenceEquals(drawn.Arena.Transaction, arenaTransaction))
            {
                drawn = drawn with { Arena = arenaTransaction.Freeze() };
            }
            if (orderingTransaction is not null)
            {
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.Freeze() } };
            }
            return (drawn, graphics);
        }
        finally
        {
            try
            {
                if (commonTransaction is not null && NativeEffectMemory?.PrimitiveProcess is { } process && ReferenceEquals(process.CommonTransaction, commonTransaction))
                {
                    NativeEffectMemory = NativeEffectMemory with { PrimitiveProcess = commonTransaction.Freeze(process) };
                }
            }
            finally
            {
                commonTransaction?.Dispose();
            }
        }
    }

    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) DrawNativeCinematicColumns2D(NativeBattleWaterExecutionFrame frame, int resourceLength, NativeBattleGraphicsState graphics)
    {
        NativeBattleWaterSlotBank bank = NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength);
        NativeBattlePilotVisualIdentity identity = NativeBattleCinematicVisualIdentity.Identity(graphics.OriginalEffect!.Binding.Effect, frame, bank, NativeBattleWaterInstructionDispatcher.CurrentIndex(frame, bank));
        frame = NativeBattleCinematicColumns2D.Draw(frame, (current, output, ordering, batch) =>
        {
            var written = AppendNativeCinematicPackets(current, output, ordering, batch, graphics);
            graphics = written.Graphics;
            return written.Frame;
        }, identity);
        return (frame, graphics);
    }

    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) AppendNativeCinematicPackets(NativeBattleWaterExecutionFrame current, uint output, uint? ordering, NativeBattleGfGeometryBatch batch, NativeBattleGraphicsState graphics, ushort flags20 = 0)
    {
        var written = AppendNativeCinematicPacketsUnpublished(current, output, ordering, batch, graphics, RequireWaterMemory(), flags20);
        NativeEffectMemory = written.Memory;
        return (written.Frame, written.Graphics);
    }

    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics, NativeBattleEffectMemory Memory) AppendNativeCinematicPacketsUnpublished(NativeBattleWaterExecutionFrame current, uint output, uint? ordering, NativeBattleGfGeometryBatch batch, NativeBattleGraphicsState graphics, NativeBattleEffectMemory inputMemory, ushort flags20 = 0)
    {
        int? bucket = ordering is uint tableAddress ? OtBucket(tableAddress) : null;
        NativeBattleEffectMemory memory;
        NativeBattlePrimitiveFrame primitiveFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic packets require their current ordering table.");
        if (output >= NativeBattleEffectNodeMemory.ArenaAddress && output - NativeBattleEffectNodeMemory.ArenaAddress <= current.Arena.LogicalLength)
        {
            memory = ReferenceEquals(inputMemory.Arena, current.Arena) && ReferenceEquals(inputMemory.ScriptedEffects, current.Core)
                ? inputMemory
                : inputMemory with { Arena = current.Arena, ScriptedEffects = current.Core };
            batch = PrepareNativeCinematicPacketGeometry(graphics, batch);
            int offset = checked((int)(output - NativeBattleEffectNodeMemory.ArenaAddress));
            graphics = RecordNativeCinematicPackets(graphics, "20DFAB8", 0, offset, batch);
            NativeBattleEffectPacketWrite written = NativeBattleEffectPacketArena.Append(memory, offset, primitiveFrame.Pending, batch, flags20, null, current.Arena.LogicalLength, bucket);
            memory = written.Memory;
            if (!ReferenceEquals(primitiveFrame.Pending, written.Ordering))
            {
                graphics = graphics with { PrimitiveFrame = primitiveFrame with { Pending = written.Ordering } };
            }
        }
        else
        {
            var written = AppendNativeCinematicCommonPackets(graphics, inputMemory.PrimitiveProcess, output, bucket, batch, flags20);
            graphics = written.Graphics;
            memory = inputMemory with { Arena = current.Arena, ScriptedEffects = current.Core, PrimitiveProcess = written.Process };
        }
        if (!ReferenceEquals(current.Arena, memory.Arena) || !ReferenceEquals(current.Core, memory.ScriptedEffects))
        {
            current = current with { Arena = memory.Arena!, Core = memory.ScriptedEffects! };
        }
        return (current, graphics, memory);
    }

    private static (NativeBattleGraphicsState Graphics, NativeBattlePrimitiveProcess Process) AppendNativeCinematicCommonPackets(NativeBattleGraphicsState graphics, NativeBattlePrimitiveProcess? process, uint output, int? bucket, NativeBattleGfGeometryBatch batch, ushort flags20)
    {
        if (process is null)
        {
            throw new NotSupportedException("Native cinematic packets require their current COMMON packet owner.");
        }
        if (process.ByteCursor != output)
        {
            throw new InvalidDataException("Native cinematic output disagrees with its COMMON packet cursor.");
        }
        batch = PrepareNativeCinematicPacketGeometry(graphics, batch);
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic packets require their current ordering table.");
        graphics = RecordNativeCinematicPackets(graphics, process.PacketBank!, process.PacketBuffer, process.ByteCursor!.Value, batch);
        var written = NativeBattleCommonPacketArena.AppendCore(process, frame.Pending, batch, flags20, null, bucket);
        if (!ReferenceEquals(frame.Pending, written.Ordering))
        {
            graphics = graphics with { PrimitiveFrame = frame with { Pending = written.Ordering } };
        }
        return (graphics, written.Process);
    }

    private static NativeBattleGfGeometryBatch PrepareNativeCinematicPacketGeometry(NativeBattleGraphicsState graphics, NativeBattleGfGeometryBatch batch)
    {
        return graphics.OriginalEffect is { Binding.Effect: 331 } ? NativeBattleCinematic33Presentation.Depths(batch) : batch;
    }

    private static NativeBattleGraphicsState RecordNativeCinematicPackets(NativeBattleGraphicsState graphics, string bank, byte buffer, int offset, NativeBattleGfGeometryBatch batch)
    {
        if (graphics.OriginalEffect is { } selected && (selected.Binding.Effect is 208 or 211 or 219 or 228 or 236 or 237 or 243 or 244 or 245 or 246 or 247 || NativeBattleCinematic30Presentation.Owns(selected.Binding.Effect) || NativeBattleCinematic31Presentation.Owns(selected.Binding.Effect) || NativeBattleCinematic33Presentation.Owns(selected.Binding.Effect)))
        {
            graphics = graphics with { OriginalEffect = selected with { PresentationPackets = NativeBattleEffectPresentationPackets.Record(selected.PresentationPackets, bank, buffer, offset, batch) } };
        }
        return graphics;
    }
}
