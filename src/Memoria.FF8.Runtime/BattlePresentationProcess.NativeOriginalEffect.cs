namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGraphicsState BeginNativeOriginalEffect(NativeBattleGraphicsState graphics, ushort effect, bool destination21DFEC0 = false, NativeBattleActionPresentationData? presentation = null)
    {
        NativeBattleOriginalEffectState selected = NativeBattleOriginalEffects.Select(effect, this.resources.NativeEffectCatalog);
        selected = NativeBattleEffectResourceResolver.MaterializeSelected(selected, nativeEffectResourceResolver);
        selected = selected with { Binding = SelectPresentationVariant(selected.Binding, presentation) };
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native50AF20 requires its retained571870 allocator owner; migrate the standalone snapshot explicitly.");
        memory = memory.RetainReturnedTaskOnModuleLoad(graphics.OriginalEffect);
        (memory, selected) = NativeBattleOriginalEffects.Initialize(memory, selected);
        NativeEffectMemory = memory.PublishEntry50AF20(selected.Binding, destination21DFEC0);
        return graphics with { OriginalEffect = selected, GuardianAnimationSkip = null };
    }

    internal static NativeBattleEffectBinding SelectPresentationVariant(NativeBattleEffectBinding binding, NativeBattleActionPresentationData? action)
    {
        if (binding.HeroResources is { CustomAnimation: { } animation } hero)
        {
            binding = binding with { HeroResources = hero with { Main = action?.Element is { } heroElement && heroElement != 128 ? animation : hero.Main, CustomAnimation = null } };
        }
        if (binding.PresentationVariant is not { } variant)
        {
            return binding;
        }
        NativeBattleEffectInitializerAsset? texture = variant.TextureElement is null || action?.Element == variant.TextureElement ? variant.Texture : null;
        if (action is not null && !variant.TextureRoutes.IsEmpty)
        {
            NativeBattleEffectTextureRoute[] matches = variant.TextureRoutes.Where(route => route.Selector.Matches(action)).Take(2).ToArray();
            if (matches.Length == 1)
            {
                texture = matches[0].Asset;
            }
        }
        if (texture is not null && binding.InitializerResource is { } original)
        {
            binding = binding with { InitializerResource = original with { Name = texture.Name }, InitializerAsset = texture };
        }
        if (variant.Camera is { } camera && variant.CameraElement is { } element)
        {
            if (action?.Element == element && binding.CuraResources is { } cura)
            {
                binding = binding with { CuraResources = cura with { Animation = camera } };
            }
            variant = variant with { Camera = null };
        }
        return binding with { PresentationVariant = variant.Camera is null ? null : variant with { Texture = null, TextureRoutes = [] } };
    }

    private NativeBattleGraphicsState PrepareNativeOriginalEffectParameters(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context, byte parameterFlags = 0)
    {
        NativeBattleOriginalEffectState effect = graphics.OriginalEffect ?? throw new NotSupportedException("Native module invocation requires the retained50AF20 entry owner.");
        graphics = PrepareNativeHeaderGeometry(graphics, context);
        NativeBattleEffectParameters parameters = CreateNativeOriginalEffectParameters(graphics, context, parameterFlags);
        return graphics with { OriginalEffect = effect with { Parameters = parameters } };
    }

    private NativeBattleEffectParameters CreateNativeOriginalEffectParameters(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context, byte parameterFlags = 0)
    {
        return new NativeBattleEffectParameters(context.ResolveActor(graphics), (byte)(context.HitFlags | parameterFlags), context.ResolveTargets(graphics), context.Header, 0, 0)
        {
            Parameter80 = NativeEffectMemory?.Parameter80,
            Parameter82 = NativeEffectMemory?.Parameter82
        }.CaptureOriginalWindow(graphics.NativeBindings.CaptureAliases(graphics.ActorModels));
    }

    private NativeBattleGraphicsState InvokeNativeOriginalEffect(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context, byte parameterFlags = 0)
    {
        graphics = PrepareNativeOriginalEffectParameters(graphics, context, parameterFlags);
        graphics = PrepareNativeOriginalEffectActor(graphics, context.ResolveActor(graphics));
        return InvokeNativeOriginalEffect(graphics);
    }

    private static NativeBattleGraphicsState PrepareNativeOriginalEffectActor(NativeBattleGraphicsState graphics, BattleModelOwner actorIndex)
    {
        NativeBattleGraphicsModel actor = graphics.ActorModels.Get(actorIndex);
        bool isParty = actorIndex is BattlePartyModelOwner;
        return graphics with { ActorModels = graphics.ActorModels.Set(actorIndex, actor with { Rotation12 = 0, Rotation14 = isParty ? (short)0 : (short)2048, Rotation16 = 0 }) };
    }

    private NativeBattleGraphicsState InvokeNativeOriginalEffect(NativeBattleGraphicsState graphics, bool assignReturnedTask = true)
    {
        NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new NotSupportedException("Native effect entry requires its retained physical memory.");
        NativeBattleOriginalEffectState selected = graphics.OriginalEffect ?? throw new InvalidDataException("Native effect entry requires its selected module.");
        selected.Validate(graphics.ActorModels.Roster);
        using NativeBattleTaskOperation operation = new(memory, selected);
        operation.AdmitStaging(NativeFileStaging);
        if (!NativeBattleTaskCallerOperation.IsActive)
        {
            operation.AdmitOrdering(graphics.PrimitiveFrame?.Pending);
        }
        NativeBattleGraphicsState entered = InvokeNativeOriginalEffectEntry(graphics);
        if (entered.OriginalEffect is { } effect)
        {
            NativeEffectMemory = BindNativeEffectTaskStorage(NativeEffectMemory ?? throw new NotSupportedException("Native effect entry requires its retained physical memory."), effect);
        }
        if (assignReturnedTask)
        {
            NativeEffectMemory = (NativeEffectMemory ?? throw new NotSupportedException("Native assigned entry requires its process task pointer owner.")).AssignReturnedTask(entered.OriginalEffect ?? throw new InvalidDataException("Native entry lost its returned pool owner."));
        }
        ObserveDiagnosticEffectDispatch(entered, entered.OriginalEffect ?? throw new InvalidDataException("Native entry lost its executed effect binding."));
        operation.Commit();
        return entered;
    }

    private static NativeBattleEffectMemory BindNativeEffectTaskStorage(NativeBattleEffectMemory memory, NativeBattleOriginalEffectState effect, bool restoring = false)
    {
        memory = NativeBattleEffectTaskMemory.BindArenaBankOwnership(memory, effect.Pools, restoring);
        if (memory.QuezacotlExecutableMemory is { } executable)
        {
            foreach (NativeBattleEffectTaskPool pool in effect.Pools)
            {
                if (restoring && pool.RestoredArenaBinding == false)
                {
                    continue;
                }
                long offset = (long)pool.BankAddress - NativeBattleQuezacotlExecutableMemory.Address;
                long length = (long)pool.Stride * pool.Slots.Length;
                if (offset >= 0 && offset <= NativeBattleQuezacotlExecutableMemory.Length - length)
                {
                    pool.BindStorage(executable.Arena, NativeBattleQuezacotlExecutableMemory.Address);
                }
            }
        }
        return memory;
    }

    private NativeBattleGraphicsState InvokeNativeOriginalEffectEntry(NativeBattleGraphicsState graphics)
    {
        NativeBattleOriginalEffectState effect = graphics.OriginalEffect ?? throw new NotSupportedException("Native effect invocation requires its actual loaded module entry.");
        if (effect.Binding.Effect == 201 && hostedGuardianFormMode == GuardianFormInvocationMode.EntryOnly)
        {
            ObserveNativeUnknownStackCallback(effect.Binding.Entry, "original effect entry");
            return EnterNativeCinematic(graphics);
        }
        _ = effect.Parameters ?? throw new InvalidDataException("Native effect entry lacks its50AFC0 parameter block.");
        ObserveNativeUnknownStackCallback(effect.Binding.Entry, "original effect entry");
        if (effect.Binding.Effect is >= 292 and <= 296)
        {
            return EnterNativeStatusCureItem(graphics);
        }
        if (effect.Binding.Entry == 0x694520)
        {
            return EnterNativeWhiteWind226(graphics);
        }
        if (effect.Binding.Entry == 0x8885D0)
        {
            return EnterNativeClash26(graphics);
        }
        if (effect.Binding.Entry == 0x6185D0)
        {
            return EnterNativeSleep145(graphics);
        }
        if (effect.Binding.Entry == NativeBattleShockwavePulsar260Profile.Entry)
        {
            return EnterNativeShockwavePulsar260(graphics);
        }
        if (effect.Binding.Entry == NativeBattleRayBomb307Profile.Entry)
        {
            return EnterNativeRayBomb307(graphics);
        }
        if (effect.Binding.Entry == NativeBattleUltraWaves184Profile.Entry)
        {
            return EnterNativeUltraWaves184(graphics);
        }
        if (effect.Binding.Entry == NativeBattleElectrocute275Profile.Entry)
        {
            return EnterNativeElectrocute275(graphics);
        }
        if (effect.Binding.Entry == NativeBattleHypnotize133Profile.Entry)
        {
            return RunNativeHypnotize133(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBeamLaser134Profile.Entry)
        {
            return RunNativeBeamLaser134(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect101Profile.Entry)
        {
            return RunNativeEffect101(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEnergyBomber217Profile.Entry)
        {
            return RunNativeEnergyBomber217(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleElectricDischarge126Profile.Entry)
        {
            return RunNativeElectricDischarge126(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleReflectBeam135Profile.Entry)
        {
            return RunNativeReflectBeam135(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleSaliva138Profile.Entry)
        {
            return RunNativeSaliva138(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect283Profile.Entry)
        {
            return RunNativeEffect283(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect69Profile.Entry)
        {
            return RunNativeEffect69(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect344Profile.Entry)
        {
            return RunNativeEffect344(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect70Profile.Entry)
        {
            return RunNativeEffect70(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect79Profile.Entry)
        {
            return RunNativeEffect79(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect64Profile.Entry)
        {
            return RunNativeEffect64(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect65Profile.Entry)
        {
            return RunNativeEffect65(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect66Profile.Entry)
        {
            return RunNativeEffect66(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect68Profile.Entry)
        {
            return RunNativeEffect68(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect166Profile.Entry)
        {
            return RunNativeEffect166(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect210Profile.Entry)
        {
            return RunNativeEffect210(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect285Profile.Entry)
        {
            return RunNativeEffect285(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect324Profile.Entry)
        {
            return RunNativeEffect324(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect290Profile.Entry)
        {
            return RunNativeEffect290(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect312Profile.Entry)
        {
            return RunNativeEffect312(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect31Profile.Entry)
        {
            return RunNativeEffect31(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect308Profile.Entry)
        {
            return RunNativeEffect308(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect251Profile.Entry)
        {
            return RunNativeEffect251(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect320Profile.Entry)
        {
            return RunNativeEffect320(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect345Profile.Entry)
        {
            return RunNativeEffect345(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect316Profile.Entry)
        {
            return RunNativeEffect316(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect63Profile.Entry)
        {
            return RunNativeEffect63(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect54Profile.Entry)
        {
            return RunNativeEffect54(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect313Profile.Entry)
        {
            return RunNativeEffect313(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect287Profile.Entry)
        {
            return RunNativeEffect287(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect301Profile.Entry)
        {
            return RunNativeEffect301(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect321Profile.Entry)
        {
            return RunNativeEffect321(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect318Profile.Entry)
        {
            return RunNativeEffect318(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect323Profile.Entry)
        {
            return RunNativeEffect323(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect322Profile.Entry)
        {
            return RunNativeEffect322(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect319Profile.Entry)
        {
            return RunNativeEffect319(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect227Profile.Entry)
        {
            return RunNativeEffect227(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect213Profile.Entry)
        {
            return RunNativeEffect213(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect209Profile.Entry)
        {
            return RunNativeEffect209(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect207Profile.Entry)
        {
            return RunNativeEffect207(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect174Profile.Entry)
        {
            return RunNativeEffect174(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect173Profile.Entry)
        {
            return RunNativeEffect173(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect167Profile.Entry)
        {
            return RunNativeEffect167(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect140Profile.Entry)
        {
            return RunNativeEffect140(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect76Profile.Entry)
        {
            return RunNativeEffect76(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect80Profile.Entry)
        {
            return RunNativeEffect80(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect83Profile.Entry)
        {
            return RunNativeEffect83(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect289Profile.Entry)
        {
            return RunNativeEffect289(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect315Profile.Entry)
        {
            return RunNativeEffect315(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect303Profile.Entry)
        {
            return RunNativeEffect303(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect298Profile.Entry)
        {
            return RunNativeEffect298(graphics, true);
        }
        if (effect.Binding.Effect is 271 or 272)
        {
            return EnterNativeLevel(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect187Profile.Entry)
        {
            return EnterNativeEffect187(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect218Profile.Entry)
        {
            return EnterNativeEffect218(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect326Profile.Entry)
        {
            return EnterNativeEffect326(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect338Profile.Entry)
        {
            return EnterNativeEffect338(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect314Profile.Entry)
        {
            return RunNativeEffect314(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMegaSpark279Profile.Entry)
        {
            return RunNativeMegaSpark279(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBoomerangSword304Profile.Entry)
        {
            return RunNativeBoomerangSword304(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleSnipeLaser302Profile.Entry)
        {
            return RunNativeSnipeLaser302(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEnemyMicroMissiles284Profile.Entry)
        {
            return RunNativeEnemyMicroMissiles284(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMiniPulseCannon286Profile.Entry)
        {
            return RunNativeMiniPulseCannon286(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEvilEye282Profile.Entry)
        {
            return RunNativeEvilEye282(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleShotgun281Profile.Entry)
        {
            return RunNativeShotgun281(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleGravija214Profile.Entry)
        {
            return RunNativeGravija214(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleJunk44Profile.Entry)
        {
            return RunNativeJunk44(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleStare45Profile.Entry)
        {
            return RunNativeStare45(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleSigh46Profile.Entry)
        {
            return RunNativeSigh46(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMagmaBreath48Profile.Entry)
        {
            return RunNativeMagmaBreath48(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleResonance49Profile.Entry)
        {
            return RunNativeResonance49(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBladeShot12Profile.Entry)
        {
            return RunNativeBladeShot12(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleAcid170Profile.Entry)
        {
            return RunNativeAcid170(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMorph172Profile.Entry)
        {
            return RunNativeMorph172(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattlePoisonGas171Profile.Entry)
        {
            return RunNativePoisonGas171(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleAdditional181Profile.Entry)
        {
            return RunNativeAdditional181(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleChainGun190Profile.Entry)
        {
            return RunNativeChainGun190(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleAdditional182Profile.Entry)
        {
            return RunNativeAdditional182(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBlaster186Profile.Entry)
        {
            return RunNativeBlaster186(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleCannonBlow151Profile.Entry)
        {
            return RunNativeCannonBlow151(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleGatlingGun150Profile.Entry)
        {
            return RunNativeGatlingGun150(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBreath129Profile.Entry)
        {
            return RunNativeBreath129(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleSonic139Profile.Entry)
        {
            return RunNativeSonic139(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect183Profile.Entry)
        {
            return RunNativeEffect183(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBreath157Profile.Entry)
        {
            return RunNativeBreath157(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleWildCannonBlow156Profile.Entry)
        {
            return RunNativeWildCannonBlow156(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleSandStorm155Profile.Entry)
        {
            return RunNativeSandStorm155(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleGastricJuice128Profile.Entry)
        {
            return RunNativeGastricJuice128(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleDisolvingAcid132Profile.Entry)
        {
            return RunNativeDisolvingAcid132(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleOilShot136Profile.Entry)
        {
            return RunNativeOilShot136(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleBadBreath131Profile.Entry)
        {
            return RunNativeBadBreath131(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleOilBlast137Profile.Entry)
        {
            return RunNativeOilBlast137(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMeltEye158Profile.Entry)
        {
            return RunNativeMeltEye158(graphics, true);
        }
        if (effect.Binding.Entry is 0x5CF760 or 0x5CEDD0)
        {
            return RunNativeNeedlesFamily(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleLaserEye71Profile.Entry)
        {
            return RunNativeLaserEye71(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect30Profile.Entry)
        {
            return RunNativeEffect30(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEerieSoundWave130Profile.Entry)
        {
            return EnterNativeEerieSoundWave130(graphics);
        }
        if (effect.Binding.Entry == NativeBattlePetrifyStare127Profile.Entry)
        {
            return EnterNativePetrifyStare127(graphics);
        }
        if (effect.Binding.Entry == NativeBattleAcid317Profile.Entry)
        {
            return EnterNativeAcid317(graphics);
        }
        if (effect.Binding.Entry == NativeBattleGatlingGun305Profile.Entry)
        {
            return EnterNativeGatlingGun305(graphics);
        }
        if (effect.Binding.Entry == NativeBattleDegenerator306Profile.Entry)
        {
            return EnterNativeDegenerator306(graphics);
        }
        if (effect.Binding.Entry == NativeBattleBadBreath300Profile.Entry)
        {
            return EnterNativeBadBreath300(graphics);
        }
        if (effect.Binding.Entry == NativeBattleMicroMissiles299Profile.Entry)
        {
            return EnterNativeMicroMissiles299(graphics);
        }
        if (effect.Binding.Entry == NativeBattleWhiteWind297Profile.Entry)
        {
            return EnterNativeWhiteWind297(graphics);
        }
        if (effect.Binding.Entry == NativeBattleCurse47Controller.Entry)
        {
            return EnterNativeCurse47(graphics);
        }
        if (effect.Binding.Entry == NativeBattleEffect9Controller.Entry)
        {
            return EnterNativeEffect9(graphics);
        }
        if (effect.Binding.Entry == NativeBattleDoom8Controller.Entry)
        {
            return EnterNativeDoom8(graphics);
        }
        if (effect.Binding.Entry is 0x8B68C0 or 0x7C4460)
        {
            return EnterNativeDeath(graphics);
        }
        if (effect.Binding.Entry == 0x60AFB0)
        {
            return EnterNativeUltrasonic152(graphics);
        }
        if (effect.Binding.Entry == 0x5CC840)
        {
            return EnterNativeSuicide180(graphics);
        }
        if (effect.Binding.Entry == 0x85F4E0)
        {
            return EnterNativeConfuse36(graphics);
        }
        if (effect.Binding.Entry == 0x6BD1C0)
        {
            return EnterNativeSlow123(graphics);
        }
        if (effect.Binding.Entry == 0x6BB6B0)
        {
            return EnterNativeHaste125(graphics);
        }
        if (effect.Binding.Entry == 0x68D650)
        {
            return EnterNativeMadRush273(graphics);
        }
        if (effect.Binding.Entry == 0x6C9380)
        {
            return EnterNativeFloat115(graphics);
        }
        if (effect.Binding.Entry == 0x6BDE80)
        {
            return EnterNativeBlind(graphics);
        }
        if (effect.Binding.Entry == 0x614290)
        {
            return EnterNativeRegen147(graphics);
        }
        if (effect.Binding.Entry == 0x67E730)
        {
            return EnterNativeFullCure280(graphics);
        }
        if (effect.Binding.Entry == 0x6BBDA0)
        {
            return EnterNativeFlare124(graphics);
        }
        if (effect.Binding.Entry == 0x6C99C0)
        {
            return EnterNativeZombie(graphics);
        }
        if (effect.Binding.Entry == 0x6BEFD0)
        {
            return EnterNativeStop119(graphics);
        }
        if (effect.Binding.Entry == 0x6791F0)
        {
            return EnterNativeRapture288(graphics);
        }
        if (effect.Binding.Entry == 0x6C16A0)
        {
            return EnterNativeBreak117(graphics);
        }
        if (effect.Binding.Entry == 0x60F690)
        {
            return EnterNativeUltima149(graphics);
        }
        if (effect.Binding.Entry == 0x5BC960)
        {
            return EnterNativeWall189(graphics);
        }
        if (effect.Binding.Entry == 0x8D8510)
        {
            return EnterNativeQuake38(graphics);
        }
        if (effect.Binding.Entry == 0x7844A0)
        {
            return RunNativeTheEnd85(graphics, true);
        }
        if (effect.Binding.Entry == 0x865600)
        {
            return EnterNativePain34(graphics);
        }
        if (effect.Binding.Entry == 0x6CF4A0)
        {
            return EnterNativeDispel109(graphics);
        }
        if (effect.Binding.Entry == 0x614D70)
        {
            return EnterNativeTornado146(graphics);
        }
        if (effect.Binding.Entry is 0x8513D0 or 0x803200)
        {
            return EnterNativeDrain39(graphics);
        }
        if (effect.Binding.Entry == 0x6CFCD0)
        {
            return EnterNativeBerserk108(graphics);
        }
        if (effect.Binding.Entry == 0x8465C0)
        {
            return EnterNativeDribble41(graphics);
        }
        if (effect.Binding.Entry == 0x83ECC0)
        {
            return EnterNativeShoot42(graphics);
        }
        if (effect.Binding.Entry == 0x7003C0)
        {
            return EnterNativeLanding17(graphics);
        }
        if (effect.Binding.Entry == 0x6CE210)
        {
            return EnterNativeControl110(graphics);
        }
        if (effect.Binding.Entry == 0x5CDF40)
        {
            return EnterNativeBombGlow179(graphics);
        }
        if (effect.Binding.Entry == 0x684EE0)
        {
            return RunNativeXatmDeath276(graphics, true);
        }
        if (effect.Binding.Entry == 0x627E60)
        {
            return RunNativeRayBomb10(graphics, true);
        }
        if (effect.Binding.Entry == 0x683F10)
        {
            return EnterNativeFunguarLaser277(graphics);
        }
        if (effect.Binding.Entry == 0x5D00F0)
        {
            return EnterNativeSandStorm176(graphics);
        }
        if (effect.Binding.Entry == 0x607C10)
        {
            return EnterNativeUltraWaves154(graphics);
        }
        if (effect.Binding.Entry == 0x609640)
        {
            return EnterNativeStickyWeb153(graphics);
        }
        if (effect.Binding.Entry == 0x8BE1F0)
        {
            return EnterNativeDarkMist13(graphics);
        }
        if (effect.Binding.Entry == 0x6CAC20)
        {
            return EnterNativeBadBreath113(graphics);
        }
        if (effect.Binding.Entry == 0x6120D0)
        {
            return EnterNativeMeltdown(graphics);
        }
        if (effect.Binding.Entry == 0x6CD920)
        {
            return EnterNativeAura(graphics);
        }
        if (effect.Binding.Entry == 0x5DEE60)
        {
            return EnterNativeGastricJuice169(graphics);
        }
        if (effect.Binding.Entry == 0x866010)
        {
            return EnterNativeShell(graphics);
        }
        if (effect.Binding.Entry == 0x86B9A0)
        {
            return EnterNativeProtect(graphics);
        }
        if (effect.Binding.Entry == 0x5E1750)
        {
            return EnterNativeSleepingGas168(graphics);
        }
        if (effect.Binding.Entry == 0x6D2AE0)
        {
            return EnterNativeReflect(graphics);
        }
        if (effect.Binding.Entry == 0x6EA500)
        {
            return EnterNativeStorm11(graphics);
        }
        if (effect.Binding.Entry is 0x6BD8E0 or 0x6BE960)
        {
            return EnterNativeStatusMagic(graphics);
        }
        if (effect.Binding.Entry == 0x5A6C20)
        {
            return EnterNativeRenzokukenVariant(graphics, effect.Binding.Renzokuken259Resources ?? throw new NotSupportedException("Native259 requires its original immutable resources."), NativeBattleRenzokukenVariantProfile.Renzokuken259);
        }
        if (effect.Binding.Entry == 0x58B930)
        {
            return EnterNativeRenzokukenVariant(graphics, effect.Binding.Renzokuken332Resources ?? throw new NotSupportedException("Native332 requires its original immutable resources."), NativeBattleRenzokukenVariantProfile.Renzokuken332);
        }
        if (effect.Binding.Entry == 0x589BD0)
        {
            return EnterNativeRenzokukenVariant(graphics, effect.Binding.Renzokuken333Resources ?? throw new NotSupportedException("Native333 requires its original immutable resources."), NativeBattleRenzokukenVariantProfile.Renzokuken333);
        }
        if (effect.Binding.Entry == 0x61DE70)
        {
            return EnterNativeRenzokuken141(graphics, effect.Binding.Renzokuken141Resources ?? throw new NotSupportedException("Native141 requires its original immutable resource bundle."));
        }
        if (effect.Binding.Effect is >= 334 and <= 337 or >= 339 and <= 343)
        {
            return EnterNativeRenzokukenSpecial(graphics, effect.Binding.RenzokukenSpecialResources ?? throw new NotSupportedException("Native special Renzokuken requires its actual immutable resources."));
        }
        if (effect.Binding.Effect == 161)
        {
            return EnterNativeRenzokukenSpecial161(graphics, effect.Binding.RenzokukenSpecialResources ?? throw new NotSupportedException("Native161 requires its original immutable resources."));
        }
        if (effect.Binding.Entry == 0x600BC0)
        {
            return EnterNativeRenzokuken159(graphics);
        }
        if (effect.Binding.Entry == 0x5FF080)
        {
            return EnterNativeRenzokuken160(graphics);
        }
        if (effect.Binding.Entry == 0x5F90F0)
        {
            return EnterNativeFatedCircle162(graphics, effect.Binding.FatedCircle162Resources ?? throw new NotSupportedException("Native Fated Circle requires its original resources."));
        }
        if (effect.Binding.Entry == 0x5B7190)
        {
            return EnterNativeShot193(graphics);
        }
        if (effect.Binding.Entry == 0x6CBBE0)
        {
            return EnterNativeDuel112(graphics, effect.Binding.Duel112Resources ?? throw new NotSupportedException("Native Duel112 requires its original resources."));
        }
        if (effect.Binding.Entry == 0x6897E0)
        {
            return EnterNativeDuel274(graphics, effect.Binding.Duel274Resources ?? throw new NotSupportedException("Native Duel opening requires its original resources."));
        }
        if (effect.Binding.Entry == 0x6A0D20)
        {
            return EnterNativeDuel212(graphics, effect.Binding.Duel212Resources ?? throw new NotSupportedException("Native Burning Rave requires its original resources."));
        }
        if (effect.Binding.Entry == 0x6959E0)
        {
            return EnterNativeDuel216(graphics, effect.Binding.Duel216Resources ?? throw new NotSupportedException("Native Different Beat requires its original resources."));
        }
        if (effect.Binding.Entry == 0x69AB60)
        {
            return EnterNativeDuel215(graphics, effect.Binding.Duel215Resources ?? throw new NotSupportedException("Native Duel215 requires its original resources."));
        }
        if (effect.Binding.Entry == 0x6391D0)
        {
            return EnterNativeNoMercy200(graphics, effect.Binding.NoMercy200Resources ?? throw new NotSupportedException("Native No Mercy requires its original resources."));
        }
        if (effect.Binding.Entry == 0x5E9470)
        {
            return EnterNativeLionHeart165(graphics, effect.Binding.LionHeart165Resources ?? throw new NotSupportedException("Native Lion Heart requires its original resources."));
        }
        if (effect.Binding.Entry == 0x5F0260)
        {
            return EnterNativeBlastingZone164(graphics, effect.Binding.BlastingZone164Resources ?? throw new NotSupportedException("Native Blasting Zone requires its original resources."));
        }
        if (effect.Binding.Entry == 0x5F5B80)
        {
            return EnterNativeRoughDivide163(graphics, effect.Binding.RoughDivide163Resources ?? throw new NotSupportedException("Native Rough Divide requires its original resources."));
        }
        if (effect.Binding.Entry == 0x78D7B0)
        {
            return EnterNativeAngelWing84(graphics);
        }
        if (effect.Binding.Entry == 0x77F250)
        {
            return EnterNativeRinoa86(graphics);
        }
        if (effect.Binding.Entry == 0x773870)
        {
            return EnterNativeRinoa87(graphics);
        }
        if (effect.Binding.Entry == 0x7684F0)
        {
            return EnterNativeRinoa88(graphics);
        }
        if (effect.Binding.Entry == 0x6F9CF0)
        {
            return EnterNativeRinoa89(graphics, effect.Binding.Rinoa89Resources ?? throw new NotSupportedException("Native Wishing Star requires its original resources."));
        }
        if (effect.Binding.Entry == 0x5AA3E0)
        {
            return EnterNativeShot198(graphics);
        }
        if (effect.Binding.Entry == 0x5AED30)
        {
            return EnterNativeShot197(graphics);
        }
        if (effect.Binding.Entry == 0x5B2A40)
        {
            return EnterNativeShot195(graphics);
        }
        if (effect.Binding.Entry == 0x5B4C60)
        {
            return EnterNativeShot194(graphics);
        }
        if (effect.Binding.Entry == 0x5B96F0)
        {
            return EnterNativeShot192(graphics);
        }
        if (effect.Binding.Entry == 0x5B1900)
        {
            return EnterNativeShot196(graphics);
        }
        if (effect.Binding.Entry == 0x5BE340)
        {
            return EnterNativeShot188(graphics);
        }
        if (effect.Binding.Entry == 0x84D030)
        {
            return RunNativeScan40(graphics, true);
        }
        if (effect.Binding.Entry == 0xA9B200)
        {
            return EnterNativeWaterA9B200(graphics);
        }
        if (NativeBattleCinematicProfile.IsSupported(effect.Binding.CinematicProgramEffect))
        {
            return EnterNativeCinematic(graphics);
        }
        if (effect.Binding.Effect == 291)
        {
            return RunNativePandemona291(graphics, true);
        }
        if (effect.Binding.Effect == 191)
        {
            return RunNativeDoomtrain191(graphics, true);
        }
        if (effect.Binding.Effect == 95)
        {
            return RunNativeSiren95(graphics, true);
        }
        if (effect.Binding.Effect == 90)
        {
            return RunNativeTonberry90(graphics, true);
        }
        if (effect.Binding.Effect == 278)
        {
            return RunNativeCarbuncle278(graphics, true);
        }
        if (effect.Binding.Effect == 325)
        {
            return RunNativeDiablos325(graphics, true);
        }
        if (effect.Binding.Entry == 0x5D1AD0)
        {
            return RunNativeHoly175(graphics, true);
        }
        if (effect.Binding.Entry == 0x6D3DB0)
        {
            return RunNativeThundaga105(graphics, true);
        }
        if (effect.Binding.Entry is 0x58D760 or 0x58D930 or 0x58DB10 or 0x58DCF0)
        {
            return RunNativeGilgamesh(graphics, true);
        }
        if (effect.Binding.Entry == 0x5A8750)
        {
            return RunNativeCactuar199(graphics, true);
        }
        if (effect.Binding.Entry == 0x5C0D50)
        {
            return RunNativeShiva185(graphics, true);
        }
        if (effect.Binding.Entry == 0x70D390)
        {
            return EnterNativeChoco70D390(graphics);
        }
        if (effect.Binding.Entry == 0x717D30)
        {
            return EnterNativeChoco717D30(graphics);
        }
        if (effect.Binding.Entry == 0x721860)
        {
            return EnterNativeChoco721860(graphics);
        }
        if (effect.Binding.Entry == 0x729A60)
        {
            return EnterNativeChoco729A60(graphics);
        }
        if (effect.Binding.Entry == 0x731DE0)
        {
            return EnterNativeMoogle731DE0(graphics);
        }
        if (effect.Binding.Entry == 0x759370)
        {
            return EnterNativeRush759370(graphics);
        }
        if (effect.Binding.Entry is 0x74E390 or 0x7475F0)
        {
            return EnterNativeAngeloRestoration(graphics);
        }
        if (effect.Binding.Entry == 0x755130)
        {
            return EnterNativeSearch755130(graphics);
        }
        if (effect.Binding.Entry == 0x6652C0)
        {
            return EnterNativeEffect311(graphics);
        }
        if (effect.Binding.Entry == 0x6D1310)
        {
            return EnterNativeEffect107(graphics);
        }
        if (effect.Binding.Entry == 0x6C0C80)
        {
            return EnterNativeAero6C0CB0(graphics);
        }
        if (effect.Binding.Entry == 0x6D6310)
        {
            return EnterNativeBlizzaga6D6320(graphics);
        }
        if (effect.Binding.Entry == 0x6DA300)
        {
            return EnterNativeBlizzara6DA310(graphics);
        }
        if (effect.Binding.Entry == 0x6DC2D0)
        {
            return EnterNativeThundara6DC2E0(graphics);
        }
        if (effect.Binding.Entry == 0x61BFE0)
        {
            return EnterNativeFiraga61BFE0(graphics);
        }
        if (effect.Binding.Entry == 0x61CE10)
        {
            return EnterNativeFira61CE10(graphics);
        }
        if (effect.Binding.Entry == 0x61ABA0)
        {
            return EnterNativeBlizzard61ABA0(graphics);
        }
        if (effect.Binding.Entry is 0x8D6A00 or 0x81FA10)
        {
            return EnterNativeCure8D6A00(graphics);
        }
        if (effect.Binding.Entry is 0x8649C0 or 0x8D4450)
        {
            return EnterNativeLife(graphics);
        }
        if (effect.Binding.Entry == 0x8D5080)
        {
            return EnterNativeDouble8D5080(graphics);
        }
        if (effect.Binding.Entry == 0x89DEF0)
        {
            return EnterNativeTriple89DEF0(graphics);
        }
        if (effect.Binding.Entry == 0x89A6B0)
        {
            return EnterNativeBio22_89A6B0(graphics);
        }
        if (effect.Binding.Entry is 0x889D60 or 0x81C800)
        {
            return EnterNativeCura889D60(graphics);
        }
        if (effect.Binding.Entry is 0x8AB140 or 0x7E58C0 or 0x7A51B0 or 0x79EE30)
        {
            return RunNativeActorDirector(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect20Profile.Entry)
        {
            return RunNativeEffect20(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleDevour62Profile.Entry)
        {
            return RunNativeDevour62(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleMeltingBubble43Profile.Entry)
        {
            return RunNativeMeltingBubble43(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleWindBlast29Profile.Entry)
        {
            return RunNativeWindBlast29(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleEffect60Profile.Entry)
        {
            return RunNativeEffect60(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattlePsychoBlast23Profile.Entry)
        {
            return RunNativePsychoBlast23(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleRaldo19Profile.Entry)
        {
            return RunNativeRaldo19(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleDrinkMagic37Profile.Entry)
        {
            return RunNativeDrinkMagic37(graphics, true);
        }
        if (effect.Binding.Entry is 0x7BE2D0 or 0x7CBDB0)
        {
            return RunNativeMightyGuard(graphics, true);
        }
        if (effect.Binding.Entry is 0x666DD0 or 0x6664A0)
        {
            return RunNativeHero(graphics, true);
        }
        if (effect.Binding.Entry == NativeBattleDrawStock15Profile.Entry)
        {
            return RunNativeDrawStock15(graphics, true);
        }
        if (effect.Binding.Entry is 0x808820 or 0x7D1E80)
        {
            return RunNativeAqua(graphics, true);
        }
        if (effect.Binding.Entry is 0x87DB10 or 0x817410)
        {
            return EnterNativeCuraga87DB10(graphics);
        }
        if (effect.Binding.Entry is 0x88CF70 or 0x883110 or 0x7FD150 or 0x7DEA20)
        {
            return EnterNativeRestoration(graphics);
        }
        if (effect.Binding.Entry is 0x8CE3D0 or 0x811F70 or 0x7F7CB0 or 0x7F2810)
        {
            return EnterNativeRecovery(graphics);
        }
        if (effect.Binding.Entry == 0x6C3550)
        {
            NativeBattleQuezacotlEntry entered = NativeBattleQuezacotl.Enter6C3640(NativeEffectMemory ?? throw new NotSupportedException("Native Quezacotl requires its retained effect memory."), effect, nativeCrtRandom ?? throw new NotSupportedException("Native Quezacotl requires its retained55CBD2 random owner."), nativeActionPackets, index => (graphics.ActorModels.Get(index).Transform ?? throw new NotSupportedException("Native6C3640 requires the actual graphical model WORD32 position.")).Position28.Z);
            NativeEffectMemory = entered.Memory;
            nativeCrtRandom = entered.Random;
            return graphics with { OriginalEffect = entered.Effect };
        }
        if (effect.Binding.Entry == 0x6298A0)
        {
            if ((effect.Parameters.Flags79 & 1) == 0)
            {
                NativeBattleEffectProgramResources resources = effect.Binding.ProgramResources ?? throw new NotSupportedException("Native Fire6298A0 requires its original DED5FC camera descriptor and sprite resources.");
                NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new InvalidDataException("Native Fire lost its original571870 arena owner.");
                NativeBattleEffectTextureState textures = memory.Textures ?? throw new NotSupportedException("Native Fire requires the retained505E30 upload slots and VRAM; migrate the named standalone snapshot explicitly.");
                textures = textures.Register5099A0(resources.Animation);
                NativeBattleEffectInitializerAsset asset = effect.Binding.InitializerAsset ?? throw new InvalidDataException("Native Fire lost its loaded mag001.tim resource.");
                (textures, _) = textures.EnqueueTim505E30(new(asset.Name, asset.Data));
                NativeEffectMemory = memory with { Textures = textures };
                NativeCamera = (NativeCamera ?? throw new NotSupportedException("Native Fire camera registration requires its actual camera owner.")).RegisterControlResource(textures.Animation);
            }
            if (graphics.Effects.StorageContract == BattleContactTaskStorageContract.ExpandableArena)
            {
                NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new InvalidDataException("Hosted Fire requires its effect task storage owner.");
                int capacity = NativeBattleFireEffect.RequiredChildCapacity(effect, nativeActionPackets);
                (memory, uint bank) = NativeBattlePresentationTaskStorage.Reserve(memory, effect, nativeActionPackets.Roster, NativeBattleFireEffect.ChildStride, capacity);
                NativeEffectMemory = memory;
                return graphics with { OriginalEffect = NativeBattleFireEffect.InitializePools(effect, nativeActionPackets, bank) };
            }
            return graphics with { OriginalEffect = NativeBattleFireEffect.InitializePools(effect, nativeActionPackets) };
        }
        if (effect.Binding.Entry == 0x700C10)
        {
            if ((effect.Parameters.Flags79 & 1) == 0)
            {
                NativeBattleEffect3Resources resources = effect.Binding.Effect3Resources ?? throw new NotSupportedException("Native effect3 requires its original embedded TIM and camera resource.");
                NativeBattleEffectMemory memory = NativeEffectMemory ?? throw new InvalidDataException("Native effect3 lost its571870 arena owner.");
                NativeBattleEffectTextureState textures = memory.Textures ?? throw new NotSupportedException("Native effect3 requires the retained505E30 upload slots and VRAM.");
                textures = textures.Register5099A0(resources.Animation);
                (textures, _) = textures.EnqueueTim505E30(resources.Texture);
                NativeEffectMemory = memory with { Textures = textures };
                NativeCamera = (NativeCamera ?? throw new NotSupportedException("Native effect3 requires its camera owner.")).RegisterControlResource(textures.Animation);
            }
            return graphics with { OriginalEffect = NativeBattleEffect3.InitializePools(effect) };
        }
        throw new NotSupportedException($"Native effect{effect.Binding.Effect} entry{effect.Binding.Entry:X} requires its original module callback and graphics-resource contract.");
    }

    private bool NativeOriginalSoundBusy()
    {
        return (NativeEffectMemory ?? throw new NotSupportedException("Native501190 requires its published501230 sound flags.")).SoundPublishedFlags != 0;
    }

    private bool NativeOriginalEffectBusy(NativeBattleGraphicsState graphics)
    {
        //A replacement DWORD100 can reference an effect resource or a row in the current shared file staging.
        if (graphics.ActorModels.Entries.Select(entry => entry.State).Any(model => (model.Flags0 & 2) != 0 && (model.ResourceMagicId is not null || model.ActiveStagedResourceRow100 is not null)))
        {
            return true;
        }
        if ((NativeEffectMemory ?? throw new NotSupportedException("Native50AE80 requires its retained task pointer owner.")).ReadReturnedTask5044B0() != 0)
        {
            return true;
        }
        return NativeCameraTaskMask != 0 || NativeOriginalSoundBusy();
    }

    private bool NativeOriginalEffectDescriptorReleased(NativeBattleGraphicsState graphics)
    {
        return (NativeEffectMemory ?? throw new NotSupportedException("Native effect completion requires its canonical task pointer owner.")).ReadReturnedTask5044B0() == 0;
    }

    private NativeBattleGraphicsState PublishNativeOriginalEffectTitle(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context)
    {
        if (context.PendingData is not { } data)
        {
            return graphics;
        }
        string text = data.FormattedText ?? throw new NotSupportedException("Native50A750 requires the actual header title string.");
        byte duration = unchecked((byte)(8 * (this.resources.NativeMessageSpeed ?? throw new NotSupportedException("Native50A750 requires the saved message-speed BYTE.")) + 8));
        if (duration != 0 && HasBattleEntry)
        {
            NativeBattleModelLifecycleServices services = hostedFrameServices ?? throw new InvalidDataException("Hosted command title requires the current frame services.");
            NativeBattleModelActorFacts actor = services.Facts.GetValueOrDefault(context.ResolveActor(graphics)) ?? throw new InvalidDataException("Hosted command title requires its current source model owner.");
            byte command = nativeActionPackets.ReadHeader(context.Header).Command;
            bool isFinisher = actor.IsParty && command == 250;
            if (!actor.IsParty || command is 5 or 19 || isFinisher)
            {
                services.EmitDescriptorText(new(Frame, "NativeText", actor.ActorId, null, duration, text)
                {
                    NativeMessageMode = 1,
                    IsEnemyActionTitle = !actor.IsParty,
                    IsAutomaticActionTitle = isFinisher,
                    NativeTextIdentity = BattleTextIdentity.ActionTitle(data)
                });
            }
        }
        return graphics with { ActionGraphics = context with { PendingData = null } };
    }

    private (NativeBattleGraphicsState Graphics, byte Phase, bool Complete) PollNativeOriginalGraphics(NativeBattleGraphicsState graphics, NativeBattleActionGraphicsState context, byte phase)
    {
        if (phase == 0)
        {
            if (ModelsBusy(graphics.ActorModels))
            {
                return (graphics, phase, false);
            }
            phase = 1;
        }
        if (phase == 1)
        {
            NativeBattleActionHeaderSlot header = nativeActionPackets.ReadHeader(context.Header);
            graphics = BeginNativeOriginalEffect(graphics, header.Effect, presentation: header.PresentationData);
            return (graphics, 2, false);
        }
        if (phase == 2)
        {
            int io = NativeEffectIoResult ?? throw new NotSupportedException("Native50B190 requires the original signed effect IO result.");
            return (graphics, io < 0 || graphics.ModuleEffects.PublishedCount != 0 ? phase : (byte)3, false);
        }
        if (phase == 3)
        {
            graphics = PublishNativeOriginalEffectTitle(graphics, context);
            graphics = PrepareNativeOriginalEffectParameters(graphics, context);
            graphics = PrepareNativeOriginalEffectActor(graphics, context.ResolveActor(graphics));
            NativeCamera = (NativeCamera ?? throw new NotSupportedException("Native50B190 requires the actual camera selector owner.")).SetActionSelector(65535);
            graphics = InvokeNativeOriginalEffect(graphics);
            return (graphics with { Flags = graphics.Flags | 0x10 }, 4, false);
        }
        if (phase == 4)
        {
            if (NativeOriginalEffectBusy(graphics) || HasRunningConcurrentEffects)
            {
                return (graphics, phase, false);
            }
            graphics = CompleteNativeHeaderGraphics(graphics);
            NativeEffectMemory = (NativeEffectMemory ?? throw new InvalidDataException("Native50B190 lost its effect memory owner.")) with { Active = 0 };
            return (graphics with { Flags = graphics.Flags & ~0x10u }, phase, true);
        }
        return (graphics, phase, false);
    }
}
