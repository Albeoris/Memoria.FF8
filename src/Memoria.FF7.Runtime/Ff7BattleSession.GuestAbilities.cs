namespace Memoria.FF7.Runtime;

/// <summary>An origin-owned ability, including capabilities that the host cannot yet execute.</summary>
public sealed record Ff7BattleGuestAbility(Ff7BattleCommand Command, ushort Ability, string Name, byte TargetFlags, int Stock = 0, string? UnsupportedReason = null)
{
    public int? MagicStockCapacity { get; init; }
    public string Category { get; init; } = "Magic";
    public bool RequiresMagic { get; init; } = true;
    public bool CanTargetDead { get; init; }
    public bool CuresPetrify { get; init; }
    public bool IncludesPetrifiedGroupTargets { get; init; }
    public bool CanInspectPetrifiedTarget { get; init; }
    internal bool CanTargetPetrified => CuresPetrify || IncludesPetrifiedGroupTargets || CanInspectPetrifiedTarget;
    public bool SelfTargetOnly { get; init; }
    public bool AllTargets { get; init; }
    public bool CapabilityPending { get; init; }
}

public interface IFf7BattleGuestAbilities
{
    IReadOnlyList<Ff7BattleGuestAbility> Abilities { get; }
    /// <summary>May omit abilities outside automatic recovery and ordinary Attack/Limit selection, before probing their presentation support.</summary>
    IReadOnlyList<Ff7BattleGuestAbility> ReadAutoPlayAbilities() => Abilities;
    Ff7BattleGuestAbility? ReadAbility(Ff7BattleCommand command, ushort ability) => Abilities.SingleOrDefault(choice => choice.Command == command && choice.Ability == ability);
    /// <summary>Opts into command menu reuse while this identity and host combat inputs remain unchanged. Replace the token when origin abilities, items, support rules or relevant presentation geometry change; return null to evaluate every read.</summary>
    object? CommandMenuState => null;
    object? CapabilityPreparationState => null;
    bool SupportsAbility(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target);
    bool IsTargetCapabilityPending(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => false;
    void PrioritizeTargetCapability(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) { }
    string? TargetUnsupportedReason(Ff7BattleCommand command, ushort ability, Ff7BattleGuestAttackTarget target) => SupportsAbility(command, ability, target) ? null : "The selected ability cannot be applied to this target.";
}

public interface IFf7BattleGuestGroupMagic
{
    IReadOnlyList<Ff7BattleGuestPhysicalHit> PreparedGroupContacts => [];
    string? PrepareGroupUnsupportedReason(IReadOnlyList<Ff7BattleGuestPhysicalHit> prepared);
    void PrepareGroup(IReadOnlyList<Ff7BattleGuestPhysicalHit> prepared);
}
