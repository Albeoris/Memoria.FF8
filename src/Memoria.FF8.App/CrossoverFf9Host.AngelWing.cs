using Memoria.Battle;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverFf9Host
{
    private BattleGuestCommand AngelWing(CrossoverFf8BattleKit kit, string name, BattleAssets assets)
    {
        var policy = appearance!.Ff8Host?.GameplayPolicy;
        if (policy?.AngelWingPolicy != null)
        {
            return Unavailable(name, 0, "This Angel Wing policy needs tactical evaluation of host targets.");
        }
        AngelWingWeaponPolicy? weapons = policy?.AngelWingWeaponPolicy;
        NativeBattleDamageStages? stages = assets.NativeDamageStages;
        Dictionary<ushort, BattleNativeAction> spells = assets.NativeActions.Where(action => action.Command == 2).ToDictionary(action => action.ActionId);
        if (weapons != null && !weapons.CanSelectSpell(kit.Weapon, SupportedSpell))
        {
            return Unavailable(name, 0, "The equipped weapon has no supported Angel Wing spell table.");
        }

        BattleAttack activation = new(Ff9BattleProfile.Targets(new CombatTargeting(TargetScope.Self, true, false)), 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        return new BattleGuestCommand(name, activation, 0) { AutomaticTurn = Select };

        BattleNativeAction? SupportedSpell(ushort id)
        {
            return spells.TryGetValue(id, out BattleNativeAction? action) && Bind(action).UnavailableReason == null ? action : null;
        }

        BattleGuestCommand Bind(BattleNativeAction action)
        {
            return EightContact(CurrentKit(kit), CrossoverGuestAbilityCatalog.Choice(action, name, 1), action);
        }

        BattleGuestCommand? Select(BattleGuestSelection context)
        {
            byte? id = CrossoverAngelWingRules.SelectSpell(working!, CurrentKit(kit), weapons, SupportedSpell, () => checked((byte)context.RandomByte()));
            if (id == null)
            {
                return null;
            }
            BattleNativeAction action = spells[id.Value];
            int multiplier = NativeBattleAngelWingRules.DamageMultiplier(action, stages) ?? 1;
            return Bind(action) with
            {
                ActivateLinks = _ => new BattleGuestLinks(ScaleDamage: amount => checked(amount * multiplier))
            };
        }
    }
}
