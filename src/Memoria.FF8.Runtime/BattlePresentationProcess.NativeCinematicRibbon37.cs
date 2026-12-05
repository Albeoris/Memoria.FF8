using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleWaterExecutionFields;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private (NativeBattleWaterExecutionFrame Frame, NativeBattleGraphicsState Graphics) DrawNativeCinematicRibbon37(NativeBattleWaterExecutionFrame frame, int resourceLength, NativeBattleGraphicsState graphics)
    {
        NativeBattlePrimitiveFrame primitiveFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native cinematic ribbon requires its current ordering table.");
        using NativeBattleLogicalOrderingTransaction? orderingTransaction = primitiveFrame.Pending.Transaction is null ? new(primitiveFrame.Pending) : null;
        if (orderingTransaction is not null)
        {
            graphics = graphics with { PrimitiveFrame = primitiveFrame with { Pending = orderingTransaction.View } };
        }
        bool capturedProjectedInput = false;
        byte[] lastProjectedInput = new byte[8];
        bool[] lastProjectedKnown = new bool[8];
        NativeBattleCinematicRibbon37Services services = new((current, selector) =>
        {
            NativeBattleWaterSlotBank bank = NativeBattleWaterInstructionDispatcher.CurrentBank(current, resourceLength);
            int index = NativeBattleWaterInstructionDispatcher.CurrentIndex(current, bank);
            int selected = NativeBattleWaterSlots.LookupB65370(current, bank, index, selector);
            return unchecked(NativeBattleEffectNodeMemory.ArenaAddress + (uint)bank.SlotOffset(current.Arena, selected));
        }, PublishInput, (current, first, second, output) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic ribbon requires its retained color registers.");
            NativeBattleCinematicRibbonRampResult result = NativeBattleCinematicRibbonWork.BuildColorRamp(current, registers, first, second, output);
            NativeEffectMemory = memory with { ScriptedColorRegisters = result.Registers };
            return result.Frame;
        }, current =>
        {
            NativeBattleWaterSlotBank bank = NativeBattleWaterInstructionDispatcher.CurrentBank(current, resourceLength);
            uint address = NativeBattleWaterMatrixCommands.ResolveB65520(current, bank, SlotWord(current, 0x9C));
            byte[] rotation = current.Core.Read(address, 18);
            NativeBattleActionMatrix basis = new(Enumerable.Range(0, 9).Select(index => BinaryPrimitives.ReadInt16LittleEndian(rotation.AsSpan(index * 2))).ToImmutableArray(), unchecked((int)CoreDword(current, address + 20)), unchecked((int)CoreDword(current, address + 24)), unchecked((int)CoreDword(current, address + 28)), 4096);
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleCinematicRibbonInputResult result = NativeBattleCinematicRibbonInput.PrepareParent(basis, memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic ribbon requires its retained V0 registers."));
            NativeEffectMemory = memory with { ScriptedColorRegisters = result.Registers };
            return new(current, result.Matrix);
        }, (current, matrix, address) =>
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            if (!capturedProjectedInput)
            {
                (memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic ribbon requires its retained V0 registers.")).Validate();
            }
            Span<byte> packed = stackalloc byte[8];
            Span<bool> known = stackalloc bool[8];
            NativeBattleCinematicRibbonInput.Read(current, address, packed, known);
            if (NativeBattleTaskOperation.IsActive && !NativeBattleTaskCallerOperation.IsActive)
            {
                NativeBattleTaskOperation.AcceptPublishedMemory(memory);
            }
            packed.CopyTo(lastProjectedInput);
            known.CopyTo(lastProjectedKnown);
            capturedProjectedInput = true;
            NativeBattleScriptedGraphicsMemory controls = memory.ScriptedGraphics ?? throw new NotSupportedException("Native cinematic ribbon requires its retained depth-cue controls.");
            NativeBattleCameraProjection projection = NativeCamera?.Projection ?? throw new NotSupportedException("Native cinematic ribbon requires its actual projection controls.");
            int offset = ArenaOffset(address, 6);
            Span<byte> coordinates = stackalloc byte[6];
            current.Arena.ReadInto(offset, coordinates);
            NativeBattleVector point = NativeBattleScriptedMeshPreparation.Vector(coordinates);
            NativeBattleModuleDepthCueVertex result = NativeBattleModuleProjection.ProjectWithCue45FAA0(matrix, point, projection, controls.Dqa, controls.Dqb);
            return new(current, result.Projected.Screen, result.Projected.Depth, result.Projected.Flags) { PilotWorld = NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(matrix, point), projection) };
        }, (current, output, ordering, batch) =>
        {
            var written = AppendNativeCinematicPackets(current, output, ordering, batch, graphics);
            graphics = written.Graphics;
            return written.Frame;
        });
        NativeBattleWaterSlotBank visualBank = NativeBattleWaterInstructionDispatcher.CurrentBank(frame, resourceLength);
        NativeBattlePilotVisualIdentity identity = NativeBattleCinematicVisualIdentity.Identity(graphics.OriginalEffect!.Binding.Effect, frame, visualBank, NativeBattleWaterInstructionDispatcher.CurrentIndex(frame, visualBank));
        try
        {
            frame = NativeBattleCinematicRibbon37.Draw(frame, services, identity);
        }
        finally
        {
            // Projection accepted the physical prefix at each original V0 write. Publish only its retained register value here.
            if (capturedProjectedInput)
            {
                NativeBattleEffectMemory memory = RequireWaterMemory();
                NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters!;
                nativeEffectMemory = memory with { ScriptedColorRegisters = NativeBattleCinematicRibbonInput.Publish(registers, lastProjectedInput, lastProjectedKnown) };
            }
        }
        if (orderingTransaction is not null)
        {
            graphics = graphics with { PrimitiveFrame = graphics.PrimitiveFrame! with { Pending = orderingTransaction.Freeze() } };
        }
        return (frame, graphics);

        NativeBattleWaterExecutionFrame PublishInput(NativeBattleWaterExecutionFrame current, uint address)
        {
            NativeBattleEffectMemory memory = RequireWaterMemory();
            NativeBattleScriptedColorRegisters registers = memory.ScriptedColorRegisters ?? throw new NotSupportedException("Native cinematic ribbon requires its retained V0 registers.");
            NativeEffectMemory = memory with { ScriptedColorRegisters = NativeBattleCinematicRibbonInput.Capture(current, address, registers) };
            return current;
        }
    }
}
