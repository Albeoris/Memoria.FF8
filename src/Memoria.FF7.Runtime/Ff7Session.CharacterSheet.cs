using System.Buffers.Binary;

namespace Memoria.FF7.Runtime;

public sealed record Ff7CharacterSheetEquipment(int ItemId, int? MateriaGrowthMultiplier, IReadOnlyList<Ff7EquippedMateriaSlot> MateriaSlots);

public sealed record Ff7CharacterSheetStats(int Strength, int Vitality, int Magic, int Spirit, int Dexterity, int Luck, int Attack, int AttackPercent, int Defense, int DefensePercent, int MagicAttack, int MagicDefense, int MagicDefensePercent, int HitPoints, int MaximumHitPoints, int MagicPoints, int MaximumMagicPoints)
{
    public Ff7CharacterSheetEquipment? Weapon { get; init; }
    public Ff7CharacterSheetEquipment? Armor { get; init; }
    public Ff7CharacterSheetEquipment? Accessory { get; init; }
    public IReadOnlyList<Ff7LinkedCommandEffect> LinkedCommandEffects { get; init; } = [];
    public IReadOnlyList<Ff7GroupTargeting> GroupTargeting { get; init; } = [];
    public Ff7EquipmentEffects Equipment { get; init; }
    public IReadOnlyList<Ff7EquipmentReaction> Reactions { get; init; } = [];
    public ushort WeaponAttackElements => Equipment.AttackElements;
    public bool LongRangeAttack { get; init; }
    public IReadOnlyList<byte> GrantedSpells { get; init; } = [];
    public IReadOnlyList<byte> GrantedSummons { get; init; } = [];
    public IReadOnlyList<byte> GrantedCommands { get; init; } = [];
    public IReadOnlyList<byte> GrantedEnemySkills { get; init; } = [];
    public Ff7BattleCommand? AttackReplacement { get; init; }
    public IReadOnlyList<byte> LimitTechniques { get; init; } = [];
    public IReadOnlyList<int> UnsupportedBattleMateria { get; init; } = [];
    public int? UnsupportedBattleAccessory { get; init; }
}

public sealed record Ff7EquipmentPreview(Ff7CharacterSheetStats Stats, IReadOnlyList<Ff7MateriaState> ReturnedMateria);

public sealed partial class Ff7Session
{
    public Ff7CharacterSheetStats? ReadMenuCharacterStats(int characterId)
    {
        if (GuestFieldVitals?.StoryCharacters.Contains(characterId) == true || Ff7NativeCharacterIdentity.ActiveRecord(Progress, characterId) is not { } character)
        {
            return null;
        }
        Ff7PartyRecoveryResult prepared = PrepareNativeMenuPartyStatistics(Progress);
        return ProjectCharacterSheet(prepared.Progress.Characters.Single(current => current.Id == character.Id), characterId);
    }

    public Ff7EquipmentPreview? PreviewMenuEquipment(int characterId, Ff7EquipmentSlot slot, int? itemId)
    {
        if (PrepareMenuEquipmentChange(characterId, slot, itemId) is not { GuestArmor: null } change)
        {
            return null;
        }
        Ff7PartyRecoveryResult prepared = PrepareNativeMenuPartyStatistics(change.Progress);
        Ff7CharacterState character = prepared.Progress.Characters.Single(current => current.Id == change.CharacterRecordId);
        return new(ProjectCharacterSheet(character, characterId), change.ReturnedMateria);
    }

    private Ff7CharacterSheetStats ProjectCharacterSheet(Ff7CharacterState character, int activeIdentity)
    {
        var kernel = MenuKernel();
        Ff7NativeBattlePlayerStats.CharacterStats stats = Ff7NativeBattlePlayerStats.Read(character, kernel, executable.NativeMateriaStatModifiers, requireBattleEffects: false);
        ReadOnlySpan<byte> record = character.NativeRecord;
        IReadOnlyList<Ff7EquippedMateriaSlot> materia = EquippedMateria(character);
        Ff7CharacterSheetEquipment? accessory = ReadEquipment(Ff7EquipmentSlot.Accessory);
        Ff7BattleCommand? replacement = Ff7NativeBattleCommandGrants.ReadAttackReplacement(character, kernel);
        IReadOnlyList<Ff7GroupTargeting> targeting = Ff7NativeBattleAll.Describe(character, kernel, replacement);
        int limitLevel = record[14];
        return new(stats.Strength, stats.Vitality, stats.Magic, stats.Spirit, stats.Dexterity, stats.Luck, stats.Attack, stats.Accuracy, stats.Defense, stats.Evade + stats.Dexterity / 4, stats.Magic, stats.Spirit, stats.MagicEvade, character.HitPoints, BinaryPrimitives.ReadUInt16LittleEndian(record[56..]), character.MagicPoints, BinaryPrimitives.ReadUInt16LittleEndian(record[58..]))
        {
            Weapon = ReadEquipment(Ff7EquipmentSlot.Weapon),
            Armor = ReadEquipment(Ff7EquipmentSlot.Armor),
            Accessory = accessory,
            Equipment = stats.Equipment,
            Reactions = stats.Reactions,
            LinkedCommandEffects = stats.LinkedCommandEffects,
            GroupTargeting = targeting,
            AttackReplacement = replacement,
            LongRangeAttack = (stats.AttackTargetFlags & 0x20) == 0 || replacement is Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash or Ff7BattleCommand.FourCut,
            GrantedSpells = Array.AsReadOnly(Ff7NativeBattleSpells.Read(character, kernel).Select(spell => spell.AttackId).ToArray()),
            GrantedSummons = Array.AsReadOnly(Ff7NativeBattleSummons.Read(character, kernel).Select(summon => summon.AttackId).ToArray()),
            GrantedCommands = Array.AsReadOnly(Ff7NativeBattleCommandGrants.Read(character, kernel).Select(grant => grant.Command).Concat(Ff7NativeBattleCommandGrants.ReadDoubleCommands(character, kernel)).ToArray()),
            GrantedEnemySkills = Ff7NativeBattleCommandGrants.ReadEnemySkills(character, kernel),
            LimitTechniques = !Ff7NativeCharacterIdentity.IsFlashbackAlias(activeIdentity) && limitLevel is >= 1 and <= 4 ? Ff7NativeBattleLimits.ReadLearnedIds(character, kernel, limitLevel) : [],
            UnsupportedBattleMateria = ReadUnsupportedBattleMateria(record, kernel[8].Data.Span),
            UnsupportedBattleAccessory = Ff7NativeEquipmentEffects.IsAccessorySpecialSupported(stats.Equipment.AccessorySpecialEffect) ? null : accessory?.ItemId
        };

        Ff7CharacterSheetEquipment? ReadEquipment(Ff7EquipmentSlot slot)
        {
            if (EquippedMenuItem(character, slot) is not int itemId)
            {
                return null;
            }
            if (slot == Ff7EquipmentSlot.Accessory)
            {
                return new(itemId, null, []);
            }
            var layout = EquipmentLayout(slot);
            ReadOnlySpan<byte> equipment = EquipmentRecords(layout.Section, layout.Stride, layout.Count);
            int growth = Ff7NativeMateriaInventory.GrowthMultiplier(equipment[(itemId - layout.FirstItemId) * layout.Stride + layout.KernelGrowthOffset]);
            int firstSlot = slot == Ff7EquipmentSlot.Weapon ? 0 : 8;
            return new(itemId, growth, Array.AsReadOnly(materia.Where(occupied => occupied.Slot >= firstSlot && occupied.Slot < firstSlot + 8).ToArray()));
        }
    }

    private static IReadOnlyList<int> ReadUnsupportedBattleMateria(ReadOnlySpan<byte> record, ReadOnlySpan<byte> materiaRecords)
    {
        List<int> ids = [];
        for (int offset = 64; offset < 128; offset += 4)
        {
            int id = record[offset];
            if (id != byte.MaxValue && !Ff7NativeBattlePlayerStats.SupportsMateriaBattleEffects(id, materiaRecords.Slice(id * 20, 20)))
            {
                ids.Add(id);
            }
        }
        return Array.AsReadOnly(ids.Distinct().ToArray());
    }
}
