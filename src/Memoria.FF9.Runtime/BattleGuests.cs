using Memoria.Battle;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

/// <summary>Source games retain their inventories, learning and progression outside the encounter.</summary>
public interface IBattleGuestProvider
{
    string? Name(int storySlot);
    string? DefaultName(int storySlot) => Name(storySlot);
    void Rename(int storySlot, string name) => throw new NotSupportedException("This guest provider does not support renaming.");
    PartyMember? FieldMember(int storySlot);
    void SetFieldVitals(int storySlot, int hp, int mp, int status);
    BattleGuest? Enter(PartyMember story);
    BattleGuest? Enter(PartyMember story, BattleResources resources, BattlePattern formation) => Enter(story);
    IReadOnlyDictionary<int, BattleMemberReward> Settle(IReadOnlyList<BattleGuestResult> results, bool victory);
}

public sealed record BattleGuestResult(int StorySlot, int Hp, int Mp, BattleCondition Status, int Experience, int AbilityPoints)
{
    public CombatGauge? Gauge { get; init; }
}

public sealed record BattleGuestLinks(int Casts = 1, Func<int, int>? ScaleDamage = null, Func<int, int, int, (int Hp, int Mp)>? Absorb = null);

public sealed record BattleGuestCharge(Func<int> Duration, Func<BattleUnit, int, int?> Step, Func<int, bool> AbsorbDamage);

/// <summary>Source operations can finish the turn themselves or prepare an ordinary host contact.</summary>
public readonly record struct BattleGuestOperation(bool Complete, string? Message = null, BattleGuestLinks? Links = null);

public sealed record BattleGuestCommand(string Name, BattleAttack Attack, int Cost, BattleCondition Statuses = 0, string? UnavailableReason = null)
{
    public BattleAttack? Presentation { get; init; }
    public Func<string>? MenuLabel { get; init; }
    public string DisplayName => MenuLabel?.Invoke() ?? Name;
    public bool CanForecastMagic => SourceContact is { Physical: false } && UnavailableReason == null && MagicDamage == null && ActivateLinks == null;
    public int Contacts { get; init; } = 1;
    public bool RandomTarget { get; init; }
    public bool RequiresReach { get; init; }
    public bool UseWeapon { get; init; }
    public bool StatusOnly { get; init; }
    public bool Steal { get; init; }
    public bool ForceCritical { get; init; }
    public int? Accuracy { get; init; }
    public bool Retarget { get; init; }
    public bool IgnoreDefense { get; init; }
    public int TargetLevelMultiple { get; init; }
    public Func<int, int, int>? MagicDamage { get; init; }
    /// <summary>Upper bound for HP damage to one target at this contact. Null uses the host's normal limit.</summary>
    public int? DamageLimit { get; init; }
    public CombatFraction? Fraction { get; init; }
    internal bool AlwaysHits { get; init; }
    internal int? FixedDamage { get; init; }
    public BattleCondition RequiredCondition { get; init; }
    public BattleCondition ConsumedCondition { get; init; }
    public bool ChangesStats { get; init; }
    public Func<bool>? Available { get; init; }
    public Func<IReadOnlyList<BattleUnit>, bool>? HasSource { get; init; }
    public Func<BattleGuestSelection, BattleGuestOperation>? Execute { get; init; }
    public Func<BattleGuestSelection, BattleGuestCommand?>? AutomaticTurn { get; init; }
    public BattleCondition AutomaticImmunity { get; init; }
    public int DamageMultiplier { get; init; } = 1;
    internal CombatContact? SourceContact { get; init; }
    public Func<bool>? Visible { get; init; }
    public Func<int, int>? CompletionHpCost { get; init; }
    public Func<bool, BattleGuestLinks>? ActivateLinks { get; init; }
    public BattleGuestCharge? Charge { get; init; }
    public bool SelectOwnTargets { get; init; }
    public Func<BattleUnit, bool>? CanTarget { get; init; }
    public Func<IReadOnlyList<BattleUnit>, BattleUnit>? PickSingle { get; init; }
    public Func<BattleGuestSelection, BattleGuestCommand?>? SelectContact { get; init; }
    public Func<BattleGuestSelection, BattleGuestCommand?>? NextContact { get; init; }
    public Func<IBattleGuestInteraction?>? BeginInteraction { get; init; }
    public Action? Completed { get; init; }
    public Action? DefeatedTarget { get; init; }
    public IReadOnlyList<BattleGuestCommand> FollowUps { get; init; } = [];
    public Func<int>? Stock { get; init; }
    public Func<bool>? Spend { get; init; }
    public Func<int>? GroupUses { get; init; }
    public Action? SpendGroupUse { get; init; }
}

public sealed record BattleGuest(string Name, PartyMember Stats, IReadOnlyList<BattleGuestCommand> Spells)
{
    public CombatModifiers Modifiers { get; init; }
    public BattleGuestCommand? WeaponCommand { get; init; }
    public BattleGuestGauge? Gauge { get; init; }
    public Action<BattleGuestSelection, int>? Ready { get; init; }
    public BattleElementDefense Elements { get; init; } = new(0, 0, 0, 0);
    public Func<int, BattleCondition, bool, int?>? ElementPercent { get; init; }
    public byte WeaponElements { get; init; }
    public byte? WeaponElementPercent { get; init; }
    public BattleCondition WeaponStatuses { get; init; }
    public int WeaponStatusChance { get; init; }
    public int Accuracy { get; init; } = 100;
    public IReadOnlyDictionary<BattleCondition, int>? Resistances { get; init; }
    public bool LongRange { get; init; }
    public bool CanGainExperience { get; init; } = true;
    public bool SeparateAbilityPointRecipients { get; init; }
    public Func<BattleGuest>? Reproject { get; init; }
    public BattleCondition Immune { get; init; }
    public BattleCondition Permanent { get; init; }

    internal PartyMember Enter(PartyMember story)
    {
        if (ReferenceEquals(story, Stats) || Stats.MaxHp <= 0 || (uint)Stats.Hp > Stats.MaxHp || Stats.MaxMp < 0 || (uint)Stats.Mp > Stats.MaxMp ||
            Stats.Level < 1 || Stats.Dexterity is < 0 or >= 60 || Stats.Spirit <= 0 || Stats.Attack <= 0 || string.IsNullOrWhiteSpace(Name))
        {
            throw new InvalidDataException("Invalid guest battle profile.");
        }
        Stats.UseRole(story);
        Stats.Equipment = [.. story.Equipment];
        return Stats;
    }
}

public sealed partial class Ff9Battle
{
    private const int GuestMagic = 22;
    private readonly Dictionary<int, BattleGuest> _guests = [];
    private readonly Dictionary<int, BattleGuestCommand> _guestCommands = [];
    private readonly Dictionary<int, int> _firstSpell = [];
    private readonly IBattleGuestProvider? _guestProvider;
    private readonly BattleAttack[] _abilities;
    private GuestCast? _guestCast;
    private PendingCharge? _charging;

    private sealed class PendingCharge(Command order, BattleGuestCharge source)
    {
        public readonly Command Order = order;
        public readonly BattleGuestCharge Source = source;
        public int Remaining = source.Duration();
        public int Elapsed;
    }

    private void AdvanceGuestCharge()
    {
        if (_charging == null)
        {
            return;
        }
        BattleUnit actor = Unit(_charging.Order.Slot);
        int? decrement = _charging.Source.Step(actor, ++_charging.Elapsed);
        if (!decrement.HasValue)
        {
            InterruptOrders(actor);
        }
        else
        {
            _charging.Remaining = Math.Max(0, _charging.Remaining - decrement.Value);
        }
    }

    private bool AbsorbChargeDamage(BattleUnit target, int amount)
    {
        return _charging is { Remaining: > 0 } charge && charge.Order.Slot == target.Slot && charge.Source.AbsorbDamage(amount);
    }

    private sealed class GuestCast(int slot, BattleGuestCommand command, int targets, BattleGuestLinks links)
    {
        public readonly int Slot = slot;
        public readonly BattleGuestCommand Command = command;
        public readonly int Targets = targets;
        public readonly BattleGuestLinks Links = links;
        public readonly Queue<BattleGuestCommand> Pending = new();
        public BattleGuestCommand Current = command;
        public IBattleGuestSeries? Series;
        public Func<BattleGuestSelection, BattleGuestCommand?>? Next;
        public int ResolvedTargets;
        public BattleGuestLinks? ActiveLinks => Current.UseWeapon && !ReferenceEquals(Current, Command) ? null : Links;
    }

    public bool HasGuests => _guests.Count != 0;
    public BattleGuestCommand? SelectedGuestCommand => SelectedAction == BattleActionKind.Spell ? _guestCommands.GetValueOrDefault(SelectedAbility) : null;
    internal BattleGuestCommand? GuestCommand(Command command)
    {
        if (command.Kind == BattleActionKind.Attack && !command.Reaction)
        {
            return _guestCast?.Slot == command.Slot ? _guestCast.Current : Unit(command.Slot).Guest?.WeaponCommand;
        }
        if (command.Kind != BattleActionKind.Spell || command.ReturnMagic)
        {
            return null;
        }
        BattleGuestCommand? ability = command.GuestOrder ?? _guestCommands.GetValueOrDefault(command.Ability);
        return _guestCast is { } cast && cast.Slot == command.Slot && ReferenceEquals(cast.Command, ability) ? cast.Current : ability;
    }

    private BattleAttack[] BindGuestAbilities(IBattleGuestProvider? provider, BattlePattern formation)
    {
        if (provider == null)
        {
            return _catalog.Abilities;
        }
        List<BattleAttack> abilities = [.. _catalog.Abilities];
        foreach (int slot in _progress.Party.Slots)
        {
            if ((uint)slot >= _progress.Party.Members.Length || provider.Enter(_progress.Party.Members[slot], Resources, formation) is not { } guest)
            {
                continue;
            }
            _guests.Add(slot, guest);
            _firstSpell.Add(slot, abilities.Count);
            foreach (BattleGuestCommand spell in guest.Spells)
            {
                if (spell.Cost < 0 || spell.Stock != null && spell.Spend == null || spell.Contacts <= 0 || spell.FollowUps.Any(step => step.Contacts <= 0))
                {
                    throw new InvalidDataException("A guest spell requires a valid cost transaction.");
                }
                _guestCommands.Add(abilities.Count, spell);
                abilities.Add(spell.Attack);
            }
        }
        return abilities.ToArray();
    }

    private bool CanCastGuest(BattleUnit actor, BattleGuestCommand spell)
    {
        return spell.UnavailableReason == null && actor.Mp >= spell.Cost && spell.Visible?.Invoke() != false && spell.Stock?.Invoke() is not <= 0 && spell.Available?.Invoke() != false &&
            (spell.RequiredCondition == 0 || actor.Has(spell.RequiredCondition)) &&
            (spell.Charge == null || _charging == null) && spell.HasSource?.Invoke(Units) != false &&
            ((spell.Attack.Category & 2) == 0 || !actor.Has(BattleCondition.Silence) && !Resources.Scene.Flags.HasFlag(BattleSceneFlags.NoMagic));
    }

    private void QueueAutomaticOrder(BattleUnit actor, int ability)
    {
        BattleGuestSelection context = GuestSelection(actor, 0);
        BattleGuestCommand? next = _guestCommands[ability].AutomaticTurn!(context);
        if (next == null)
        {
            QueueForcedAttack(actor);
            return;
        }
        int targets = context.Targets(next);
        PrepareOrder(actor);
        _commands.Enqueue(new Command(BattleActionKind.Spell, actor.Slot, targets, ability, GuestMagic) { GuestOrder = next });
    }

    private bool CommitGuestCommand(BattleUnit actor, BattleGuestCommand spell, Command order)
    {
        int targets = order.TargetMask;
        if (!CanCastGuest(actor, spell))
        {
            return false;
        }
        BattleGuestSelection selection = GuestSelection(actor, targets);
        BattleGuestCommand? selected = spell.SelectContact != null ? spell.SelectContact(selection) : spell;
        if (selected == null || selected.UnavailableReason != null)
        {
            return false;
        }
        int chosen = selected.SelectOwnTargets ? selection.Targets(selected) : targets;
        bool grouped = !selected.RandomTarget && System.Numerics.BitOperations.PopCount((uint)chosen) > 1;
        if (chosen == 0 || (spell.RequiresReach || selected.RequiresReach) && chosen > 15 && CannotReach(actor) || grouped && spell.GroupUses?.Invoke() is <= 0 || spell.Spend?.Invoke() == false)
        {
            return false;
        }
        if (grouped)
        {
            spell.SpendGroupUse?.Invoke();
        }
        if (spell.ConsumedCondition != 0)
        {
            RemoveStatuses(actor, (uint)spell.ConsumedCondition);
        }
        if (spell.AutomaticTurn != null)
        {
            actor.AutomaticAbility = order.Ability;
            actor.AutomaticImmunity = spell.AutomaticImmunity;
            return true;
        }
        BattleGuestOperation operation = spell.Execute?.Invoke(selection) ?? default;
        if (operation.Message != null)
        {
            SetBattleText(operation.Message, 3);
        }
        if (spell.ChangesStats)
        {
            // A shared stock can supply junctions for other participants.
            foreach (BattleUnit unit in Units)
            {
                if (unit.Guest?.Reproject is { } read)
                {
                    unit.RefreshGuest(read());
                    _guests[unit.Member!.Slot] = unit.Guest!;
                }
            }
        }
        if (operation.Complete)
        {
            spell.Completed?.Invoke();
            return true;
        }
        BattleGuestLinks links = operation.Links ?? spell.ActivateLinks?.Invoke(grouped) ?? new();
        _guestCast = new GuestCast(actor.Slot, spell, targets, links) { Current = selected, Next = selected.NextContact };
        for (int cast = 0; cast < links.Casts; cast++)
        {
            for (int i = cast == 0 ? 1 : 0; i < selected.Contacts; i++)
            {
                _guestCast.Pending.Enqueue(selected);
            }
            foreach (BattleGuestCommand step in selected.FollowUps)
            {
                for (int i = 0; i < step.Contacts; i++)
                {
                    _guestCast.Pending.Enqueue(step);
                }
            }
        }
        return true;
    }

    private bool ContinueGuestCast()
    {
        if (_guestCast is not { } cast || _currentCommand is not { } order)
        {
            return false;
        }
        BattleUnit actor = Unit(order.Slot);
        while (_pendingResult == null && actor.CanAct)
        {
            BattleGuestSelection selection = GuestSelection(actor, cast.Targets);
            bool newStep = false;
            if (!cast.Pending.TryDequeue(out BattleGuestCommand? step))
            {
                if (cast.Next?.Invoke(selection) is not { } nextStep)
                {
                    if (cast.Series is { } series && series.Resume(selection))
                    {
                        Performance = null;
                        _interaction = new InteractionWindow(series, order with { TargetMask = cast.Targets }, 0, null);
                        return true;
                    }
                    break;
                }
                newStep = true;
                cast.Next = nextStep.NextContact;
                step = nextStep;
                for (int i = 1; i < step.Contacts; i++)
                {
                    cast.Pending.Enqueue(step);
                }
            }
            int targets = step.SelectOwnTargets ? selection.Targets(step) : SelectTargets(cast.Targets, step.Attack.TargetsDead, step.Retarget);
            if (targets == 0)
            {
                continue;
            }
            if (step.RequiresReach && targets > 15 && CannotReach(actor))
            {
                continue;
            }
            cast.Current = step;
            cast.ResolvedTargets = 0;
            if (step.RandomTarget)
            {
                targets = RandomTarget(targets);
            }
            Command next = OfferCover(order with { TargetMask = targets }, step.Attack);
            StartContact(next, actor, step.Attack.Program, ReflectSpell(next.TargetMask, step.Attack), newStep);
            return true;
        }
        if (actor.Alive && cast.Command.CompletionHpCost is { } charge)
        {
            int amount = charge(actor.MaxHp);
            actor.Hp = Math.Max(0, actor.Hp - amount);
            actor.UpdateHealth();
            actor.ShowImpact(Frame, amount, false, 0);
            QueueFigures(Performance!, Frame);
        }
        cast.Command.Completed?.Invoke();
        _guestCast = null;
        return false;
    }

    private uint AbilityStatuses(BattleAttack attack)
    {
        return _currentCommand is { } command && GuestCommand(command) is { } guest
            ? (uint)guest.Statuses
            : _catalog.AddedStatuses[attack.AddedStatus];
    }

    private void FinishBattle()
    {
        if (HasGuests)
        {
            bool victory = Result == 1 && Rewards.Paid;
            List<BattleGuestResult> results = [];
            foreach (BattleUnit unit in Units.Where(unit => unit.Guest != null))
            {
                int slot = unit.Member!.Slot;
                BattleMemberReward? reward = Rewards.Members.GetValueOrDefault(slot);
                bool grantsAp = reward != null || victory && !unit.Expelled && unit.Guest!.SeparateAbilityPointRecipients;
                results.Add(new BattleGuestResult(slot, unit.Hp, unit.Mp, unit.GuestExitStatus ?? (BattleCondition)unit.Status, reward?.Experience ?? 0, grantsAp ? Rewards.AbilityPoints : 0)
                {
                    Gauge = unit.Guest!.Gauge?.Current
                });
            }
            foreach ((int slot, BattleMemberReward reward) in _guestProvider!.Settle(results, victory))
            {
                Rewards.UpdateGuest(slot, reward);
                _guests[slot].Stats.Level += reward.Levels;
                _guests[slot].Stats.Experience += reward.Experience;
            }
        }
        Finished = true;
    }
}
