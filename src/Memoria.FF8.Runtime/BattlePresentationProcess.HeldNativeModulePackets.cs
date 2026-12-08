using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

internal sealed record NativeBattleHeldModulePackets(long SourceCallback, ImmutableArray<NativeBattleModuleDraw> Draws, ImmutableArray<NativeBattleHeldEffectPacket> Direct, ImmutableArray<NativeBattleHeldEffectPacket> Submitted)
{
    internal const string DirectBank = "HeldModuleDirect";
    internal const string SubmittedBank = "HeldModuleSubmitted";
}

public sealed partial class BattlePresentationProcess
{
    private sealed class ModulePacketFrame(Action<NativeBattleHeldModulePackets>? publish, NativeBattleHeldModulePackets? replay)
    {
        internal Action<NativeBattleHeldModulePackets>? Publish { get; } = publish;
        internal NativeBattleHeldModulePackets? Replay { get; } = replay;
        internal ImmutableArray<NativeBattleModuleDraw> Draws { get; set; } = [];
        internal ImmutableArray<NativeBattleHeldEffectPacket> Direct { get; set; } = [];
    }

    private ModulePacketFrame? nextModulePacketFrame;

    internal void CaptureNextModuleEffectPackets(Action<NativeBattleHeldModulePackets> publish)
    {
        ArgumentNullException.ThrowIfNull(publish);
        if (nextModulePacketFrame is not null)
        {
            throw new InvalidOperationException("The next module list callback already has a held packet operation.");
        }
        nextModulePacketFrame = new(publish, null);
    }

    internal void ReplayNextModuleEffectPackets(NativeBattleHeldModulePackets packets)
    {
        ArgumentNullException.ThrowIfNull(packets);
        if (nextModulePacketFrame is not null)
        {
            throw new InvalidOperationException("The next module list callback already has a held packet operation.");
        }
        if (NativeGraphics?.Callback != checked(packets.SourceCallback + 1) || packets.SourceCallback < 0 || packets.Draws.IsDefault || packets.Direct.IsDefault || packets.Submitted.IsDefault)
        {
            throw new InvalidDataException("Held module packets require the preceding module list callback and its retained draws.");
        }
        nextModulePacketFrame = new(null, packets);
    }

    private ModulePacketFrame? BeginNextModulePacketFrame()
    {
        ModulePacketFrame? frame = nextModulePacketFrame;
        nextModulePacketFrame = null;
        return frame;
    }

    private NativeBattleGraphicsState AdvanceModulePacketFrame(NativeBattleGraphicsState graphics, ModulePacketFrame frame)
    {
        if (frame.Replay is { } replay)
        {
            frame.Draws = replay.Draws;
            return ReplayModulePackets(graphics with { ModuleDraws = frame.Draws }, replay.Direct, NativeBattleHeldModulePackets.DirectBank, 0);
        }
        NativeBattleLogicalOrdering ordering = RequireModulePacketOrdering(graphics);
        using NativeBattleHeldPacketCapture capture = ordering.BeginHeldPacketCapture();
        NativeBattleGraphicsState advanced = AdvanceNativeModuleEffects(graphics);
        frame.Draws = advanced.ModuleDraws;
        frame.Direct = capture.Complete();
        return advanced;
    }

    private NativeBattleGraphicsState FinishModulePacketFrame(NativeBattleGraphicsState graphics, ModulePacketFrame frame)
    {
        int count = frame.Draws.Length;
        if (graphics.ModuleDraws.Length < count || !graphics.ModuleDraws.AsSpan(0, count).SequenceEqual(frame.Draws.AsSpan()))
        {
            throw new InvalidDataException("Deferred module draws no longer match their source callback prefix.");
        }
        if (frame.Replay is { } replay)
        {
            graphics = ReplayModulePackets(graphics, replay.Submitted, NativeBattleHeldModulePackets.SubmittedBank, count);
        }
        else
        {
            NativeBattleLogicalOrdering ordering = RequireModulePacketOrdering(graphics);
            using NativeBattleHeldPacketCapture capture = ordering.BeginHeldPacketCapture(count);
            graphics = SubmitNativeModulePackets(graphics, endExclusive: count);
            frame.Publish!(new(graphics.Callback, frame.Draws, frame.Direct, capture.Complete()));
        }
        return graphics;
    }

    private NativeBattleGraphicsState ReplayModulePackets(NativeBattleGraphicsState graphics, ImmutableArray<NativeBattleHeldEffectPacket> packets, string bank, int moduleDrawCount, int firstModuleDraw = 0)
    {
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new InvalidDataException("Held module packets require the current ordering frame.");
        NativeBattlePrimitiveTables tables = resources.NativeGraphics?.PrimitiveTables ?? throw new InvalidDataException("Held module packets require original primitive command tables.");
        return graphics with { PrimitiveFrame = frame with { Pending = NativeBattleHeldEffectPackets.ReplayPackets(packets, bank, moduleDrawCount, frame.Pending, tables, firstModuleDraw) } };
    }

    private static NativeBattleLogicalOrdering RequireModulePacketOrdering(NativeBattleGraphicsState graphics) => graphics.PrimitiveFrame?.Pending ?? throw new InvalidDataException("Held module packets require the current ordering frame.");
}
