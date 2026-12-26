using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    public Ff7BattlePrimaryState? PrimaryEffects => state.PrimaryEffects;

    private bool HasPrimaryPresentationCallbacks => state.PrimaryEffects?.HasCallbacks == true || state.ActorSizePresentation is { } size && (size.ActiveSlot is not null || !size.SmallScales.IsEmpty || state.Action is null && size.Pending.Length != 0);

    private Ff7BattleActionState StartPrimaryElectromag(Ff7BattleActionState action)
    {
        Ff7BattlePrimaryState previous = EnsurePrimaryEffects();
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleElectromag(previous, action.Command.ActorSlot, action.Command.TargetMask, PrimaryContext());
        state = state with { PrimaryEffects = primary };
        foreach (Ff7BattlePrimaryPositionedSound cue in primary.PositionedSounds.Skip(previous.PositionedSounds.Count))
        {
            EmitPrimaryPositionedSound(cue);
        }
        return action with { ElectromagStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattlePrimaryContext? primaryContext;

    private Ff7BattlePrimaryContext PrimaryContext()
    {
        if (primaryContext is not null)
        {
            return primaryContext;
        }
        ushort modelMask = 0;
        foreach (Ff7BattleActorModelState model in state.ActorModels)
        {
            modelMask |= (ushort)(1 << model.Slot);
        }
        return primaryContext = new(SecondaryActorPoint, slot => new(0, (short)VisualPlacement(slot).Yaw, 0), CollisionRadius, random.NextCrt, slot => animations!.BoneCount(ActorModel(slot)), JointPoint, (slot, selector) => animations!.JointSelector(ActorModel(slot), selector), PrimaryWeaponPoint, LiveActorModelOutput, slot => (short)VisualPlacement(slot).Position.Z, slot => (short)HomePlacement(slot).Position.Z)
        {
            ModelMask = modelMask,
            QuakeEmissionTables = animations?.ActorResources?.QuakeEmissions is { } emissions ? () => emissions.Value : null,
            ShadowFlareTables = animations?.ActorResources?.ShadowFlareTables is { } shadowflare ? () => shadowflare.Value : null,
            BetaField = animations?.ActorResources?.BetaField is { } beta ? () => beta.Value : null,
            Ice3Tables = animations?.ActorResources?.Ice3Tables is { } ice ? () => ice.Value : null,
            ActorDeathResources = animations?.ActorResources?.Death,
            Hitmarks = animations?.Hitmarks,
            TargetMaskCenter = TargetMaskCenter,
            BaseCollisionRadius = slot => animations!.CollisionRadius(ActorModel(slot)),
            ActorScale = slot => GetActorScale(slot),
            ShadowScale = slot => animations!.ShadowScale(ActorModel(slot)),
            ShadowParameters = slot => animations!.ShadowParameters(ActorModel(slot)),
            EffectPose = ReadEffectPose,
            TentacleGround = animations?.ActorResources?.TentacleGround is { } ground ? () => ground.Value : null,
            IfritFlight = animations?.ActorResources?.IfritFlight is { } flight ? () => flight.Value : null,
            RamuhRock = animations?.ActorResources?.RamuhRock is { } rock ? () => rock.Value : null,
            HadesField = animations?.ActorResources?.HadesField is { } hades ? () => hades.Value : null,
            TypoonLayout = animations?.ActorResources?.TypoonLayout is { } typoon ? () => typoon.Value : null,
            NeoBahamutRim = animations?.ActorResources?.NeoBahamutRim is { } rim ? () => rim.Value : null,
            FinalDissolveFlashes = animations?.ActorResources?.FinalDissolveFlashes is { } flashes ? () => flashes.Value : null,
            ActorRoot = slot => VisualPlacement(slot).Position,
            ActorHomeYaw = slot => (short)HomePlacement(slot).Yaw,
            BonePosition = BonePosition,
            JointRotation = CurrentJointRotation,
            WeaponRotation = CurrentLimitWeaponRotation,
            SummonPoint = ActiveSummonPoint,
            SummonJoint = ActiveSummonJoint,
            KnightPoint = ActiveKnightPoint,
            KnightPose = ActiveKnightPose,
            SummonRoot = () => state.Action?.Summon?.Model?.Position.ToVector() ?? throw new InvalidOperationException("FFVII summon root requires a live model."),
            CurrentCamera = () => RenderCameraOutput,
            SuperNovaProjection = ReadSuperNovaProjection,
            PointPan = SoundPointPan,
            ScriptCamera = () => CameraOutput
        };
    }

    private System.Numerics.Vector3 PrimaryWeaponPoint(int slot, System.Numerics.Vector3 point)
    {
        Ff7BattleActionState action = state.Action is { } current && current.Command.ActorSlot == slot ? current : throw new InvalidOperationException("FFVII linked-weapon presentation requires its retained source action.");
        return LimitWeaponPoint(action, point);
    }

    private Ff7BattlePrimaryState EnsurePrimaryEffects()
    {
        if (state.PrimaryEffects is { } existing)
        {
            return existing;
        }
        Ff7BattlePrimaryState primary = new() { SearchScopeCounter = state.SearchScopeScaleCounter, SilkLines = new() { Direction = state.SilkDirection } };
        if (state.StageFade is { } fade)
        {
            primary = Ff7BattlePrimaryEffects.ImportStageFade(primary, fade);
        }
        if (state.Action is { } action)
        {
            foreach (Ff7BattleTargetCallbacks reaction in TargetReactionState(action).Pending)
            {
                primary = Ff7BattlePrimaryEffects.ImportTargetReaction(primary, new(reaction.RemainingTargets, reaction.Delay) { Age = reaction.Elapsed });
            }
            if (action.SearchScope is { } scope)
            {
                primary = Ff7BattlePrimaryEffects.ImportSearchScope(primary, scope);
            }
            if (action.Fire is { } fire)
            {
                primary = Ff7BattlePrimaryEffects.ImportFire(primary, fire, PrimaryContext());
            }
            if (action.Ice is { } ice)
            {
                primary = Ff7BattlePrimaryEffects.ImportIce(primary, ice, PrimaryContext());
            }
            if (action.Braver is { } braver)
            {
                primary = Ff7BattlePrimaryEffects.ImportBraver(primary, braver, action.Command.ActorSlot);
            }
            if (action.BeatRushEffect is { } beatRush)
            {
                primary = Ff7BattlePrimaryEffects.ImportBeatRush(primary, beatRush, action.Command.ActorSlot);
            }
            if (action.BigShot is { } bigShot)
            {
                primary = Ff7BattlePrimaryEffects.ImportBigShot(primary, bigShot, action.Command.ActorSlot);
            }
            if (action.SmokeShot is { } smokeShot)
            {
                primary = Ff7BattlePrimaryEffects.ImportSmokeShot(primary, smokeShot, action.Command.ActorSlot);
            }
            if (action.Smog is { } smog)
            {
                primary = Ff7BattlePrimaryEffects.ImportSmog(primary, smog, action.Command.ActorSlot);
            }
            if (action.Rockets is { } rockets)
            {
                primary = Ff7BattlePrimaryEffects.ImportRocket(primary, rockets, action.Command.ActorSlot);
            }
            if (action.Cure is { } cure)
            {
                primary = Ff7BattlePrimaryEffects.ImportCure(primary, cure);
            }
            if (action.Bolt is { } bolt)
            {
                primary = Ff7BattlePrimaryEffects.ImportBolt(primary, bolt, PrimaryContext());
            }
            if (action.Destroyed is { } destroyed)
            {
                primary = Ff7BattlePrimaryEffects.ImportDestroyed(primary, destroyed);
            }
        }
        state = state with { PrimaryEffects = primary, Action = state.Action is { } imported ? imported with { Reactions = null, TargetReactions = null } : null };
        return primary;
    }

    private void AdvancePrimaryPresentation()
    {
        AdvanceActorSizePresentation();
        if (animations is null)
        {
            if (state.Action is { Applied: true, Command.GuestAttack: false } numerical)
            {
                FinishActionPresentation(numerical);
            }
            return;
        }
        AdvanceActorFades();
        if (state.Action is { Applied: true, Command.GuestAttack: false, Summon: { Completed: false, Camera: null, Age: >= 15 } summon } summoning)
        {
            if (summon.NativeModel is null)
            {
                PrepareChocoMog(summoning, summon);
            }
            else
            {
                PrepareModelSummon(summoning, summon);
            }
        }
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.Advance(EnsurePrimaryEffects(), PrimaryContext());
        jointModel = null;
        state = state with { PrimaryEffects = primary, StageFade = primary.ResolveStageFade(state.StageFade), SearchScopeScaleCounter = primary.SearchScopeCounter, SilkDirection = primary.SilkLines.Direction };
        foreach (Ff7BattleActorModelWrite write in primary.ActorWrites)
        {
            ApplyActorModelWrite(write);
        }
        foreach (Ff7BattleActorModelSound sound in primary.ActorSounds)
        {
            EmitActorModelSound(sound);
        }
        foreach (Ff7BattleBossDeathShakeRequest shake in primary.BossDeathShakes)
        {
            state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleBossDeathShake(EnsureSecondaryEffects(), shake.Target, shake.BaseZ) };
        }
        foreach (Ff7BattlePrimaryHitmark hitmark in primary.Hitmarks)
        {
            StartHitmark(hitmark.Target, hitmark.Style, hitmark.Scale);
        }
        foreach (ushort sound in primary.SoundIds)
        {
            AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, sound, Ff7NativeBattleSound.ActorPan(SoundScreenX(state.SoundAttacker))));
        }
        ApplyPrimaryEffectReceipts(primary);
        if (state.Action is not { Applied: true, Command.GuestAttack: false } action)
        {
            return;
        }
        Ff7BattleActionState before = action;
        action = ApplyLimitMovement(action, primary);
        if (action.Fire is { Completed: false } fire)
        {
            action = action with { Fire = Ff7BattlePrimaryEffects.ProjectFire(primary, fire) };
        }
        if (action.Ice is { Completed: false } ice)
        {
            action = action with { Ice = Ff7BattlePrimaryEffects.ProjectIce(primary, ice) };
        }
        if (action.Braver is { Completed: false } braver)
        {
            action = action with { Braver = Ff7BattlePrimaryEffects.ProjectBraver(primary, braver) };
        }
        if (action.BeatRushEffect is { Completed: false } beatRush)
        {
            action = action with { BeatRushEffect = Ff7BattlePrimaryEffects.ProjectBeatRush(primary, beatRush) };
        }
        if (action.BigShot is { Completed: false } bigShot)
        {
            Ff7BattleBigShotState projected = Ff7BattlePrimaryEffects.ProjectBigShot(primary, bigShot);
            action = action with { BigShot = projected };
            state = state with { BigShotChargeRotation = projected.ChargeRotation, BigShotCounterRotation = projected.CounterRotation };
        }
        if (action.SmokeShot is { Completed: false } smokeShot)
        {
            action = action with { SmokeShot = Ff7BattlePrimaryEffects.ProjectSmokeShot(primary, smokeShot) };
        }
        if (action.Smog is { Completed: false } smog)
        {
            action = action with { Smog = Ff7BattlePrimaryEffects.ProjectSmog(primary, smog) };
        }
        if (action.Rockets is { Completed: false } rockets)
        {
            action = action with { Rockets = Ff7BattlePrimaryEffects.ProjectRocket(primary, rockets) };
        }
        if (action.SearchScope is { Completed: false } scope)
        {
            action = action with { SearchScope = Ff7BattlePrimaryEffects.ProjectSearchScope(primary, scope) };
        }
        if (action.Cure is { Completed: false } cure)
        {
            action = action with { Cure = Ff7BattlePrimaryEffects.ProjectCure(primary, cure) };
        }
        if (action.Bolt is { Completed: false } bolt)
        {
            action = action with { Bolt = Ff7BattlePrimaryEffects.ProjectBolt(primary, bolt) };
        }
        if (action.Destroyed is { Completed: false } destroyed)
        {
            action = action with { Destroyed = Ff7BattlePrimaryEffects.ProjectDestroyed(primary, destroyed) };
        }
        if (action.Summon is { Completed: false })
        {
            action = AdvanceSummonPresentation(action);
        }
        EffectCallbackSounds(before, action);
        for (int index = 0; index < primary.TargetReactions.Count; index++)
        {
            Ff7BattlePrimaryReactionReceipt reaction = primary.TargetReactions[index];
            action = PublishTargetReaction(action, reaction.Target, reaction.Row, reaction.AttackId);
        }
        state = state with { Action = action };
        action = action with { PrimaryCallbacksRunning = primary.HasOwner(0) };
        FinishActionPresentation(action);
    }

    private Ff7BattleActionState StartPrimaryCure(Ff7BattleActionState action, Ff7BattleCureKind kind)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleCure(EnsurePrimaryEffects(), action.Command.TargetMask, kind) };
        return action with { Cure = Ff7BattleCureEffect.CreateState(action.Command.TargetMask, kind), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryFire(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleFire(EnsurePrimaryEffects(), action.Command.TargetMask) };
        return action with { Fire = Ff7BattleFireEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryIce(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleIce(EnsurePrimaryEffects(), action.Command.TargetMask) };
        return action with { Ice = new(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryBolt(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleBolt(EnsurePrimaryEffects(), action.Command.TargetMask) };
        return action with { Bolt = new(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryCrossSlash(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleCrossSlash(EnsurePrimaryEffects(), action.Command.TargetMask) };
        return action with { CrossSlashStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryBraver(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleBraver(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { Braver = Ff7BattleBraverEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryBeatRush(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleBeatRush(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { BeatRushEffect = Ff7BattleBeatRushEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryMindblow(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleMindblow(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { MindblowStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryBigShot(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleBigShot(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask, state.BigShotChargeRotation, state.BigShotCounterRotation) };
        return action with { BigShot = Ff7BattleBigShotEffect.CreateState(action.Command.TargetMask, state.BigShotChargeRotation, state.BigShotCounterRotation), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimarySmokeShot(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleSmokeShot(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { SmokeShot = Ff7BattleSmokeShotEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimarySmog(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleSmog(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { Smog = Ff7BattleSmogEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryRocket(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleRocket(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask) };
        return action with { Rockets = Ff7BattleRocketEffect.CreateState(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimaryDestroyed(Ff7BattleActionState action)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleDestroyed(EnsurePrimaryEffects(), action.Command.TargetMask) };
        return action with { Destroyed = new(action.Command.TargetMask), PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartPrimarySilk(Ff7BattleActionState action)
    {
        int target = System.Numerics.BitOperations.TrailingZeroCount((uint)action.Command.TargetMask);
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleSilk(EnsurePrimaryEffects(), action.Command.TargetMask, action.Command.ActorSlot, target) };
        AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, 0x6A, Ff7NativeBattleSound.ActorPan(SoundScreenX(action.Command.ActorSlot))));
        return action with { SilkStarted = true, PrimaryCallbacksRunning = true };
    }

    private static Ff7BattlePrimaryState CopyPrimaryEffects(Ff7BattlePrimaryState source)
    {
        return Ff7BattlePrimaryEffects.Copy(source);
    }

    private static Ff7BattleActionState? CopyActionPrimaryEffects(Ff7BattleActionState? action)
    {
        return action is null ? null : action with
        {
            Fire = action.Fire is { } fire ? fire with { Targets = fire.Targets.ToArray(), Sprites = fire.Sprites.ToArray(), Primary = fire.Primary is null ? null : CopyPrimaryEffects(fire.Primary) } : null,
            Ice = action.Ice is { } ice ? ice with { Crystals = ice.Crystals?.ToArray(), Primary = ice.Primary is null ? null : CopyPrimaryEffects(ice.Primary) } : null,
            Braver = action.Braver is { } braver ? braver with { Primary = braver.Primary is null ? null : CopyPrimaryEffects(braver.Primary) } : null,
            BeatRushEffect = action.BeatRushEffect is { } beatRush ? beatRush with { Trails = beatRush.Trails?.Select(trail => trail with { Samples = trail.Samples.ToArray() }).ToArray(), Sprites = beatRush.Sprites?.ToArray(), Primary = beatRush.Primary is null ? null : CopyPrimaryEffects(beatRush.Primary) } : null,
            BigShot = action.BigShot is { } bigShot ? bigShot with { Particles = bigShot.Particles?.ToArray(), Primary = bigShot.Primary is null ? null : CopyPrimaryEffects(bigShot.Primary) } : null,
            SmokeShot = action.SmokeShot is { } smokeShot ? smokeShot with { Targets = smokeShot.Targets.ToArray(), Sprites = smokeShot.Sprites.ToArray(), Primary = smokeShot.Primary is null ? null : CopyPrimaryEffects(smokeShot.Primary) } : null,
            Smog = action.Smog is { } smog ? smog with { Targets = smog.Targets.ToArray(), Sprites = smog.Sprites.ToArray(), Primary = smog.Primary is null ? null : CopyPrimaryEffects(smog.Primary) } : null,
            Rockets = action.Rockets is { } rockets ? rockets with { Targets = rockets.Targets.ToArray(), Explosions = rockets.Explosions.ToArray(), Missiles = rockets.Missiles.ToArray(), Sprites = rockets.Sprites.ToArray(), Points = rockets.Points.ToArray(), Primary = rockets.Primary is null ? null : CopyPrimaryEffects(rockets.Primary) } : null,
            Cure = action.Cure is { } cure ? cure with { Targets = cure.Targets.ToArray(), Particles = cure.Particles.ToArray(), Primary = cure.Primary is null ? null : CopyPrimaryEffects(cure.Primary) } : null,
            Bolt = action.Bolt is { } bolt ? bolt with { Strikes = bolt.Strikes?.ToArray(), Sparks = bolt.Sparks?.ToArray(), Primary = bolt.Primary is null ? null : CopyPrimaryEffects(bolt.Primary) } : null,
            Destroyed = action.Destroyed is { } destroyed ? destroyed with { Sprites = destroyed.Sprites?.ToArray(), Primary = destroyed.Primary is null ? null : CopyPrimaryEffects(destroyed.Primary) } : null,
            SearchScope = action.SearchScope is { } scope ? scope with { Meshes = scope.Meshes.ToArray(), Sprites = scope.Sprites.ToArray(), Primary = scope.Primary is null ? null : CopyPrimaryEffects(scope.Primary) } : null
        };
    }

    private static void ValidatePrimaryEffects(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.PrimaryEffects is not { } primary)
        {
            return;
        }
        if (primary.Slots is not { Count: Ff7BattlePrimaryEffects.Capacity } || primary.Tick < -1 ||
            primary.Slots.Any(callback => callback is { Age: < 0 } or { Owner: < -1 }) ||
            primary.Draws is null || primary.Draws.Any(draw => draw is null || draw.Slot is < 0 or >= Ff7BattlePrimaryEffects.Capacity))
        {
            throw new InvalidDataException("FFVII primary presentation has invalid native slots or draw receipts.");
        }
        if (primary.Aero is { } aero && (aero.Controllers is < 1 or > 9 || aero.Segments is not { Count: <= 200 } || aero.Segments.Any(row => row.Remaining is < 0 or > 8 || row.Phase > 1)))
        {
            throw new InvalidDataException("FFVII Aero3 has invalid ribbon slots or controller count.");
        }
        if (primary.StoneStare is { } stone && (stone.Velocities.IsDefault || stone.Velocities.Length != 128 || stone.ShatterAge is < 0 or > 150) ||
            primary.BadMouth is { } mouth && (mouth.Parts.IsDefault || mouth.Parts.Length != 128))
        {
            throw new InvalidDataException("FFVII battle fracture lost its shared trajectory.");
        }
        foreach (Ff7BattlePrimaryDraw draw in primary.Draws)
        {
            if (draw is Ff7BattlePrimaryStoneStareFractureDraw shards && (shards.Step is < 0 or >= 150 || shards.Velocities.IsDefault || shards.Velocities.Length != 128) ||
                draw is Ff7BattlePrimaryBadMouthDraw { Resource: 8 } debris && (debris.Parts.IsDefault || debris.Parts.Length != 128))
            {
                throw new InvalidDataException("FFVII battle fracture has an incomplete draw packet.");
            }
        }
        if (primary.SoundIds is null || primary.SoundReleases is null || primary.SoundReleases.Any(release => release is null || release.QueueBank is < 0 or > 15) ||
            primary.PositionedSounds is null || primary.PositionedSounds.Any(cue => cue is null || cue.Channel is < 1 or > 5 ||
                (cue.RawPan ? cue.Actor != -1 : cue.FallbackPan > 127) || cue.Actor != -1 && snapshot.Actors.All(actor => actor.Actor.Slot != cue.Actor)))
        {
            throw new InvalidDataException("FFVII primary presentation has an invalid sound owner, pan or channel.");
        }
        if (primary.Hitmarks is null || primary.Hitmarks.Any(hit => hit is null || hit.Scale is <= 0 or > short.MaxValue) || primary.TargetReactions is null ||
            primary.WaveGlobals is null || primary.EnergyBallGlobals is null || primary.WaveSparks is not { Count: <= Ff7BattleSecondaryEffects.Capacity } ||
            primary.Bubbles?.Particles is not { Count: 200 } || primary.Bubbles.Particles.Any(particle => particle is { Age: < 0 or > 24 }) ||
            primary.SilkLines is not { Slots.Count: 200, Direction: -1 or 1 } || primary.SilkLines.Slots.Any(line => line is { Age: < 0 or > 9 }) ||
            primary.Sandgun is not { Segments.Count: <= 500, Direction: -1 or 1 } || primary.Sandgun.Segments.Any(segment => segment.Remaining is < 0 or > 8))
        {
            throw new InvalidDataException("FFVII primary presentation has invalid native slots or callback state.");
        }
        foreach (Ff7BattlePrimaryElectromagController controller in primary.Slots.OfType<Ff7BattlePrimaryElectromagController>())
        {
            if (controller.Age > 54 || controller.Source is < 0 or 3 or > 9 || snapshot.Actors.All(actor => actor.Actor.Slot != controller.Source) || (controller.Targets & ~0x3F7) != 0)
            {
                throw new InvalidDataException("FFVII Electromag has invalid native source, target or age state.");
            }
        }
        if (primary.Slots.OfType<Ff7BattlePrimaryResourceProjectile>().Any(projectile => projectile.Owner != 0 || projectile.Age > Ff7BattlePrimaryEffects.ResourceProjectileMaximumAge + 1 || projectile.Source is null || projectile.Target is null))
        {
            throw new InvalidDataException("A saved FFVII resource projectile requires its action owner, anchors and presentation age.");
        }
        foreach (Ff7BattlePrimaryIndexedReaction series in primary.Slots.OfType<Ff7BattlePrimaryIndexedReaction>())
        {
            series.Validate();
            if (snapshot.Action is not { Applied: true } action || series.Targets.Any(target => (action.Command.TargetMask & 1 << target) == 0))
            {
                throw new InvalidDataException("An indexed impact requires an active attack on its targets.");
            }
        }
        ValidateSecondaryReceipts(primary);
        ValidateTailLaserPrimary(primary, snapshot);
    }
}
