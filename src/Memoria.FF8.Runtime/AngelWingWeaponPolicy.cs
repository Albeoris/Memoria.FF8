using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record AngelWingSpellWeight([property: JsonRequired] byte SpellId, [property: JsonRequired] int Weight);

public sealed record AngelWingWeaponTable([property: JsonRequired] int WeaponId, [property: JsonRequired] ImmutableArray<AngelWingSpellWeight> Spells)
{
    internal byte Select(byte draw)
    {
        int cumulative = 0;
        foreach (AngelWingSpellWeight spell in Spells)
        {
            cumulative += spell.Weight;
            if (draw < cumulative)
            {
                return spell.SpellId;
            }
        }
        throw new InvalidDataException("Angel Wing spell weights do not cover the full random byte.");
    }
}

public sealed record AngelWingWeaponPolicy([property: JsonRequired] ImmutableArray<AngelWingWeaponTable> Tables)
{
    internal AngelWingWeaponTable? ForWeapon(int? weapon)
    {
        return Tables.FirstOrDefault(table => table.WeaponId == weapon);
    }

    public bool CanSelectSpell(int? weapon, Func<ushort, BattleNativeAction?> readSpell)
    {
        return ForWeapon(weapon) is { } table && table.Spells.All(spell => Supports(readSpell(spell.SpellId)));
    }

    public byte SelectSpell(int? weapon, Func<int> nextRandomByte)
    {
        AngelWingWeaponTable table = ForWeapon(weapon) ?? throw new NotSupportedException("The selected weapon has no Angel Wing spell table.");
        return table.Select((byte)nextRandomByte());
    }

    public void Validate()
    {
        HashSet<int> weapons = [];
        if (Tables.IsDefaultOrEmpty || Tables.Length > 256)
        {
            throw new InvalidDataException("Angel Wing requires between one and 256 weapon tables.");
        }
        foreach (AngelWingWeaponTable table in Tables)
        {
            if (table is null || table.WeaponId is < 0 or > 255 || !weapons.Add(table.WeaponId) ||
                table.Spells.IsDefaultOrEmpty || table.Spells.Length > 63 ||
                table.Spells.Any(spell => spell is null || spell.SpellId is 0 or >= 64 || spell.Weight is < 1 or > 256) ||
                table.Spells.Select(spell => spell.SpellId).Distinct().Count() != table.Spells.Length ||
                table.Spells.Sum(spell => spell.Weight) != 256)
            {
                throw new InvalidDataException("Angel Wing requires distinct weapons and distinct valid spell weights totaling 256 per weapon.");
            }
        }
    }

    public void ValidateBindings(IEnumerable<int> weaponIds, IEnumerable<BattleNativeAction> actions)
    {
        HashSet<int> availableWeapons = weaponIds.ToHashSet();
        HashSet<ushort> availableSpells = actions.Where(Supports).Select(action => action.ActionId).ToHashSet();
        foreach (AngelWingWeaponTable table in Tables)
        {
            if (!availableWeapons.Contains(table.WeaponId))
            {
                throw new InvalidDataException($"The selected kernel does not define Angel Wing weapon {table.WeaponId}.");
            }
            foreach (AngelWingSpellWeight spell in table.Spells)
            {
                if (!availableSpells.Contains(spell.SpellId))
                {
                    throw new InvalidDataException($"The selected kernel does not provide a supported Angel Wing spell {spell.SpellId} for weapon {table.WeaponId}.");
                }
            }
        }
    }

    internal static bool Supports(BattleNativeAction? action)
    {
        return action is { Command: 2, KernelSection: 1, TargetFlags: byte flags } && (flags & 0x30) != 0x30 &&
            ExpandedBattleActionRules.SupportsPlayerAction(BattleAbility.Magic, action);
    }
}
