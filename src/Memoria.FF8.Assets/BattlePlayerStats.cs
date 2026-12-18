using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record BattlePlayerStats(int Strength, int Vitality, int Magic, int Spirit, int Speed, int Luck, int Hit, int Evasion, int[] ElementDefenses, int ElementAttack, int ElementAttackPercent);

/// <summary>Copies original kernel inputs for the shared native runtime player-stat projector.</summary>
public sealed class BattlePlayerStatReader(byte[] kernel)
{
    private readonly int[] sections = NativeKernelDirectory.Read(kernel);

    public BattlePlayerStats Read(NativeCharacterVitals vitals, int row, int? weaponId = null)
    {
        BattleNativePlayerStatRules rules = ReadRules(vitals, row, weaponId);
        NativeCharacterVital character = vitals.Records[row];
        BattleNativePlayerStatistics stats = rules.Project(vitals.GetMagicInventory(row), character.Growth);
        return new BattlePlayerStats(stats.Strength, stats.Vitality, stats.Magic, stats.Spirit, stats.Speed, stats.Luck, stats.Hit, stats.Evasion, stats.ElementDefenses.ToArray(), stats.ElementAttack, stats.ElementAttackPercent);
    }

    public BattleNativePlayerStatRules ReadRules(NativeCharacterVitals vitals, int row, int? weaponId = null)
    {
        vitals.Validate();
        NativeCharacterVital character = vitals.Records[row];
        int weapon = weaponId ?? vitals.GetBattleWeapon(row);
        int magicCount = NativeKernelDirectory.ReadMagic(kernel, sections).Length / NativeKernelDirectory.MagicRecordSize;
        BattleNativePlayerStatRules rules = new(character.CharacterId, vitals.CharacterLevel(character), Record(6, character.CharacterId, 36).ToArray().ToImmutableArray(), Record(4, weapon, 12).ToArray().ToImmutableArray(), Enumerable.Range(0, magicCount).Select(index => Record(1, index, NativeKernelDirectory.MagicRecordSize).ToArray().ToImmutableArray()).ToImmutableArray(), Enumerable.Range(0, 19).Select(index => Record(13, index, 8).ToArray().ToImmutableArray()).ToImmutableArray(), character.Junction.MagicJunctions.ToImmutableArray(), character.Junction.Abilities, vitals.Definitions);
        uint statusPassiveFlags = 0;
        for (int slot = 0; slot < 4; slot++)
        {
            int ability = (byte)(character.Junction.Abilities >> (8 * slot));
            if (ability is >= 58 and < 78)
            {
                ReadOnlySpan<byte> passive = Record(14, ability - 58, 8);
                statusPassiveFlags |= (uint)(passive[5] | passive[6] << 8 | passive[7] << 16);
            }
            else if (vitals.Definitions.FindAbilityExtension(ability) is { Kind: NativeGuardianForceAbilityKind.Character } extension)
            {
                statusPassiveFlags |= extension.Flags;
            }
        }
        rules = rules with
        {
            InitialWeaponRecord = vitals.Definitions.FindStatPolicy(character.CharacterId) is null ? default : Record(4, NativeCharacterStatPolicy.InitialWeaponId(character.CharacterId), 12).ToArray().ToImmutableArray(),
            NativeStatusPassiveFlags = statusPassiveFlags,
            LevelBasedStatBonuses = vitals.LevelBasedStatBonuses,
            EquippedWeapon = vitals.Definitions.EquipmentStatBonuses is null ? null : checked((byte)weapon),
            GuardianForceElementalDefense = ReadGuardianForceElementalDefense(vitals, character.Junction.GuardianForces)
        };
        rules.Validate();
        return rules;
    }

    private static ImmutableArray<int> ReadGuardianForceElementalDefense(NativeCharacterVitals vitals, ushort assigned)
    {
        if (vitals.Definitions.ElementalDefense is not { } table || assigned == 0)
        {
            return default;
        }
        int[] contributions = new int[NativeElementalDefenseTable.ElementCount];
        for (int id = 0; id < vitals.GuardianForces.Length; id++)
        {
            if ((assigned & (1 << id)) == 0)
            {
                continue;
            }
            int level = NativeStatDefinitions.Level(vitals.GuardianForces[id].Experience, vitals.Definitions.GuardianForces[id]);
            if (table.FindGuardianForce(id, level) is { } tier)
            {
                for (int element = 0; element < contributions.Length; element++)
                {
                    contributions[element] += tier.Percentages[element];
                }
            }
        }
        return [.. contributions];
    }

    private ReadOnlySpan<byte> Record(int section, int index, int size)
    {
        int start = sections[section];
        int end = sections[section + 1];
        if (index < 0 || index >= (end - start) / size)
        {
            throw new InvalidDataException("Native combat stat record exceeds its installed kernel section.");
        }
        return kernel.AsSpan(start + index * size, size);
    }
}
