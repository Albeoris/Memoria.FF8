namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private static NativeBattleEffect209Frame DeliverNativeEffect209Batch(ref NativeBattleGraphicsState graphics, NativeBattleEffect209Frame frame, NativeBattleEffect209DrawBatch draw, NativeBattleEffectPresentationPackets.Collector packets)
    {
        NativeBattlePrimitiveFrame primitive = graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect209 requires its current ordering table.");
        if (draw.CursorGlobal != 0x1D8E054)
        {
            throw new NotSupportedException("Effect209 selected an unsupported packet cursor.");
        }
        draw = draw with { Batch = NativeBattleCinematicCapturePresentation.Depths(draw.Batch) };
        NativeBattlePrimitiveProcess process = frame.Memory.PrimitiveProcess!;
        packets.Record(process.PacketBank!, process.PacketBuffer, process.ByteCursor!.Value, draw.Batch);
        NativeBattleCommonPacketWrite common = NativeBattleCommonPacketDelivery.Deliver(frame.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect209 requires its ordinary packet process."), primitive.Pending, draw.Batch, draw.Flags);
        graphics = graphics with { PrimitiveFrame = primitive with { Pending = common.Ordering } };
        return frame with { Memory = frame.Memory with { PrimitiveProcess = common.Process } };
    }

    private static NativeBattleEffect209Frame DeliverNativeEffect209Grid(ref NativeBattleGraphicsState graphics, NativeBattleEffect209Frame frame, NativeBattleEffect209DrawGrid draw, NativeBattleEffectPresentationPackets.Collector packets)
    {
        int offset = checked((int)(draw.Address - 0x209FAB8));
        NativeBattlePrimitiveFrame primitive = graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect209 requires its current ordering table.");
        packets.Record(NativeBattleGuardianWorkPacketArena.PacketBank, 0, offset, draw.Batch);
        NativeBattleEffectPacketWrite written = NativeBattleGuardianWorkPacketArena.Append(frame.Memory, offset, primitive.Pending, draw.Batch, flags20: 1);
        graphics = graphics with { PrimitiveFrame = primitive with { Pending = written.Ordering } };
        return frame with { Memory = written.Memory };
    }
}
