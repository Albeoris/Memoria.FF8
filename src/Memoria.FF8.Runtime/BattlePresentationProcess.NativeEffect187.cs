using System.Buffers.Binary;
using System.Collections.Immutable;
using static Memoria.FF8.Runtime.NativeBattleEffect187Controller;
using static Memoria.FF8.Runtime.NativeBattleEffect187Profile;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleDecodedGeometryCache<NativeBattleEffect187ModelGeometry>? odinModelGeometry;

    private NativeBattleGraphicsState EnterNativeEffect187(NativeBattleGraphicsState graphics) => RunNativeEffect187(graphics, true);
    private NativeBattleGraphicsState AdvanceNativeEffect187(NativeBattleGraphicsState graphics) => RunNativeEffect187(graphics, false);

    private NativeBattleGraphicsState RunNativeEffect187(NativeBattleGraphicsState graphics, bool initialize)
    {
        if (initialize)
        {
            odinModelGeometry = null;
        }
        NativeBattleOriginalEffectState effect = (graphics.OriginalEffect ?? throw new NotSupportedException("Effect187 requires its selected original effect.")) with { PresentationPackets = [] };
        NativeBattleEffect187Resources resources = effect.Binding.Effect187Resources ?? throw new NotSupportedException("Effect187 requires its original resources.");
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Effect187 requires its current process memory.");
        NativeBattleEffect187Frame frame = new(memory, effect, nativeCrtRandom ?? throw new NotSupportedException("Effect187 requires its current CRT stream."), memory.Effect187 ?? throw new NotSupportedException("Effect187 requires its retained storage; explicitly migrate a needed older snapshot.")) { Staging = NativeFileStaging ?? throw new NotSupportedException("Effect187 requires its addressed memory.") };
        NativeBattleEffectPresentationPackets.Collector presentationPackets = new();
        int commonStart = frame.Memory.PrimitiveProcess?.ByteCursor ?? throw new NotSupportedException("Effect187 requires its actual callback COMMON cursor.");
        frame = SynchronizeCursor(frame);
        NativeBattleEffect187Inputs inputs = new(this.resources.NativeGraphics?.Rules.SummonColors ?? throw new NotSupportedException("Effect187 requires its arithmetic constants."), _ => nativeActionPackets, _ => graphics.Flags, current => new(current, NativeEffectIoResult ?? throw new NotSupportedException("Effect187 requires its current signed I/O result.")), _ => Camera().CapturePackedView1D97778(), _ => Projection(), _ => Camera().Roll, _ => (Camera().CurrentPose ?? throw new NotSupportedException("Effect187 requires its current camera pose.")) with { FocalLength = Camera().FocalLength, Roll = Camera().Roll }, _ => Camera().EyePaddingF6, _ => Camera().TargetPaddingFE, (_, actor) => graphics.ActorModels.Get(actor), (_, actor) => NativeBattlePackedMatrix32.FromMatrix(graphics.ActorModels.Get(actor).GeometryWorldMatrix ?? throw new NotSupportedException("Effect187 requires its current actor world matrix."), null), Center, Point, (_, handle) => (NativeVibrationProcess ?? throw new NotSupportedException("Effect187 requires its current vibration process.")).IsPlaying(handle), Execute)
        {
            CapturePresentation = true,
            PrimitiveCapabilities = this.resources.NativeGraphics?.PrimitiveCapabilities ?? throw new NotSupportedException("Effect187 requires its actual primitive capabilities."),
            ReadColor = (_, address) => address == 0xB8B7D8 ? (NativeStage?.ModelColors ?? throw new NotSupportedException("Effect187 requires its current stage model colors.")).Color40 : throw new NotSupportedException("Effect187 selected an unsupported color owner."),
            ModelGeometry = odinModelGeometry ??= new(1, DecodeOwnedModelGeometry),
            CompactModelPackets = true
        };
        frame = initialize ? Initialize(frame, resources, inputs) : NativeBattleEffect187Controller.Advance(frame, resources, inputs);
        if (frame.Effect.ReturnedDescriptor == 0)
        {
            odinModelGeometry = null;
        }
        int commonEnd = frame.Memory.PrimitiveProcess?.ByteCursor ?? throw new NotSupportedException("Effect187 lost its actual callback COMMON cursor.");
        frame = frame with { State = frame.State with { CommonPacketStart = commonStart, CommonPacketEnd = commonEnd }, Effect = frame.Effect with { PresentationPackets = presentationPackets.Capture() } };
        Publish(frame);
        return graphics with { OriginalEffect = frame.Effect };

        NativeBattleCameraState Camera() => NativeCamera ?? throw new NotSupportedException("Effect187 requires its current camera.");
        NativeBattleCameraProjection Projection() => Camera().Projection ?? throw new NotSupportedException("Effect187 requires its current projection.");

        void Publish(NativeBattleEffect187Frame current)
        {
            NativeEffectMemory = current.Memory with { Effect187 = current.State };
            nativeCrtRandom = current.Random;
            NativeFileStaging = current.Staging ?? throw new NotSupportedException("Effect187 lost its addressed memory.");
        }

        NativeBattleEffect187Frame Import(NativeBattleEffect187Frame current)
        {
            NativeBattleEffectMemory latest = NativeEffectMemory ?? throw new InvalidDataException("Effect187 service lost its process memory.");
            return current with { Memory = latest, State = latest.Effect187 ?? throw new InvalidDataException("Effect187 service lost its retained storage."), Random = nativeCrtRandom ?? throw new InvalidDataException("Effect187 service lost its CRT stream."), Staging = NativeFileStaging ?? throw new InvalidDataException("Effect187 service lost its addressed memory.") };
        }

        NativeBattleEffect187Frame SynchronizeCursor(NativeBattleEffect187Frame current)
        {
            int cursor = current.Memory.PrimitiveProcess?.ByteCursor ?? throw new NotSupportedException("Effect187 requires its actual COMMON packet cursor.");
            return current with { Staging = (current.Staging ?? throw new NotSupportedException("Effect187 requires its actual addressed cursor owner.")).Write(0x1D8E054, BitConverter.GetBytes(checked(NativeEffect187CommonBase(current.Memory.PrimitiveProcess!) + (uint)cursor))) };
        }

        NativeBattleEffectArena Center(NativeBattleEffect187Frame current, BattleModelTargets targets, NativeBattleEffectArena retained)
        {
            NativeBattleVector center = NativeBattleActionGeometryRules.TargetCenter(targets.Enumerate().Select(actor => graphics.ActorModels.Get(actor).Transform?.Position28 ?? throw new NotSupportedException("Effect187 requires its actual selected target positions.")).ToArray());
            return retained.Write(0, BitConverter.GetBytes(center.X)).Write(2, BitConverter.GetBytes(center.Y)).Write(4, BitConverter.GetBytes(center.Z));
        }

        NativeBattleEffect187PointStep Point(NativeBattleEffect187Frame current, BattleModelOwner actor, int selector, int fraction, NativeBattleEffectArena retained)
        {
            NativeFileStaging = current.Staging;
            if (NativeGraphicsUsesForeignPose(graphics, actor))
            {
                (NativeBattleEffectMemory memory, NativeBattleVector anchor) = ObserveNativeGraphicsBoneAnchor(current.Memory, graphics, actor, checked((byte)selector), checked((short)fraction));
                return new(current with { Memory = memory }, retained.Write(0, BitConverter.GetBytes(anchor.X)).Write(2, BitConverter.GetBytes(anchor.Y)).Write(4, BitConverter.GetBytes(anchor.Z)));
            }
            NativeBattleGraphicsModel model = graphics.ActorModels.Get(actor);
            NativeBattlePoseSource? source = (model.Flags0 & 2) == 0 ? null : NativeGraphicsPoseResource(graphics, actor).PoseSource ?? throw new NotSupportedException("Effect187 requires its actual actor skeleton.");
            NativeBattleBoneAnchorProducer producer = NativeBattlePoseMatrices.ResolveBoneAnchor502170(model, source!, checked((byte)selector), checked((short)fraction));
            NativeBattleEffectMemory observed = ObserveNativeBoneAnchor(current.Memory, producer);
            NativeBattleVector point = producer.Enabled ? new(unchecked((short)observed.ScriptedColorRegisters!.Mac[0]!.Value), unchecked((short)observed.ScriptedColorRegisters.Mac[1]!.Value), unchecked((short)observed.ScriptedColorRegisters.Mac[2]!.Value)) : producer.DisabledPosition;
            return new(current with { Memory = observed, Staging = NativeFileStaging }, retained.Write(0, BitConverter.GetBytes(point.X)).Write(2, BitConverter.GetBytes(point.Y)).Write(4, BitConverter.GetBytes(point.Z)));
        }

        NativeBattleEffect187Frame Execute(NativeBattleEffect187Frame current, NativeBattleEffect187Operation operation)
        {
            switch (operation)
            {
                case NativeBattleEffect187Queue508480 queue:
                    NativeBattleEffectFileAsset file = resources.File(queue.FileId);
                    current = WriteBytes(current, queue.DestinationAddress, NativeBattleEffectArena.Clear().Write(0, file.Data.AsSpan()), file.Data.Length);
                    if (queue.DestinationAddress == checked(CommonAddress + (uint)resources.TextureArenaOffset))
                    {
                        // The model load can follow a queued TIM upload before that upload drains.
                        // Keep the filename on its verified arena range rather than in the global file context.
                        NativeBattleEffectArena arena = current.Memory.Arena ?? throw new NotSupportedException("Effect187 requires its loaded TIM arena.");
                        arena = arena.RememberTextureFile(resources.TextureArenaOffset, file.Data.AsSpan(), new(file.Name, NativeBattleTextureDomain.Battle));
                        current = current with { Memory = current.Memory with { Arena = arena } };
                    }
                    NativeEffectIoResult = -1;
                    QueueNativeFileIo482610(file.Data.Length, 0x508470);
                    return current;
                case NativeBattleEffect187UploadTim505E30 upload:
                    NativeBattleEffectTextureState textures = current.Memory.Textures ?? throw new NotSupportedException("Effect187 requires its current texture queue.");
                    textures = upload.SourceAddress == TextureAddress ? textures.EnqueueTim505E30(resources.Texture).State : textures.EnqueueArenaTim505E30(current.Memory.Arena ?? throw new NotSupportedException("Effect187 requires its actual loaded TIM bytes."), NativeBattleWaterExecutionFields.ArenaOffset(upload.SourceAddress, 1)).State;
                    return current with { Memory = current.Memory with { Textures = textures } };
                case NativeBattleEffect187UploadPixels505DF0 upload:
                    byte[] rectangle = upload.RectangleAddress == 0xE41EA0 ? resources.ScrollRectangle.ToArray() : throw new NotSupportedException("Effect187 selected an unsupported pixel rectangle.");
                    NativeBattleEffectTextureRectangle target = new(BinaryPrimitives.ReadInt16LittleEndian(rectangle.AsSpan(0, 2)), BinaryPrimitives.ReadInt16LittleEndian(rectangle.AsSpan(2, 2)), BinaryPrimitives.ReadInt16LittleEndian(rectangle.AsSpan(4, 2)), BinaryPrimitives.ReadInt16LittleEndian(rectangle.AsSpan(6, 2)));
                    NativeBattleEffectHeapAllocation pixels = new("current-effect-pixels", ReadBytes(current, upload.SourceAddress, checked(target.Width * target.Height * 2)).Read(0, checked(target.Width * target.Height * 2)).ToImmutableArray());
                    return current with { Memory = current.Memory with { Textures = (current.Memory.Textures ?? throw new NotSupportedException("Effect187 requires its texture queue.")).EnqueueRectangle505DF0(target, pixels) } };
                case NativeBattleEffect187PublishStream501860 stream:
                    int number = stream.SourceAddress == StreamAddress ? unchecked((int)resources.StreamNumber) : BinaryPrimitives.ReadInt32LittleEndian(ReadBytes(current, stream.SourceAddress, 4).Read(0, 4));
                    current = current with { Memory = current.Memory with { SummonStream = (current.Memory.SummonStream ?? throw new NotSupportedException("Effect187 requires its current summon stream owner.")).Publish501860(stream.SourceAddress, number) } };
                    return WriteBytes(current, stream.CompletionAddress, NativeBattleEffectArena.Clear().Write(0, [1]), 1);
                case NativeBattleEffect187PlayStream5018C0 stream:
                    Publish(current);
                    PublishNativeModuleSound((current.Memory.SummonStream ?? throw new NotSupportedException("Effect187 requires its published stream number.")).Play5018C0(stream.Pan, stream.Volume));
                    return Import(current);
                case NativeBattleEffect187Sound501330 sound:
                    int index = checked((int)(sound.SourceAddress - SoundAddress) / 4);
                    if (sound.SourceAddress < SoundAddress || sound.SourceAddress != SoundAddress + index * 4 || (uint)index >= (uint)resources.Sounds.Length)
                    {
                        throw new NotSupportedException("Effect187 selected an unsupported sound descriptor.");
                    }
                    Publish(current);
                    PublishNativeModuleSound(new(resources.Sounds[index], sound.Flags, null) { Pan = sound.Pan });
                    return Import(current);
                case NativeBattleEffect187Vibration4A29A0 vibration when vibration.SourceAddress == VibrationAddress:
                    ImmutableArray<byte> bytes = resources.Vibration.Data;
                    NativeVibrationBank bank = new(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes.AsSpan())), [BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan()), BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan().Slice(4))], bytes);
                    NativeVibrationEnqueue queued = StartNativeBattleEffectVibration(effect.Binding.Effect, bank, vibration.Mode, vibration.Magnitude);
                    return WriteBytes(current, vibration.OutputAddress, NativeBattleEffectArena.Clear().Write(0, BitConverter.GetBytes(queued.Handle)), 4);
                case NativeBattleEffect187StopVibration4A2940 stop:
                    NativeVibrationProcess = (NativeVibrationProcess ?? throw new NotSupportedException("Effect187 requires its current vibration process.")).Stop4A2940(stop.Handle);
                    return current;
                case NativeBattleEffect187Stage5713E0 intensity:
                    NativeBattleStageState stage = NativeStage ?? throw new NotSupportedException("Effect187 requires its current stage.");
                    NativeStage = stage with { Groups = stage.Groups.Select(group => group with { ColorDepth = unchecked((short)intensity.Intensity), ColorFlags = unchecked((uint)intensity.Selector) }).ToImmutableArray() };
                    return current;
                case NativeBattleEffect187StageGroupFlags flags:
                    NativeBattleStageState flagStage = NativeStage ?? throw new NotSupportedException("Effect187 requires its current stage.");
                    NativeStage = flagStage with { Groups = flagStage.Groups.Select(group => group with { Flags = (byte)((group.Flags & flags.AndMask) | flags.OrMask) }).ToImmutableArray() };
                    return current;
                case NativeBattleEffect187ModelFlags flags:
                    NativeBattleGraphicsModel model = graphics.ActorModels.Get(flags.Actor);
                    graphics = graphics with { ActorModels = graphics.ActorModels.Set(flags.Actor, model with { Flags0 = (ushort)((model.Flags0 & flags.AndMask) | flags.OrMask) }) };
                    return current;
                case NativeBattleEffect187ModelColor color:
                    graphics = graphics with { ActorModels = graphics.ActorModels.Set(color.Actor, graphics.ActorModels.Get(color.Actor) with { Color40 = color.Value }) };
                    return current;
                case NativeBattleEffect187PublishCameraPose camera:
                    NativeCamera = Camera().WriteEffectGlobals(camera.Pose) with { EyePaddingF6 = camera.EyePadding, TargetPaddingFE = camera.TargetPadding };
                    return current;
                case NativeBattleEffect187Contacts506BA0:
                    Publish(current);
                    ImmutableArray<NativeBattleContactPacket> pending = graphics.PendingContacts;
                    graphics = ConsumeNativeGraphicsContacts(graphics with { PendingContacts = nativeActionPackets.ReadHeaderContacts(current.Effect.Parameters!.Header) });
                    graphics = graphics with { PendingContacts = pending };
                    return Import(current);
                case NativeBattleEffect187Flash5712C0 flash:
                    graphics = graphics with { ModuleEffects = graphics.ModuleEffects.AppendFlash(unchecked((short)flash.Rise), unchecked((short)flash.Hold), unchecked((short)flash.Fall), checked((byte)flash.Intensity)) };
                    return current;
                case NativeBattleEffect187QueueTextureRelease508630 load:
                    (NativeBattleAuxiliaryState auxiliary, _) = graphics.Auxiliary.AppendCommonTextureLoad508630(load.SourceAddress, load.CompletionAddress, (address, value) => current = WriteBytes(current, address, NativeBattleEffectArena.Clear().Write(0, [value]), 1));
                    graphics = graphics with { Auxiliary = auxiliary };
                    return current;
                case NativeBattleEffect187WriteModelBytes write:
                    graphics = graphics with { ActorModels = graphics.ActorModels.Set(write.Actor, ApplyNativeEffect187ModelBytes(graphics.ActorModels.Get(write.Actor), write)) };
                    return current;
                case NativeBattleEffect187DrawBody464 body:
                    (graphics, current) = DrawNativeEffect187Body(graphics, current, body.TemporaryAddress, body.Actor, body.OffsetWorld, resources, body.PilotIdentity);
                    return SynchronizeCursor(current);
                case NativeBattleEffect187DeliverModelPackets draw:
                {
                    NativeBattlePrimitiveFrame modelFrame = graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect187 model requires its current ordering table.");
                    NativeBattlePrimitiveProcess modelProcess = current.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect187 model requires its actual COMMON packet process.");
                    // Effect callbacks can run before the clock opens the model phase's COMMON transaction.
                    using NativeBattleCommonPacketTransaction? common = modelProcess.CommonTransaction is null ? new(modelProcess) : null;
                    var writtenModel = NativeBattleCommonPacketArena.AppendCinematicModel(common?.View ?? modelProcess, modelFrame.Pending, draw.Packets, draw.AllocationBytes);
                    NativeBattlePrimitiveProcess published = common?.Freeze(writtenModel.Process) ?? writtenModel.Process;
                    presentationPackets.Record(writtenModel.References);
                    graphics = graphics with { PrimitiveFrame = modelFrame with { Pending = writtenModel.Ordering } };
                    return SynchronizeCursor(current with { Memory = current.Memory with { PrimitiveProcess = published } });
                }
                case NativeBattleEffect187DeliverBatch draw when draw.CursorGlobal == 0x1D8E054:
                    NativeBattlePrimitiveFrame primitive = graphics.PrimitiveFrame ?? throw new NotSupportedException("Effect187 requires its current ordering table.");
                    NativeBattlePrimitiveProcess process = current.Memory.PrimitiveProcess ?? throw new NotSupportedException("Effect187 requires its actual COMMON packet process.");
                    presentationPackets.Record(process.PacketBank!, process.PacketBuffer, process.ByteCursor!.Value, draw.Batch);
                    NativeBattleCommonPacketWrite written = NativeBattleCommonPacketDelivery.Deliver(process, primitive.Pending, draw.Batch, draw.Flags);
                    graphics = graphics with { PrimitiveFrame = primitive with { Pending = written.Ordering } };
                    return SynchronizeCursor(current with { Memory = current.Memory with { PrimitiveProcess = written.Process } });
                default:
                    throw new NotSupportedException($"Effect187 emitted unsupported service {operation.GetType().Name}.");
            }
        }
    }

    private static uint NativeEffect187CommonBase(NativeBattlePrimitiveProcess process)
    {
        uint bank = process.PacketBank switch
        {
            "off_B6D070" => 0x1901018,
            "off_B6D094" => 0x199B018,
            _ => throw new NotSupportedException("Effect187 requires its actual COMMON packet bank.")
        };
        return checked(bank + (uint)process.PacketBuffer * (uint)process.CommonPacketNominalCapacity);
    }

    private static NativeBattleGraphicsModel ApplyNativeEffect187ModelBytes(NativeBattleGraphicsModel model, NativeBattleEffect187WriteModelBytes write)
    {
        if (write.Offset == 7 && write.Length == 1)
        {
            return model with { Alpha7 = write.Data.Read(0, 1)[0] };
        }
        if (write.Offset is 0x28 or 0x2C && write.Length == 4)
        {
            uint color = BinaryPrimitives.ReadUInt32LittleEndian(write.Data.Read(0, 4));
            return write.Offset == 0x28 ? model with { Color40 = color } : model with { Color44 = color };
        }
        return NativeBattleRaldo19ModelMemory.Apply(model, write.Offset, write.Data, 0, write.Length);
    }
}
