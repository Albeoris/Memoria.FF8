using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) DrawNativeCinematicGrid28(NativeBattleWaterExecutionFrame frame, int resourceLength, NativeBattleCinematicResources resources, NativeBattleGraphicsState graphics, uint? selectedHandler = null)
    {
        using NativeBattleEffectArenaTransaction? arenaTransaction = frame.Arena.Transaction is null ? new(frame.Arena) : null;
        frame = frame with { Arena = arenaTransaction?.View ?? frame.Arena };
        NativeBattlePrimitiveFrame primitiveFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic grid requires its current ordering table.");
        using NativeBattleLogicalOrderingTransaction? orderingTransaction = primitiveFrame.Pending.Transaction is null ? new(primitiveFrame.Pending) : null;
        if (orderingTransaction is not null)
        {
            graphics = graphics with { PrimitiveFrame = primitiveFrame with { Pending = orderingTransaction.View } };
        }
        NativeBattleActionMatrix? matrix = null;
        long referencedSlotBirth = 0;
        NativeBattleScriptedLightingMemory? lastLighting = null;
        NativeBattleModelRendererRegisters? lastFarColor = null;
        NativeBattleVector lastNormal = default;
        uint lastMaterial = 0;
        NativeBattleScriptedNormalDepthColor.PreparedColor preparedColor = default;
        NativeBattleCommonPacketTransaction? commonTransaction = null;
        NativeBattlePrimitiveProcess? acceptedCommonProcess = null;
        NativeBattleWaterExecutionFrame? acceptedCommonFrame = null;
        NativeBattleCinematicGrid28Services services = new((current, texture) => NativeBattleWaterTextureMetadata.SelectTPageB665C0(current, resources, texture), (current, texture) => new(current, NativeBattleWaterTextureMetadata.ReadClutB66640(current, resources, texture)), (current, selector) =>
        {
            NativeBattleWaterSlotBank bank = NativeBattleWaterInstructionDispatcher.CurrentBank(current, resourceLength);
            int selected = NativeBattleWaterSlots.LookupB65370(current, bank, NativeBattleWaterInstructionDispatcher.CurrentIndex(current, bank), selector);
            if (graphics.OriginalEffect!.Binding.Effect == 219)
            {
                referencedSlotBirth = NativeBattleCinematicVisualIdentity.Identity(219, current, bank, selected).Generation;
            }
            return unchecked(NativeBattleEffectNodeMemory.ArenaAddress + (uint)bank.SlotOffset(current.Arena, selected));
        }, current =>
        {
            NativeBattleCinematicScaledBasisResult prepared = NativeBattleCinematicScaledBasis.Prepare(current, resourceLength);
            current = prepared.Frame;
            matrix = prepared.Matrix;
            return current;
        }, (current, color) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic grid lighting requires its retained color registers.");
            NativeBattleScriptedMaterialStep prepared = NativeBattleScriptedMaterial.Prepare(current, registers, color);
            NativeEffectMemory = memory with { ScriptedLighting = prepared.Lighting, ScriptedColorRegisters = prepared.Registers };
            return prepared.Frame;
        }, (current, near, far, third) =>
        {
            int difference = far - near;
            if (difference == 0)
            {
                difference = 1;
            }
            int quotient = unchecked(far << 12) / difference;
            int coefficient = unchecked(-(unchecked(near * far) / difference) << 8);
            if (third != 0)
            {
                coefficient /= third;
            }
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedGraphicsMemory registers = memory.ScriptedGraphics ?? throw new NotSupportedException("Native cinematic grid lighting requires its retained depth-cue controls.");
            NativeEffectMemory = memory with { ScriptedGraphics = registers with { Dqa = unchecked((short)coefficient), Dqb = unchecked(quotient << 12) } };
            return current;
        }, (current, color) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattlePrimitiveProcess process = memory.PrimitiveProcess ?? throw new NotSupportedException("Native cinematic grid lighting requires its canonical far-color owner.");
            NativeEffectMemory = memory with { PrimitiveProcess = process.PublishModelColor(color) };
            return current;
        }, (current, vertex, normal, material, screen, color, flags) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedGraphicsMemory controls = memory.ScriptedGraphics ?? throw new NotSupportedException("Native cinematic grid projection requires its current depth-cue controls.");
            NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native cinematic grid projection requires its current camera projection.");
            NativeBattleWaterTemporaryFrame temporary = current.TemporaryFrame;
            temporary.Validate();
            Span<byte> position = stackalloc byte[6];
            temporary.ReadInto(checked((int)(vertex - temporary.Address)), position);
            NativeBattleVector point = NativeBattleScriptedMeshPreparation.Vector(position);
            NativeBattleModuleDepthCueVertex projected = NativeBattleModuleProjection.ProjectWithCue45FAA0(matrix ?? throw new InvalidOperationException("Native cinematic grid basis has not been prepared."), point, projection, controls.Dqa, controls.Dqb);
            current = StoreNativeGridDword(current, screen, projected.Projected.Screen);
            current = StoreNativeGridDword(current, flags, projected.Projected.Flags);
            int normalOffset = checked((int)(normal - temporary.Address));
            Span<byte> normalBytes = stackalloc byte[8];
            Span<bool> normalFlags = stackalloc bool[8];
            normalBytes.Clear();
            normalFlags.Clear();
            temporary.ReadWithKnownness(normalOffset, normalBytes, normalFlags);
            if (normalFlags[..6].Contains(false))
            {
                temporary.ReadInto(normalOffset, normalBytes[..6]);
            }
            NativeBattleVector normalVector = NativeBattleScriptedMeshPreparation.Vector(normalBytes);
            uint command = temporary.ReadUInt32(checked((int)(material - temporary.Address)));
            NativeBattleScriptedLightingMemory lighting = memory.ScriptedLighting ?? throw new NotSupportedException("Native cinematic grid projection requires its current lighting controls.");
            NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic grid projection requires its retained normal-color registers.");
            ImmutableArray<byte> packedNormal = registers.NormalInput is { } priorNormal && priorNormal.AsSpan().SequenceEqual(normalBytes) ? priorNormal : ImmutableArray.Create<byte>(normalBytes);
            ImmutableArray<bool> normalKnown = registers.NormalInputKnown is { } priorKnown && priorKnown.AsSpan().SequenceEqual(normalFlags) ? priorKnown : ImmutableArray.Create<bool>(normalFlags);
            if (registers.NormalInput != packedNormal || registers.NormalInputKnown != normalKnown || registers.Material != command)
            {
                registers = registers with { NormalInput = packedNormal, NormalInputKnown = normalKnown, Material = command };
            }
            NativeBattleModelRendererRegisters distant = memory.PrimitiveProcess?.ModelRendererRegisters ?? throw new NotSupportedException("Native cinematic grid projection requires its current far-color controls.");
            if (!ReferenceEquals(lighting, lastLighting) || !ReferenceEquals(distant, lastFarColor) || normalVector != lastNormal || command != lastMaterial)
            {
                preparedColor = NativeBattleScriptedNormalDepthColor.Prepare(lighting, normalVector, command, distant);
                lastLighting = lighting;
                lastFarColor = distant;
                lastNormal = normalVector;
                lastMaterial = command;
            }
            registers = NativeBattleScriptedNormalDepthColor.Transform45EE80(preparedColor, unchecked((short)projected.Cue), registers);
            NativeEffectMemory = memory with { ScriptedColorRegisters = registers };
            current = StoreNativeGridDword(current, color, registers.Rgb[2] ?? throw new NotSupportedException("Native cinematic grid projection did not publish its normal color."));
            return new(current, projected.Projected.Depth >> 2) { PilotWorld = NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix!, point), projection) };
        }, (current, output, ordering, batch) =>
        {
            NativeBattleEffectMemory previousMemory = RequireWaterMemory();
            bool common = !(output >= NativeBattleEffectNodeMemory.ArenaAddress && output - NativeBattleEffectNodeMemory.ArenaAddress <= NativeBattleEffectArena.Length);
            ushort flags = selectedHandler is 0xAAB290 or 0xAAB6D0 ? (ushort)1 : (ushort)0;
            if (orderingTransaction is not null && !ReferenceEquals(graphics.PrimitiveFrame!.Pending, orderingTransaction.View))
            {
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.View } };
            }
            // After projection the cell loop only reads the work arena. COMMON stores cannot change that input.
            if (common && arenaTransaction is not null && orderingTransaction is not null && previousMemory.PrimitiveProcess is { CommonTransaction: null } source)
            {
                commonTransaction ??= new(source);
                commonTransaction.BeginCheckpoint();
                (NativeBattleGraphicsState Graphics, NativeBattlePrimitiveProcess Process) packet;
                try
                {
                    packet = AppendNativeCinematicCommonPackets(graphics, acceptedCommonProcess ?? commonTransaction.View, output, OtBucket(ordering), batch, flags);
                }
                catch
                {
                    commonTransaction.RollbackCheckpoint();
                    throw;
                }
                commonTransaction.CommitCheckpoint();
                acceptedCommonFrame = current;
                acceptedCommonProcess = packet.Process;
                graphics = packet.Graphics;
                return current;
            }

            NativeBattleEffectMemory appendMemory = previousMemory;
            if (common && previousMemory.PrimitiveProcess is { CommonTransaction: null } process)
            {
                commonTransaction ??= new(process);
                appendMemory = previousMemory with { PrimitiveProcess = process with { CommonTransaction = commonTransaction } };
            }
            arenaTransaction?.BeginCheckpoint();
            if (common)
            {
                commonTransaction?.BeginCheckpoint();
            }
            (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics, NativeBattleEffectMemory Memory) written;
            try
            {
                written = AppendNativeCinematicPacketsUnpublished(current, output, ordering, batch, graphics, appendMemory, flags);
            }
            catch
            {
                arenaTransaction?.RollbackCheckpoint();
                if (common)
                {
                    commonTransaction?.RollbackCheckpoint();
                }
                throw;
            }
            arenaTransaction?.CommitCheckpoint();
            if (common)
            {
                commonTransaction?.CommitCheckpoint();
            }
            NativeBattleEffectMemory acceptedMemory = written.Memory;
            if (arenaTransaction is not null)
            {
                acceptedMemory = acceptedMemory with { Arena = arenaTransaction.Freeze() };
            }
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
        NativeBattleWaterSlotBank visualBank = NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength);
        services = services with { PilotIdentity = NativeBattleCinematicVisualIdentity.Identity(graphics.OriginalEffect!.Binding.Effect, frame, visualBank, NativeBattleWaterInstructionDispatcher.CurrentIndex(frame, visualBank)) };
        if (graphics.OriginalEffect!.Binding.Effect == 219)
        {
            services = services with { PilotResourceGeneration = () => referencedSlotBirth };
        }
        NativeBattleEffectArena? publishedArena = null;
        try
        {
            NativeBattleWaterExecutionFrame drawn = selectedHandler switch
            {
                null => NativeBattleCinematicGrid28.Draw(frame, services),
                0xAAB290 => NativeBattleApocalypse221Grid.Draw51(frame, services),
                0xAAB6D0 => NativeBattleApocalypse221Grid.Draw68(frame, services, resources.ReadStatic(0x186D4FC, 17).ToArray().ToImmutableArray()),
                0xAC2230 => NativeBattleCinematicGrid28.DrawEnemy67(frame, services),
                _ => throw new NotSupportedException("Native cinematic grid requires its authenticated selected spacing and UV directory.")
            };
            if (arenaTransaction is not null)
            {
                publishedArena = arenaTransaction.Freeze();
                drawn = drawn with { Arena = publishedArena };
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
                if (acceptedCommonFrame is { } accepted)
                {
                    // A later bad cell rolls back its own writes. Publish the cells already accepted by the grid.
                    NativeBattleEffectArena arena = publishedArena ?? arenaTransaction!.Freeze();
                    NativeBattlePrimitiveProcess acceptedProcess = commonTransaction!.Freeze(acceptedCommonProcess!);
                    if (publishedArena is null)
                    {
                        orderingTransaction!.Freeze();
                    }
                    NativeEffectMemory = RequireWaterMemory() with { Arena = arena, ScriptedEffects = accepted.Core, PrimitiveProcess = acceptedProcess };
                }
                else if (arenaTransaction is not null && NativeEffectMemory is { } memory && ReferenceEquals(memory.Arena?.Transaction, arenaTransaction))
                {
                    NativeEffectMemory = memory with { Arena = publishedArena ?? arenaTransaction.Freeze() };
                }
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

    private static NativeBattleWaterExecutionFrame StoreNativeGridDword(NativeBattleWaterExecutionFrame frame, uint address, uint value)
    {
        if (address >= frame.TemporaryFrame.Address && (long)address - frame.TemporaryFrame.Address <= 0x17C)
        {
            return frame.WriteTemporaryDword(checked((int)(address - frame.TemporaryFrame.Address)), value);
        }
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        if (address >= NativeBattleScriptedEffectMemory.Address && (long)address - NativeBattleScriptedEffectMemory.Address <= NativeBattleScriptedEffectMemory.Length - 4)
        {
            return frame with { Core = frame.Core.Write(address, bytes) };
        }
        NativeBattleEffectArena arena = frame.Arena.Write(ArenaOffset(address, 4), bytes);
        return ReferenceEquals(arena, frame.Arena) ? frame : frame with { Arena = arena };
    }
}
