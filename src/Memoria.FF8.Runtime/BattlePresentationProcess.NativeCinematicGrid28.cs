using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private readonly record struct NativeBattleGridColor(NativeBattleScriptedNormalColor.ColorResult Result, uint? PreviousRgb0, uint? PreviousRgb1, ImmutableArray<byte> NormalInput, ImmutableArray<bool> NormalInputKnown, uint Material);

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
        NativeBattleGridColor? projectedRegisters = null;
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
            ImmutableArray<byte>? priorNormal = projectedRegisters?.NormalInput ?? registers.NormalInput;
            ImmutableArray<bool>? priorKnown = projectedRegisters?.NormalInputKnown ?? registers.NormalInputKnown;
            ImmutableArray<byte> packedNormal = priorNormal is { } previousInput && previousInput.AsSpan().SequenceEqual(normalBytes) ? previousInput : ImmutableArray.Create<byte>(normalBytes);
            ImmutableArray<bool> normalKnown = priorKnown is { } previousKnown && previousKnown.AsSpan().SequenceEqual(normalFlags) ? previousKnown : ImmutableArray.Create<bool>(normalFlags);
            NativeBattleModelRendererRegisters distant = memory.PrimitiveProcess?.ModelRendererRegisters ?? throw new NotSupportedException("Native cinematic grid projection requires its current far-color controls.");
            if (!ReferenceEquals(lighting, lastLighting) || !ReferenceEquals(distant, lastFarColor) || normalVector != lastNormal || command != lastMaterial)
            {
                preparedColor = NativeBattleScriptedNormalDepthColor.Prepare(lighting, normalVector, command, distant);
                lastLighting = lighting;
                lastFarColor = distant;
                lastNormal = normalVector;
                lastMaterial = command;
            }
            if (projectedRegisters is null)
            {
                (registers with { NormalInput = packedNormal, NormalInputKnown = normalKnown, Material = command }).Validate();
            }
            NativeBattleScriptedNormalColor.ColorResult output = NativeBattleScriptedNormalDepthColor.Calculate45EE80(preparedColor, unchecked((short)projected.Cue));
            uint? rgb0 = projectedRegisters is { } previousColor ? previousColor.PreviousRgb1 : registers.Rgb[1];
            uint? rgb1 = projectedRegisters?.Result.Rgb ?? registers.Rgb[2];
            if (NativeBattleTaskOperation.IsActive && !NativeBattleTaskCallerOperation.IsActive)
            {
                NativeBattleTaskOperation.AcceptPublishedMemory(memory);
            }
            projectedRegisters = new(output, rgb0, rgb1, packedNormal, normalKnown, preparedColor.Material);
            current = StoreNativeGridDword(current, color, output.Rgb);
            return new(current, projected.Projected.Depth >> 2) { PilotWorld = NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix!, point), projection) };
        }, (current, output, ordering, batch) =>
        {
            PublishProjectedRegisters();
            NativeBattleEffectMemory previousMemory = RequireWaterMemory();
            bool common = !(output >= NativeBattleEffectNodeMemory.ArenaAddress && output - NativeBattleEffectNodeMemory.ArenaAddress <= NativeBattleEffectArena.Length);
            ushort flags = selectedHandler is 0xAAB290 or 0xAAB6D0 ? (ushort)1 : (ushort)0;
            if (orderingTransaction is not null && !ReferenceEquals(graphics.PrimitiveFrame!.Pending, orderingTransaction.View))
            {
                graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.View } };
            }
            // After projection the cell loop only reads the work arena. COMMON stores cannot change that input.
            if (common && previousMemory.PrimitiveProcess is { } source)
            {
                if (source.CommonTransaction is null)
                {
                    commonTransaction ??= new(source);
                }
                commonTransaction?.BeginCheckpoint();
                (NativeBattleGraphicsState Graphics, NativeBattlePrimitiveProcess Process) packet;
                try
                {
                    packet = AppendNativeCinematicCommonPackets(graphics, acceptedCommonProcess ?? commonTransaction?.View ?? source, output, OtBucket(ordering), batch, flags);
                }
                catch
                {
                    commonTransaction?.RollbackCheckpoint();
                    throw;
                }
                commonTransaction?.CommitCheckpoint();
                acceptedCommonFrame = current;
                acceptedCommonProcess = packet.Process;
                graphics = packet.Graphics;
                return current;
            }

            PublishCommonPrefix();
            arenaTransaction?.BeginCheckpoint();
            (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics, NativeBattleEffectMemory Memory) written;
            try
            {
                written = AppendNativeCinematicPacketsUnpublished(current, output, ordering, batch, graphics, RequireWaterMemory(), flags);
            }
            catch
            {
                arenaTransaction?.RollbackCheckpoint();
                throw;
            }
            arenaTransaction?.CommitCheckpoint();
            NativeBattleEffectMemory acceptedMemory = written.Memory;
            if (arenaTransaction is not null)
            {
                acceptedMemory = acceptedMemory with { Arena = arenaTransaction.Freeze() };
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
                PublishProjectedRegisters();
                if (acceptedCommonFrame is not null)
                {
                    // A later bad cell rolls back its own writes. Publish the cells already accepted by the grid.
                    PublishCommonPrefix(publishedArena, finalizeOrdering: publishedArena is null);
                }
                else if (arenaTransaction is not null && NativeEffectMemory is { } memory && ReferenceEquals(memory.Arena?.Transaction, arenaTransaction))
                {
                    NativeEffectMemory = memory with { Arena = publishedArena ?? arenaTransaction.Freeze() };
                }
            }
            finally
            {
                commonTransaction?.Dispose();
            }
        }

        void PublishProjectedRegisters()
        {
            if (projectedRegisters is { } projected)
            {
                // The physical task prefix was accepted at each vertex; only its retained color FIFO remains to publish.
                NativeBattleScriptedColorRegisters registers = projected.Result.Publish(projected.PreviousRgb0, projected.PreviousRgb1, projected.NormalInput, projected.NormalInputKnown, projected.Material, projected.Result.Flags);
                nativeEffectMemory = RequireWaterMemory() with { ScriptedColorRegisters = registers };
                projectedRegisters = null;
            }
        }

        void PublishCommonPrefix(NativeBattleEffectArena? published = null, bool finalizeOrdering = false)
        {
            if (acceptedCommonFrame is not { } accepted)
            {
                return;
            }
            NativeBattleEffectArena arena = published ?? arenaTransaction?.Freeze() ?? accepted.Arena;
            NativeBattlePrimitiveProcess process = acceptedCommonProcess!;
            if (commonTransaction is not null)
            {
                process = commonTransaction.Freeze(process);
                commonTransaction.Dispose();
                commonTransaction = null;
            }
            if (finalizeOrdering)
            {
                orderingTransaction?.Freeze();
            }
            NativeEffectMemory = RequireWaterMemory() with { Arena = arena, ScriptedEffects = accepted.Core, PrimitiveProcess = process };
            acceptedCommonFrame = null;
            acceptedCommonProcess = null;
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
