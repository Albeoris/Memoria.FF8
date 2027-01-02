using Memoria.Battle.Profiles;

namespace Memoria.FF7.Runtime;

/// <summary>Translates shared elemental identities at the boundary of a mixed hit.</summary>
public static class Ff7GuestBattleElements
{
    public static ushort ToHost(byte elements) => Ff7BattleProfile.Elements(Ff8BattleProfile.Elements(elements));

    public static byte ToOrigin(ushort elements) => Ff8BattleProfile.Elements(Ff7BattleProfile.Elements(elements));

    internal static Ff7BattleDamageAction WithDefense(Ff7BattleDamageAction action, ushort elements, Ff7BattleGuestProjection? projection, ushort saved)
    {
        if (projection?.OriginElementDefenses is not { } defenses || elements == ushort.MaxValue || ToOrigin(elements) is 0)
        {
            return action;
        }
        Ff8ElementRule rule = projection.OriginElementRule.GetValueOrDefault();
        bool zombie = !action.Healing && Ff7OriginSavedStatusRules.IsZombie(saved);
        bool physical = action.NativePhysicalCategory ?? action.UsePhysicalStats;
        int resistance = rule.Defense(defenses.AsSpan(), ToOrigin(elements), zombie, !physical);
        return action with { GuestElementAdjustment = 800 - resistance, HasGuestElementDefense = true };
    }
}
