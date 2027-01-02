using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGraphicsState AdvanceNativeLoadedModels(NativeBattleGraphicsState graphics, uint flags, NativeBattleModelLifecycleServices services)
    {
        services.ValidateCurrentModels(HostedPlannedModelRoster, graphics);
        BattleActorModels models = graphics.ActorModels;
        foreach (BattleModelOwner owner in models.Owners)
        {
            NativeBattleModelActorFacts actorFacts = services.Facts[owner];
            NativeBattleGraphicsModel model = models.Get(owner);
            if ((model.Flags0 & 1) != 0 && model.Flags8 is uint status && (status & 0x400000) != 0 &&
                !graphics.Descriptors.Queue.Any(slot => graphics.Descriptors.Packets[slot] is { Command: 102 or 103, ModelSubject: NativeBattleDescriptorModelSubject.PlannedLoad load } && load.Owner == owner))
            {
                // 502AB0 unlinks the model callback before testing the drawable flag. 509D10 already hid the ejected model.
                // Existing effect tasks can still read the retained row until a later 102 rebinds it.
                NativeBattleModelTextureCache cache = NativeModelTextureCache ?? throw new InvalidDataException("Native508230 requires its current model resource table.");
                NativeModelTextureCache = cache.ReleaseEjectedModel508230(owner, model.ModelId4 ?? throw new InvalidDataException("The ejected model has no current resource identity."));
                models = models.Set(owner, model with { Flags0 = 0 });
                graphics = graphics with { ActorModels = models };
                continue;
            }
            if ((model.Flags0 & 2) == 0)
            {
                continue;
            }
            model = NativeBattleGraphicsModels.PublishResourceOnlyReadiness502AB0(model);
            ushort modelFlags = model.Flags2 ?? throw new InvalidDataException("Native loaded graphics model lacks Flags2.");
            if ((modelFlags & 4) == 0)
            {
                NativeBattleEffectMemory colorMemory = NativeEffectMemory ?? throw new NotSupportedException("Native50A0A0 requires the retained process model-color owner.");
                NativeBattleSummonColors colorRules = this.resources.NativeGraphics!.Rules.SummonColors ?? throw new NotSupportedException("Native50A0A0 requires its authenticated interpolation constants.");
                NativeBattleStageColors modelColors = NativeStage?.ModelColors ?? throw new NotSupportedException("Native50A0A0 requires the actual stage color DWORDs.");
                NativeBattleModelColorStep colorStep = NativeBattleModelColors.Advance50A0A0(owner, model, flags, colorRules with { Transition = modelColors.Color40, Normal = modelColors.Color44 }, colorMemory.ModelColorOverrides, models, graphics.NativeBindings, this.resources.NativeGraphics.Rules.ShowStatusDuringEffects);
                model = colorStep.Model;
                NativeEffectMemory = colorMemory with { ModelColorOverrides = colorStep.Overrides };
                if (colorStep.CountdownRequired)
                {
                    AdvanceNativeStatusCountdowns(graphics, owner, model, actorFacts);
                }
                (graphics, model) = AdvanceNativeStatusIcons(graphics, owner, model);
                (graphics, model) = AdvanceStatusBarriers(graphics, owner, model);
                byte? dispatchedKind = model.Kind5;
                NativeBattleSummonColors lifecycleColors = colorRules with { Transition = modelColors.Color40, Normal = modelColors.Color44 };
                model = NativeBattleGraphicsModels.AdvanceCover(model);
                model = NativeBattleGraphicsModels.AdvanceAppearance(model, (flags & 1) != 0, lifecycleColors);
                if (model.Kind5 == 3)
                {
                    NativeBattleSummonColors colors = this.resources.NativeGraphics!.Rules.SummonColors ?? throw new NotSupportedException("Native50C410 requires its authenticated interpolation constants.");
                    NativeBattleStageColors stageColors = NativeStage?.ModelColors ?? throw new NotSupportedException("Native50C410 requires its retained stage color DWORDs.");
                    model = NativeBattleModelFade.Advance50C410(model, (flags & 1) != 0, colors with { Transition = stageColors.Color40, Normal = stageColors.Color44 });
                }
                if (model.Kind5 == 4)
                {
                    model = NativeBattleModelFade.Advance50C560(model, (flags & 1) != 0, lifecycleColors);
                }
                if (model.Kind5 == 8)
                {
                    model = NativeBattleModelFade.AdvanceFlash50C670(model, lifecycleColors, NextNativeGlobalRandom);
                }
                if (model.Kind5 is 10 or 11 or 12 or 13)
                {
                    NativeBattleSummonColors colors = this.resources.NativeGraphics!.Rules.SummonColors ?? throw new NotSupportedException("Native summon model service requires its authenticated color constants.");
                    NativeBattleStageColors stageColors = NativeStage?.ModelColors ?? throw new NotSupportedException("Native50C4D0/50C330 requires its retained stage color DWORD producers.");
                    colors = colors with { Transition = stageColors.Color40, Normal = stageColors.Color44 };
                    model = NativeBattleSummonModels.Advance(model, (flags & 1) != 0, colors);
                }
                byte camera = dispatchedKind == 5 && model.Phase6 > 0 ? NativeCameraTaskMask : (byte)0;
                NativeBattleGraphicsModel beforeRemoval = model;
                bool soundBusy = dispatchedKind == 5 && model.Phase6 > 0 && NativeOriginalSoundBusy();
                NativeBattleGraphicsRemoval removal = dispatchedKind is 5 or 6 or 7 ? NativeBattleGraphicsModels.AdvanceRemoval(model, (flags & 1) != 0, soundBusy, camera, lifecycleColors) : new(model, false);
                if (dispatchedKind is 5 or 6 && (removal.ReleaseParticipant || removal.Model.Kind5 != dispatchedKind))
                {
                    ObserveHostedContactFreeRemoval(graphics, owner, beforeRemoval, removal);
                }
                model = removal.Model;
                if ((model.Flags0 & 2) == 0 && beforeRemoval.ModelId4 != 143)
                {
                    NativeBattleModelTextureCache cache = NativeModelTextureCache ?? throw new NotSupportedException("Native5080D0 requires its original resource-row texture owner.");
                    int releasedRow = beforeRemoval.TextureResourceIndex ?? throw new NotSupportedException("Native5080D0 requires the original model DWORD100 resource-row binding.");
                    if (cache.Rows[releasedRow].Kind == 3)
                    {
                        (NativeModelCpuResources, NativeFileStaging) = NativeBattleModelEnemyHeap.Release(NativeModelCpuResources ?? throw new NotSupportedException("Native5080D0 requires its actual retained heap rows."), NativeFileStaging ?? throw new NotSupportedException("Native5080D0 requires its actual shared heap bytes."), cache, releasedRow);
                    }
                    NativeModelTextureCache = cache.Release5080D0(releasedRow);
                    if (cache.PresentationActors is not null && cache.Rows[releasedRow] is { Kind: 3, EnemyTextureAllocationId: int allocation })
                    {
                        ReleaseHostedEnemyTexture(owner, allocation);
                    }
                }
                if (removal.ReleaseParticipant)
                {
                    services.Emit(new NativeBattleModelParticipantReleased(owner, actorFacts.ActorId));
                }
            }
            bool encounterArrivalActive = ApplyEncounterArrivalBeforeDraw(graphics with { ActorModels = models.Set(owner, model) }, owner, ref model);
            if ((model.Flags0 & 2) != 0)
            {
                NativeBattleGraphicsResource drawResource = NativeGraphicsPoseResource(graphics with { ActorModels = models.Set(owner, model) }, owner);
                if ((model.Flags0 & 6) == 2 && (model.Flags2!.Value & 0x84) == 0)
                {
                    model = NativeBattlePoseMatrices.PublishShadowBounds5086F0(model, drawResource.PoseSource ?? throw new NotSupportedException("Native5086F0 requires its actual posed body skeleton."));
                }
                using (NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.ModelSubmission))
                {
                    graphics = SubmitNativeModelPackets502D40(graphics with { ActorModels = models.Set(owner, model) }, owner, model, drawResource);
                }
                models = graphics.ActorModels;
                model = models.Get(owner);
            }
            if (!encounterArrivalActive && (model.Flags0 & 2) != 0 && (model.Flags0 & 8) == 0 && !((model.Flags8!.Value & 0x18) != 0 && (model.ResourceFlags44!.Value & 0x40) != 0) && (flags & 0x201) == 0 && !HoldNativeGunbladePose(graphics, owner, model))
            {
                NativeBattleGraphicsResource originalResource = ReadStandingPresentationModelResource(graphics, owner) ?? throw new InvalidDataException("Native graphics callback lost its standing resource binding.");
                NativeBattleGraphicsResource resource = NativeGraphicsPoseResource(graphics, owner);
                NativeBattleSequenceStep step;
                using (NativeBattlePhaseTiming.MeasureDetail(NativeBattleTimedDetail.ModelSequence))
                {
                    step = NativeBattleSequenceMachine.Advance(owner, model, resource, new(NativeEntryAdvantage, NativeCamera?.Mask)
                    {
                        GunbladeAttackPoseDivisor = this.resources.NativeGraphics?.Rules.GunbladeTriggers?.AttackPoseDivisor ?? 1,
                        OriginalResource = model.ModelId4 >= 16 ? model.OriginalResourceRow104 == model.ActiveResourceRow100 && model.ResourceMagicId is null ? resource : ResolveNativeEnemyResource(model.OriginalResourceRow104 ?? throw new NotSupportedException("Native enemy original resource row remains unknown."), originalResource) : originalResource,
                        GlobalRandom = NextNativeGlobalRandom,
                        BindModelRing90 = (current, selector) =>
                        {
                            models = NativeBattleModelRings.Bind90(models.Set(owner, current), owner, selector, graphics.NativeBindings, ReadSourceBindings(graphics, owner));
                            graphics = graphics with { ActorModels = models };
                            return models.Get(owner);
                        },
                        ReadModelExternal = (current, variable) => ReadNativeGraphicsSequenceVariable(graphics with { ActorModels = models.Set(owner, current) }, owner, variable),
                        WriteExternal = WriteNativeGraphicsSequenceVariable,
                        ScheduleContactEffect = (current, program) =>
                        {
                            graphics = graphics with { ActorModels = models.Set(owner, current) };
                            (graphics, int offset) = ScheduleNativeSequenceParticle(graphics, owner, program, true);
                            models = graphics.ActorModels;
                            return (models.Get(owner), offset);
                        },
                        ScheduleModelParticle = (current, program) =>
                        {
                            graphics = graphics with { ActorModels = models.Set(owner, current) };
                            (graphics, int offset) = ScheduleNativeSequenceParticle(graphics, owner, program, false);
                            models = graphics.ActorModels;
                            return (models.Get(owner), offset);
                        },
                        WriteModelExternal = (current, variable, value) =>
                        {
                            BattleModelOwner target = (graphics.ActionContext ?? throw new NotSupportedException("Native sequence target write requires its50D300 target identity.")).ResolveTarget(models, graphics.NativeBindings) ?? throw new NotSupportedException("Native sequence target write requires its physical target identity.");
                            models = models.Set(owner, current);
                            models = models.Set(target, NativeBattleActionGraphics.WriteSequenceTarget5048E0(models.Get(target), variable, value));
                            graphics = graphics with { ActorModels = models };
                            return models.Get(owner);
                        },
                        ScheduleSoundParticle = (program, soundTwo, bone) => graphics = ScheduleNativeSoundParticle(graphics, owner, program, soundTwo, bone),
                        ScheduleCameraShake = (start, end, duration) => graphics = graphics with { Auxiliary = graphics.Auxiliary.AppendCameraShake50F680(start, end, duration) },
                        ScheduleModelGroupFade = group => graphics = graphics with { Auxiliary = graphics.Auxiliary.AppendModelGroupFade50F0B0(owner, group, graphics.NativeBindings.CaptureAliases(graphics.ActorModels)) },
                        ScheduleModelDeformation = (current, group, velocity, angle) =>
                        {
                            graphics = ScheduleNativeModelDeformation50F250(graphics with { ActorModels = models.Set(owner, current) }, owner, group, velocity, angle);
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        ScheduleStageFade = duration =>
                        {
                            NativeBattleStageState stage = NativeStage ?? throw new NotSupportedException("Native501F50 requires its four retained stage rows.");
                            NativeStage = stage with { Groups = stage.Groups.Select(group => group with { ColorFlags = group.ColorFlags & 0xFF000000u }).ToImmutableArray() };
                            graphics = graphics with { Auxiliary = graphics.Auxiliary.AppendStageFade501F50(duration) };
                        },
                        StageControl = command =>
                        {
                            graphics = DispatchNativeStageControl(graphics with { ActorModels = models }, command);
                            models = graphics.ActorModels;
                        },
                        PlaySound = (current, cue) =>
                        {
                            NativeBattleGraphicsState sounding = graphics with { ActorModels = models.Set(owner, current) };
                            PublishNativeSequenceSound(sounding, owner, current, actorFacts.ActorId, cue);
                        },
                        ScheduleTextureAnimation = (program, sequence) => graphics = ScheduleNativeTextureAnimation(graphics, owner, program, sequence),
                        ScheduleModelEffect = effect => graphics = ScheduleNativeModelEffect(graphics, owner, effect),
                        ApplyTexture = (selector, variant) => ApplyNativeTextureMotion(graphics, owner, selector, variant),
                        AdvanceTexture = (current, selector) => AdvanceNativeTextureMotion(owner, current, selector),
                        RebindActionGeometry = (current, selector) =>
                        {
                            graphics = RebindNativeSequenceGeometry92(graphics with { ActorModels = models.Set(owner, current) }, owner, selector);
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        ScheduleModelMotion = (current, opcode, first, second, fraction, duration) =>
                        {
                            graphics = graphics with { ActorModels = models.Set(owner, current) };
                            BattleModelOwner target = opcode == 0x9E ? ResolveSourceModelOperand(graphics, owner, first) : (graphics.ActionContext?.ResolveTarget(graphics.ActorModels, graphics.NativeBindings) ?? throw new NotSupportedException("Native AD/AE requires its retained50D300 target identity."));
                            (NativeBattleAuxiliaryState auxiliary, bool allocated) = graphics.Auxiliary.AppendModelMotion(opcode, owner, target, first, second, fraction, duration, graphics.NativeBindings.CaptureAliases(graphics.ActorModels));
                            graphics = graphics with { Auxiliary = auxiliary };
                            if (allocated && opcode != 0x9E)
                            {
                                NativeBattleGraphicsModel targetModel = graphics.ActorModels.Get(target);
                                ushort targetFlags = targetModel.Flags2 ?? throw new NotSupportedException("Native AD/AE requires its target flagsWORD2.");
                                graphics = graphics with { ActorModels = graphics.ActorModels.Set(target, targetModel with { Flags2 = (ushort)(targetFlags | 0x20) }) };
                            }
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        ApplyCurrentContact = current =>
                        {
                            graphics = ApplyNativeCurrentSequenceContact(graphics with { ActorModels = models.Set(owner, current) });
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        SelectModelSequence = (current, opcode, selector, selected) =>
                        {
                            graphics = SelectNativeSequenceModels(graphics with { ActorModels = models.Set(owner, current) }, owner, opcode, selector, selected);
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        SchedulePendingSequence = (current, selected) =>
                        {
                            graphics = ScheduleNativeRingSequence505C00(graphics with { ActorModels = models.Set(owner, current) }, owner, selected);
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        ApplyNextContact = current =>
                        {
                            graphics = ApplyNativeNextSequenceContact(graphics with { ActorModels = models.Set(owner, current) });
                            models = graphics.ActorModels;
                            return models.Get(owner);
                        },
                        ObserveStandingRestore = (restoredResource, restoredSequence, offset) => ObserveHostedContactFreeStandingRestore(graphics, owner, restoredResource, restoredSequence, offset),
                        ApplyActionContacts = current =>
                        {
                            models = models.Set(owner, current);
                            graphics = ApplyNativeActiveHeaderContacts(graphics with { ActorModels = models }, owner);
                            models = graphics.ActorModels;
                            //TODO(TD-009): the component presentation phase observes the original AA publication while104 owns native completion.
                            graphics = graphics with { ActionCallbackReady = true };
                            return models.Get(owner);
                        }
                    });
                }
                model = step.Model with { Flags2 = (ushort)(step.Model.Flags2!.Value & ~4) };
                foreach (NativeBattleSequenceCue cue in step.Cues)
                {
                    if (cue.Kind == NativeBattleSequenceCueKind.CommandTitle)
                    {
                        if (graphics.ActionGraphics is { } titleContext)
                        {
                            graphics = PublishNativeOriginalEffectTitle(graphics, titleContext);
                        }
                        continue;
                    }
                    graphics = PublishHostedModelLifecycleCue(graphics, owner, model, actorFacts, cue, services);

                }
                graphics = PublishNativeTriggerSound(graphics with { ActorModels = models.Set(owner, model) });
            }
            else if ((model.Flags0 & 2) != 0 && model.ModelId4 != 0x8F)
            {
                NativeBattleGraphicsResource refreshResource = NativeGraphicsPoseResource(graphics with { ActorModels = models.Set(owner, model) }, owner);
                model = refreshResource.PoseSource is { } bodySource
                    ? NativeBattleBodyBoneMatrices.Publish508F60(model, bodySource, refreshResource.LinkedPoseSource)
                    : model with { CurrentBodyBoneMatrices = null };
            }
            if ((model.Flags0 & 2) != 0)
            {
                NativeBattleGraphicsResource matrixResource = NativeGraphicsPoseResource(graphics with { ActorModels = models.Set(owner, model) }, owner);
                model = model with { GeometryWorldMatrix = NativeBattlePoseMatrices.PublishGeometryWorldMatrix502AB0(model, matrixResource.PoseSource ?? throw new NotSupportedException("Native502AB0 requires its actual body skeleton source."), ReadNativeModelScaleVector502AB0(graphics, model)) };
                model = NativeBattleModelRings.BindWorldMatrix502AB0(models, owner, model);
            }
            models = models.Set(owner, model);
        }
        return graphics with { ActorModels = models };
    }
}
