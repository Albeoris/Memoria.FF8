using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

internal static class BattleHudTestPresentation
{
    internal static BattleSession Victory(BattleDefinition definition, BattleAtbMode mode)
    {
        BattleCombatantDefinition[] actors = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { CurrentHp = 0, InitialAtb = 0, NativeStatus0 = 1 }).ToArray();
        return new(definition with { Combatants = actors }, mode);
    }

    internal static BattlePresentationUiState Visible()
    {
        return new(commandMenuHidden: false, vitalsVisible: true, guardianBoostOwnsInput: false, paused: false);
    }

    internal static BattleActionDefinition Magic(int id, string name, bool allTargets = false)
    {
        BattleNativeAction record = new(2, (ushort)id, 1, id)
        {
            Name = name,
            MagicId = (ushort)id,
            AttackType = 2,
            Power = 10,
            HitCount = 1,
            TargetFlags = allTargets ? (byte)0x48 : (byte)0x50,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
        return new(BattleAbility.Magic, id, name, BattleActionEffect.Native, 10, false, AllTargets: allTargets) { NativeAction = record };
    }
}
