using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public enum NativeEquipmentBonusStat
{
    HitPoints = 0,
    Strength = 1,
    Vitality = 2,
    Magic = 3,
    Spirit = 4,
    Speed = 5,
    Luck = 8
}

public readonly record struct NativeEquipmentStatBonus([property: JsonRequired] byte CharacterId, [property: JsonRequired] byte WeaponId, [property: JsonRequired] NativeEquipmentBonusStat Stat, [property: JsonRequired] int Amount);

/// <summary>Bonuses applied to the live statistic while the matching weapon is equipped.</summary>
public sealed record NativeEquipmentStatBonuses([property: JsonRequired] ImmutableArray<NativeEquipmentStatBonus> Entries)
{
    public int Bonus(int characterId, byte? weapon, NativeEquipmentBonusStat stat)
    {
        if (weapon is not byte weaponId)
        {
            return 0;
        }
        foreach (NativeEquipmentStatBonus entry in Entries)
        {
            if (entry.CharacterId == characterId && entry.WeaponId == weaponId && entry.Stat == stat)
            {
                return entry.Amount;
            }
        }
        return 0;
    }

    public void Validate()
    {
        if (Entries.IsDefaultOrEmpty || Entries.Any(entry => entry.CharacterId > 10 || !Enum.IsDefined(entry.Stat) || entry.Amount < 0 || entry.Amount > (entry.Stat == NativeEquipmentBonusStat.HitPoints ? 9999 : 255)) || Entries.DistinctBy(entry => (entry.CharacterId, entry.WeaponId, entry.Stat)).Count() != Entries.Length)
        {
            throw new InvalidDataException("Equipment stat bonuses require distinct character, weapon and statistic rows with bounded addends.");
        }
    }

    public bool Equals(NativeEquipmentStatBonuses? other)
    {
        return ReferenceEquals(this, other) || other is not null && Entries.AsSpan().SequenceEqual(other.Entries.AsSpan());
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        foreach (NativeEquipmentStatBonus entry in Entries.AsSpan())
        {
            hash.Add(entry);
        }
        return hash.ToHashCode();
    }
}
