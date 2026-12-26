using System.Collections.Immutable;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private void PrepareModelSummon(Ff7BattleActionState action, Ff7BattleSummonPresentation summon)
    {
        byte attack = action.ResolvedSummonAttack!.Value;
        int age = summon.Age - 15;
        // Titan seeds the fragments before selecting the camera variant.
        var fragments = age == 0 && attack == 0x3C ? Ff7BattlePrimaryEffects.PrepareTitan(random.NextCrt) : default;
        summon = BeginModelCamera(action, summon, attack, age);
        // Joint emitters run before this pass publishes the next summon pose. Older saves
        // already past the entrance must not consume the entrance's random numbers again.
        Ff7BattlePrimaryState? effects = age == 0 ? StartSummonEffects(action, summon, attack, fragments) : state.PrimaryEffects;
        state = state with { Action = action with { Summon = summon }, PrimaryEffects = effects };
    }

    private Ff7BattlePrimaryState? StartSummonEffects(Ff7BattleActionState action, Ff7BattleSummonPresentation summon, byte attack, ImmutableArray<Ff7BattleTitanFragment> fragments)
    {
        return attack switch
        {
            0x39 => Ff7BattlePrimaryEffects.ScheduleShiva(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x3A => Ff7BattlePrimaryEffects.ScheduleIfrit(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x3B => Ff7BattlePrimaryEffects.ScheduleRamuh(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.EffectHitMask),
            0x3C => Ff7BattlePrimaryEffects.ScheduleTitan(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.EffectHitMask, fragments),
            0x3D => Ff7BattlePrimaryEffects.ScheduleOdin(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.Command.TargetMask, action.EffectHitMask),
            0x3E => Ff7BattlePrimaryEffects.ScheduleLeviathan(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.Command.TargetMask, action.Command.ActorSlot),
            0x3F => Ff7BattlePrimaryEffects.ScheduleBahamut(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x40 => Ff7BattlePrimaryEffects.ScheduleKjata(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x41 => Ff7BattlePrimaryEffects.ScheduleAlexander(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x42 => Ff7BattlePrimaryEffects.SchedulePhoenix(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x43 => Ff7BattlePrimaryEffects.ScheduleNeoBahamut(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.Command.TargetMask),
            0x44 => Ff7BattlePrimaryEffects.ScheduleHades(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.Command.TargetMask),
            0x45 => Ff7BattlePrimaryEffects.ScheduleTypoon(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw, action.Command.TargetMask, action.EffectHitMask),
            0x46 => Ff7BattlePrimaryEffects.ScheduleBahamutZero(EnsurePrimaryEffects(), summon.TargetZ, summon.Yaw),
            0x47 => Ff7BattlePrimaryEffects.ScheduleKnights(EnsurePrimaryEffects(), action.Command.ActorSlot, summon.TargetZ, summon.Yaw, action.Command.TargetMask),
            0x61 => StartGungnir(summon, action.Command.TargetMask),
            _ => state.PrimaryEffects
        };
    }

    private Ff7BattlePrimaryState StartGungnir(Ff7BattleSummonPresentation summon, ushort targets)
    {
        string bank = animations!.ActorResources!.SummonModels!.Banks(0x61)[0];
        int bones = animations.GetSummonAnimation(bank).Model.Bones.Count;
        int targetY = (int)JointPoint(SummonTarget(targets, 0), 0).Y;
        return Ff7BattlePrimaryEffects.ScheduleGungnir(EnsurePrimaryEffects(), summon.NativeModel!.TargetX, summon.TargetZ, summon.Yaw, bones, targetY);
    }
}
