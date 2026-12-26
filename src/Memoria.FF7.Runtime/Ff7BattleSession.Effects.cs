using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Ff7BattleActionState StartEffect(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        if (command.CommandId == (byte)Ff7BattleCommand.Summon)
        {
            return StartSummonPresentation(action);
        }
        if (command.CommandId == (byte)Ff7BattleCommand.EnemySkill)
        {
            return StartSharedEffect(action, Ff7BattleCommand.EnemySkill, ReadKernelAttack(0x48 + command.Argument).AttackEffect);
        }
        if (command.CommandId == 0x20)
        {
            byte effect = ReadSceneAttack(command).AttackEffect;
            return effect switch
            {
                0x02 when !action.SilkStarted => StartPrimarySilk(action),
                0x04 when !action.LaserCannonStarted => StartLaserCannon(action),
                0x13 when action.Rockets is null => StartPrimaryRocket(action),
                0x16 when !action.BeamGunStarted => StartBeamGun(action),
                0x19 when !action.ElectromagStarted => StartPrimaryElectromag(action),
                0x15 when action.Smog is null => StartPrimarySmog(action),
                0x2A when !action.WaveStarted => StartPrimaryWave(action),
                0x2B when !action.EnergyBallStarted => StartPrimaryEnergyBall(action),
                0x40 when action.SmokeShot is null => StartPrimarySmokeShot(action),
                0x4C when !action.TailLaserStarted => StartPrimaryTailLaser(action),
                0x4F when !action.HellBubblesStarted => StartHellBubbles(action),
                0x4B when action.SearchScope is null => StartSearchScope(action),
                0x58 when !action.BigBomberStarted => StartBigBomber(action),
                0x5A when action.Destroyed is null => StartPrimaryDestroyed(action),
                0x5E when action.Cure is null => StartPrimaryCure(action, Ff7BattleCureKind.Howling),
                0x94 when action.Cure is null => StartPrimaryCure(action, Ff7BattleCureKind.Elixir),
                _ => StartSharedEffect(action, Ff7BattleCommand.ControlledEnemy, effect)
            };
        }
        if (command.CommandId == (byte)Ff7BattleCommand.Magic)
        {
            byte selector = ReadKernelAttack(command.Argument).AttackEffect;
            Ff7BattleCureKind? kind = selector switch
            {
                0x00 => Ff7BattleCureKind.Cure,
                0x01 => Ff7BattleCureKind.XPotion,
                0x02 => Ff7BattleCureKind.Elixir,
                0x03 => Ff7BattleCureKind.Regen,
                0x04 => Ff7BattleCureKind.Antidote,
                _ => null
            };
            if (kind is Ff7BattleCureKind recovery && action.Cure is null)
            {
                return StartPrimaryCure(action, recovery);
            }
            return selector switch
            {
                0x1B when action.Fire is null => StartPrimaryFire(action),
                0x1E when action.Ice is null => StartPrimaryIce(action),
                0x21 when action.Bolt is null => StartPrimaryBolt(action),
                _ => StartSharedEffect(action, Ff7BattleCommand.Magic, selector)
            };
        }
        if (command.CommandId != (byte)Ff7BattleCommand.Limit || action.PrimaryEffectStarted)
        {
            return action;
        }
        ushort targets = command.TargetMask;
        return command.Argument switch
        {
            0x80 when action.Braver is null => StartPrimaryBraver(action),
            0x81 when !action.CrossSlashStarted => StartPrimaryCrossSlash(action),
            0x82 => StartBladeBeam(action),
            0x83 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleClimhazzard(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0x84 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleMeteorain(EnsurePrimaryEffects(), command.ActorSlot, OrderedReactionTargets(action), PrimaryContext())),
            0x85 => StartFinishingTouch(action),
            0x86 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleOmnislash(EnsurePrimaryEffects(), command.ActorSlot, OrderedReactionTargets(action), PrimaryContext())),
            0x87 when action.BigShot is null => StartPrimaryBigShot(action),
            0x88 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGrenadeBomb(EnsurePrimaryEffects(), targets, TargetMaskCenter(targets))),
            0x89 when !action.MindblowStarted => StartPrimaryMindblow(action),
            0x8A => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHammerblow(EnsurePrimaryEffects(), command.ActorSlot, targets, Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType).KnockedOut)),
            0x8B => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSatelliteBeam(EnsurePrimaryEffects(), command.ActorSlot, targets, TargetMaskCenter(targets), (short)VisualPlacement(command.ActorSlot).Yaw)),
            0x8C => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleUngarmax(EnsurePrimaryEffects(), command.ActorSlot, OrderedReactionTargets(action))),
            0x8D => StartCatastrophe(action),
            0x8E => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHealingWind(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0x8F => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSealEvil(EnsurePrimaryEffects(), targets), 577),
            0x90 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEarthBreath(EnsurePrimaryEffects(), targets), 475),
            0x91 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFuryBrand(EnsurePrimaryEffects(), targets)),
            0x92 => StartTargetEffect(action, Ff7BattlePrimaryEffects.SchedulePlanetProtector(EnsurePrimaryEffects(), targets)),
            0x93 => StartTargetEffect(action, Ff7BattlePrimaryEffects.SchedulePulseOfLife(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0x94 => StartGreatGospel(action),
            0x9C => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBoostJump(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0x9D => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleCidDragon(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0x9E => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHyperJump(EnsurePrimaryEffects(), command.ActorSlot, targets, PrimaryContext().NextCrt)),
            0x9F => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDynamite(EnsurePrimaryEffects(), command.ActorSlot, targets, TargetMaskCenter(targets))),
            0xA0 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDragonDive(EnsurePrimaryEffects(), command.ActorSlot, OrderedReactionTargets(action), PrimaryContext())),
            0xA1 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBigBrawl(EnsurePrimaryEffects(), command.ActorSlot, TargetMaskCenter(targets), OrderedReactionTargets(action))),
            0xA2 => StartHighwind(action),
            0xA3 or 0xA5 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSledFang(EnsurePrimaryEffects(), command.ActorSlot, targets, blood: command.Argument == 0xA5)),
            0xA4 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHowlingMoon(EnsurePrimaryEffects(), command.ActorSlot, targets)),
            0xA6 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleStardustRay(EnsurePrimaryEffects(), TargetMaskCenter(targets), OrderedReactionTargets(action))),
            0xA7 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleLunaticHigh(EnsurePrimaryEffects(), targets), 386),
            0xA8 => StartEarthRave(action),
            0xA9 => StartCosmoMemory(action),
            0xAA when action.PendingDisplayHit?.Damage.DiceFaces > 0 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDice(EnsurePrimaryEffects(), command.ActorSlot, targets, action.PendingDisplayHit.Damage.DiceFaces)),
            0xAC => StartCaitSlots(action),
            _ => action
        };
    }

    private Ff7BattleActionState StartFinishingTouch(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        ushort survivors = action.SecondaryTargets;
        if (survivors == 0 && action.PendingDamagePopups is { } hits)
        {
            foreach (Ff7BattleHit hit in hits)
            {
                if (hit.AttackId == 0x78)
                {
                    survivors |= (ushort)(1 << hit.Target);
                }
            }
        }
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFinishingTouch(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask, survivors, TargetMaskCenter(command.TargetMask), PrimaryContext()));
    }

    private Ff7BattleActionState StartBladeBeam(Ff7BattleActionState action)
    {
        ushort reflections = action.SecondaryTargets;
        // Saves made before secondary targeting was recorded still retain the resolved damage rows.
        if (reflections == 0 && action.PendingDamagePopups is { } hits)
        {
            foreach (Ff7BattleHit hit in hits)
            {
                if ((action.Command.TargetMask & 1 << hit.Target) == 0)
                {
                    reflections |= (ushort)(1 << hit.Target);
                }
            }
        }
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBladeBeam(EnsurePrimaryEffects(), action.Command.ActorSlot, action.Command.TargetMask, reflections));
    }

    private Ff7BattleActionState StartSharedEffect(Ff7BattleActionState action, Ff7BattleCommand bank, byte selector)
    {
        if (action.PrimaryEffectStarted)
        {
            return action;
        }
        ushort targets = action.Command.TargetMask;
        return (bank, selector) switch
        {
            (Ff7BattleCommand.Magic, 0x05) or (Ff7BattleCommand.Item, 0x34) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleRecoveryMagic(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Esuna), BitOperations.PopCount(targets) <= 3 ? (ushort)139 : null),
            (Ff7BattleCommand.Magic, 0x06) or (Ff7BattleCommand.Item, 0x13) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleRecoveryMagic(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Resist), BitOperations.PopCount(targets) <= 3 ? (ushort)128 : null),
            (Ff7BattleCommand.Magic, 0x07) or (Ff7BattleCommand.ControlledEnemy, 0x90) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleReviveMagic(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, heartless: bank == Ff7BattleCommand.ControlledEnemy), 382),
            (Ff7BattleCommand.Magic, 0x08) or (Ff7BattleCommand.EnemySkill, 0x05) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleLife2(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, descending: bank == Ff7BattleCommand.EnemySkill), 423),
            (Ff7BattleCommand.Magic, 0x09) or (Ff7BattleCommand.Item, 0x0B or 0x33) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTransformation(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Mini), 308),
            (Ff7BattleCommand.Magic, 0x0A) or (Ff7BattleCommand.Item, 0x0A or 0x32) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTransformation(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Toad), 308),
            (Ff7BattleCommand.Magic, 0x0B) or (Ff7BattleCommand.Item, 0x1A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSleepel(EnsurePrimaryEffects(), targets), 73),
            (Ff7BattleCommand.Magic, 0x0C) or (Ff7BattleCommand.Item, 0x1D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleConfusion(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.Magic, 0x0D) or (Ff7BattleCommand.Item, 0x1B) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSilence(EnsurePrimaryEffects(), targets), 84),
            (Ff7BattleCommand.Magic, 0x0E) or (Ff7BattleCommand.Item, 0x1C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBerserk(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x0F) or (Ff7BattleCommand.Item, 0x2C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleProtection(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Barrier), 94),
            (Ff7BattleCommand.Magic, 0x10) or (Ff7BattleCommand.Item, 0x2D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleProtection(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.MBarrier), 67, fixedPan: 64),
            (Ff7BattleCommand.Magic, 0x11) or (Ff7BattleCommand.Item, 0x2E) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleProtection(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Reflect), 72, fixedPan: 64),
            (Ff7BattleCommand.Magic, 0x12) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleProtection(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Wall), 68, fixedPan: 64),
            (Ff7BattleCommand.Magic, 0x13) or (Ff7BattleCommand.Item, 0x11) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHaste(EnsurePrimaryEffects(), targets), 83),
            (Ff7BattleCommand.Magic, 0x14) or (Ff7BattleCommand.Item, 0x19) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSlow(EnsurePrimaryEffects(), targets, TargetMaskCenter(targets), RenderCameraOutput), 65),
            (Ff7BattleCommand.Magic, 0x15) or (Ff7BattleCommand.Item, 0x17) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleStop(EnsurePrimaryEffects(), targets), 87),
            (Ff7BattleCommand.Magic, 0x16) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDispel(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.DeBarrier)),
            (Ff7BattleCommand.Magic, 0x17) or (Ff7BattleCommand.Item, 0x2F) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDispel(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.DeSpell)),
            (Ff7BattleCommand.Magic, 0x18) or (Ff7BattleCommand.Item, 0x18) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDeathMagic(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, action.EffectHitMask)),
            (Ff7BattleCommand.Magic, 0x19) when state.EscapeSpellPending => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEscape(EnsurePrimaryEffects(), random.NextCrt), 93, fixedPan: 64),
            (Ff7BattleCommand.Magic, 0x1A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleRemove(EnsurePrimaryEffects(), targets, action.EffectHitMask, TargetMaskCenter(targets)), 79, fixedPan: 64),
            (Ff7BattleCommand.Magic, 0x1C) or (Ff7BattleCommand.Item, 0x1E) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFire2(EnsurePrimaryEffects(), targets), 10),
            (Ff7BattleCommand.Magic, 0x1D) or (Ff7BattleCommand.Item, 0x1F) => StartFire3(action, bank == Ff7BattleCommand.Item || action.EffectRowCount != 1),
            (Ff7BattleCommand.Magic, 0x1F) or (Ff7BattleCommand.Item, 0x20) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleIce2(EnsurePrimaryEffects(), targets), 29),
            (Ff7BattleCommand.Magic, 0x20) when action.EffectRowCount == 1 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleIce3(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x20) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleAreaIce3(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x22) or (Ff7BattleCommand.Item, 0x22) or (Ff7BattleCommand.ControlledEnemy, 0x88) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBolt2(EnsurePrimaryEffects(), targets), 12),
            (Ff7BattleCommand.Magic, 0x23) or (Ff7BattleCommand.Item, 0x23) => StartBolt3(action, bank == Ff7BattleCommand.Item || action.EffectRowCount != 1),
            (Ff7BattleCommand.Magic, 0x24) or (Ff7BattleCommand.ControlledEnemy, 0x85) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleQuake(EnsurePrimaryEffects(), targets), 71),
            (Ff7BattleCommand.Magic, 0x25) or (Ff7BattleCommand.Item, 0x24) or (Ff7BattleCommand.ControlledEnemy, 0x86) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleQuake2(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x26) or (Ff7BattleCommand.Item, 0x25) or (Ff7BattleCommand.ControlledEnemy, 0x87) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleQuake3(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x27) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBio(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Bio), 63),
            (Ff7BattleCommand.Magic, 0x28) or (Ff7BattleCommand.Item, 0x26) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBio(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Bio2)),
            (Ff7BattleCommand.Magic, 0x29) when action.EffectRowCount == 1 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBio(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Bio3), 90),
            (Ff7BattleCommand.Magic, 0x29) or (Ff7BattleCommand.Item, 0x27) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBio(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Bio3Area, TargetMaskCenter)),
            (Ff7BattleCommand.Magic, 0x2A) or (Ff7BattleCommand.Item, 0x38) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDemi(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.Magic, 0x2B) or (Ff7BattleCommand.Item, 0x39) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGreaterDemi(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, third: false)),
            (Ff7BattleCommand.Magic, 0x2C) when action.EffectRowCount == 1 => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGreaterDemi(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, third: true)),
            (Ff7BattleCommand.Magic, 0x2C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleAreaDemi(EnsurePrimaryEffects(), targets, TargetMaskCenter), 147),
            (Ff7BattleCommand.Magic, 0x2D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleComet(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.Magic, 0x2E) or (Ff7BattleCommand.Item, 0x28) => StartCachedPair(action, Ff7BattlePrimaryEffects.ScheduleComet2(EnsurePrimaryEffects(), action.Command.ActorSlot, TargetMaskCenter(targets), OrderedReactionTargets(action)), 148, 412, SoundMaskPan(targets)),
            (Ff7BattleCommand.Magic, 0x2F) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFreeze(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x30) or (Ff7BattleCommand.Item, 0x2B) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBreak(EnsurePrimaryEffects(), targets), 85),
            (Ff7BattleCommand.Magic, 0x31) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTornado(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Magic, 0x32) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFlare(EnsurePrimaryEffects(), targets), 372),
            (Ff7BattleCommand.Magic, 0x33) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFullCure(EnsurePrimaryEffects(), targets), 510),
            (Ff7BattleCommand.Magic, 0x34) => StartCachedPair(action, Ff7BattlePrimaryEffects.ScheduleUltima(EnsurePrimaryEffects(), targets), 310, 311, 64),
            (Ff7BattleCommand.Magic, 0x35) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleShield(EnsurePrimaryEffects(), targets), 365),

            (Ff7BattleCommand.Item, 0x0C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEchoScreen(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Item, 0x0E) or (Ff7BattleCommand.ControlledEnemy, 0x72) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTranquilizer(EnsurePrimaryEffects(), targets), 286),
            (Ff7BattleCommand.Item, 0x0F) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleRecoveryMagic(EnsurePrimaryEffects(), targets, Ff7BattlePrimaryFamily.Remedy)),
            (Ff7BattleCommand.Item, 0x10) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleSmokeBomb(EnsurePrimaryEffects()), 609, fixedPan: 64),
            (Ff7BattleCommand.Item, 0x15) or (Ff7BattleCommand.ControlledEnemy, 0x79) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBarrage(EnsurePrimaryEffects(), targets, shrapnel: true)),
            (Ff7BattleCommand.Item, 0x16) or (Ff7BattleCommand.ControlledEnemy, 0x5D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBarrage(EnsurePrimaryEffects(), targets, shrapnel: false)),
            (Ff7BattleCommand.Item, 0x21) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleIce3(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.Item, 0x29) or (Ff7BattleCommand.ControlledEnemy, 0x17) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleDrain(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattlePrimaryFamily.HpDrain), 126),
            (Ff7BattleCommand.Item, 0x2A) or (Ff7BattleCommand.ControlledEnemy, 0x41) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleDrain(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattlePrimaryFamily.MpDrain), 126),
            (Ff7BattleCommand.Item, 0x30) or (Ff7BattleCommand.ControlledEnemy, 0x56) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWind(EnsurePrimaryEffects(), targets, moving: false), 362),
            (Ff7BattleCommand.Item, 0x36) or (Ff7BattleCommand.ControlledEnemy, 0x59) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBigBomber(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, mine: true)),
            (Ff7BattleCommand.Item, 0x37) or (Ff7BattleCommand.ControlledEnemy, 0x6B) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleNapalm(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.Item, 0x3B) or (Ff7BattleCommand.ControlledEnemy, 0x1F) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleNeedles(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 99),
            (Ff7BattleCommand.Item, 0x3C) or (Ff7BattleCommand.ControlledEnemy, 0x6A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDragonFang(EnsurePrimaryEffects(), targets), 371, fixedPan: 64),
            (Ff7BattleCommand.Item, >= 0x3E and <= 0x45) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGreens(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, (byte)(selector - 0x3E))),

            (Ff7BattleCommand.EnemySkill, 0x00) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFrogSong(EnsurePrimaryEffects(), targets), 155),
            (Ff7BattleCommand.EnemySkill, 0x01) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleLevel4Suicide(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 278),
            (Ff7BattleCommand.EnemySkill, 0x02) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleMagicHammer(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.EnemySkill, 0x03) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWhiteWind(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, ImpactAnchor), 129),
            (Ff7BattleCommand.EnemySkill, 0x04) or (Ff7BattleCommand.Item, 0x12) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBigGuard(EnsurePrimaryEffects(), targets), 368),
            (Ff7BattleCommand.EnemySkill, 0x06) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDragonForce(EnsurePrimaryEffects(), targets), 304),
            (Ff7BattleCommand.EnemySkill, 0x07) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDeathForce(EnsurePrimaryEffects(), targets), 361),
            (Ff7BattleCommand.EnemySkill, 0x08) or (Ff7BattleCommand.ControlledEnemy, 0x8A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFlameThrower(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 478),
            (Ff7BattleCommand.EnemySkill, 0x09) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHoming(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, laser: true), 98),
            (Ff7BattleCommand.EnemySkill, 0x0A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleHoming(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, laser: false), 130),
            (Ff7BattleCommand.EnemySkill, 0x0B) or (Ff7BattleCommand.Item, 0x3D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBadBreath(EnsurePrimaryEffects(), targets), 162),
            (Ff7BattleCommand.EnemySkill, 0x0C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBeta(EnsurePrimaryEffects(), targets), 140),
            (Ff7BattleCommand.EnemySkill, 0x0D) or (Ff7BattleCommand.Item, 0x31) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleAqualung(EnsurePrimaryEffects(), targets), 157),
            (Ff7BattleCommand.EnemySkill, 0x0E) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTrine(EnsurePrimaryEffects(), targets), 160),
            (Ff7BattleCommand.EnemySkill, 0x0F) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleMagicBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 156),
            (Ff7BattleCommand.EnemySkill, 0x10) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleQuestionMarks(EnsurePrimaryEffects(), targets), 133),
            (Ff7BattleCommand.EnemySkill, 0x11) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGoblinPunch(EnsurePrimaryEffects(), targets), 158),
            (Ff7BattleCommand.EnemySkill, 0x12) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleChocobuckle(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.EnemySkill, 0x13) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleLevel5Death(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.EnemySkill, 0x14) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDeathSentence(EnsurePrimaryEffects(), targets, false)),
            (Ff7BattleCommand.EnemySkill, 0x15) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDeathSentence(EnsurePrimaryEffects(), targets, true, action.LivingTargetsAtStart)),
            (Ff7BattleCommand.EnemySkill, 0x16) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleShadowFlare(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.EnemySkill, 0x17) => StartCachedPair(action, Ff7BattlePrimaryEffects.SchedulePandora(EnsurePrimaryEffects(), targets), 295, 296, 64),

            (Ff7BattleCommand.ControlledEnemy, 0x00) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleLightShell(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 392),
            (Ff7BattleCommand.ControlledEnemy, 0x01) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleFireball(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 355),
            (Ff7BattleCommand.ControlledEnemy, 0x03) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleShot(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattleShotKind.Spit), 102),
            (Ff7BattleCommand.ControlledEnemy, 0x05) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSandgun(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, BitOperations.TrailingZeroCount(targets)), 108),
            (Ff7BattleCommand.ControlledEnemy, 0x06) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleWaterGun(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 235),
            (Ff7BattleCommand.ControlledEnemy, 0x07) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleShot(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattleShotKind.Seed), 100),
            (Ff7BattleCommand.ControlledEnemy, 0x08) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleCrawlerBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 176),
            (Ff7BattleCommand.ControlledEnemy, 0x09 or 0x7A) => StartPoisonBreath(action, Ff7BattlePrimaryEffects.SchedulePoisonBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, selector)),
            (Ff7BattleCommand.ControlledEnemy, 0x0A) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleBadMouth(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, BitOperations.TrailingZeroCount(targets), PrimaryContext().NextCrt), 289),
            (Ff7BattleCommand.ControlledEnemy, 0x0B) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleUltrasound(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 280),
            (Ff7BattleCommand.ControlledEnemy, 0x0C) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSandstorm(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 8), TargetMaskCenter(targets)), 105),
            (Ff7BattleCommand.ControlledEnemy, 0x0D) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleThunder(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 281),
            (Ff7BattleCommand.ControlledEnemy, 0x0E) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleShot(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattleShotKind.Wheel), 103),
            (Ff7BattleCommand.ControlledEnemy, 0x0F) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleOil(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 213),
            (Ff7BattleCommand.ControlledEnemy, 0x10) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleEyeFlash(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattlePrimaryFamily.EyeFlash), 107),
            (Ff7BattleCommand.ControlledEnemy, 0x11) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSearch(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 98),
            (Ff7BattleCommand.ControlledEnemy, 0x14) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleRefuse(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets)), 186),
            (Ff7BattleCommand.ControlledEnemy, 0x18) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGrandSpark(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, swamp: true), 371, fixedPan: 64),
            (Ff7BattleCommand.ControlledEnemy, 0x1A) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleBigWave(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets)), 306),
            (Ff7BattleCommand.ControlledEnemy, 0x1B) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleVacuum(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 97),
            (Ff7BattleCommand.ControlledEnemy, 0x1C) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSelfDestruct(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 124),
            (Ff7BattleCommand.ControlledEnemy, 0x1D or 0x44) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSouthernCross(EnsurePrimaryEffects(), targets, TargetMaskCenter(targets), northern: selector == 0x44), 291),
            (Ff7BattleCommand.ControlledEnemy, 0x20) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleStardustMarch(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets)), 305),
            (Ff7BattleCommand.ControlledEnemy, 0x21) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleAvalanche(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets)), 395),
            (Ff7BattleCommand.ControlledEnemy, 0x22) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleFlyingSickle(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 131),
            (Ff7BattleCommand.ControlledEnemy, 0x23) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleAutumnLeaves(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 0), TargetMaskCenter(targets)), 104),
            (Ff7BattleCommand.ControlledEnemy, 0x24) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleFallingRocks(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 214),
            (Ff7BattleCommand.ControlledEnemy, 0x25) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleFascination(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 125),
            (Ff7BattleCommand.ControlledEnemy, 0x26) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleBlaster(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 120),
            (Ff7BattleCommand.ControlledEnemy, 0x27) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleTriangleAttack(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 255),
            (Ff7BattleCommand.ControlledEnemy, 0x28) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleAtomicRay(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 207),
            (Ff7BattleCommand.ControlledEnemy, 0x2C) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleHarrier(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 101),
            (Ff7BattleCommand.ControlledEnemy, >= 0x2E and <= 0x37) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleCard(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, selector, action.EffectHitMask)),
            (Ff7BattleCommand.ControlledEnemy, 0x38) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleFlyingSickle(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, shamSeal: true), 131),
            (Ff7BattleCommand.ControlledEnemy, 0x39) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleLightShell(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, fourLaser: true), 392),
            (Ff7BattleCommand.ControlledEnemy, 0x3A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFireShell(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x3B) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleColdBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x3C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.SchedulePoisonBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, selector), 178, fixedPan: 64),
            (Ff7BattleCommand.ControlledEnemy, 0x3D) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleUltrasound(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, warCry: true), 96),
            (Ff7BattleCommand.ControlledEnemy, 0x3E) => StartSourceEffect(action, Ff7BattlePrimaryEffects.SchedulePollen(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 105),
            (Ff7BattleCommand.ControlledEnemy, 0x3F) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleNapalm(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, hellBomber: true), 130),
            (Ff7BattleCommand.ControlledEnemy, 0x42) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGrandSpark(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x43) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleBombBlast(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 318),
            (Ff7BattleCommand.ControlledEnemy, 0x45 or 0x6D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWaveArtillery(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext(), selector)),
            (Ff7BattleCommand.ControlledEnemy, 0x46) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleRollingFire(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x47 or 0x61 or 0x8B) => StartTwinFlame(action, selector),
            (Ff7BattleCommand.ControlledEnemy, 0x48 or 0x49) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleBigWave(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets), sewer: true, reverse: selector == 0x49), 306),
            (Ff7BattleCommand.ControlledEnemy, 0x4A) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWaterball(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x4D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleShadyBreath(EnsurePrimaryEffects(), targets), 162),
            (Ff7BattleCommand.ControlledEnemy, 0x4E) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleIcicleDrop(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 366),
            (Ff7BattleCommand.ControlledEnemy, 0x50) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleShower(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, >= 0x51 and <= 0x54) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleGeyser(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, selector), selector switch { 0x53 => 357, 0x54 => 286, _ => 267 }),
            (Ff7BattleCommand.ControlledEnemy, 0x55) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWind(EnsurePrimaryEffects(), targets, moving: true), 362),
            (Ff7BattleCommand.ControlledEnemy, 0x57) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleStoneStare(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext()), 98),
            (Ff7BattleCommand.ControlledEnemy, 0x5B) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleWLaser(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 58),
            (Ff7BattleCommand.ControlledEnemy, 0x5C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleAero3(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x5F) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleColdSnap(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 101),
            (Ff7BattleCommand.ControlledEnemy, 0x60 or 0x83) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleFlameThrower(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, blue: true, sourceSelector: selector == 0x60 ? 8 : 9), 506),
            (Ff7BattleCommand.ControlledEnemy, 0x63) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleEyeFlash(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattlePrimaryFamily.RedEyeFlash), 107),
            (Ff7BattleCommand.ControlledEnemy, 0x64) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleEyeFlash(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, Ff7BattlePrimaryFamily.BlueEyeFlash), 107),
            (Ff7BattleCommand.ControlledEnemy, 0x65) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleWaterWave(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x66) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTropicWind(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 357),
            (Ff7BattleCommand.ControlledEnemy, 0x67) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTornadeWave(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x68) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleConfuMissile(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 130),
            (Ff7BattleCommand.ControlledEnemy, 0x6C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGas(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x6E) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBigBreath(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext())),
            (Ff7BattleCommand.ControlledEnemy, 0x6F) => StartSourceEffect(action, Ff7BattlePrimaryEffects.SchedulePeacock(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 286),
            (Ff7BattleCommand.ControlledEnemy, 0x70) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleAbnormalBreath(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 8), TargetMaskCenter(targets)), 287),
            (Ff7BattleCommand.ControlledEnemy, 0x71) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleMagicExtinguish(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x73) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleBoltBall(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x75) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDarkDragonBreath(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x76) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleEruption(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 8)), 357),
            (Ff7BattleCommand.ControlledEnemy, 0x77) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTimeDamage(EnsurePrimaryEffects(), targets, JointPoint(BitOperations.TrailingZeroCount(targets), 0))),
            (Ff7BattleCommand.ControlledEnemy, 0x78) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGrudge(EnsurePrimaryEffects(), targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x7C) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleSmokeBullet(EnsurePrimaryEffects(), action.Command.ActorSlot, targets), 138),
            (Ff7BattleCommand.ControlledEnemy, 0x7D) => StartGlassShatter(action),
            (Ff7BattleCommand.ControlledEnemy, 0x7E) => StartTargetEffect(action, Ff7BattlePrimaryEffects.SchedulePetrifiedFrog(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, >= 0x7F and <= 0x82) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleShieldThrow(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, selector), selector <= 0x80 ? (ushort)322 : (ushort)355),
            (Ff7BattleCommand.ControlledEnemy, 0x84) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleJammer(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 8), TargetMaskCenter(targets), bigSound: true), 280),
            (Ff7BattleCommand.ControlledEnemy, 0x89) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleJammer(EnsurePrimaryEffects(), targets, JointPoint(action.Command.ActorSlot, 9), TargetMaskCenter(targets)), 286),
            (Ff7BattleCommand.ControlledEnemy, 0x8C) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleScatterBeam(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext()), 305),
            (Ff7BattleCommand.ControlledEnemy, 0x8D) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleUltimaBeam(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext())),
            (Ff7BattleCommand.ControlledEnemy, 0x8E) => StartStigma(action),
            (Ff7BattleCommand.ControlledEnemy, 0x8F) => StartSuperNova(action),
            (Ff7BattleCommand.ControlledEnemy, 0x92) => StartSourceEffect(action, Ff7BattlePrimaryEffects.ScheduleRockToss(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext().NextCrt), 355),
            (Ff7BattleCommand.ControlledEnemy, 0x93) => StartFinalDissolve(action),
            (Ff7BattleCommand.ControlledEnemy, 0x95) => StartWhirlsand(action),
            (Ff7BattleCommand.ControlledEnemy, 0x96) => StartRisingTentacles(action),
            (Ff7BattleCommand.ControlledEnemy, 0x97) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleTentacles(EnsurePrimaryEffects())),
            (Ff7BattleCommand.ControlledEnemy, 0x98) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEmeraldBeam(EnsurePrimaryEffects(), action.Command.ActorSlot, targets)),
            (Ff7BattleCommand.ControlledEnemy, 0x99 or 0x9C) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleEmeraldLaser(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, gold: selector == 0x9C)),
            (Ff7BattleCommand.ControlledEnemy, 0x9A) => StartAireTamStorm(action),
            (Ff7BattleCommand.ControlledEnemy, 0x9B) => StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleDiamondFlash(EnsurePrimaryEffects(), action.Command.ActorSlot, targets, PrimaryContext())),
            _ => action
        };
    }

    private Ff7BattleActionState StartFire3(Ff7BattleActionState action, bool area)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleFire3(EnsurePrimaryEffects(), action.Command.TargetMask, area);
        return StartTargetEffect(action, primary, area ? (ushort)169 : (ushort)142);
    }

    private Ff7BattleActionState StartBolt3(Ff7BattleActionState action, bool area)
    {
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBolt3(EnsurePrimaryEffects(), action.Command.TargetMask, area, TargetMaskCenter);
        return StartTargetEffect(action, primary, area ? (ushort)86 : (ushort)70, fixedPan: 64);
    }

    private Ff7BattleActionState StartCachedPair(Ff7BattleActionState action, Ff7BattlePrimaryState primary, ushort first, ushort second, byte pan)
    {
        EmitPrimaryPositionedSound(new(first, -1, pan, PlayCached: true));
        EmitPrimaryPositionedSound(new(second, -1, pan, PlayCached: true));
        return StartTargetEffect(action, primary);
    }

    private Ff7BattleActionState StartTwinFlame(Ff7BattleActionState action, byte selector)
    {
        int source = action.Command.ActorSlot;
        ushort targets = action.Command.TargetMask;
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleTwinFlame(EnsurePrimaryEffects(), source, targets, selector, JointPoint(source, 0), TargetMaskCenter(targets));
        if (selector == 0x61)
        {
            EmitPrimaryPositionedSound(new(0, -1, SoundMaskPan(targets), PlayCached: true));
            return StartTargetEffect(action, primary);
        }
        return StartTargetEffect(action, primary, 478);
    }

    private Ff7BattleActionState StartPoisonBreath(Ff7BattleActionState action, Ff7BattlePrimaryState primary)
    {
        EmitPrimaryPositionedSound(new(107, action.Command.ActorSlot, 0));
        EmitPrimaryPositionedSound(new(178, -1, 64));
        AppendSounds(Ff7NativeBattleSound.Release(state.Sounds ?? Ff7BattleSoundState.Empty, 107, 15));
        AppendSounds(Ff7NativeBattleSound.Release(state.Sounds ?? Ff7BattleSoundState.Empty, 178, 15));
        return StartTargetEffect(action, primary);
    }

    private Ff7BattleActionState StartSourceEffect(Ff7BattleActionState action, Ff7BattlePrimaryState primary, ushort sound)
    {
        return StartTargetEffect(action, primary, sound, fixedPan: Ff7NativeBattleSound.ActorPan(SoundScreenX(action.Command.ActorSlot)));
    }

    private Ff7BattleActionState StartTargetEffect(Ff7BattleActionState action, Ff7BattlePrimaryState primary, ushort? sound = null, byte? fixedPan = null)
    {
        state = state with { PrimaryEffects = primary };
        if (sound is ushort id)
        {
            AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, id, fixedPan ?? SoundMaskPan(action.Command.TargetMask)));
        }
        return action with { PrimaryEffectStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartGlassShatter(Ff7BattleActionState action)
    {
        Ff7BattleSecondaryState secondary = Ff7BattleSecondaryEffects.ScheduleGun(EnsureSecondaryEffects(), 4, 19, 1500, 0, 45);
        state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleGun(secondary, 4, 35, 1500, 0, 45) };
        return StartTargetEffect(action, Ff7BattlePrimaryEffects.ScheduleGlassShatter(EnsurePrimaryEffects()));
    }

    private Ff7BattleActionState StartBigBomber(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleBigBomber(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask) };
        return action with { BigBomberStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartBeamGun(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleBeamGun(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask);
        AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, 101, Ff7NativeBattleSound.ActorPan(SoundScreenX(command.ActorSlot))));
        state = state with { PrimaryEffects = primary };
        return action with { BeamGunStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartHellBubbles(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleHellBubbles(EnsurePrimaryEffects(), command.ActorSlot, command.TargetMask);
        AppendSounds(Ff7NativeBattleSound.Emit(state.Sounds ?? Ff7BattleSoundState.Empty, 287, Ff7NativeBattleSound.ActorPan(SoundScreenX(command.ActorSlot))));
        state = state with { PrimaryEffects = primary };
        return action with { HellBubblesStarted = true, PrimaryCallbacksRunning = true };
    }

    private Ff7BattleActionState StartItemEffect(Ff7BattleActionState action)
    {
        byte? effect = ReadBattleItem(action.Command.Argument)?.AttackEffect;
        // These item selectors share their native effect routines with scene attacks or magic.
        switch (effect)
        {
            case 0x09 when action.SmokeShot is null:
                return StartPrimarySmokeShot(action);
            case 0x0D when action.Destroyed is null:
                return StartPrimaryDestroyed(action);
            case 0x35 when action.Fire is null:
                return StartPrimaryFire(action);
            case 0x3A when action.Smog is null:
                return StartPrimarySmog(action);
        }
        if (effect == 20 && !action.GrenadeStarted)
        {
            ushort targets = action.Command.TargetMask;
            int target = BitOperations.TrailingZeroCount(targets);
            StartHitmark(target, 0x2C);
            return ScheduleTargetReactions(action with { GrenadeStarted = true }, targets, 1);
        }
        Ff7BattleCureKind? kind = effect switch
        {
            0 => Ff7BattleCureKind.Cure,
            1 => Ff7BattleCureKind.HiPotion,
            2 => Ff7BattleCureKind.XPotion,
            3 => Ff7BattleCureKind.Ether,
            4 => Ff7BattleCureKind.TurboEther,
            5 or 6 => Ff7BattleCureKind.Elixir,
            7 => Ff7BattleCureKind.PhoenixDown,
            8 => Ff7BattleCureKind.Antidote,
            _ => null
        };
        if (kind is Ff7BattleCureKind item && action.Cure is null)
        {
            return StartPrimaryCure(action, item);
        }
        return effect is byte selector ? StartSharedEffect(action, Ff7BattleCommand.Item, selector) : action;
    }

    private void RestoreGrenadePresentation()
    {
        if (state.Action is not { Grenade: { } legacy } action)
        {
            return;
        }
        int target = BitOperations.TrailingZeroCount(action.Command.TargetMask);
        if (legacy.Frame < 0)
        {
            StartHitmark(target, 0x2C);
        }
        else if (legacy.Frame < 8)
        {
            Ff7BattleHitmarkState hitmark = new(target, animations!.Hitmarks[0x2C], legacy.Frame, new(legacy.X, legacy.Y, legacy.Z), legacy.CollisionRadius);
            state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ImportHitmark(EnsureSecondaryEffects(), hitmark) };
        }
        if (legacy.Targets != 0)
        {
            Ff7BattlePrimaryTargetReaction reaction = new(legacy.Targets, 1) { Age = legacy.Frame < 0 ? 0 : 1 };
            state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ImportTargetReaction(EnsurePrimaryEffects(), reaction) };
        }
        state = state with { Action = action with { Grenade = null, GrenadeStarted = true } };
    }

    private Vector3 ImpactAnchor(int slot) => JointPoint(slot, 0);

    private Ff7BattleActionState StartSearchScope(Ff7BattleActionState action)
    {
        Ff7BattleQueuedCommand command = action.Command;
        System.Numerics.Vector3 source = JointPoint(command.ActorSlot, 9);
        System.Numerics.Vector3 center = MeanImpactAnchor(command.TargetMask);
        Ff7BattlePrimaryState primary = Ff7BattlePrimaryEffects.ScheduleSearchScope(EnsurePrimaryEffects(), command.TargetMask, source, center);
        state = state with { PrimaryEffects = primary, StageFade = primary.ResolveStageFade(state.StageFade) };
        return action with { SearchScope = Ff7BattleSearchScopeEffect.CreateState(command.TargetMask, source, center, state.SearchScopeScaleCounter), PrimaryCallbacksRunning = true };
    }

    private Vector3 MeanImpactAnchor(ushort mask)
    {
        int x = 0;
        int y = 0;
        int z = 0;
        int count = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if ((mask & (1 << actor.Actor.Slot)) == 0)
            {
                continue;
            }
            Vector3 point = ImpactAnchor(actor.Actor.Slot);
            x += (short)point.X;
            y += (short)point.Y;
            z += (short)point.Z;
            count++;
        }
        if (count == 0)
        {
            throw new InvalidDataException("FFVII effect anchor requires a selected physical target.");
        }
        return new((short)(x / count), (short)(y / count), (short)(z / count));
    }
    private Vector3 JointPoint(int slot, int selector) => BonePosition(slot, animations!.JointSelector(ActorModel(slot), selector));
    private int CollisionRadius(int slot) => unchecked(animations!.CollisionRadius(ActorModel(slot)) * GetActorScale(slot)) >> 12;

    private Vector3 LimitWeaponPoint(Ff7BattleActionState action, Vector3 point)
    {
        int slot = action.Command.ActorSlot;
        (int clip, int frame) = VisualPose(slot);
        Ff7BattlePlacement placement = VisualPlacement(slot);
        if (action.Motion is { } motion)
        {
            placement = placement with { Position = motion.Position.ToVector() };
        }
        return animations!.LimitWeaponPosition(ActorModel(slot), clip, frame, placement, action.Command.Argument, point, LiveActorModelOutput(slot).PoseTransform);
    }


}
