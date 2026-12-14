namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGraphicsState SubmitNativeShadowPackets5088A0(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel model, NativeBattleCameraProjection projection, int tableBaseBucket, bool ordinaryModel, byte depthShift = 16, uint? privateOrderingAddress = null, bool pilotScreenSpace = false, bool pilotContinuous = true, NativeBattlePilotVisualIdentity? callerPilotIdentity = null)
    {
        if ((model.Flags0 & 0x20) != 0)
        {
            return graphics;
        }
        NativeBattleHostedModelPackets? hosted = ordinaryModel && privateOrderingAddress is null && callerPilotIdentity is null ? hostedModelPackets : null;
        if (ordinaryModel)
        {
            ushort flags2 = model.Flags2 ?? throw new NotSupportedException("Native502D40 shadow requires modelWORD2.");
            uint color = model.Color44 ?? throw new NotSupportedException("Native502D40 shadow requires modelDWORD44.");
            if ((flags2 & 0x20) != 0 || color == 0x32000000)
            {
                return graphics;
            }
            NativeBattlePrimitiveProcess process = NativeEffectMemory?.PrimitiveProcess ?? throw new NotSupportedException("Native502D40 shadow requires its actual packet bank/cursor.");
            if (hosted is null && process.NativeRemaining500820() <= 0xF0)
            {
                return graphics;
            }
        }
        NativeBattleGraphicsDefinition definition = this.resources.NativeGraphics ?? throw new NotSupportedException("Native5088A0 requires its actual graphics definition.");
        bool gouraud = (definition.PrimitiveCapabilities ?? throw new NotSupportedException("Native5088A0 requires its selected primitive-device capability profile; explicitly migrate the named snapshot.")).GouraudAlpha;
        NativeBattleEffectLocalBounds bounds = model.GeometryBounds52 ?? throw new NotSupportedException("Native5088A0 requires its retained5086F0 model bounds.");
        NativeBattleShadowSource source = definition.Rules.ShadowSource ?? throw new NotSupportedException("Native5088A0 requires its authenticated matrix/vector seeds.");
        NativeBattleShadowGeometry shape = NativeBattlePoseMatrices.ShadowGeometry5088A0(model, bounds, projection.View ?? throw new NotSupportedException("Native5088A0 requires its prior published camera matrix."), source, gouraud);
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native5088A0 requires its retained packet memory.");
        NativeBattlePrimitiveProcess packets = memory.PrimitiveProcess ?? throw new NotSupportedException("Native5088A0 requires its actual common packet cursor.");
        NativeBattlePrimitiveFrame frame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Native5088A0 requires its initialized OT.");
        NativeBattlePilotVisualIdentity? identity = callerPilotIdentity ?? NativePilotModelIdentity(0x5088A0, owner);
        NativeBattleGfGeometryBatch batch = NativeBattleShadowPackets.EmitActorBatch5088A0(shape, projection, model.Color44 ?? throw new NotSupportedException("Native5088A0 requires modelDWORD44."), gouraud, tableBaseBucket, depthShift, ReadGraphicsPresentationId(owner), identity, pilotScreenSpace, pilotContinuous);
        if (hosted is not null)
        {
            NativeBattleLogicalOrdering ordering;
            // The hosted branch is gated by ordinaryModel and runs inside ModelSubmission.
            using (NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.ModelPacketPlacement))
            {
                ordering = hosted.Append(packets, frame.Pending, batch);
            }
            return graphics with { PrimitiveFrame = frame with { Pending = ordering } };
        }
        if (privateOrderingAddress is uint table)
        {
            NativeBattleRinoa89Frame capture = new(memory, graphics.OriginalEffect ?? throw new NotSupportedException("Native private shadow capture requires its actual effect owner."), NativeFileStaging ?? throw new NotSupportedException("Native private shadow capture requires its actual staging owner."), nativeCrtRandom ?? throw new NotSupportedException("Native private capture requires its actual CRT owner."));
            NativeBattleRinoa89CaptureStep captured = NativeBattleRinoa89Capture.AppendCommon(capture, frame.Pending, batch, table);
            NativeEffectMemory = captured.Frame.Memory;
            return graphics with { PrimitiveFrame = frame with { Pending = captured.Ordering } };
        }
        NativeBattleOriginalEffectState? selected = graphics.OriginalEffect;
        if (callerPilotIdentity is { Effect: 276 } && selected is { Binding.Effect: 276 })
        {
            selected = selected with { PresentationPackets = NativeBattleEffectPresentationPackets.Record(selected.PresentationPackets, packets.PacketBank!, packets.PacketBuffer, packets.ByteCursor!.Value, batch) };
            graphics = graphics with { OriginalEffect = selected };
        }
        NativeBattleCommonPacketWrite written = NativeBattleCommonPacketArena.Append(packets, frame.Pending, batch);
        NativeEffectMemory = memory with { PrimitiveProcess = written.Process };
        return graphics with { PrimitiveFrame = frame with { Pending = written.Ordering } };
    }
}
