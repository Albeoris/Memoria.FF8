using System.Buffers.Binary;
using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public enum Ff7BattleCommand : byte
{
    Attack = 1,
    Magic = 2,
    Summon = 3,
    Item = 4,
    Steal = 5,
    Sense = 6,
    Coin = 7,
    Throw = 8,
    Morph = 9,
    Deathblow = 0x0A,
    Manipulate = 0x0B,
    Mime = 0x0C,
    EnemySkill = 0x0D,
    Mug = 0x11,
    SlashAll = 0x18,
    DoubleCut = 0x19,
    Flash = 0x1A,
    FourCut = 0x1B,
    ControlledEnemy = 0x20,
    Limit = 0x14,
    Change = 0x12,
    Defend = 0x13,
    Technique = 0x25
}

public sealed record Ff7BattleCommandOption(Ff7BattleCommand Command, ushort Argument, ushort ValidTargets, bool SelectSingle, bool DefaultsToEnemies, int Cost = 0, int GroupUses = 0)
{
    public bool AllTargets { get; init; }
    public int? RemainingUses { get; init; }
    public int QuadraMagicUses { get; init; }
    public int QuadraMagicCasts { get; init; }
    public ushort? MaximumCoinUnits { get; init; }
    public int? MagicStockCapacity { get; init; }
    public ushort? CandidateTargets { get; init; }
    public string? DisplayName { get; init; }
    public string? Category { get; init; }
    public string? UnsupportedReason { get; init; }
    public bool CapabilityPending { get; init; }
    public bool HealingWeapon { get; init; }
}

public sealed partial class Ff7BattleSession
{
    private CommandMenuCache? playerMenuCache;
    private CommandMenuCache? autoPlayMenuCache;
    private bool useAutoPlayCommandScope;
    private readonly NativeCommandLoadout?[] nativeCommandLoadouts = new NativeCommandLoadout?[3];

    public IReadOnlyList<Ff7NativeBattleCommandGrant> NativeCommandGrants(int slot)
    {
        if (IsVisitor(slot))
        {
            return [];
        }
        if ((uint)slot >= nativeCommandLoadouts.Length || characters[slot] is not { } character)
        {
            throw new ArgumentOutOfRangeException(nameof(slot));
        }
        NativeCommandLoadout loadout = ReadNativeCommandLoadout(slot);
        return loadout.Grants ??= Ff7NativeBattleCommandGrants.Read(character, kernel);
    }

    private IReadOnlyList<Ff7BattleSpell> NativeBattleSpells(int slot, bool? activeMenu = null)
    {
        if (VisitorCommands(slot, activeMenu) is { } menu)
        {
            return menu.Spells;
        }
        NativeCommandLoadout loadout = ReadNativeCommandLoadout(slot);
        return loadout.Spells ??= Ff7NativeBattleSpells.Read(characters[slot]!, kernel);
    }

    private NativeCommandLoadout ReadNativeCommandLoadout(int slot)
    {
        Ff7CharacterState? character = characters[slot];
        ArgumentNullException.ThrowIfNull(character);
        if (nativeCommandLoadouts[slot] is not { } loadout || !loadout.Matches(character))
        {
            nativeCommandLoadouts[slot] = loadout = new(character);
        }
        return loadout;
    }

    private sealed class NativeCommandLoadout(Ff7CharacterState character)
    {
        private readonly int characterId = character.Id;
        private readonly byte[] characterRecord = character.NativeRecord.ToArray();
        public IReadOnlyList<Ff7NativeBattleCommandGrant>? Grants { get; set; }
        public IReadOnlyList<Ff7BattleSpell>? Spells { get; set; }
        public IReadOnlyList<Ff7BattleSummon>? Summons { get; set; }

        public bool Matches(Ff7CharacterState current)
        {
            return characterId == current.Id && characterRecord.AsSpan().SequenceEqual(current.NativeRecord);
        }
    }

    public IReadOnlyList<Ff7BattleCommandOption> Commands(int slot)
    {
        return ReadCommandMenu(slot, autoPlay: false).All;
    }

    public IReadOnlyList<Ff7BattleCommandOption> PlayerMenuCommands(int slot)
    {
        return ReadCommandMenu(slot, autoPlay: false).Visible;
    }

    public IReadOnlyList<Ff7BattleCommandOption> AutoPlayCommands(int slot)
    {
        return ReadCommandMenu(slot, autoPlay: true).All;
    }

    private CommandMenu ReadCommandMenu(int slot, bool autoPlay)
    {
        if (ReadReadyPlayer() is not { } source || source.Actor.Slot != slot)
        {
            playerMenuCache = null;
            autoPlayMenuCache = null;
            useAutoPlayCommandScope = false;
            return CommandMenu.Empty;
        }
        IFf7BattleGuestAttack? provider = GetGuestAttack(slot);
        IFf7BattleGuestAbilities? abilities = provider as IFf7BattleGuestAbilities;
        object? token = abilities?.CommandMenuState;
        NativeCommandLoadout loadout = ReadNativeCommandLoadout(slot);
        ref CommandMenuCache? cache = ref (autoPlay ? ref autoPlayMenuCache : ref playerMenuCache);
        bool cacheable = provider is null || token is not null;
        if (cacheable && cache is { } cached && cached.Matches(this, source, provider, token, loadout))
        {
            useAutoPlayCommandScope = autoPlay && token is not null;
            return cached.Menu;
        }

        Ff7BattleCommandOption[] options = BuildCommands(slot, autoPlay);
        CommandMenu menu = new(Array.AsReadOnly(options), autoPlay ? [] : Array.AsReadOnly(Array.FindAll(options, static option => (option.CandidateTargets ?? option.ValidTargets) != 0 || option.UnsupportedReason is not null)));
        object? completedToken = abilities?.CommandMenuState;
        cache = provider is null || completedToken is not null ? new(this, source, provider, completedToken, loadout, menu) : null;
        useAutoPlayCommandScope = autoPlay && completedToken is not null;
        return menu;
    }

    private Ff7BattleCommandOption? ReadAvailableCommand(int slot, Ff7BattleCommand command, ushort argument)
    {
        if (useAutoPlayCommandScope)
        {
            Ff7BattleCommandOption? scoped = AutoPlayCommands(slot).SingleOrDefault(option => option.Command == command && option.Argument == argument);
            if (scoped is not null)
            {
                return scoped;
            }
        }
        return Commands(slot).SingleOrDefault(option => option.Command == command && option.Argument == argument);
    }

    private readonly record struct CommandMenu(IReadOnlyList<Ff7BattleCommandOption> All, IReadOnlyList<Ff7BattleCommandOption> Visible)
    {
        public static CommandMenu Empty { get; } = new([], []);
    }

    private readonly record struct CommandMenuActor(int Identity, Ff7BattleAiActor Actor, Ff7BattleGuestVitalsBinding? GuestBinding, ushort? OriginSavedStatuses, Ff7BattleParameterOperation? ParameterStatus, bool ParameterStatusInitialized, int? ManipulationController, bool PlayerTheftConsumed, uint LearnedEnemySkills)
    {
        public CommandMenuActor(Ff7BattleSession session, Ff7BattleActorState actor)
            : this(actor.Identity, actor.Actor, session.GetGuestBinding(actor.Actor.Slot), actor.OriginSavedStatuses, actor.ParameterStatus, actor.ParameterStatusInitialized, actor.ManipulationController, actor.PlayerTheftConsumed, actor.LearnedEnemySkills)
        {
        }
    }

    private sealed class CommandMenuCache
    {
        private readonly int slot;
        private readonly IFf7BattleGuestAttack? provider;
        private readonly object? token;
        private readonly CommandMenuActor[] actors;
        private readonly Ff7InventorySlot[] inventory;
        private readonly uint? coinGil;
        private readonly NativeCommandLoadout loadout;
        private readonly byte limitGauge;
        private readonly bool activeMenu;
        private readonly object? visitorSpent;
        private readonly KeyValuePair<byte, int>[] allUses;
        private readonly KeyValuePair<byte, int>[] summonUses;
        private readonly KeyValuePair<byte, int>[] quadraMagicUses;

        public CommandMenu Menu { get; }

        public CommandMenuCache(Ff7BattleSession session, Ff7BattleActorState source, IFf7BattleGuestAttack? provider, object? token, NativeCommandLoadout loadout, CommandMenu menu)
        {
            slot = source.Actor.Slot;
            this.provider = provider;
            this.token = token;
            this.loadout = loadout;
            actors = Array.ConvertAll(session.state.Actors, actor => new CommandMenuActor(session, actor));
            inventory = session.state.Inventory.ToArray();
            coinGil = menu.All.Any(option => option.Command == Ff7BattleCommand.Coin) ? session.BattleGil : null;
            limitGauge = source.LimitGauge;
            activeMenu = source.VisitorGauge?.Active == true;
            visitorSpent = session.state.VisitorStockSpent;
            allUses = source.AllUses?.ToArray() ?? [];
            summonUses = source.SummonUses?.ToArray() ?? [];
            quadraMagicUses = source.QuadraMagicUses?.ToArray() ?? [];
            Menu = menu;
        }

        public bool Matches(Ff7BattleSession session, Ff7BattleActorState source, IFf7BattleGuestAttack? selectedProvider, object? selectedToken, NativeCommandLoadout currentLoadout)
        {
            if (activeMenu != (source.VisitorGauge?.Active == true) || !ReferenceEquals(visitorSpent, session.state.VisitorStockSpent))
            {
                return false;
            }
            if (slot != source.Actor.Slot || !ReferenceEquals(provider, selectedProvider) || !ReferenceEquals(token, selectedToken) || !ReferenceEquals(loadout, currentLoadout) || actors.Length != session.state.Actors.Length || !inventory.AsSpan().SequenceEqual(session.state.Inventory) || coinGil is uint priorGil && priorGil != session.BattleGil || limitGauge != source.LimitGauge || !SameUses(allUses, source.AllUses) || !SameUses(summonUses, source.SummonUses) || !SameUses(quadraMagicUses, source.QuadraMagicUses))
            {
                return false;
            }

            for (int index = 0; index < actors.Length; index++)
            {
                if (actors[index] != new CommandMenuActor(session, session.state.Actors[index]))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool SameUses(KeyValuePair<byte, int>[] previous, Dictionary<byte, int>? current)
        {
            if (previous.Length != (current?.Count ?? 0))
            {
                return false;
            }
            foreach (KeyValuePair<byte, int> use in previous)
            {
                if (!current!.TryGetValue(use.Key, out int remaining) || remaining != use.Value)
                {
                    return false;
                }
            }
            return true;
        }
    }

    private Ff7BattleCommandOption[] BuildCommands(int slot, bool autoPlay)
    {
        if (ControlledEnemySlot(slot) is int enemySlot)
        {
            return ControlledEnemyCommands(Actor(enemySlot));
        }
        Ff7BattleActorState actor = Actor(slot);
        Ff7BattlePlayerStats stats = party[slot]!.Value;
        List<Ff7BattleCommandOption> commands = [];
        if (!IsVisitor(slot) && (actor.Actor.Statuses & Ff7NativeBattleStatuses.Frog) == 0 && Ff7NativeBattleLimits.IsReady(actor.LimitGauge) && limits.Count != 0)
        {
            foreach (byte limit in Ff7NativeBattleLimits.ReadLearnedIds(characters[slot]!, kernel))
            {
                if (CanUseLimit(actor, limit))
                {
                    commands.Add(Option(Ff7BattleCommand.Limit, limit, limits[limit - 0x80].TargetFlags));
                }
            }
        }
        if (commands.Count == 0)
        {
            if (!IsVisitor(slot) && (actor.Actor.Statuses & Ff7NativeBattleStatuses.Frog) == 0 && ResidentPlayerStats(slot) is not null && Ff7NativeBattleCommandGrants.ReadAttackReplacement(characters[slot]!, kernel) is { } replacement)
            {
                byte flags = WeaponTargetFlags(replacement, stats);
                commands.Add(Option(replacement, 0, flags) with { AllTargets = (flags & 0x14) == 0x14 });
            }
            else
            {
                commands.Add(Option(Ff7BattleCommand.Attack, 0, WeaponTargetFlags(Ff7BattleCommand.Attack, stats)));
            }
        }
        foreach (Ff7BattleSpell spell in NativeBattleSpells(slot))
        {
            if (Ff7NativeBattleStatuses.CanUseCommand(actor.Actor.Statuses, (byte)Ff7BattleCommand.Magic, spell.AttackId, spell.Attack.CastingCost, actor.Actor.Conditions) && CanSpendCastingCost(actor, spell.Attack))
            {
                Ff7LinkedCommandEffect quadra = QuadraMagicProfile(slot, (byte)Ff7BattleCommand.Magic, spell.AttackId);
                commands.Add(Option(Ff7BattleCommand.Magic, spell.AttackId, spell.Attack.TargetFlags, spell.Attack.CastingCost, Ff7NativeBattleActionResolver.IsRevival(spell.Attack)) with { GroupUses = actor.AllUses?.GetValueOrDefault(spell.AttackId) ?? 0, QuadraMagicUses = QuadraMagicUses(actor, quadra), QuadraMagicCasts = quadra.QuadraMagicCasts });
            }
        }
        foreach (Ff7BattleSummon summon in NativeBattleSummons(slot))
        {
            int uses = SummonUses(actor, summon);
            Ff7LinkedCommandEffect quadra = QuadraMagicProfile(slot, (byte)Ff7BattleCommand.Summon, summon.AttackId);
            int quadraUses = QuadraMagicUses(actor, quadra);
            if ((uses > 0 || quadraUses > 0) && CanSpendCastingCost(actor, summon.Attack) && HasSummonResources(summon.AttackId))
            {
                Ff7BattleCommandOption option = Option(Ff7BattleCommand.Summon, summon.AttackId, summon.Attack.TargetFlags, summon.Attack.CastingCost);
                commands.Add(option with { AllTargets = true, RemainingUses = uses, QuadraMagicUses = quadraUses, QuadraMagicCasts = quadra.QuadraMagicCasts });
            }
        }
        foreach (Ff7InventorySlot item in state.Inventory)
        {
            if (item.Quantity > 0 && ReadBattleItem((ushort)item.ItemId) is { } attack)
            {
                commands.Add(Option(Ff7BattleCommand.Item, (ushort)item.ItemId, attack.TargetFlags, item.Quantity, Ff7NativeBattleActionResolver.IsRevival(attack)));
            }
        }
        commands.Add(new(Ff7BattleCommand.Change, 0, (ushort)(1 << slot), true, false));
        commands.Add(new(Ff7BattleCommand.Defend, 0, (ushort)(1 << slot), true, false));
        if (IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null)
        {
            IFf7BattleGuestAttack? guestAttack = GetGuestAttack(slot);
            IFf7BattleGuestItems? items = guestAttack as IFf7BattleGuestItems;
            List<Ff7BattleCommandOption> guest = items?.HasOriginItems == true ? [] : commands.Where(option => option.Command == Ff7BattleCommand.Item).ToList();
            if (guestAttack is not null)
            {
                string? attackReason = guestAttack.PlayerAttackUnsupportedReason;
                ushort targets = attackReason is null ? Mask(state.Actors.Where(target => target.Actor.Slot >= 4 && IsAlive(target) && (target.Actor.Conditions & 8) != 0 && guestAttack.Supports(DescribeGuestTarget(target.Actor.Slot)) && GuestPlayerTheftUnavailableReason(guestAttack, target.Actor.Slot) is null)) : (ushort)0;
                guest.Insert(0, new(Ff7BattleCommand.Attack, 0, targets, true, true) { UnsupportedReason = attackReason });
                if (guestAttack is not IFf7BattleGuestAbilities && guestAttack is IFf7BattleGuestLimit { LimitReady: true } limit)
                {
                    ushort limitTargets = Mask(state.Actors.Where(target => GuestLimitTarget(limit, target)));
                    if (limitTargets != 0)
                    {
                        guest.Insert(0, new(Ff7BattleCommand.Limit, 0, limitTargets, true, true));
                    }
                }
                if (guestAttack is IFf7BattleGuestAbilities abilities)
                {
                    int abilityIndex = 1;
                    foreach (Ff7BattleGuestAbility ability in autoPlay ? abilities.ReadAutoPlayAbilities() : abilities.Abilities)
                    {
                        bool enemies = (ability.TargetFlags & 2) != 0;
                        bool locked = (ability.TargetFlags & 0x10) != 0;
                        bool single = (ability.TargetFlags & 4) == 0 || (ability.TargetFlags & 8) != 0;
                        ushort candidates = Mask(state.Actors.Where(target => target.Actor.Slot != 3 && (!ability.SelfTargetOnly || target.Actor.Slot == slot) && ((target.Actor.Conditions & 8) != 0 || ability.CanTargetDead && target.Actor.Slot < 3) && (ability.CanTargetDead ? GuestRevivalTarget(target) : Ff7GuestBattleStatuses.IsLivingTarget(target.Actor, ability.CanTargetPetrified)) && (!locked || (target.Actor.Slot >= 4) == enemies)));
                        ushort abilityTargets = Mask(state.Actors.Where(target => (candidates & (1 << target.Actor.Slot)) != 0 && abilities.SupportsAbility(ability.Command, ability.Ability, DescribeGuestTarget(target.Actor.Slot))));
                        string? reason = ability.UnsupportedReason;
                        if (reason is null && ability.RequiresMagic && !Ff7GuestBattleStatuses.CanCastMagic(actor.Actor.Statuses))
                        {
                            reason = "The character's current status prevents using this ability.";
                        }
                        if (reason is null && candidates == 0)
                        {
                            reason = "No valid target is available for this ability.";
                        }
                        guest.Insert(abilityIndex++, new(ability.Command, ability.Ability, abilityTargets, single, enemies, ability.Stock) { AllTargets = ability.AllTargets, CandidateTargets = candidates, DisplayName = ability.Name, Category = ability.Category, MagicStockCapacity = ability.MagicStockCapacity, UnsupportedReason = reason, CapabilityPending = reason is null && ability.CapabilityPending });
                    }
                }
                else if (guestAttack is IFf7BattleGuestMagic magic && Ff7GuestBattleStatuses.CanCastMagic(actor.Actor.Statuses))
                {
                    int magicIndex = 1;
                    foreach (ushort ability in magic.MagicIds)
                    {
                        ushort magicTargets = Mask(state.Actors.Where(target => IsAlive(target) && (target.Actor.Conditions & 8) != 0 && SupportsGuestAbility(guestAttack, ability, DescribeGuestTarget(target.Actor.Slot))));
                        if (magicTargets != 0)
                        {
                            guest.Insert(magicIndex++, new(Ff7BattleCommand.Magic, ability, magicTargets, true, (magicTargets & 0x3F0) != 0, magic.MagicStock(ability)));
                        }
                    }
                }
            }
            if (items?.HasOriginItems == true)
            {
                guest.AddRange(GuestItemOptions(items, autoPlay));
            }
            return guest.ToArray();
        }
        Ff7VisitorMenu? visitor = VisitorCommands(slot);
        if (visitor != null)
        {
            TechniqueInventory inventory = CurrentVisitorInventory();
            for (int index = 0; index < visitor.Techniques.Count; index++)
            {
                BattleTechnique technique = visitor.Techniques[index];
                if (!technique.InCurrentForm(actor.VisitorGauge, visitor.Techniques))
                {
                    continue;
                }
                string? reason = TechniqueUnavailable(technique, actor, inventory);
                byte flags = Ff7BattleProfile.Targets(technique.Targets, selectable: true);
                Ff7BattleCommandOption option = Option(Ff7BattleCommand.Technique, checked((ushort)index), flags, technique.Cost);
                if (reason == null && technique.Meal is { } meal)
                {
                    option = option with { ValidTargets = MealTargets(option.ValidTargets, meal, out reason) };
                }
                if (autoPlay && reason != null)
                {
                    continue;
                }
                commands.Add(option with
                {
                    Category = technique.Category,
                    DisplayName = technique.Name,
                    UnsupportedReason = reason,
                    ValidTargets = reason == null ? option.ValidTargets : (ushort)0,
                    AllTargets = technique.Targets.Scope == TargetScope.Group,
                    RemainingUses = technique.Stock is { } stock ? inventory.Available(stock) : null
                });
            }
        }
        foreach (Ff7BattleCommand command in GrantedCommands(slot, visitor))
        {
            if (commands.Any(option => option.Command == command))
            {
                continue;
            }
            string name = commandResources?.Name((byte)command) ?? command.ToString();
            if (command == Ff7BattleCommand.EnemySkill)
            {
                foreach (byte skill in NativeEnemySkills(slot))
                {
                    Ff7BattleAttack attack = ReadKernelAttack(0x48 + skill);
                    if (CanSpendCastingCost(actor, attack))
                    {
                        commands.Add(Option(command, skill, attack.TargetFlags, attack.CastingCost) with { AllTargets = (attack.TargetFlags & 0x40) != 0 });
                    }
                }
                continue;
            }
            if (command == Ff7BattleCommand.Sense)
            {
                commands.Add(Option(command, 0, 0x13) with { DisplayName = name, Category = name });
                continue;
            }
            if (command == Ff7BattleCommand.Throw)
            {
                foreach (Ff7BattleInventorySlot weapon in ThrowableWeapons())
                {
                    string itemName = systemMessages?.ItemName(weapon.ItemId) ?? weapon.ItemId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    commands.Add(Option(command, weapon.ItemId, NativeResourceTargetFlags(command), weapon.Quantity) with { DisplayName = itemName, Category = name });
                }
                if (!commands.Any(option => option.Command == command))
                {
                    commands.Add(new(command, 0, 0, true, true) { DisplayName = name, Category = name, UnsupportedReason = "There are no weapons available to throw." });
                }
                continue;
            }
            if (command == Ff7BattleCommand.Mime)
            {
                commands.Add(new(command, 0, (ushort)(1 << slot), true, false) { DisplayName = name, Category = name });
                continue;
            }
            if (command == Ff7BattleCommand.Coin)
            {
                Ff7BattleCommandOption option = Option(command, 0, NativeResourceTargetFlags(command));
                ushort available = MaximumCoinUnits();
                commands.Add(option with { DisplayName = name, Category = name, AllTargets = true, MaximumCoinUnits = available, UnsupportedReason = available == 0 ? "There is not enough gil to throw." : null });
                continue;
            }
            if (command is Ff7BattleCommand.Morph or Ff7BattleCommand.Deathblow)
            {
                Ff7BattleCommandOption option = Option(command, 0, stats.AttackTargetFlags) with { DisplayName = name, Category = name };
                if (command == Ff7BattleCommand.Morph)
                {
                    ushort valid = Mask(state.Actors.Where(target => (option.ValidTargets & 1 << target.Actor.Slot) != 0 && MorphUnavailableReason(target.Actor.Slot) is null));
                    string? reason = valid == 0 && option.ValidTargets != 0 ? state.Actors.Where(target => (option.ValidTargets & 1 << target.Actor.Slot) != 0).Select(target => MorphUnavailableReason(target.Actor.Slot)).FirstOrDefault() : null;
                    option = option with { ValidTargets = valid, UnsupportedReason = reason };
                }
                commands.Add(option);
                continue;
            }
            if (IsPlayerTheftCommand((byte)command))
            {
                Ff7BattleCommandOption option = Option(command, 0, stats.AttackTargetFlags) with { DisplayName = name, Category = name };
                ushort valid = Mask(state.Actors.Where(target => (option.ValidTargets & 1 << target.Actor.Slot) != 0 && PlayerTheftUnavailableReason(target.Actor.Slot) is null));
                string? reason = valid == 0 && option.ValidTargets != 0 ? state.Actors.Where(target => (option.ValidTargets & 1 << target.Actor.Slot) != 0).Select(target => PlayerTheftUnavailableReason(target.Actor.Slot)).FirstOrDefault() : null;
                commands.Add(option with { ValidTargets = valid, UnsupportedReason = reason });
                continue;
            }
            if (command == Ff7BattleCommand.Manipulate)
            {
                commands.Add(Option(command, 0, ManipulateTargetFlags) with { DisplayName = name, Category = name });
                continue;
            }
            commands.Add(new(command, 0, 0, true, false) { DisplayName = name, Category = "Command", UnsupportedReason = $"{name} is not supported yet." });
        }
        List<Ff7BattleCommandOption> menu = new(commands.Count);
        foreach (Ff7BattleCommandOption option in commands)
        {
            byte id = MenuCommandId(slot, option.Command, option.Argument);
            int cost = option.Command is Ff7BattleCommand.Magic or Ff7BattleCommand.Summon or Ff7BattleCommand.EnemySkill ? option.Cost : 0;
            if (!Ff7NativeBattleStatuses.CanUseCommand(actor.Actor.Statuses, (byte)option.Command, option.Argument, cost, actor.Actor.Conditions))
            {
                continue;
            }
            Ff7BattleCommandOption entry = Ff7NativeBattleAll.SupportsMegaAllGrouping(option.Command) ? option with { GroupUses = GroupUses(actor, option.Command) } : option;
            if (option.Command == Ff7BattleCommand.Magic && visitor != null)
            {
                entry = entry with { DisplayName = visitor.SpellNames.GetValueOrDefault(checked((byte)option.Argument)) };
            }
            menu.Add(id == (byte)option.Command ? entry : entry with { Category = commandResources?.Name(id) });
        }
        if (!autoPlay && visitor != null)
        {
            for (int index = 0; index < visitor.Unavailable.Count; index++)
            {
                string name = visitor.Unavailable[index];
                menu.Add(new(Ff7BattleCommand.Magic, checked((ushort)(ushort.MaxValue - index)), 0, true, false) { DisplayName = name, UnsupportedReason = $"{name} has no compatible FFVII battle operation." });
            }
        }
        return menu.ToArray();

        Ff7BattleCommandOption Option(Ff7BattleCommand command, ushort argument, byte flags, int cost = 0, bool revive = false)
        {
            if (flags == 0)
            {
                return new(command, argument, (ushort)(1 << slot), false, false, cost);
            }
            bool enemies = (flags & 2) != 0;
            bool locked = (flags & 0x10) != 0 || revive;
            bool closeRange = (flags & 0x20) != 0 && kernel[0].Data.Span[(int)command * 8] == 7;
            Ff7BattleAttack? recovery = command switch
            {
                Ff7BattleCommand.Magic => ReadCasterSpell(slot, argument),
                Ff7BattleCommand.Item => ReadBattleItem(argument),
                Ff7BattleCommand.EnemySkill => ReadKernelAttack(0x48 + argument),
                Ff7BattleCommand.Limit => limits[argument - 0x80],
                _ => null
            };
            uint removed = Ff7NativeBattleStatuses.ReadRecordMode(recovery) == 1 ? Ff7NativeBattleStatuses.ReadRecordMask(recovery) : 0;
            bool healingWeapon = command == Ff7BattleCommand.Attack && stats.Attack.Healing;
            ushort validTargets = Mask(state.Actors.Where(target => (healingWeapon || !IsGuestVitalsSlot(target.Actor.Slot) || SupportsResidentCommandOnGuest(command, argument, recovery)) && (!locked || (target.Actor.Slot >= 4) == enemies) && ValidRecipient(target)));
            return new(command, argument, validTargets, (flags & 4) == 0 || (flags & 8) != 0, enemies, cost) { HealingWeapon = healingWeapon };

            bool ValidRecipient(Ff7BattleActorState target)
            {
                if (closeRange && IsCoveredEnemy(target.Actor))
                {
                    return false;
                }
                if ((target.Actor.Statuses & Ff7NativeBattleActionResolver.Death) != 0)
                {
                    return target.Actor.Slot < 3 && (removed & Ff7NativeBattleActionResolver.Death) != 0;
                }
                return !revive && (target.Actor.Conditions & 8) != 0 && (IsAlive(target) || (target.Actor.Statuses & removed & 0x4000) != 0);
            }
        }
    }

    public bool Submit(int slot, Ff7BattleCommand command, ushort argument, ushort targets, bool group = false)
    {
        if (MenuCommandId(slot, command, argument) != (byte)command)
        {
            return false;
        }
        if (command == Ff7BattleCommand.Magic && !submittingMagicSequence)
        {
            int maximum = MaximumMagicCasts(slot, argument);
            if (maximum > 1)
            {
                int casts = AffordableMagicCasts(slot, argument, maximum);
                return SubmitMagicSequence(slot, argument, Enumerable.Repeat(targets, casts).ToArray(), Enumerable.Repeat(group, casts).ToArray());
            }
        }
        if ((IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null) && command == Ff7BattleCommand.Attack && argument == 0 && !group && System.Numerics.BitOperations.IsPow2((uint)targets))
        {
            return SubmitGuestAttack(slot, System.Numerics.BitOperations.TrailingZeroCount((uint)targets));
        }
        if ((IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null) && command == Ff7BattleCommand.Limit)
        {
            return argument == 0 && !group && System.Numerics.BitOperations.IsPow2(targets) && SubmitGuestLimit(slot, System.Numerics.BitOperations.TrailingZeroCount(targets));
        }
        if ((IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null) && command == Ff7BattleCommand.Magic)
        {
            return SubmitGuestMagicTargets(slot, targets, argument, group);
        }
        if ((IsGuestVitalsSlot(slot) || GetGuestAttack(slot) is not null) && command == Ff7BattleCommand.Item && GetGuestAttack(slot) is IFf7BattleGuestItems { HasOriginItems: true })
        {
            return SubmitGuestItemTargets(slot, targets, argument, group);
        }
        Ff7BattleCommandOption? option = Commands(slot).SingleOrDefault(candidate => candidate.Command == command && (candidate.Argument == argument || command == Ff7BattleCommand.Coin));
        if (option?.UnsupportedReason is string reason)
        {
            throw new NotSupportedException(reason);
        }
        if (option is null || targets == 0 || (targets & ~option.ValidTargets) != 0)
        {
            return false;
        }
        if (command == Ff7BattleCommand.ControlledEnemy)
        {
            return SubmitControlledEnemyCommand(slot, option, targets);
        }
        if (command is Ff7BattleCommand.SlashAll or Ff7BattleCommand.Flash or Ff7BattleCommand.FourCut && (group || targets != option.ValidTargets))
        {
            return false;
        }
        if (group && Ff7NativeBattleAll.SupportsMegaAllGrouping(command) && System.Numerics.BitOperations.IsPow2(targets))
        {
            group = false;
        }
        if (command == Ff7BattleCommand.Coin && (group || argument == 0 || argument > MaximumCoinUnits() || targets != option.ValidTargets))
        {
            return false;
        }
        if (command == Ff7BattleCommand.Summon && (group || (targets & 15) != 0))
        {
            return false;
        }
        if (group ? option.GroupUses <= 0 || targets != (option.ValidTargets & ((targets & 15) == 0 ? 0x3F0 : 15)) : option.SelectSingle && (targets & (targets - 1)) != 0)
        {
            return false;
        }
        Ff7BattleActorState actor = Actor(slot);
        if (command == Ff7BattleCommand.Limit && argument is >= 0x95 and <= 0x9B)
        {
            IReadOnlyList<byte> techniques = Ff7NativeBattleLimits.ReadTifaTechniques(characters[slot]!, kernel);
            state = state with { BeatRush = new(slot, targets, Ff7BeatRushReel.Start(techniques, state.BeatRushPosition, state.BeatRushPositions)) };
        }
        else if (command == Ff7BattleCommand.Limit && argument == 0xAC)
        {
            StartCaitSlots(slot, targets);
        }
        else if (command is Ff7BattleCommand.Magic or Ff7BattleCommand.Technique && actor.VisitorGauge?.Active == true)
        {
            Ff7BattleQueuedCommand cast = new(Ff7BattleCommandQueue.ReadyPriority((byte)command), slot, (byte)command, argument, targets, GroupTarget: group) { ActiveVisitorMenu = true };
            state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, cast) };
        }
        else
        {
            state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, slot, (byte)command, argument, targets, group) };
        }
        Replace(actor with { AwaitingTurn = false });
        return true;
    }

    public void CancelBeatRush()
    {
        if (state.BeatRush is { Reel.CanCancel: true } selection)
        {
            Ff7BattleActorState actor = Actor(selection.Slot);
            Replace(actor with { AwaitingTurn = true });
            state = state with { BeatRush = null, BeatRushPosition = selection.Reel.Position };
        }
    }

    private void AdvanceBeatRush(bool confirm)
    {
        Ff7BattleLimitSelection selection = state.BeatRush!;
        if (!IsAlive(Actor(selection.Slot)))
        {
            state = state with { BeatRush = null, BeatRushPosition = selection.Reel.Position };
            return;
        }
        Ff7BeatRushReel reel = selection.Reel.Advance(confirm);
        state = state with { BeatRush = selection with { Reel = reel }, BeatRushPosition = reel.Position, BeatRushPositions = reel.Positions };
        if (reel.Stopped)
        {
            Ff7TifaReelResult first = reel.ReadResults(beatRushSymbols).FirstOrDefault(result => result.Symbol != Ff7BeatRushSlot.Miss);
            ushort attack = first.Technique == 0 ? (ushort)0x95 : first.Technique;
            state = state with { Queue = Ff7BattleCommandQueue.StageReady(state.Queue, selection.Slot, (byte)Ff7BattleCommand.Limit, attack, selection.Targets) };
        }
    }

    private static bool CanSpendCastingCost(Ff7BattleActorState actor, Ff7BattleAttack record)
    {
        Ff7BattleActionVitals vitals = new(actor.Actor.HitPoints, actor.Actor.MaxHitPoints, actor.Actor.MagicPoints, actor.Actor.MaxMagicPoints, actor.Actor.Statuses);
        return Ff7NativeBattleActionResolver.TrySpendCastingCost(vitals, record, out _, actor.Actor.Conditions);
    }

    private static Ff7BattleQueuedCommand ResolveEnemyCommand(Ff7BattleQueuedCommand command)
    {
        if (command.ActorSlot >= 4 && command.CommandId == 0x20 && command.AttackId is < 0x100)
        {
            ushort attack = command.AttackId.Value;
            (Ff7BattleCommand bank, ushort argument) = Ff7NativeEnemyCommandBanks.Resolve(attack);
            if (bank == Ff7BattleCommand.Magic)
            {
                return command with { CommandId = (byte)bank, Argument = argument, AttackId = null };
            }
            if (bank == Ff7BattleCommand.EnemySkill)
            {
                return command with { CommandId = (byte)bank, Argument = argument };
            }
            throw new NotSupportedException($"FFVII enemy attack {attack:X2} requires its native command-bank consumer.");
        }
        return command;
    }

    internal static int PlayerAttackAnimation(Ff7CharacterState? character, IReadOnlyList<KernelSection> kernel)
    {
        return character is { Id: 1 } ? 0x14 + (WeaponModelSelector(character, kernel) >> 4) : 0x14;
    }

    private int Animation(Ff7BattleQueuedCommand command)
    {
        if (command.StatusCountdown)
        {
            return 0x34;
        }
        if (command.ActorSlot >= 4 && command.CommandId is 0x20 or (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.EnemySkill)
        {
            ushort attackId = command.AttackId ?? command.Argument;
            return Enemy(command.ActorSlot).Attacks.First(attack => attack.AttackId == attackId).ActionAnimation;
        }
        return command.CommandId switch
        {
            (byte)Ff7BattleCommand.Attack => PlayerAttackAnimation(command.ActorSlot < characters.Length ? characters[command.ActorSlot] : null, kernel),
            (byte)Ff7BattleCommand.Technique => Technique(command).Stock.HasValue ? PlayerItemAnimation(targetsParty: false) : PlayerAttackAnimation(characters[command.ActorSlot], kernel),
            (byte)Ff7BattleCommand.SlashAll => 0x15,
            (byte)Ff7BattleCommand.DoubleCut => 0x16,
            (byte)Ff7BattleCommand.Flash => 0x1C,
            (byte)Ff7BattleCommand.FourCut => 0x18,
            (byte)Ff7BattleCommand.Steal => PlayerStealAnimation,
            (byte)Ff7BattleCommand.Mug => PlayerMugAnimation,
            (byte)Ff7BattleCommand.Manipulate => 0x2C,
            (byte)Ff7BattleCommand.Magic => PlayerMagicAnimation,
            (byte)Ff7BattleCommand.EnemySkill => 0x1E,
            (byte)Ff7BattleCommand.Summon => PlayerSummonAnimation,
            (byte)Ff7BattleCommand.Morph => 0x28,
            (byte)Ff7BattleCommand.Deathblow => 0x2A,
            (byte)Ff7BattleCommand.Item => PlayerItemAnimation((command.TargetMask & 15) != 0),
            (byte)Ff7BattleCommand.Coin or (byte)Ff7BattleCommand.Throw => PlayerItemAnimation(targetsParty: false),
            (byte)Ff7BattleCommand.Change => (Actor(command.ActorSlot).Actor.Conditions & 0x40) != 0 ? 3 : 4,
            (byte)Ff7BattleCommand.Limit when IsVincentStrike(command) => 0x40 + command.Argument - 0x70,
            (byte)Ff7BattleCommand.Limit => IsTifaStrike(command) && TifaReels.All(row => row.Symbol == Ff7BeatRushSlot.Miss) ? -1 : Ff7NativeBattleLimits.ReadActionAnimation(characters[command.ActorSlot]!, kernel, command.Argument),
            _ => -1
        };
    }

    public const int PlayerMagicAnimation = 0x1D;
    public const int PlayerSummonAnimation = 0x1F;
    public const int PlayerStealAnimation = 0x22;
    public const int PlayerMugAnimation = 0x24;

    public static int PlayerItemAnimation(bool targetsParty) => targetsParty ? 0x20 : 0x21;

    private ushort ResolveQueuedTargets(Ff7BattleQueuedCommand command) => ResolveQueuedTargets(command, out _);

    private ushort ResolveQueuedTargets(Ff7BattleQueuedCommand command, out ushort mimeTargets, bool quadraMagic = false, Ff7BattleAiMasks? dispatchMasks = null)
    {
        mimeTargets = 0;
        int slot = command.ActorSlot;
        Ff7BattleAttack? record = ReadCommandAttack(command, AttackRecordSelection.Queued);
        bool megaAllGroup = command.GroupTarget && Ff7NativeBattleAll.SupportsMegaAllGrouping((Ff7BattleCommand)command.CommandId);
        bool revalidateSense = command.CommandId == (byte)Ff7BattleCommand.Sense && (command.EquipmentReaction is not null || megaAllGroup);
        bool manipulate = command.CommandId == (byte)Ff7BattleCommand.Manipulate;
        if (record is null && !UsesWeaponDamage(command.CommandId) && !IsPlayerTheftCommand(command.CommandId) && !revalidateSense && !manipulate)
        {
            return command.TargetMask;
        }
        byte flags = revalidateSense ? (byte)0x13 : manipulate ? ManipulateTargetFlags : record?.TargetFlags ?? WeaponTargetFlags((Ff7BattleCommand)command.CommandId, party[slot]!.Value);
        if (megaAllGroup)
        {
            flags |= 0x0C;
        }
        bool groupCast = command.GroupTarget && (!megaAllGroup || AdmitsMegaAllGroup(command));
        ushort special = record?.SpecialFlags ?? ushort.MaxValue;
        Ff7BattleAiMasks masks = dispatchMasks ?? Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType);
        ushort group0 = Mask(state.Actors.Where(actor => FacingGroup(actor.Actor) == 0));
        ushort group2 = Mask(state.Actors.Where(actor => FacingGroup(actor.Actor) == 2));
        Ff7BattleTargetMasks selection = new(masks.TurnEligible, masks.Targetable, masks.KnockedOut, CloseRangeTargets(masks.Targetable), group0, group2, state.WithdrawnMask.GetValueOrDefault());
        if (record is { AdditionalEffect: 0x1D })
        {
            ushort candidates = (ushort)(masks.TurnEligible | masks.KnockedOut);
            selection = selection with { Available = candidates, Targetable = candidates };
        }
        if (slot < 3 && command.CommandId is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.EnemySkill or (byte)Ff7BattleCommand.Limit && (state.GuestVitals is not null || state.GuestSlots is not null) && !SupportsResidentCommandOnGuest((Ff7BattleCommand)command.CommandId, command.Argument, record))
        {
            // Random and group selection can expand the submitted mask. Preserve the menu's mixed-party target scope.
            ushort guests = Mask(state.Actors.Where(actor => IsGuestVitalsSlot(actor.Actor.Slot)));
            selection = selection with { Targetable = (ushort)(selection.Targetable & ~guests), KnockedOut = (ushort)(selection.KnockedOut & ~guests) };
        }
        ushort eligible = (ushort)(selection.Available & selection.Targetable);
        if ((special & 0x900) != 0x900)
        {
            eligible |= (ushort)(selection.KnockedOut & ~selection.ExcludedKnockouts);
        }
        ushort redirected = RedirectNativeSuccessorTargets(command.TargetMask, eligible);
        ushort targets = Ff7NativeBattleTargets.Resolve(slot, redirected, flags, special, groupCast, selection, random, Actor(slot).Actor.Statuses, command.CommandId, quadraMagic);
        ushort numerical = Ff7NativeBattleTargets.ResolveNumericalPass(targets, flags, command.CommandId, random, quadraMagic);
        // Empty automatic requests take their first resolved group before the numerical pass.
        ushort original = command.TargetMask != 0 ? command.TargetMask : targets;
        if (original != numerical && CanRememberMimeAction(command))
        {
            mimeTargets = original;
        }
        return numerical;
    }

    private void AdvanceAction(Ff7BattleActionState active)
    {
        Ff7BattleQueuedCommand command = active.Command;
        if (active.DelayedEffectFrames is int frames)
        {
            if (frames > 0)
            {
                active = active with { DelayedEffectFrames = frames - 1 };
            }
            else if (state.PrimaryEffects?.HasOwner(0) != true)
            {
                Ff7BattleActionState pending = active with { DelayedEffectFrames = null };
                active = StartEffect(pending);
                EffectEntrySound(pending, active);
            }
        }
        if (command.CommandId == 0x24 && state.Messages is { BlocksQueue: true })
        {
            return;
        }
        PreparedCast cast = default;
        if (!active.Applied)
        {
            if (!TryPrepareCast(ref active, out cast, out bool insufficientMp))
            {
                active = BeginCastFailure(active, insufficientMp);
            }
            command = active.Command;
        }
        if (!active.Applied)
        {
            BeginSourceModel(active);
            BeginSoundAction();
            presentationRows = [];
            secondaryTargets = 0;
            // Selection effects must still be able to point at a target knocked out by this action.
            Ff7BattleAiMasks initialMasks = Ff7BattleAiCallbacks.ProjectActiveMasks(state.Actors, NativeImprisonedType);
            BeginDamagePopupCapture(command);
            if (command.CommandId == (byte)Ff7BattleCommand.Summon)
            {
                byte? selected = ResolveSummon(command, cast: cast);
                active = active with { ResolvedSummonAttack = selected };
                command = command with { AttackId = selected };
            }
            else
            {
                ApplyAction(ref command, cast);
                if (IsCaitSlots(active.Command) && command.CommandId == (byte)Ff7BattleCommand.Summon)
                {
                    active = active with { Animation = Animation(command), ResolvedSummonAttack = checked((byte?)command.AttackId) };
                }
            }
            if (command.LuckySevens && Actor(command.ActorSlot).Actor.HitPoints == Ff7NativeBattleDamage.LuckySevensHitPoints)
            {
                state = state with { LuckySevensMessageUntil = Tick + LuckySevensMessageFrames * LogicUpdatesPerPresentation };
            }
            QueueLuckySevens();
            RememberMimeAction(IsCaitSlots(active.Command) ? active.Command : command, cast.MpTurboLevel, active.MimeTargets != 0 ? active.MimeTargets : active.Command.TargetMask);
            if (animations is not null && (command.CommandId is (byte)Ff7BattleCommand.DoubleCut or (byte)Ff7BattleCommand.FourCut || IsTifaStrike(command)) && capturedDamageContacts is { Count: > 1 } strikes)
            {
                active = active with { RemainingStrikes = [.. strikes.Skip(1)] };
                presentationRows = [new(strikes[0].Target, !strikes[0].Damage.Missed)];
                strikes.RemoveRange(1, strikes.Count - 1);
            }
            if (secondaryTargets != 0)
            {
                active = active with { SecondaryTargets = secondaryTargets };
            }
            active = BeginActionPresentation(active, command, (ushort)(initialMasks.Targetable & ~initialMasks.KnockedOut));
            command = active.Command;
            Ff7BattleHit? hit = active.RemainingStrikes is not null ? capturedDamageContacts![0] : state.LastHit is { } current && current.Tick == Tick ? current : null;
            // A later status-only contact can be silent. The single-popup path must
            // keep the one visible row, even when that row belongs to an earlier target.
            if (hit is { SuppressNumericPopup: true } && capturedDamageContacts is [var visible])
            {
                hit = visible;
            }
            active = active with { Applied = true, MimeTargets = 0, PendingDisplayHit = hit, PendingDamagePopups = FinishDamagePopupCapture(), ResourceProjectilePending = hit is not null && command.CommandId is (byte)Ff7BattleCommand.Coin or (byte)Ff7BattleCommand.Throw };
        }
        Ff7BattleAnimationResources? presentation = active.Animation >= 0 ? animations : null;
        if (presentation is not null)
        {
            if (active.Motion is { WrapHorizontalPosition: true, Remaining: > 0 })
            {
                fixedActorMotionAdvanced.Add(command.ActorSlot);
            }
            active = active with { Motion = active.Motion?.Advance() };
            Ff7BattleActorState actor = Actor(command.ActorSlot);
            string model = ActorModel(command.ActorSlot);
            ushort? limit = LimitOverlay(command);
            BattleActionSequence sequence = presentation.Get(model, active.Animation, limit);
            // TODO(TD-024) Bind the remaining original effect callbacks after native asset readiness.
            AdvanceActorReactionModels(actorModelCursor, command.ActorSlot);
            actorModelCursor = command.ActorSlot + 1;
            BattleActionPoseUpdate update = active.Pose is { } held && command.CommandId == (byte)Ff7BattleCommand.Limit && IsLimitPosePaused(command)
                ? new(held, [])
                : sequence.Advance(active.Pose ?? new(), effectReady: true, primaryCallbacksReady: !HasPrimaryPresentationCallbacks, linkedActorReady: LinkedModelReady(command.ActorSlot), enemy: command.ActorSlot >= 4);
            active = active with { Pose = update.State };
            PublishSourceModel(active, update.State);
            foreach (BattleActionInstruction instruction in update.Events)
            {
                if (TargetReactionDelay(instruction) is byte delay && command.TargetMask != 0)
                {
                    bool suppressed = instruction.Opcode == 0xBE && command.ActorSlot < 3 && Actor(command.ActorSlot).Identity == 2 && delay == 8 && (Actor(command.ActorSlot).Actor.Statuses & 0x800) != 0;
                    if (!suppressed)
                    {
                        active = ScheduleTargetReactions(active, command.TargetMask, delay);
                    }
                }
                else if (instruction.Opcode == 0xA1 && command.TargetMask != 0)
                {
                    active = ScheduleIndexedReactions(active, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xF8)
                {
                    ScheduleActorUvAnimation(command.ActorSlot, instruction.Operands.Span[0]);
                }
                else if (instruction.Opcode == 0x90)
                {
                    ApplyActorPaletteColor(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode is 0xE1 or 0xE2)
                {
                    BeginActorFade(command.ActorSlot, instruction.Opcode == 0xE1);
                }
                else if (instruction.Opcode == 0xC3)
                {
                    StartScriptedActorFade(command.ActorSlot);
                }
                else if (instruction.Opcode == 0xB8)
                {
                    SetActorModelVisibility(command.ActorSlot, false);
                }
                else if (instruction.Opcode == 0xC6)
                {
                    state = state with { ActorFadeDuration = instruction.Operands.Span[0] };
                }
                else if (instruction.Opcode == 0xE7)
                {
                    SetActorModelVisibility(command.ActorSlot, instruction.Operands.Span[0] != 0);
                }
                else if (instruction.Opcode == 0x97)
                {
                    StartExplicitActorDeath(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xC7)
                {
                    DispatchLinkedActorAction(command.ActorSlot, instruction, copyFacing: true);
                }
                else if (instruction.Opcode == 0x91)
                {
                    ScheduleActionScreenPulse(instruction.Operands.Span[0]);
                }
                else if (instruction.Opcode == 0x92)
                {
                    SetCameraActiveAction();
                }
                else if (instruction.Opcode == 0x93)
                {
                    ScheduleActionScreenFade();
                }
                else if (instruction.Opcode == 0x94)
                {
                    ScheduleActorYawMotion(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xB9)
                {
                    SetCameraEntry(instruction.Operands.Span[0]);
                }
                else if (instruction.Opcode == 0xBF)
                {
                    SetActionClockFlag(instruction.Operands.Span);
                }
                else if (instruction.Opcode is 0x8E or 0x8F)
                {
                    UpdateActionCursor(instruction.Opcode);
                }
                else if (instruction.Opcode == 0xC8)
                {
                    active = active with { Motion = BeginFixedActorMotion(command.ActorSlot, active.Motion, instruction.Operands.Span) };
                }
                else if (instruction.Opcode == 0xD4)
                {
                    ScheduleActorVerticalMotion(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xB5)
                {
                    ScheduleActorDust(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xCB)
                {
                    Ff7BattleSecondaryState secondary = EnsureSecondaryEffects();
                    state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleTrail(secondary, command.ActorSlot, instruction.Operands.Span) };
                }
                else if (instruction.Opcode == 0xCC)
                {
                    active = active with { Motion = BeginApproach(active, 0, instruction.Operands.Span[0], doubleCenter: true)?.Advance() };
                }
                else if (instruction.Opcode is 0xD0 or 0xD1 or 0x99)
                {
                    active = active with { Motion = BeginActorApproach(active, instruction) };
                }
                else if (instruction.Opcode == 0xA8)
                {
                    ReadOnlySpan<byte> operands = instruction.Operands.Span;
                    active = active with { Motion = BeginReturnMotion(active, operands[0], operands[1]).Advance() };
                }
                else if (instruction.Opcode == 0xBD)
                {
                    active = PositionForStrike(active, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xFB)
                {
                    active = active with { Motion = new(PositionBesidePrimaryTarget(instruction.Operands.Span), default, 0) };
                }
                else if (instruction.Opcode == 0xFA)
                {
                    active = active with { Motion = null };
                    ResetActorPosition(command.ActorSlot);
                }
                else if (instruction.Opcode is 0xFC or 0xDF)
                {
                    active = active with { FacingYaw = TurnTowardTarget(active, groupCenter: instruction.Opcode == 0xDF) };
                }
                else if (instruction.Opcode == 0xE5)
                {
                    active = active with { FacingYaw = null };
                    ResetActorFacing(command.ActorSlot);
                }
                else if (instruction.Opcode == 0xE3 && command.CommandId == (byte)Ff7BattleCommand.Change)
                {
                    active = active with { Motion = null };
                }
                else if (instruction.Opcode == 0xEC && command.CanStartEffect)
                {
                    state = state with { Action = active };
                    Ff7BattleActionState beforeEffect = active;
                    active = StartEffect(active);
                    EffectEntrySound(beforeEffect, active);
                }
                else if (instruction.Opcode == 0xD6 && command.CanStartEffect)
                {
                    active = active with { DelayedEffectFrames = instruction.Operands.Span[0] };
                }
                else if (instruction.Opcode is 0xA4 or 0xA5 or 0xE0 or 0xE6)
                {
                    Ff7BattleCastingKind kind = instruction.Opcode switch
                    {
                        0xA4 => Ff7BattleCastingKind.EnemySkill,
                        0xA5 => Ff7BattleCastingKind.Summon,
                        0xE0 => Ff7BattleCastingKind.Limit,
                        _ => Ff7BattleCastingKind.Magic
                    };
                    Ff7BattleSecondaryState secondary = EnsureSecondaryEffects();
                    state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleCasting(secondary, command.ActorSlot, presentation.JointSelector(model, 0), kind) };
                }
                else if (instruction.Opcode is 0x98 or 0xEA)
                {
                    ScheduleActorActionTitle(command, instruction.Opcode == 0x98 ? instruction.Operands.Span[0] : (byte)0);
                }
                else if (instruction.Opcode == 0xEB && active.ResourceProjectilePending)
                {
                    active = StartResourceProjectile(active);
                }
                else if (instruction.Opcode == 0xEB && command.CommandId == (byte)Ff7BattleCommand.Item && command.CanStartEffect)
                {
                    Ff7BattleActionState beforeEffect = active;
                    active = StartItemEffect(active);
                    EffectEntrySound(beforeEffect, active);
                }
                else if (instruction.Opcode == 0xD8)
                {
                    ScheduleActorAnimationSound(instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0xD7)
                {
                    ScheduleActorHitmark(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode == 0x9C)
                {
                    AppendSounds(Ff7NativeBattleSound.SetChannelGain(state.Sounds ?? Ff7BattleSoundState.Empty, 1, 127));
                }
                else if (instruction.Opcode == 0xA3)
                {
                    AppendSounds(Ff7NativeBattleSound.SetChannelGain(state.Sounds ?? Ff7BattleSoundState.Empty, 1, 0, instruction.Operands.Span[0]));
                }
                else if (instruction.Opcode == 0xAF)
                {
                    if (command.TargetMask != 0)
                    {
                        active = active with { AttachedTargetBone = instruction.Operands.Span[0] };
                    }
                }
                else if (instruction.Opcode == 0xAE)
                {
                    active = active with { AttachedTargetBone = null };
                }
                else if (instruction.Opcode == 0xAD)
                {
                    ScheduleActorGun(command.ActorSlot, instruction.Operands.Span);
                }
                else if (instruction.Opcode is 0xAC or 0xA2)
                {
                    active = AdvanceVincentModel(active, instruction.Opcode, instruction.Operands.Span[0]);
                }
                else if (instruction.Opcode == 0x9D && command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: 0x95, TargetMask: not 0 } && instruction.Operands.Span[0] == 0 && active.BeatRushEffect is null)
                {
                    active = StartPrimaryBeatRush(active);
                }
                else if (instruction.Opcode == 0x9D && command is { CommandId: (byte)Ff7BattleCommand.Limit, Argument: >= 0x96 and <= 0x9B, TargetMask: not 0 } && !active.PrimaryEffectStarted)
                {
                    active = StartTifaStrike(active, instruction.Operands.Span[0]);
                }
            }
            state = state with { Action = active };
            PublishSourceMotion(active);
            AdvanceCameraPresentation();
        }
        state = state with { Action = active };
    }

    public bool CursorSuppressedByAction => state.CursorSuppressedByAction;

    private void UpdateActionCursor(byte opcode)
    {
        if (opcode == 0x8F)
        {
            state = state with { CursorSuppressedByAction = false };
        }
        else if (!state.CursorSuppressionUsed)
        {
            state = state with { CursorSuppressedByAction = true, CursorSuppressionUsed = true };
        }
    }

    private void ScheduleActorActionTitle(Ff7BattleQueuedCommand command, byte delay)
    {
        ushort argument = command.CommandId == (byte)Ff7BattleCommand.Summon ? command.AttackId ?? command.Argument : command.Argument;
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleActionTitle(EnsurePrimaryEffects(), command.CommandId, argument, Ff7NativeBattleMessage.DefaultSpeed, delay, command.ActorSlot) };
    }

    private void SetActionClockFlag(ReadOnlySpan<byte> operands)
    {
        if (operands[0] != 0)
        {
            throw new NotSupportedException($"FFVII battle action clock selector {operands[0]} requires its original byte owner.");
        }
        state = state with { ActionClockPaused = operands[1] != 0 };
    }

    private void FinishActionPresentation(Ff7BattleActionState active)
    {
        Ff7BattleQueuedCommand command = active.Command;
        if (active.Summon is { Completed: false } || animations is not null && active.Animation >= 0 && active.Pose?.Completed != true || !NativeActorModelsReady || HasTargetReactions(active) || active.DelayedEffectFrames is not null || state.PrimaryEffects?.HasOwner(0) == true)
        {
            state = state with { Action = active };
            return;
        }
        if (active.InsufficientMpMessagePending)
        {
            PublishInsufficientMp(command.ActorSlot);
            Ff7BattleActionState next = active with { Animation = 0x3B, Pose = null, InsufficientMpMessagePending = false };
            BeginSourceModel(next);
            state = state with { Action = next };
            return;
        }
        active = ReleaseDamagePopups(active);
        if (active.RemainingStrikes is { } remaining)
        {
            Ff7BattleHit nextHit = remaining[0];
            ushort targets = (ushort)(1 << nextHit.Target);
            Ff7BattleQueuedCommand followup = command with { TargetMask = targets };
            int animation = active.Animation + 1;
            if (IsTifaStrike(command))
            {
                followup = followup with { Argument = nextHit.AttackId };
                animation = Ff7NativeBattleLimits.ReadActionAnimation(characters[command.ActorSlot]!, kernel, nextHit.AttackId);
            }
            Ff7BattleActionState next = new(followup, Tick, animation, Applied: true)
            {
                PendingDisplayHit = nextHit,
                RemainingStrikes = remaining.Length == 1 ? null : remaining.RemoveAt(0)
            };
            BeginSourceModel(next);
            BeginSoundAction();
            state = state with
            {
                Action = next,
                ModelPrimaryTarget = nextHit.Target,
                Camera = state.Camera is { } camera ? camera with { Target = nextHit.Target, TargetMask = targets } : null,
                DisplayedHit = active.PendingDisplayHit is { } previous ? previous with { Tick = Tick } : state.DisplayedHit
            };
            return;
        }
        if (ContinueQuadraMagic(active))
        {
            return;
        }
        if (!command.IsAutomaticAction && command.Priority != 0 && command.CommandId != 0x23 && !command.StatusCountdown)
        {
            if (command.ManipulationController is int controller)
            {
                FinishTurn(controller);
            }
            else
            {
                SpendVisitorGauge(command);
                CompleteGuestMagic(command);
                if (command.CommandId == (byte)Ff7BattleCommand.Technique && Actor(command.ActorSlot).VisitorGauge?.Active == true && Technique(command).Jump is { Repeat: true } jump)
                {
                    StartVisitorJump(command, jump);
                }
            }
        }
        if (active.Motion is { WrapHorizontalPosition: true, Remaining: > 0 } motion)
        {
            Ff7BattleActorModelState model = ActorModelState(command.ActorSlot);
            ReplaceActorModel(model with { Motion = motion });
        }
        FinishPartyRemovalPresentation(command.TargetMask);
        state = state with { Action = null, DisplayedHit = active.PendingDisplayHit is { } undisplayed ? undisplayed with { Tick = Tick } : state.DisplayedHit };
        if (state.EscapeSpellPending)
        {
            state = state with { EscapeSpellPending = false, Outcome = Ff7BattleOutcome.Escaped };
        }
        CompleteEconomyStatusPhase();
        FlushFormationAi();
    }

    private Ff7BattleActionState PublishTargetReactions(Ff7BattleActionState active, IEnumerable<int> targets)
    {
        foreach (int slot in targets)
        {
            active = PublishTargetReaction(active, slot);
        }
        return active;
    }

    private Ff7BattleActionState PublishTargetReaction(Ff7BattleActionState active, int slot, byte? row = null, ushort? attackId = null)
    {
        Ff7BattleHit? hit = active.PendingDisplayHit;
        if (attackId.HasValue && hit?.AttackId != attackId)
        {
            hit = null;
        }
        if (row is byte index && active.PendingDamagePopups is { } contacts)
        {
            if (index >= contacts.Length || contacts[index].Target != slot)
            {
                throw new InvalidDataException("Indexed FFVII impact differs from its ordered attack contacts.");
            }
            hit = contacts[index];
            if (index + 1 == contacts.Length)
            {
                active = active with { PendingDamagePopups = null };
            }
        }
        else
        {
            active = ReleaseDamagePopups(active, slot, attackId);
        }
        QueueImpactPresentation(active.Command, slot);
        if (hit is not null && hit.Target == slot)
        {
            state = state with { DisplayedHit = hit with { Tick = Tick } };
            active = active with { PendingDisplayHit = null };
        }
        if (hit is null || hit.Target != slot || !hit.Damage.Missed && hit.Damage.Damage > 0)
        {
            state = state with { Reaction = new(slot, Tick) };
        }
        return active;
    }

    private Ff7BattleActionState ScheduleTargetReactions(Ff7BattleActionState action, ushort targets, byte delay)
    {
        state = state with { PrimaryEffects = Ff7BattlePrimaryEffects.ScheduleTargetReactions(EnsurePrimaryEffects(), targets, delay) };
        return action with { TargetReactions = null, Reactions = null, PrimaryCallbacksRunning = true };
    }

    private static bool HasTargetReactions(Ff7BattleActionState action)
    {
        return action.Reactions is { RemainingTargets: not 0 } || action.TargetReactions is { Pending.Length: > 0 };
    }

    private static Ff7BattleReactionState TargetReactionState(Ff7BattleActionState action)
    {
        return action.TargetReactions ?? new(action.Reactions is { RemainingTargets: not 0 } previous ? [previous] : []);
    }

    private void ApplyAction(ref Ff7BattleQueuedCommand command, PreparedCast cast)
    {
        Ff7BattleActorState source = Actor(command.ActorSlot);
        if (cast.Record is null && !command.StatusCountdown && command.CommandId < 0x23 && !IsGuestVitalsSlot(command.ActorSlot) && GetGuestAttack(command.ActorSlot) is null && !Ff7NativeBattleStatuses.CanUseCommand(source.Actor.Statuses, command.CommandId, command.Argument, conditions: source.Actor.Conditions))
        {
            return;
        }
        if (command.StatusCountdown)
        {
            Ff7BattleAiActor updated = source.Actor with { Statuses = source.Actor.Statuses & ~0x200000u };
            source = source with { Actor = updated, Timers = Ff7NativeBattleStatusClock.Apply(source.Timers, source.Actor.Statuses, updated.Statuses) };
            Replace(source);
        }
        switch (command.CommandId)
        {
            case 0x24:
                break;
            case 0x23:
                Ff7BattleDamageAction poison = Ff7NativeBattleStatusClock.PoisonAttack;
                ApplyHit(command, command.ActorSlot, poison, null, Ff7NativeBattleStatusClock.PoisonElement);
                break;
            case (byte)Ff7BattleCommand.Sense:
                ApplySense(command);
                QueueAddedCut(command, MimeCommandEffects(command));
                break;
            case (byte)Ff7BattleCommand.Steal:
                ApplyStealCommand(command);
                QueueAddedCut(command, MimeCommandEffects(command));
                break;
            case (byte)Ff7BattleCommand.Manipulate:
                ApplyManipulate(command);
                QueueAddedCut(command, MimeCommandEffects(command));
                break;
            case (byte)Ff7BattleCommand.Mime:
                ApplyMimeCommand(command);
                break;
            case (byte)Ff7BattleCommand.Defend:
                Replace(source with { Defending = true });
                break;
            case (byte)Ff7BattleCommand.Change:
                Replace(source with { Defending = false, Actor = source.Actor with { Conditions = source.Actor.Conditions ^ 0x40u } });
                break;
            default:
                ResolveAction(command, cast, out command);
                break;
        }
    }

    private void ResolveAction(Ff7BattleQueuedCommand command, PreparedCast cast, out Ff7BattleQueuedCommand resolved)
    {
        resolved = command;
        if (command.HostAutoPotionInventorySlot.HasValue && !OwnsHostAutoPotion(command))
        {
            return;
        }
        int slot = command.ActorSlot;
        Ff7BattleActorState source = Actor(slot);
        if (IsCaitSlots(command))
        {
            ResolveCaitSlots(command, source, out resolved);
            return;
        }
        if (IsTifaStrike(command))
        {
            ResolveTifaStrikes(command, source);
            return;
        }
        Ff7BattleAttack? record = cast.Record ?? ReadCommandAttack(command, AttackRecordSelection.Damage);
        byte additional = record?.AdditionalEffect ?? byte.MaxValue;
        if (command.CommandId == (byte)Ff7BattleCommand.Limit && additional == 0x03)
        {
            EnterVincentForm(command, source, record!.AdditionalEffectModifier);
            return;
        }
        int contacts = ContactCount((Ff7BattleCommand)command.CommandId, record);
        BattleTechnique? technique = command.CommandId == (byte)Ff7BattleCommand.Technique ? Technique(command) : null;
        if (technique != null)
        {
            if (!AdmitsTechniqueTargets(technique, command.TargetMask) || TechniqueUnavailable(technique, source, CurrentVisitorInventory()) != null)
            {
                return;
            }
            contacts = technique.Contacts;
        }
        if (additional is 0 or 5 or 0x14 or 0x18 or 0x1A)
        {
            record = record! with { AdditionalEffect = byte.MaxValue };
        }
        if (cast.Record is null && !command.StatusCountdown && !Ff7NativeBattleStatuses.CanUseCommand(source.Actor.Statuses, command.CommandId, command.Argument, command.CommandId == (byte)Ff7BattleCommand.Item ? 0 : record?.CastingCost ?? 0, source.Actor.Conditions))
        {
            return;
        }
        Ff7BattleActionVitals sourceVitals = new(source.Actor.HitPoints, source.Actor.MaxHitPoints, source.Actor.MagicPoints, source.Actor.MaxMagicPoints, source.Actor.Statuses);
        if (cast.Record is not null)
        {
            sourceVitals = sourceVitals with { Mp = cast.RemainingMp };
        }
        else if (record is not null && command.MimeSource is null && command.QuadraMagic is not { Followup: true } && !Ff7NativeBattleActionResolver.TrySpendCastingCost(sourceVitals, record, out sourceVitals, source.Actor.Conditions))
        {
            return;
        }
        Ff7BattleDamageAction action = record is null ? ReadWeaponCommandDamage((Ff7BattleCommand)command.CommandId, party[slot]!.Value.Attack) : Ff7BattleDamageAction.FromAttack(record);
        if (record == null && source.VisitorGauge is { Active: true } weaponGauge && visitors[slot].Gauge?.WeaponPower is { } power)
        {
            int adjusted = power(weaponGauge, Ff7BattleProfile.Conditions.Read(source.Actor.Statuses), action.Power);
            action = action with { Power = (byte)Math.Clamp(adjusted, 0, byte.MaxValue) };
        }
        action = Ff7NativeBattleDamage.BindBattleOperands(action, source.Actor.HitPoints, source.Actor.MaxHitPoints, battleEscapes, ElapsedSeconds);
        action = action with { LinkedMateriaEffects = MimeCommandEffects(command), QuadraMagic = command.QuadraMagic is not null };
        if (cast.MpTurboLevel > 0)
        {
            action = action with { MpTurboLevel = cast.MpTurboLevel };
        }
        if ((command.GroupTarget || command.CommandId == (byte)Ff7BattleCommand.SlashAll) && (command.TargetMask & (command.TargetMask - 1)) != 0)
        {
            action = action with { Split = true };
        }
        action = ApplyMagicSequenceDamage(command, action);
        ushort elements = record?.Elements ?? (source.Actor.HitPoints == Ff7NativeBattleDamage.LuckySevensHitPoints ? (ushort)0 : party[slot]!.Value.AttackElements);
        Ff7BattleRng candidateRandom = new(kernel[2].Data.Span, random.Capture());
        command = command with { TargetMask = ResolveCoverTarget(command, record, action, candidateRandom, out bool consumeProvocation) };
        if (action.Formula == Ff7NativeBattleDamage.EnemyLevelWeaponFormula)
        {
            action = action with { EnemyTargetLevelPower = ResolveEnemyTargetLevelPower(command.TargetMask) };
        }
        foreach (Ff7BattleGuestSlotState guest in state.GetGuestSlotStates())
        {
            int guestSlot = guest.Binding.HostSlot;
            if ((command.TargetMask & (1 << guestSlot)) != 0)
            {
                ValidateGuestIncoming(command, guestSlot, record);
            }
        }
        ReflectionPlan? reflection = PrepareReflections(command, new(Stats(source), action, elements) { StatusRecord = record }, candidateRandom, false, sourceVitals);
        if (reflection is not null)
        {
            foreach (Ff7BattleReflectedContact contact in reflection.Contacts)
            {
                ValidateGuestIncoming(command with { Reflected = true }, contact.TargetSlot, record);
            }
        }
        if (RequestsPlayerTheft(command, action.LinkedMateriaEffects))
        {
            ushort theftTargets = reflection is null ? command.TargetMask : Mask(reflection.Contacts.Where(contact => contact.Receipt.PlayerTheftAdmitted).Select(contact => Actor(contact.TargetSlot)));
            ValidatePlayerTheftTargets(theftTargets);
        }
        if (!TrySpendNativeResource(ref command, ref action, candidateRandom))
        {
            if (command.CommandId == (byte)Ff7BattleCommand.Throw && command.Argument == ushort.MaxValue)
            {
                random.Adopt(candidateRandom);
            }
            return;
        }
        resolved = resolved with { Argument = command.Argument };
        if (command.CommandId == (byte)Ff7BattleCommand.Item && command.MimeSource is null)
        {
            if (!command.HostAutoPotionInventorySlot.HasValue && !Ff7NativeBattleActionResolver.TrySpendItem(state.Inventory, command.Argument, out _))
            {
                return;
            }
            Ff7BattleInventorySlot[] working = command.HostAutoPotionInventorySlot is int hostSlot
                ? Ff7NativeBattleInventory.SpendAt(state.Economy!.Inventory, hostSlot, command.Argument)
                : Ff7NativeBattleInventory.Spend(state.Economy!.Inventory, command.Argument);
            state = state with { Economy = state.Economy with { Inventory = working }, Inventory = Ff7NativeBattleInventory.Project(working) };
        }
        byte limitGauge = command.CommandId == (byte)Ff7BattleCommand.Limit && command.MimeSource is null && !IsVincentStrike(command) ? Ff7NativeBattleLimits.Consume(source.LimitGauge) : source.LimitGauge;
        Dictionary<byte, int>? allUses = source.AllUses;
        if (!UsesResidentCastRows(command) && !TrySpendAllUse(source, command, out allUses))
        {
            return;
        }
        if (technique?.Stock is { } stock)
        {
            state = state with { VisitorStockSpent = CurrentVisitorInventory().Spend(stock).Spent };
        }
        Replace(source with { ProvokedByGuest = consumeProvocation ? null : source.ProvokedByGuest, Defending = (command.IsAutomaticAction || command.HostAutoPotionInventorySlot.HasValue) && source.Defending, LimitGauge = limitGauge, AllUses = allUses, Actor = source.Actor with { MagicPoints = sourceVitals.Mp } });
        if (additional == 5)
        {
            // A paid escape attempt has an effect even though it produces no damage or camera rows.
            resolved = command with { TargetlessEffect = true };
            bool escapeAllowed = Ff7NativeBattleEscape.IsAllowed(Formation, (state.RequestFlags & 8) != 0);
            state = state with { EscapeSpellPending = escapeAllowed, EscapeBlocked = !escapeAllowed };
            if (!escapeAllowed && systemMessages is not null)
            {
                state = state with { Messages = Ff7NativeBattleMessage.Enqueue(state.Messages ?? Ff7BattleMessageState.Empty, systemMessages.ReadPlainMessage(Ff7BattleSystemMessages.EscapeSpellBlocked)) };
            }
            return;
        }
        resolved = command;
        random.Adopt(candidateRandom);
        if (technique is { Inspect: true })
        {
            PublishScan(command, technique.Name);
            return;
        }
        if (additional == 0x14)
        {
            // The camera and the effect use the resolved target rows, including the caster.
            // Only the subsequent Limit charge excludes its source.
            for (int target = 0; target < 10; target++)
            {
                if ((command.TargetMask & (1 << target)) != 0)
                {
                    presentationRows?.Add(new(target, (Actor(target).Actor.Statuses & Ff7NativeBattleStatuses.Petrify) == 0));
                }
            }
            foreach (Ff7BattleActorState ally in state.Actors.Where(actor => actor.Actor.Slot < 3 && !actor.RemovedFromParty && actor.Actor.Slot != slot && !IsGuestVitalsSlot(actor.Actor.Slot) && !IsVisitor(actor.Actor.Slot)).ToArray())
            {
                Replace(ally with { LimitGauge = byte.MaxValue });
            }
            return;
        }
        if (reflection is not null)
        {
            CommitReflections(reflection);
            foreach (Ff7BattleReflectedContact contact in reflection.Contacts)
            {
                ApplyHit(command with { Reflected = true }, contact.TargetSlot, contact.Attack, record, elements, contact.Receipt);
            }
            QueueAddedCut(command, action.LinkedMateriaEffects);
            return;
        }
        ushort contactTargets = command.TargetMask;
        for (int contact = 0; contact < contacts; contact++)
        {
            if (contact != 0 && (command.CommandId is (byte)Ff7BattleCommand.DoubleCut or (byte)Ff7BattleCommand.FourCut || record is not null && (record.TargetFlags & 0x80) != 0))
            {
                contactTargets = ResolveQueuedTargets(command);
            }
            foreach (Ff7BattleActorState target in state.Actors.Where(target => (contactTargets & 1 << target.Actor.Slot) != 0).ToArray())
            {
                if (!Ff7NativeBattleActionResolver.CanTarget(new(target.Actor.HitPoints, target.Actor.MaxHitPoints, target.Actor.MagicPoints, target.Actor.MaxMagicPoints, target.Actor.Statuses), record))
                {
                    continue;
                }
                if (technique?.Meal != null)
                {
                    // A foreign meal has no host item, card or Devour effect. Keep ordinary defeat rewards.
                    PublishMonsterDefeat(command, target, 0);
                    continue;
                }
                Ff7BattleDamageAction hit = technique != null ? TechniqueDamage(technique, command, target, action) : action;
                ApplyHit(command, target.Actor.Slot, hit, record, elements);
            }
        }
        if (additional is 0x18 or 0x1A)
        {
            List<PresentationRow>? primaryRows = presentationRows;
            presentationRows = null;
            secondaryTargets = ResolveSecondaryAttack(command, additional, record!.AdditionalEffectModifier);
            presentationRows = primaryRows;
        }
        QueueAddedCut(command, action.LinkedMateriaEffects);
    }

    private void ApplyHit(Ff7BattleQueuedCommand command, int targetSlot, Ff7BattleDamageAction action, Ff7BattleAttack? record, ushort elements, Ff7BattleActionReceipt? preparedReceipt = null)
    {
        ushort properties = record?.SpecialFlags ?? (command.ActorSlot < 3 ? party[command.ActorSlot]!.Value.AttackFlags : ushort.MaxValue);
        Ff7BattleAttack? statusRecord = record ?? ReadWeaponStatusAttack(command, action, properties, elements);
        PublishNativeActionContext(command, elements, action.NativePhysicalCategory == true ? (ushort)(properties & ~4) : properties);
        PublishNativeStatusContext(record);
        action = action with
        {
            NativeElements = elements == ushort.MaxValue ? (ushort)0 : elements,
            Affinity = action.IgnoreNativeAffinity ? Ff7BattleDamageAffinity.Normal : ResolveBattleAffinity(targetSlot, elements, action.Affinity),
            IsItem = command.CommandId is (byte)Ff7BattleCommand.Item or (byte)Ff7BattleCommand.Throw or (byte)Ff7BattleCommand.Coin
        };
        ValidateGuestIncoming(command, targetSlot, record);
        ValidateTheftContact(record, targetSlot);
        if (command.CommandId == (byte)Ff7BattleCommand.Morph && MorphUnavailableReason(targetSlot) is string reason)
        {
            throw new NotSupportedException(reason);
        }
        Ff7BattleActorState source = Actor(command.ActorSlot);
        Ff7BattleActorState target = Actor(targetSlot);
        if (record == null && action.Healing && IsVisitor(command.ActorSlot) && VisitorIsZombie(targetSlot))
        {
            action = action with { Healing = false };
        }
        if (action.Formula >> 4 is 1 or 0xB || action.Formula == Ff7NativeBattleDamage.EnemyLevelWeaponFormula)
        {
            (source, action) = ProjectPhysicalFacing(source, target, action);
            action = Ff7NativeBattleActionResolver.ApplyFacingEffect(action, record, target.Actor.Conditions);
            Replace(source);
        }
        Ff7BattleActionVitals sourceVitals = new(source.Actor.HitPoints, source.Actor.MaxHitPoints, source.Actor.MagicPoints, source.Actor.MaxMagicPoints, source.Actor.Statuses);
        Ff7BattleActionVitals targetVitals = BattleContactVitals(target);
        bool requestPlayerTheft = RequestsPlayerTheft(command, action.LinkedMateriaEffects);
        Ff7BattleActionReceipt result;
        if (preparedReceipt is { } prepared)
        {
            result = prepared;
        }
        else if (GetGuestProjection(targetSlot) is { } projection)
        {
            action = Ff7GuestBattleElements.WithDefense(action, elements, projection, GetOriginSavedStatuses(targetSlot));
            IReadOnlyList<byte>? statusResistances = projection.OriginStatusResistances is { } statuses ? statuses : null;
            result = Ff7NativeBattleActionResolver.ResolveGuestContact(Stats(source), sourceVitals, Stats(target), targetVitals, action, Ff7GuestBattleStatuses.ProjectIncoming(statusRecord), random, source.Actor.Slot == targetSlot, statusResistances, GetOriginBattleStatuses(targetSlot), GetOriginSavedStatuses(source.Actor.Slot), GetOriginSavedStatuses(targetSlot), requestPlayerTheft: requestPlayerTheft);
        }
        else if (requestPlayerTheft)
        {
            result = Ff7NativeBattleActionResolver.ResolvePlayerTheftContact(Stats(source), sourceVitals, Stats(target), targetVitals, action, statusRecord, random, source.Actor.Slot == targetSlot, GetOriginBattleStatuses(targetSlot));
        }
        else
        {
            result = Ff7NativeBattleActionResolver.Resolve(Stats(source), sourceVitals, Stats(target), targetVitals, action, statusRecord, random, source.Actor.Slot == targetSlot, GetOriginBattleStatuses(targetSlot));
        }
        if (result.TheftEffect is not null && targetSlot < 3 && record is { Power: 0 })
        {
            result = result with { NativeResultMarker = unchecked((sbyte)target.Actor.HurtAction) };
        }
        if (TryAbsorbGuestGuardianDamage(command, target, action, result))
        {
            return;
        }
        if (source.Actor.Slot != targetSlot)
        {
            Replace(source with { Actor = source.Actor with { HitPoints = result.Source.Hp, MagicPoints = result.Source.Mp, Statuses = result.Source.Statuses } });
        }
        presentationRows?.Add(new(targetSlot, !result.Damage.Missed));
        CaptureImpactPresentation(command, targetSlot, source, result, action, record);
        if (requestPlayerTheft && result.PlayerTheftAdmitted)
        {
            ApplyResidentTheft(command.ActorSlot, targetSlot);
            target = Actor(targetSlot);
        }
        if (!result.Damage.Missed && record is { AdditionalEffect: 0x15 or 0x1C })
        {
            int change = record.AdditionalEffectModifier - 100;
            target = target with { DefensiveModifier = (sbyte)Math.Clamp(target.DefensiveModifier + change, -100, 100), VincentForm = target.VincentForm?.WithDefenseChange(change) };
            if (record.AdditionalEffect == 0x15)
            {
                target = target with { AttackModifier = (sbyte)Math.Clamp(target.AttackModifier + change, -100, 100), MagicModifier = (sbyte)Math.Clamp(target.MagicModifier + change, -100, 100) };
            }
        }
        PublishHit(command, target, action, result);
        if (!result.Damage.Missed && record is { AdditionalEffect: 0x16 or 0x17 })
        {
            Ff7BattleActorState caster = Actor(command.ActorSlot);
            int change = record.AdditionalEffectModifier - 100;
            Replace(record.AdditionalEffect == 0x16
                ? caster with { EvasionModifier = (sbyte)Math.Clamp(caster.EvasionModifier + change, -100, 100) }
                : caster with { AttackModifier = (sbyte)Math.Clamp(caster.AttackModifier + change, -100, 100) });
        }
        ApplyTheftContact(command.ActorSlot, targetSlot, result.TheftEffect);
        if (command.CommandId == (byte)Ff7BattleCommand.Morph && !action.TargetsMagicPoints && target.Actor.HitPoints != 0 && result.Damage.Damage > 0 && result.Target.Hp == 0)
        {
            ApplyMorphReward(command.ActorSlot, targetSlot);
        }
    }

    private bool PublishHit(Ff7BattleQueuedCommand command, Ff7BattleActorState target, Ff7BattleDamageAction action, Ff7BattleActionReceipt result, bool runCounters = true, bool preview = false)
    {
        int targetSlot = target.Actor.Slot;
        if (!preview && TryAbsorbGuestGuardianDamage(command, target, action, result))
        {
            return false;
        }
        if (result.RemovePartyTarget && targetSlot < 3)
        {
            state = state with { PendingPartyRemoval = (byte)(state.PendingPartyRemoval | 1 << targetSlot) };
        }
        if (result.WithdrawTarget && (targetSlot >= 4 || result.RemovePartyTarget))
        {
            state = state with { WithdrawnMask = (ushort)(state.WithdrawnMask.GetValueOrDefault() | 1 << targetSlot) };
        }
        Ff7BattleAiActor native = target.Actor with { CoveredCharacter = byte.MaxValue };
        if (Ff7NativeBattleModelReaction.RowChangeSelector(targetSlot, Ff7NativeAtb.BattleTypeForLayout(Layout), native.Conditions, result.ToggleTargetRow) is short rowSelector)
        {
            result = result with { NativeResultMarker = (sbyte)rowSelector };
            native = native with { Conditions = native.Conditions ^ 0x40u };
        }
        native = ApplyTargetVitals(command, target, native, action, result, preview);
        Ff7BattleHit hit = new(command.ActorSlot, targetSlot, command.AttackId ?? command.Argument, result.Damage, Tick) { NativeResultMarker = result.NativeResultMarker, SuppressNumericPopup = result.SuppressNumericPopup };
        state = state with { LastHit = hit };
        CaptureDamagePopup(hit);
        if (runCounters && !result.Damage.Missed)
        {
            bool firstHit = (state.CounterProcessedMask.GetValueOrDefault() & (1 << targetSlot)) == 0;
            QueueGuestContactReaction(command, target, action, result, firstHit, Ff7BattleGuestReaction.Counter);
            QueueGuestAngeloSupport(command, target, action, result, firstHit);
            QueueGuestContactReaction(command, target, action, result, firstHit, Ff7BattleGuestReaction.AutoPotion);
            PublishActorCounters(command, native, (result.AddedStatuses & 1) != 0, action.NativePhysicalCategory ?? action.UsePhysicalStats);
        }
        return true;
    }

    private Ff7BattleAiActor ApplyTargetVitals(Ff7BattleQueuedCommand command, Ff7BattleActorState target, Ff7BattleAiActor native, Ff7BattleDamageAction action, Ff7BattleActionReceipt result, bool preview)
    {
        int targetSlot = target.Actor.Slot;
        byte gauge = target.LimitGauge;
        if (targetSlot < 3 && (result.Target.Statuses & 1) != 0)
        {
            gauge = 0;
        }
        else if (targetSlot < 3 && target.VincentForm is null && !IsGuestVitalsSlot(targetSlot) && command.ActorSlot >= 4 && !action.TargetsMagicPoints && result.Damage.Damage > 0)
        {
            if (!visitors.TryGetValue(targetSlot, out Ff7BattleVisitor? visitor))
            {
                gauge = Ff7NativeBattleLimits.GainFromEnemyDamage(gauge, result.Damage.Damage, native.MaxHitPoints, native.Statuses, limitDivisors[targetSlot], (GetOriginBattleStatuses(targetSlot) & Ff7GuestBattleStatuses.OriginAura) != 0);
            }
            else if (!preview && target.VisitorGauge is { } current && visitor.Gauge is { } rules)
            {
                CombatCondition ailments = Ff7BattleProfile.Conditions.Read(result.Target.Statuses);
                target = target with { VisitorGauge = rules.ReceiveHit(current, ailments, result.Damage.Damage, checked((int)native.MaxHitPoints), () => random.NextWord()) };
            }
        }
        Ff7BattleStatusTimers timers = Ff7NativeBattleStatusClock.Apply(target.Timers, native.Statuses, result.Target.Statuses);
        uint conditions = action.BackAttack && !result.Damage.Missed ? native.Conditions ^ 0x80u : native.Conditions;
        native = native with { HitPoints = result.Target.Hp, MagicPoints = result.Target.Mp, Statuses = result.Target.Statuses, Conditions = conditions };
        Ff7BattleParameterOperation? parameter = target.ParameterStatus;
        if (parameter is not null && (result.RemovedParameterStatus & parameter.SourceStatusMask) != 0)
        {
            parameter = null;
        }
        parameter ??= result.AddedParameterStatus;
        ushort originSaved = (ushort)((GetOriginSavedStatuses(targetSlot) | result.AddedOriginSavedStatuses) & ~result.RemovedOriginSavedStatuses & Ff7OriginSavedStatusRules.Supported);
        bool receivedInvincibility = target.ReceivedGuestInvincibility || action.LimitGuestInvincibility && (result.AddedStatuses & Ff7NativeBattleStatuses.Peerless) != 0;
        if (!preview)
        {
            target = LearnEnemySkill(command, target);
        }
        Replace(target with { Actor = native, Timers = timers, LimitGauge = gauge, ParameterStatus = parameter, ParameterStatusInitialized = true, OriginSavedStatuses = originSaved, ReceivedGuestInvincibility = receivedInvincibility }, command, preview);
        ReleaseInvalidManipulations();
        ApplyGuestOriginContact(targetSlot, result);
        return Actor(targetSlot).Actor;
    }

    private bool TryAbsorbGuestGuardianDamage(Ff7BattleQueuedCommand command, Ff7BattleActorState target, Ff7BattleDamageAction action, Ff7BattleActionReceipt result)
    {
        int slot = target.Actor.Slot;
        if (target.Actor.HitPoints == 0 || action.TargetsMagicPoints || result.Damage.Missed || result.Damage.Damage <= 0 ||
            GetGuestAttack(slot) is not IFf7BattleGuestGuardian guardian || !guardian.AbsorbGuardianForceDamage(result.Damage.Damage))
        {
            return false;
        }
        Ff7BattleHit hit = new(command.ActorSlot, slot, command.AttackId ?? command.Argument, result.Damage, Tick);
        state = state with { LastHit = hit };
        CaptureDamagePopup(hit);
        return true;
    }

    private void PublishActorCounters(Ff7BattleQueuedCommand command, Ff7BattleAiActor target, bool knockedOut, bool physical, bool typed = true)
    {
        int targetSlot = target.Slot;
        ushort bit = (ushort)(1 << targetSlot);
        ushort hitMask = command.ActorSlot == targetSlot ? (ushort)0 : bit;
        ushort processed = state.CounterProcessedMask ?? 0;
        Ff7BattleAiCounterPlan plan = Ff7BattleAiCallbacks.SelectCounter(target, command.ActorSlot, hitMask, typed ? hitMask : (ushort)0, knockedOut ? bit : (ushort)0, state.WithdrawnMask.GetValueOrDefault(), processed, physical ? (ushort)0 : (ushort)4);
        state = state with { CounterProcessedMask = plan.ProcessedMask };
        Ff7BattleAiActor updated = !typed || (state.WithdrawnMask.GetValueOrDefault() & bit) != 0 ? plan.Target : physical ? plan.Target with { LastPhysicalAttackerMask = (ushort)(1 << command.ActorSlot) } : plan.Target with { LastMagicAttackerMask = (ushort)(1 << command.ActorSlot) };
        Replace(Actor(targetSlot) with { Actor = updated });
        foreach (byte callback in plan.Callbacks)
        {
            InvokeAi(targetSlot, callback);
        }
        if (typed && (state.WithdrawnMask.GetValueOrDefault() & bit) == 0)
        {
            QueueContactEquipmentReactions(command.ActorSlot, targetSlot, plan.Callbacks.Contains((byte)3), !knockedOut && (processed & bit) == 0);
        }
    }

    private (Ff7BattleActorState Source, Ff7BattleDamageAction Action) ProjectPhysicalFacing(Ff7BattleActorState source, Ff7BattleActorState target, Ff7BattleDamageAction action)
    {
        int sourceGroup = FacingGroup(source.Actor);
        int targetGroup = FacingGroup(target.Actor);
        bool sourceFacing = (source.Actor.Conditions & 0x80) != 0;
        bool targetFacing = (target.Actor.Conditions & 0x80) != 0;
        if (sourceGroup == 1 && targetGroup != 1)
        {
            sourceFacing = targetGroup == 0;
        }
        if (sourceFacing != ((source.Actor.Conditions & 0x80) != 0))
        {
            source = source with { Actor = source.Actor with { Conditions = source.Actor.Conditions ^ 0x80u } };
        }
        byte multiplier = target.Actor.Slot < 3 ? (byte)16 : Enemy(target.Actor.Slot).Rewards.Raw.Span[0xA2];
        return (source, action with { BackAttack = sourceGroup != targetGroup && sourceFacing == targetFacing, BackAttackMultiplier = multiplier });
    }

    private int FacingGroup(Ff7BattleAiActor actor)
    {
        bool enemy = actor.Slot >= 4;
        return Ff7NativeAtb.BattleTypeForLayout(Layout) switch
        {
            0 or 1 => enemy ? 1 : 0,
            2 => enemy ? 0 : 1,
            4 => enemy ? (actor.Conditions & 2) != 0 ? 2 : 0 : 1,
            _ => enemy ? 1 : (actor.Slot == 1) == (Layout == 7) ? 0 : 2
        };
    }

    internal Ff7Progress PublishVitals(Ff7Progress progress)
    {
        Ff7CharacterState[] updated = (Ff7CharacterState[])progress.Characters.Clone();
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.Actor.Slot >= 3 || IsVisitor(actor.Actor.Slot))
            {
                continue;
            }
            bool transformed = TrySplitTransform(state, actor, out Ff7BattleAiActor native);
            if (actor.RemovedFromParty && (!transformed || IsGuestVitalsSlot(actor.Actor.Slot)))
            {
                continue;
            }
            if (actor.VincentForm is { } form)
            {
                native = form.RestoreVitals(native);
            }
            int index = Array.FindIndex(updated, character => character.Id == Ff7NativeCharacterIdentity.RecordId(actor.Identity));
            Ff7CharacterState original = updated[index];
            Ff7CharacterState projected = actor.RemovedFromParty ? original with { NativeRecord = original.NativeRecord.ToArray() } : Ff7NativeBattlePartyRecord.ProjectStatusesAndRow(original, native);
            byte[] record = projected.NativeRecord;
            if (IsGuestVitalsSlot(actor.Actor.Slot))
            {
                updated[index] = projected;
                continue;
            }
            record[15] = actor.LimitGauge;
            uint hp = native.HitPoints;
            ushort mp = native.MagicPoints;
            if (transformed)
            {
                hp = Math.Min(hp, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(56)));
                mp = Math.Min(mp, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(58)));
            }
            if (hp == Ff7NativeBattleDamage.LuckySevensHitPoints)
            {
                hp = 1;
            }
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), checked((ushort)hp));
            BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), mp);
            updated[index] = original with { NativeRecord = record, HitPoints = (int)hp, MagicPoints = mp };
        }
        return progress with { Characters = updated, Inventory = (Ff7InventorySlot[])state.Inventory.Clone(), Gil = BattleGil, BattleRng = random.Capture(), PartyAiAliases = state.PartyAiAliases?.ToArray() };
    }

    internal Ff7VictoryProjection ProjectVictory(Ff7Progress progress, long fieldGeneration)
    {
        if (Outcome != Ff7BattleOutcome.Victory)
        {
            throw new InvalidOperationException("Only a completed FFVII victory has rewards.");
        }
        int[] guestStoryCharacters = [.. state.GetGuestSlotStates().Select(guest => guest.Binding.StoryCharacter), .. visitors.Values.Select(visitor => visitor.StoryCharacter)];
        Ff7BattleRng candidate = new(kernel[2].Data.Span, random.Capture());
        bool completed = progress.CompletedBattles.Any(receipt => receipt.FieldGeneration == fieldGeneration && receipt.RequestId == RequestId);
        Ff7Progress resultProgress = completed ? progress : PublishEnemySkills(PublishVitals(progress));
        int removedCharacterMask = 0;
        foreach (Ff7BattleActorState actor in state.Actors)
        {
            if (actor.RemovedFromParty)
            {
                removedCharacterMask |= 1 << actor.Identity;
            }
        }
        return Ff7DebugVictory.Project(resultProgress, Formation, kernel, fieldGeneration, RequestId, candidate, IsDefeated, guestStoryCharacters: guestStoryCharacters, suppressRewards: RewardsSuppressed, experienceReward: ReadActorExperienceReward, gilReward: ReadActorGilReward, maximumCharacterLevel: state.MaximumCharacterLevel, suppressItemDrop: HasConsumedEnemyDrop, occurrenceReward: ReadRewardForOccurrence, activePetrified: id => state.Actors.Any(actor => actor.Actor.Slot < 3 && actor.Identity == id && (actor.Actor.Statuses & 0x4000) != 0), capturedCardEnemyIds: CapturedCardEnemyIds(), droppedMonsterCards: DropMonsterCards(), ff8AbilityPoints: ReadFf8AbilityPoints, removedCharacterMask: removedCharacterMask);
    }

    public Ff7BattleReward PreviewVictory()
    {
        if (Outcome != Ff7BattleOutcome.Victory)
        {
            throw new InvalidOperationException("Only a completed FFVII victory has rewards.");
        }
        if (RewardsSuppressed)
        {
            return new(0, 0, 0, []);
        }
        Ff7BattleRng preview = new(kernel[2].Data.Span, random.Capture());
        Ff7BattleReward reward = Ff7DebugVictory.ResolveRewards(Formation, preview, IsDefeated, ReadActorExperienceReward, ReadActorGilReward, HasConsumedEnemyDrop, ReadRewardForOccurrence, ReadFf8AbilityPoints);
        int gilBonus = state.Actors.Where(actor => actor.Actor.Slot < 3 && !actor.RemovedFromParty).Sum(actor => ResidentEquipment(actor.Actor.Slot).Passives.GilBonusUnits);
        return Ff7DebugVictory.ApplyGilBonus(reward with { CapturedCardEnemyIds = CapturedCardEnemyIds(), DroppedMonsterCards = DropMonsterCards() }, gilBonus);
    }

    private bool IsBossBattle => animations is not null && state.Actors.Any(actor => actor.Actor.Slot >= 4 && Ff7BattleActorDeath.IsBossKind(animations.DeathType(ActorModel(actor.Actor.Slot))));

    private uint ReadActorExperienceReward(SceneEnemyInstance instance)
    {
        SceneBattleEnemy enemy = Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance));
        return IsGuestMonsterDefeat(instance) ? 0u : Ff7BattleAi.ReadExperienceReward(Data, Actor(enemy.FormationSlot + 4).Actor);
    }

    private uint ReadActorGilReward(SceneEnemyInstance instance)
    {
        SceneBattleEnemy enemy = Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance));
        return Ff7BattleAi.ReadGilReward(Data, Actor(enemy.FormationSlot + 4).Actor);
    }

    private bool HasConsumedEnemyDrop(SceneEnemyInstance instance)
    {
        SceneBattleEnemy enemy = Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance));
        return Actor(enemy.FormationSlot + 4) is { PlayerTheftConsumed: true } or { Morphed: true };
    }

    private SceneEnemyReward ReadRewardForOccurrence(SceneEnemyInstance instance)
    {
        return Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance)).Rewards;
    }

    private byte ReadFf8AbilityPoints(SceneEnemyInstance instance)
    {
        SceneBattleEnemy enemy = Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance));
        return state.EnemyExtensions?.SingleOrDefault(extension => extension.ActorSlot == enemy.FormationSlot + 4)?.Ff8AbilityPoints ?? 0;
    }

    private bool IsDefeated(SceneEnemyInstance instance)
    {
        SceneBattleEnemy enemy = Data.Enemies.Single(candidate => ReferenceEquals(candidate.Placement, instance));
        int slot = enemy.FormationSlot + 4;
        return !IsAlive(Actor(slot)) && (state.WithdrawnMask.GetValueOrDefault() & 1 << slot) == 0;
    }
}
