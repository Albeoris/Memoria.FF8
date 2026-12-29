using Memoria.Battle;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

public sealed partial class BattleUnit
{
    internal BattleUnit ForContact()
    {
        BattleUnit copy = (BattleUnit)MemberwiseClone();
        copy.LifeChanged = null;
        copy.StatusTime = (int[])StatusTime.Clone();
        copy.PulseTime = (int[])PulseTime.Clone();
        return copy;
    }
}

public sealed partial class Ff9Battle
{
    private BattleGuestSelection GuestSelection(BattleUnit actor, int targets) => new(actor, Units, targets, _random.Byte) { Host = this };

    // The evaluator uses the same ability and contact resolution as a live turn. Only catalog data is
    // read from the owner. It never schedules a performance, publishes commands or advances live RNG.
    private Ff9Battle(Ff9Battle owner, int actor, BattleGuestCommand spell, int targets)
    {
        _catalog = owner._catalog;
        _program = owner._program;
        _machine = owner._machine;
        _progress = owner._progress;
        Configuration = owner.Configuration;
        _abilities = owner._abilities;
        Resources = owner.Resources;
        Rig = owner.Rig;
        Units = [];
        Actions = _actions;
        _random = new GameplayRandom();
        _currentCommand = new Command(BattleActionKind.Spell, actor, targets, 0, GuestMagic) { GuestOrder = spell };
        _guestCast = new GuestCast(actor, spell, targets, new());
    }

    internal CombatForecast ForecastGuestMagic(BattleUnit actor, BattleGuestCommand spell, BattleUnit target, int targets)
    {
        if (!Units.Contains(actor) || !Units.Contains(target))
        {
            throw new ArgumentException("The forecast requires participants of the current battle.");
        }
        if (!spell.CanForecastMagic || spell.SourceContact is not { } contact ||
            spell.Attack.Program != Ff9BattleProfile.BindContact(spell.Name, spell.Cost, contact).Attack.Program)
        {
            throw new InvalidOperationException("A magic preview requires a bound, independently resolved spell contact.");
        }
        BattleAttack ability = spell.Attack;
        if ((targets & target.Mask) == 0 || Reflects(target, ability) || spell.TargetLevelMultiple > 0 && target.Level % spell.TargetLevelMultiple != 0)
        {
            return default;
        }
        Ff9Battle evaluator = new(this, actor.Slot, spell, targets);
        CombatForecastSamples samples = new();
        bool blocked = false;
        for (int phase = 0; phase < CombatForecastSamples.Phases; phase++)
        {
            BattleUnit recipient = target.ForContact();
            BattleUnit caster = actor == target ? recipient : actor.ForContact();
            int? result = evaluator.ApplyAbility(caster, recipient, ability, out int? mp, out BattleImpactSymbol symbols, out bool direct, out bool damageAtZero);
            int amount = 0;
            if (result.HasValue)
            {
                amount = evaluator.ResolveContactAmount(caster, recipient, ability, result.Value, direct, damageAtZero, ref mp, out _);
                evaluator.ApplyHpDamage(recipient, amount, direct);
                recipient.UpdateHealth();
            }
            blocked |= symbols == BattleImpactSymbol.Guard || amount < 0 && contact.Effect.Operation == CombatOperation.Damage;
            samples.Add(amount, !target.Alive ? recipient.Hp : 0, target.MaxHp, recipient.Status & ~target.Status, target.Status & ~recipient.Status);
        }
        return samples.Result(blocked);
    }
}
