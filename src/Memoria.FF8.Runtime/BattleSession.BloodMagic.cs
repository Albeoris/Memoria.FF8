namespace Memoria.FF8.Runtime;

public static class BattleBloodMagic
{
    public static int Cost(int maximumHp) => Math.Max(1, (int)((long)maximumHp * 30 / 100));

    public static MagicCastQuote Quote(NativeCharacterVitals vitals, int row, int spell)
    {
        return MagicJunctionPolicy.CanAccess(vitals, row, spell)
            ? new(int.MaxValue, int.MaxValue, true)
            : new(0, 0, false, "This spell is reserved for another Junction owner or has no stock.");
    }
}

public sealed partial class BattleSession
{
    public bool UsesBloodMagic(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        return actor.IsPlayer && actor.MagicPoints is null && actor.MagicRecordId is int row && magicVitals?.HasEquippedCommand(row, EngineGuardianAbilities.BloodMagic) == true && GetGuardianForm(actorId) is null;
    }

    private void PayBloodMagicCost(BattleCombatant actor)
    {
        if (actor.IsAlive)
        {
            ApplyDamage(null, actor, BattleBloodMagic.Cost(actor.MaximumHp), "Blood Magic", counterEligible: false, bypassDamageLimit: true, cause: EncounterHpCause.HpCost);
        }
    }
}
