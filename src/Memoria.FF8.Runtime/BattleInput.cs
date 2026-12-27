namespace Memoria.FF8.Runtime;

public enum BattleInputKind
{
    ConfigurePlaythrough,
    StartEncounter,
    Tick,
    Attack,
    AdvanceTurn,
    SetMode,
    Return,
    InstantVictory,
    Action,
    ConfigureEncounters,
    InstantDefeat,
    SetGunbladeMode,
    GunbladeTrigger,
    ShotTrigger,
    GuardianBoost,
    GuardianFormActivate,
    GuardianFormAction,
    GuardianFormSkip,
    ScanInput
}

public enum BattleScanButton
{
    Confirm
}

/// <summary>Live combat controls and settings for the current game.</summary>
public readonly record struct BattleSpellSelection(int Id, bool Group);

public sealed record BattleInput(BattleInputKind Kind, int Frames = 1, string? ActorId = null, string? TargetId = null, BattleAtbMode Mode = BattleAtbMode.Normal, bool FullCombat = false, BattleAbility Ability = BattleAbility.Attack, int ActionId = 0, bool DrawCast = false, bool? RandomEncounters = null, byte? NativeSeed = null, BattleGunbladeMode GunbladeMode = BattleGunbladeMode.Manual)
{
    internal bool StrategicEmergencyCure { get; init; }
    internal bool StrategicRecovery { get; init; }
    public bool ForcePhysical { get; init; }
    public BattleSmartAttackPreview? SmartAttackPreview { get; init; }
    public string? DrawCastTargetId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GroupMagic { get; init; }
    public BattleSpellSelection? SecondSpell { get; init; }
    public System.Collections.Immutable.ImmutableArray<string> MagicTargets { get; init; } = [];
    public BattleScanButton? ScanButton { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? LimitLevel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BattleMultiItemSelection? MultiItem { get; init; }
    public void Validate()
    {
        if (LimitLevel is byte level && (level > 3 || Kind != BattleInputKind.Action || Ability != BattleAbility.LimitBreak || (ActionId >> 16) != 15))
        {
            throw new InvalidDataException("A selectable spell level requires a Blue Magic Limit action and a level from zero to three.");
        }
        if (DrawCast && (Kind != BattleInputKind.Action || Ability != BattleAbility.Draw))
        {
            throw new InvalidDataException("Draw Cast belongs only to an explicit Draw action input.");
        }
        if (Kind == BattleInputKind.ScanInput ? ScanButton is null || !Enum.IsDefined(ScanButton.Value) || Frames != 1 : ScanButton is not null)
        {
            throw new InvalidDataException("Scan input requires one explicit supported ScanButton on a single ScanInput command.");
        }
        if (DrawCastTargetId is not null && (string.IsNullOrWhiteSpace(DrawCastTargetId) || DrawCastTargetId.Length > 128 || Kind != BattleInputKind.Action || Ability != BattleAbility.Draw || !DrawCast))
        {
            throw new InvalidDataException("Draw Cast recipient belongs only to an explicit Draw Cast input.");
        }
        if (MultiItem is { } multiItem && (Kind != BattleInputKind.Action || Ability != BattleAbility.Item ||
            multiItem.Picks.IsDefaultOrEmpty || multiItem.Picks.Length > 2 || multiItem.Picks.Any(pick => pick is null || pick.ItemId is <= 0 or >= byte.MaxValue ||
                string.IsNullOrWhiteSpace(pick.TargetId) || pick.TargetId.Length > 128) || multiItem.Picks[0].ItemId != ActionId || multiItem.Picks[0].TargetId != TargetId))
        {
            throw new InvalidDataException("A multi-item action requires one or two selected items and targets.");
        }
        if (GroupMagic && (Kind != BattleInputKind.Action || Ability != BattleAbility.Magic))
        {
            throw new InvalidDataException("A spell is required for group magic.");
        }
        if (SecondSpell is { } second && (second.Id <= 0 || MagicTargets.IsDefault || MagicTargets.Length != 2))
        {
            throw new InvalidOperationException("The second spell requires a pair of selected targets.");
        }
        if (MagicTargets.IsDefault || MagicTargets.Length > 3 || !MagicTargets.IsEmpty && (Kind != BattleInputKind.Action || Ability != BattleAbility.Magic || MagicTargets[0] != TargetId || MagicTargets.Any(target => string.IsNullOrWhiteSpace(target) || target.Length > 128)))
        {
            throw new InvalidDataException("Repeated Magic input requires up to three target identities for one spell command.");
        }
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Mode) || !Enum.IsDefined(Ability) || !Enum.IsDefined(GunbladeMode) || ActionId < 0 || Frames is < 1 or > 30000 || ActorId?.Length > 128 || TargetId?.Length > 128 || NativeSeed is not null && Kind != BattleInputKind.StartEncounter || Kind is BattleInputKind.Attack or BattleInputKind.Action or BattleInputKind.GuardianFormActivate or BattleInputKind.GuardianFormAction && (string.IsNullOrWhiteSpace(ActorId) || string.IsNullOrWhiteSpace(TargetId)))
        {
            throw new InvalidDataException("Invalid battle input.");
        }
        if (Kind == BattleInputKind.ShotTrigger && string.IsNullOrWhiteSpace(ActorId))
        {
            throw new InvalidDataException("Shot trigger requires its active process owner.");
        }
    }
}
