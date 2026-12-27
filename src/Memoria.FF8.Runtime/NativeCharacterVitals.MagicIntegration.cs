using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    /// <summary>Supplies the equipped weapon for maximum HP by physical row and current character identity.</summary>
    [JsonIgnore]
    public Func<int, byte, byte?>? ReadMaximumHpWeapon { get; init; }

    public ushort GetMagicMaximumHitPoints(int physicalRow)
    {
        return GetMagicMaximumHitPoints(physicalRow, null);
    }

    public ushort GetMagicMaximumHitPoints(int physicalRow, byte? equippedWeapon)
    {
        return CalculateMaximumHitPoints(Records[physicalRow], physicalRow, equippedWeapon);
    }

    private ushort MagicMaximumHitPoints(NativeCharacterVital character)
    {
        int row = Array.FindIndex(Records, record => record.CharacterId == character.CharacterId);
        return CalculateMaximumHitPoints(character, row, null);
    }

    private ushort CalculateMaximumHitPoints(NativeCharacterVital character, int row, byte? equippedWeapon)
    {
        byte spell = character.Junction.MagicJunctions[0];
        int quantity = MagicJunctionPolicy.GetEffectiveCount(this, row, spell);
        byte weapon = equippedWeapon ?? ReadMaximumHpWeapon?.Invoke(row, character.CharacterId) ?? GetBattleWeapon(row);
        return Definitions.CharacterMaximum(character.CharacterId, CharacterLevel(character), EffectiveGrowth(character).HitPointBonus, spell, quantity, character.Junction.Abilities, weapon);
    }

    public int? ResolveFieldMagicCaster(int selectedRow, int spellId, Func<int, BattleNativePlayerStatRules> readRules, NativeWorldControlState? controls = null, IFieldRecoveryTargets? otherTargets = null)
    {
        bool Eligible(int row) => IsMenuCharacterAvailable(row, controls) && otherTargets?.Read(row) is null;
        if (!MagicSystem.SharedMagicStock)
        {
            return Eligible(selectedRow) && MagicJunctionPolicy.CanAccess(this, selectedRow, spellId) ? selectedRow : null;
        }
        if (MagicJunctionPolicy.GetOwner(this, spellId) is int owner)
        {
            return Eligible(owner) && MagicJunctionPolicy.CanAccess(this, owner, spellId) ? owner : null;
        }
        int? selected = null;
        int maximum = -1;
        foreach (byte row in CombatParty)
        {
            if (row == 255 || !Eligible(row) || !MagicJunctionPolicy.CanAccess(this, row, spellId))
            {
                continue;
            }
            NativeCharacterVital character = Records[row];
            int magic = readRules(row).Project(GetMagicInventory(row), character.Growth).Magic;
            if (magic > maximum)
            {
                maximum = magic;
                selected = row;
            }
        }
        return selected;
    }
}
