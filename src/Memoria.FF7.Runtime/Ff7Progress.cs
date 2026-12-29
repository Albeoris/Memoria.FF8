namespace Memoria.FF7.Runtime;

public sealed record Ff7CharacterState(int Id, string Name, int Level, uint Experience, int HitPoints, int MagicPoints, byte[] NativeRecord);
public sealed record Ff7InventorySlot(int ItemId, int Quantity, int? NativeSlot = null);
public sealed record Ff7MateriaState(int MateriaId, uint AbilityPoints, int? NativeSlot = null);
public sealed record Ff7RewardItem(int ItemId, int Quantity);
public sealed record Ff7MonsterCardReward(short EnemyId, Ff7EnemyCollectibleCard Card);
public sealed record Ff7BattleReward(uint Gil, uint Experience, uint AbilityPoints, Ff7RewardItem[] Items)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public short[]? CapturedCardEnemyIds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7MonsterCardReward[]? DroppedMonsterCards { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public uint Ff8AbilityPoints { get; init; }
}
public sealed record Ff7VictoryCharacterGrowth(int CharacterId, string Name, uint PreviousExperience, uint Experience, int PreviousLevel, int Level);
public sealed record Ff7VictoryMateriaGrowth(int CharacterId, string CharacterName, int Slot, int MateriaId, uint PreviousAp, uint Ap, uint EarnedAp, int LearnedLevels, bool Mastered, bool OffspringAdded);
public sealed record Ff7VictoryItem(int ItemId, int Accepted, int Rejected);
public sealed record Ff7VictoryProjection(Ff7Progress Progress, Ff7BattleReward Reward, IReadOnlyList<Ff7VictoryCharacterGrowth> Characters, IReadOnlyList<Ff7VictoryMateriaGrowth> Materia, IReadOnlyList<Ff7VictoryItem> Items);
public sealed record Ff7BattleReceipt(long FieldGeneration, long RequestId, ushort Formation, Ff7BattleReward Reward);
public sealed record Ff7WorldBattleResultReceipt(long FieldGeneration, long RequestId, int Formation, Ff7BattleOutcome Outcome);
public sealed record Ff7FieldBattleResultReceipt(long FieldGeneration, long RequestId, int Formation, Ff7BattleOutcome Outcome);

/// <summary>FFVII progression has no FFVIII character, item, variable or reward identifiers.</summary>
public sealed record Ff7Progress
{
    public const byte DefaultNativeBattleSpeed = 128;
    public required byte[] InitialKernelData { get; init; }
    public required Ff7CharacterState[] Characters { get; init; }
    public required int[] Party { get; init; }
    public required Ff7InventorySlot[] Inventory { get; init; }
    public required Ff7MateriaState[] Materia { get; init; }
    public uint Gil { get; init; }
    public bool NativePartyStatisticsDirty { get; init; }
    public byte NativeMessageSpeed { get; init; } = 128;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte? NativeBattleSpeed { get; init; }
    public Ff7ClockState? Clock { get; init; }
    public ushort AvailableCharacters { get; init; }
    public ushort LockedCharacters { get; init; }
    public Ff7EncounterState Encounters { get; init; } = new();
    public bool RandomEncountersEnabled { get; init; } = true;
    public bool FullCombatEnabled { get; init; }
    public ushort BattleEscapes { get; init; }
    public long NextEncounterRequestId { get; init; } = 1L << 60;
    public byte FieldRandomIndex { get; init; }
    public byte? FieldRandomStride { get; init; }
    public Ff7BattleRngState? BattleRng { get; init; }
    public string DebugVictoryPolicy { get; init; } = "instant-defeat-v1";
    public Ff7BattleReceipt[] CompletedBattles { get; init; } = [];
    public Ff7WorldBattleResultReceipt[] WorldBattleResults { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7FieldBattleResultReceipt[]? FieldBattleResults { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? PartyAiAliases { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Ff7BattleEnemyGroup[]? EnemyGroups { get; init; }

    public Ff7Progress AddGil(uint amount)
    {
        return this with { Gil = (uint)Math.Min((ulong)Gil + amount, uint.MaxValue) };
    }

    public void Validate()
    {
        Clock?.Validate();
        BattleRng?.Validate();
        if (EnemyGroups is { } groups && (groups.Any(group => group is null || group.Group is < 0 or >= Ff7BattleSession.EnemyGroupCount || group.HitPoints is not { Length: 6 }) || groups.Select(group => group.Group).Distinct().Count() != groups.Length))
        {
            throw new InvalidDataException("FFVII enemy groups require distinct native group numbers and six HP values each.");
        }
        if (PartyAiAliases is { Length: not Ff7KernelBattleAi.IdentityCount })
        {
            throw new InvalidDataException("FFVII party AI aliases require their complete native table.");
        }
        if (Encounters is null || NextEncounterRequestId < 1L << 60)
        {
            throw new InvalidDataException("FFVII encounter continuation is invalid.");
        }
        if (DebugVictoryPolicy != "instant-defeat-v1")
        {
            throw new NotSupportedException("The FFVII automatic victory policy is unsupported.");
        }
        if (InitialKernelData is null || InitialKernelData.Length == 0 || Characters is null || Party is not { Length: 3 } || Inventory is null || Materia is null || CompletedBattles is null || WorldBattleResults is null)
        {
            throw new InvalidDataException("FFVII progression is missing required owners.");
        }
        if (Characters.Select(character => character.Id).Distinct().Count() != Characters.Length || Characters.Any(character => character.Id is < 0 or > 8 || character.Level is < 0 or > Ff7EnemyLevelRules.HighestLevel || character.HitPoints < 0 || character.MagicPoints < 0 || character.NativeRecord is not { Length: 132 } || character.Level > Ff7NativeGrowth.NativeMaximumLevel && character.NativeRecord[1] != Ff7NativeGrowth.NativeMaximumLevel || character.Name is null))
        {
            throw new InvalidDataException("FFVII character progression is invalid.");
        }
        if (Party.Any(character => character != 255 && Characters.All(candidate => candidate.Id != Ff7NativeCharacterIdentity.RecordId(character))) || Inventory.Length > Ff7NativeInventory.SlotCount || Inventory.Any(item => item is null || item.ItemId is < 0 or > 511 || item.Quantity is < 0 or > 127 || item.ItemId == 511 && item.Quantity == 127) || Inventory.Select(item => item.ItemId).Distinct().Count() != Inventory.Length || Materia.Length > 200 || Materia.Any(materia => materia.MateriaId is < 0 or > 254 || materia.AbilityPoints > 0xFFFFFF))
        {
            throw new InvalidDataException("FFVII party or inventory is invalid.");
        }
        _ = Ff7NativeInventory.Normalize(Inventory);
        if (CompletedBattles.Any(receipt => receipt.FieldGeneration < 0 || receipt.RequestId < 1 || receipt.Reward is null ||
            receipt.Reward.CapturedCardEnemyIds?.Any(id => id < 0) == true ||
            receipt.Reward.DroppedMonsterCards?.Any(offer => offer is null || offer.EnemyId < 0 || offer.Card is not { DefeatRate: not null }) == true) ||
            CompletedBattles.Select(receipt => (receipt.FieldGeneration, receipt.RequestId)).Distinct().Count() != CompletedBattles.Length)
        {
            throw new InvalidDataException("FFVII battle receipts are invalid.");
        }
        if (WorldBattleResults.Any(receipt => receipt is null || receipt.FieldGeneration < 0 || receipt.RequestId < 1 || receipt.Formation is < 0 or > 1023 || receipt.Outcome is not (Ff7BattleOutcome.Victory or Ff7BattleOutcome.Escaped or Ff7BattleOutcome.Defeat)) || WorldBattleResults.Select(receipt => (receipt.FieldGeneration, receipt.RequestId)).Distinct().Count() != WorldBattleResults.Length)
        {
            throw new InvalidDataException("FFVII world battle result receipts are invalid.");
        }
        if (FieldBattleResults is { } results && (results.Any(receipt => receipt is null || receipt.FieldGeneration < 0 || receipt.RequestId < 1 || receipt.Formation is < 0 or > 1023 || receipt.Outcome is not (Ff7BattleOutcome.Escaped or Ff7BattleOutcome.Defeat)) || results.Select(receipt => (receipt.FieldGeneration, receipt.RequestId)).Distinct().Count() != results.Length || results.Any(receipt => CompletedBattles.Any(victory => victory.FieldGeneration == receipt.FieldGeneration && victory.RequestId == receipt.RequestId) || WorldBattleResults.Any(world => world.FieldGeneration == receipt.FieldGeneration && world.RequestId == receipt.RequestId))))
        {
            throw new InvalidDataException("FFVII field battle result receipts are invalid.");
        }
        _ = Ff7NativeMateriaInventory.Normalize(Materia);
    }
}
