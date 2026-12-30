using Memoria.Battle;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    public IReadOnlyList<BattleTechnique> VisitorTechniques(PartyMember member, bool trance, IReadOnlyList<int>? deployedSlots = null)
    {
        List<BattleChoice> choices = [];
        Ff9Battle.AddWeaponChoices(choices, Catalog, Ff9Battle.ActiveCommands(Catalog, member, trance), member.HasSupport(SupportAbility.Mug), Progress.ItemCount);
        List<BattleTechnique> techniques = [];
        BattleUnit actor = CreateVisitor(member);
        foreach (BattleChoice choice in choices)
        {
            string category = FieldMessages.PlainText(resources.CommandNames[choice.CommandId]);
            if (choice.Kind == BattleActionKind.Throw)
            {
                int item = choice.Ability;
                string name = FieldMessages.PlainText(Progress.ItemName(resources, item));
                var damage = Ff9Battle.ThrowContact(member.Level, member.Strength, Catalog.Weapons[item].Power, member.HasSupport(SupportAbility.PowerThrow));
                techniques.Add(new(name, category, new(TargetScope.Single, false, false), damage)
                {
                    SourceId = choice.CommandId,
                    Stock = new(item, choice.Count)
                });
            }
            else if (choice.Kind == BattleActionKind.Jump)
            {
                int power = actor.Weapon!.Power;
                var damage = Ff9Battle.SpearContact(member.Level, member.Strength, power, member.HasSupport(SupportAbility.HighJump), trance);
                techniques.Add(new(category, category, new(trance ? TargetScope.Group : TargetScope.Single, false, false), damage)
                {
                    SourceId = choice.CommandId,
                    Jump = Ff9Battle.JumpTiming(Catalog, member.Spirit, trance),
                    RequiresGauge = trance
                });
            }
        }
        PartyMember? swordSource = deployedSlots?.Select(slot => Progress.Party.Members[slot]).FirstOrDefault(Ff9Battle.IsSwordSource);
        foreach (BattleChoice choice in LearnedSpells(member, trance, swordSource).DistinctBy(choice => choice.Ability))
        {
            BattleAttack attack = Catalog.Abilities[choice.Ability];
            if (!IsVisitorTechnique(attack))
            {
                continue;
            }
            string category = FieldMessages.PlainText(resources.CommandNames[choice.CommandId]);
            CombatTargeting targets = Ff9BattleProfile.Targets(attack);
            BattleTechnique technique = new(SpellName(choice.Ability), category, targets)
            {
                SourceId = choice.Ability,
                Cost = choice.Cost,
                BlockedBySilence = (attack.Category & 2) != 0
            };
            if (attack.Program is 19 or 20)
            {
                ItemWeapon weapon = actor.Weapon!;
                int power = Ff9Battle.WeaponSkillPower(weapon.Power, attack.Power);
                uint statuses = attack.Rate > 0 ? Catalog.AddedStatuses[attack.AddedStatus] : 0;
                bool physical = attack.Program == 19;
                byte element = physical ? checked((byte)weapon.Element) : attack.Element;
                var effect = new SpellEffect(CombatOperation.Damage, Ff9BattleProfile.Elements(element), Ff9BattleProfile.Conditions.Read(statuses));
                technique = technique with
                {
                    Contact = new(effect, targets, power, attack.Rate) { Physical = physical, AlwaysHits = true },
                    Damage = Ff9Battle.WeaponSkillContact(actor.Level, actor.Strength, power, physical)
                };
            }
            else if (attack.Program == 59)
            {
                technique = technique with { Inspect = true, Targets = targets with { Allies = false, EitherSide = false } };
            }
            else if (attack.Program == 63)
            {
                if (swordSource == null || swordSource == member)
                {
                    continue;
                }
                int power = actor.Weapon!.Power + attack.Power;
                byte element = member.HasSupport(SupportAbility.MagicElementNull) ? (byte)0 : attack.Element;
                var effect = new SpellEffect(CombatOperation.Damage, Ff9BattleProfile.Elements(element));
                ConditionMap conditions = Ff9BattleProfile.Conditions;
                technique = technique with
                {
                    MinimumMp = attack.MpCost,
                    Partner = new(swordSource.Slot, conditions.Read((uint)Ff9Battle.SwordCasterBlocked), conditions.Read((uint)Ff9Battle.SwordPartnerBlocked)),
                    Contact = new(effect, targets, power, 0) { Physical = true, AlwaysHits = true },
                    Damage = Ff9Battle.SwordContact(actor.Level, actor.Strength, power, (actor.ElementBoost & element) != 0)
                };
            }
            else if (attack.Program == 65)
            {
                technique = technique with { Name = category, Meal = new(attack.Power) };
            }
            else
            {
                int amount = Ff9Battle.ProgressDamage(attack.Program, Progress, actor.Level, actor.Dexterity);
                technique = technique with
                {
                    Contact = new(new(CombatOperation.FixedDamage), targets, amount, 0),
                    Damage = _ => amount
                };
            }
            techniques.Add(technique);
        }
        return techniques;
    }

    public static bool IsVisitorTechnique(BattleAttack attack) => Ff9BattleProfile.SupportsVisitorTargeting(attack) && attack.Program is 19 or 20 or 59 or 63 or 65 or 66 or 67 or 68;

    public void SpendVisitorWeapons(IReadOnlyDictionary<int, int> spent)
    {
        if (Battle != null || spent.Any(pair => (uint)pair.Key >= Catalog.Weapons.Length || (Catalog.Weapons[pair.Key].Category & 4) == 0 || pair.Value <= 0 || pair.Value > Progress.ItemCount(pair.Key)))
        {
            throw new InvalidOperationException("The selected weapon stock is no longer available.");
        }
        foreach ((int item, int count) in spent)
        {
            Progress.RemoveItem(item, count);
        }
    }
}
