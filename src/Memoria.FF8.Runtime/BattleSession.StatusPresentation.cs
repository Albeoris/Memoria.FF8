namespace Memoria.FF8.Runtime;

public readonly record struct BattleStatusPresentation(ushort Saved, uint Battle)
{
    public uint ProtectionStatuses { get; init; }
}

public sealed partial class BattleSession
{
    /// <summary>Reads effective status bits without allocating a battle snapshot or changing status owners.</summary>
    public BattleStatusPresentation ReadStatusPresentation(string actorId)
    {
        BattleCombatant actor = GetActor(actorId);
        uint battle = NativeBattleStatusBits(actor);
        uint protection = battle & (definition.StatusTimingPolicy?.StatusProtection?.OwnerBattleStatusMask ?? 0);
        if (!UsesDoubleStatusAlias)
        {
            protection &= ~BattleDoubleStatusRule.Original;
        }
        return new(actor.ProjectBerserkForControl(NativeSavedStatusBits(actor)), ProjectDoubleStatus(battle)) { ProtectionStatuses = protection };
    }
}
