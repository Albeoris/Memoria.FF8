using Memoria.Battle;

namespace Memoria.FF7.Runtime;

public sealed record Ff7VisitorMenu(IReadOnlyList<Ff7BattleSpell> Spells)
{
    public IReadOnlyList<BattleTechnique> Techniques { get; init; } = [];
    public IReadOnlyDictionary<byte, string> SpellNames { get; init; } = new Dictionary<byte, string>();
    public IReadOnlyList<string> Unavailable { get; init; } = [];
    public CombatTheft Theft { get; init; }
    public IReadOnlySet<ushort> DoubleCastSpells { get; init; } = new HashSet<ushort>();

    internal bool CanCastTwice(ushort? first, int mp)
    {
        int cheapest = int.MaxValue;
        int? reserved = null;
        foreach (Ff7BattleSpell spell in Spells)
        {
            if (!DoubleCastSpells.Contains(spell.AttackId))
            {
                continue;
            }
            cheapest = Math.Min(cheapest, spell.Attack.CastingCost);
            if (first == spell.AttackId)
            {
                reserved = spell.Attack.CastingCost;
            }
        }
        return cheapest <= mp && (first.HasValue ? reserved : cheapest) <= mp - cheapest;
    }

    internal void Validate()
    {
        if (Spells.Select(spell => spell.AttackId).Distinct().Count() != Spells.Count || Spells.Any(spell => !Ff7NativeBattleActionResolver.SupportsResidentAttack(spell.Attack)))
        {
            throw new InvalidDataException("A visiting FFVII participant requires unique supported commands.");
        }
    }
}

/// <summary>A visiting combatant in a story slot, using the host command transaction and battle animations.</summary>
public sealed record Ff7BattleVisitor(int StoryCharacter, string Name, ushort Hp, ushort MaximumHp, ushort Mp, ushort MaximumMp, Ff7BattlePlayerStats Stats, Ff7VisitorMenu Commands)
{
    public int? OriginSlot { get; init; }
    public CombatCondition UnmappedConditions { get; init; }
    public byte WeaponStatusThreshold { get; init; }
    public CombatGaugeRules? Gauge { get; init; }
    public Ff7VisitorMenu? ActiveCommands { get; init; }

    internal Dictionary<byte, int> GroupUses() => Commands.Spells.Concat(ActiveCommands?.Spells ?? []).Where(spell => (spell.Attack.TargetFlags & 8) != 0).DistinctBy(spell => spell.AttackId).ToDictionary(spell => spell.AttackId, _ => Ff7NativeBattleAll.UnlimitedUses);

    internal void Validate()
    {
        if (string.IsNullOrWhiteSpace(Name) || MaximumHp == 0 || Hp > MaximumHp || Mp > MaximumMp || Stats.Actor.Level == 0 ||
            ActiveCommands != null && Gauge == null)
        {
            throw new InvalidDataException("A visiting FFVII participant requires a complete battle profile.");
        }
        Commands.Validate();
        ActiveCommands?.Validate();
    }
}

public sealed partial class Ff7BattleSession
{
    private readonly Dictionary<int, Ff7BattleVisitor> visitors = [];

    public bool IsVisitor(int slot) => visitors.ContainsKey(slot);

    private bool VisitorIsZombie(int slot) => visitors.TryGetValue(slot, out Ff7BattleVisitor? visitor) && (visitor.UnmappedConditions & CombatCondition.Zombie) != 0;

    public string? VisitorCommandName(int slot, byte command, ushort argument)
    {
        Ff7BattleQueuedCommand? active = state.Action?.Command;
        bool? useTrance = active != null && active.ActorSlot == slot && active.CommandId == command && active.Argument == argument ? active.ActiveVisitorMenu : null;
        Ff7VisitorMenu? menu = VisitorCommands(slot, useTrance);
        if (menu == null)
        {
            return null;
        }
        return (Ff7BattleCommand)command switch
        {
            Ff7BattleCommand.Magic when argument <= byte.MaxValue => menu.SpellNames.GetValueOrDefault((byte)argument),
            Ff7BattleCommand.Technique when argument < menu.Techniques.Count => menu.Techniques[argument].Name,
            _ => null
        };
    }

    private Ff7VisitorMenu? VisitorCommands(int slot, bool? activeMenu = null)
    {
        if (!visitors.TryGetValue(slot, out Ff7BattleVisitor? visitor))
        {
            return null;
        }
        bool active = activeMenu ?? Actor(slot).VisitorGauge?.Active == true;
        return active && visitor.ActiveCommands != null ? visitor.ActiveCommands : visitor.Commands;
    }

    private IEnumerable<Ff7BattleCommand> GrantedCommands(int slot, Ff7VisitorMenu? visitor)
    {
        if (visitor != null)
        {
            if (visitor.Theft != CombatTheft.None)
            {
                yield return visitor.Theft == CombatTheft.Mug ? Ff7BattleCommand.Mug : Ff7BattleCommand.Steal;
            }
            yield break;
        }
        foreach (Ff7NativeBattleCommandGrant grant in NativeCommandGrants(slot))
        {
            yield return (Ff7BattleCommand)grant.Command;
        }
    }

    private void SpendVisitorGauge(Ff7BattleQueuedCommand command)
    {
        if (visitors.GetValueOrDefault(command.ActorSlot)?.Gauge is { } rules && Actor(command.ActorSlot) is { VisitorGauge: { Active: true } gauge } actor)
        {
            bool doubleCast = command.CommandId == (byte)Ff7BattleCommand.Magic && VisitorCommands(command.ActorSlot, command.ActiveVisitorMenu)?.DoubleCastSpells.Contains(command.Argument) == true;
            Replace(actor with { VisitorGauge = rules.Spend(gauge, doubleCast) });
        }
    }

    private Ff7BattleActorState RestoreVisitor(Ff7BattleActorState actor)
    {
        Ff7BattleVisitor? visitor = visitors.GetValueOrDefault(actor.Actor.Slot);
        if (actor.VisitorOriginSlot.HasValue && actor.VisitorOriginSlot != visitor?.OriginSlot)
        {
            throw new InvalidDataException("A saved visitor's source party member has changed.");
        }
        if (visitor?.OriginSlot is int owner && actor.VisitorOriginSlot == null)
        {
            actor = actor with { VisitorOriginSlot = owner };
        }
        CombatGaugeRules? rules = visitor?.Gauge;
        if (actor.VisitorGauge.HasValue && rules == null)
        {
            throw new InvalidDataException("A saved visitor gauge requires its source battle profile.");
        }
        if (visitor != null && !actor.VisitorGauge.HasValue)
        {
            // Older encounters stored only the host's unused Limit gauge.
            Dictionary<byte, int> uses = visitor.GroupUses();
            if (actor.AllUses != null)
            {
                foreach ((byte ability, int remaining) in actor.AllUses)
                {
                    uses[ability] = remaining;
                }
            }
            return actor with { VisitorGauge = rules?.Initial, LimitGauge = 0, AllUses = uses };
        }
        return actor;
    }

    private void BindVisitors(IReadOnlyList<Ff7BattleVisitor>? participants, int[] partyIds, IReadOnlyList<Ff7BattleGuestSlotState>? guests)
    {
        HashSet<int> owners = [];
        foreach (Ff7BattleVisitor participant in participants ?? [])
        {
            int slot = Array.IndexOf(partyIds, participant.StoryCharacter);
            participant.Validate();
            if (participant.OriginSlot is int owner && (owner < 0 || !owners.Add(owner)))
            {
                throw new InvalidOperationException("Each visiting party member may occupy only one active slot.");
            }
            if (slot < 0 || guests?.Any(guest => guest.Binding.HostSlot == slot) == true || !visitors.TryAdd(slot, participant))
            {
                throw new InvalidOperationException("Each visiting combatant must occupy a distinct current FFVII party slot.");
            }
        }
        sourceInventory = new TechniqueInventory(visitors.Values.SelectMany(visitor => visitor.Commands.Techniques.Concat(visitor.ActiveCommands?.Techniques ?? [])));
    }
}

public sealed partial class Ff7Session
{
    public Func<int[], IReadOnlyList<Ff7BattleVisitor>>? ReadBattleVisitors { get; set; }
}
