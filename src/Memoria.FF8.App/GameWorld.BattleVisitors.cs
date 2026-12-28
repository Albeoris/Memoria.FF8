using Memoria.Battle;
using Memoria.Battle.Profiles;
using System.Collections.Immutable;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private sealed record VisitingWorlds(Func<CombinedSessionSave?> Read, Action<CombinedSessionSave> Commit, Func<Ff7Installation> OpenFf7, string? Ff9GameDirectory);
    private VisitingWorlds? visitingWorlds;

    internal void ConfigureCrossover(Func<CombinedSessionSave?> read, Action<CombinedSessionSave> commit, Func<Ff7Installation> openFf7, string? ff9GameDirectory)
    {
        visitingWorlds = new(read, commit, openFf7, ff9GameDirectory);
    }

    private BattleCombatantDefinition[] BindVisitors(BattleCombatantDefinition[] party)
    {
        if (visitingWorlds?.Read() is not { ActiveGame: SessionGame.Ff8 } state)
        {
            return party;
        }
        CharacterAppearanceMapping[] mappings = state.MappingsFor(SessionGame.Ff8).Where(mapping => party.Any(actor => actor.ModelId == mapping.StoryCharacter)).ToArray();
        if (mappings.Length == 0)
        {
            return party;
        }
        if (mappings.Select(mapping => (mapping.AppearanceGame, mapping.AppearanceCharacter)).Distinct().Count() != mappings.Length)
        {
            throw new InvalidOperationException("Each visiting party member may occupy only one active slot.");
        }
        using CrossoverFf9Guest? nine = mappings.Any(mapping => mapping.AppearanceGame == SessionGame.Ff9)
            ? new(visitingWorlds.Ff9GameDirectory, state.Ff9Payload ?? throw new InvalidDataException("A visiting FFIX party requires its saved world.")) : null;
        Ff7Installation? seven = null;
        foreach (CharacterAppearanceMapping mapping in mappings)
        {
            int index = Array.FindIndex(party, actor => actor.ModelId == mapping.StoryCharacter);
            CrossoverVisitor guest = mapping.AppearanceGame switch
            {
                SessionGame.Ff7 => CrossoverVisitor.FromSeven(new(seven ??= visitingWorlds.OpenFf7(), state.Ff7 ?? throw new InvalidDataException("A visiting FFVII party requires its saved world."), mapping.AppearanceCharacter)),
                SessionGame.Ff9 => ReadVisitor(nine!, mapping.AppearanceCharacter),
                _ => throw new InvalidDataException("Unknown source of the visiting party member.")
            };
            if (state.CharacterNameOverride(SessionGame.Ff8, mapping.StoryCharacter) is string name)
            {
                guest = guest with { Name = name };
            }
            party[index] = BindVisitor(party[index], guest, BattleResources.ActionDefinitions, BattleResources.ReadNativeCommand, BattleResources.NativeCommandVariants);
        }
        return party;
    }

    private static CrossoverVisitor ReadVisitor(CrossoverFf9Guest source, int slot)
    {
        CrossoverVisitor guest = source.Read(slot);
        if (source.Trance(slot) is not { } rules)
        {
            return guest;
        }
        CrossoverVisitor active = source.Read(slot, trance: true);
        var unlocked = active.Spells.ToDictionary(spell => spell.SourceId!.Value);
        List<CombatSpell> spells = [];
        foreach (CombatSpell normal in guest.Spells)
        {
            // Keep a queued cast valid when the actor changes form before their turn.
            spells.Add(unlocked.Remove(normal.SourceId!.Value, out CombatSpell? upgraded) ? normal with { DoubleCastWhileActive = upgraded.DoubleCast } : normal);
        }
        spells.AddRange(unlocked.Values.Select(spell => spell with { RequiresGauge = true }));
        var known = guest.Techniques.Select(technique => (technique.SourceId, technique.Stock, technique.Jump?.Repeat)).ToHashSet();
        var additions = active.Techniques.Where(technique => !known.Contains((technique.SourceId, technique.Stock, technique.Jump?.Repeat)));
        return guest with
        {
            GaugeRules = rules,
            Spells = spells,
            Techniques = [.. guest.Techniques, .. additions.Select(technique => technique with { RequiresGauge = true })],
            Unsupported = [.. guest.Unsupported.Union(active.Unsupported)]
        };
    }

    internal static BattleCombatantDefinition BindVisitor(BattleCombatantDefinition resident, CrossoverVisitor guest, IEnumerable<BattleActionDefinition> actions, Func<byte, BattleNativeCommandBinding> command, NativeBattleCommandVariant[]? variants = null)
    {
        static int ByteStat(int value) => Math.Clamp(value, 0, byte.MaxValue);
        CombatAffinities equipment = guest.Equipment;
        byte attack = Ff8BattleProfile.Elements(equipment.Attack);
        byte percent = attack == 0 ? (byte)0 : (byte)100;
        int[] defenses = new int[8];
        for (int bit = 0; bit < defenses.Length; bit++)
        {
            defenses[bit] = 900 - equipment.DamagePercent(Ff8BattleProfile.Elements((byte)(1 << bit)));
        }
        ConditionMap conditions = Ff8BattleProfile.Conditions;
        ulong initial = conditions.Write(equipment.Initial | equipment.Permanent);
        ulong onHit = conditions.Write(equipment.OnHit);
        ulong immune = conditions.Write(equipment.Prevented);
        byte[] resistances = new byte[40];
        for (int bit = 0; bit < resistances.Length; bit++)
        {
            resistances[bit] = (immune & (1UL << bit)) != 0 ? (byte)200 : (byte)100;
        }
        var matched = CombatSpell.BindCommands(guest.Spells, actions, Ff8CombatActions.DescribeSpell, action => action.Id, BattleMagicPoints.AdditionalSlots, Ff8BattleProfile.Profile).ToArray();
        BattleMagicPoints pool = new(guest.Mp, guest.MaxMp, matched.ToImmutableDictionary(pair => pair.Slot, pair => pair.Source))
        {
            Templates = matched.Where(pair => pair.Host.Id != pair.Slot).ToImmutableDictionary(pair => pair.Slot, pair => pair.Host.Id),
            Unavailable = [.. guest.Unsupported, .. guest.Spells.Except(matched.Select(pair => pair.Source)).Select(spell => spell.Name)]
        };
        byte physicalCommand = guest.Theft == CombatTheft.Mug ? (byte)12 : (byte)1;
        byte theft = guest.Theft == CombatTheft.Steal ? variants?.FirstOrDefault(rule => rule.Kind == NativeBattleCommandVariantKind.Theft)?.Command ?? 0 : (byte)0;
        ImmutableArray<BattleTechnique> techniques = [.. guest.Techniques];
        if (guest.Theft == CombatTheft.Steal && theft == 0 && guest.TheftName is { } name)
        {
            techniques = techniques.Add(new(name, name, new(TargetScope.Single, false, false)) { Theft = CombatTheft.Steal });
        }
        ImmutableArray<byte> slots = matched.Length == 0 && pool.Unavailable.IsEmpty ? [physicalCommand, 4, theft, 0] : [physicalCommand, 2, 4, theft];
        ImmutableArray<BattleNativeCommandBinding> commands = BattlePartyProjection.ReadCommandBindings(slots, command);
        BattleNativeAction? physical = resident.NativeAttack is { } weapon ? weapon with
        {
            AttackType = 1,
            Power = (byte)ByteStat(guest.Attack),
            Critical = 0,
            Element = attack,
            ElementPercent = percent,
            Statuses0 = (byte)onHit,
            Statuses1 = (uint)(onHit >> 8),
            StatusAttack = (byte)(100 + equipment.OnHitChance),
            Hit = (byte)ByteStat(guest.Accuracy)
        } : null;
        return resident with
        {
            Name = guest.Name,
            Level = guest.Level,
            MaximumHp = guest.MaxHp,
            CurrentHp = guest.Hp,
            Attack = ByteStat(guest.Strength),
            PhysicalPower = ByteStat(guest.Attack),
            Speed = Math.Clamp(guest.Speed, 1, 255),
            Defense = ByteStat(guest.Defense),
            Magic = ByteStat(guest.Magic),
            Spirit = ByteStat(guest.MagicDefense),
            Luck = ByteStat(guest.Luck),
            Evasion = ByteStat(guest.Evade),
            Hit = ByteStat(guest.Accuracy),
            NativeStatus0 = (byte)initial,
            NativeStatus1 = (uint)(initial >> 8),
            NativeStatusResistances = resistances,
            NativeRetainedStatusBits = 0,
            ElementAttack = attack,
            ElementAttackPercent = percent,
            ElementDefenses = defenses,
            NativePlayerStatRules = null,
            MaximumHpMultiplier = 1,
            GuardianForceCompatibility = null,
            // The linked model loader still needs the story weapon resource. The guest owns the mechanics.
            WeaponName = null,
            WeaponProfile = resident.WeaponId is int weaponId ? new(weaponId, resident.WeaponProfile?.ResourceOwner ?? resident.ModelId, 0, BattleWeaponCapabilities.None, 0) : null,
            NativeRenzokukenMagicIds = [],
            NativeKillCount = 0,
            DrainPercent = 0,
            NativeAttack = physical,
            NativeLimitFamilies = null,
            NativeLimit = null,
            AutoRegen = (equipment.Permanent & CombatCondition.Regen) != 0,
            AutoRevive = (equipment.Initial & CombatCondition.AutoLife) != 0,
            Hide = false,
            NativeStartsWithFullGauge = false,
            NativeCommands = commands,
            NativeCommandSlots = slots,
            Abilities = BattlePartyProjection.ReadCommandAbilities(commands),
            NativeMagicInventory = null,
            MagicStocks = [],
            Techniques = techniques,
            Modifiers = guest.Modifiers,
            GaugeRules = guest.GaugeRules,
            MagicPoints = pool,
            EquipmentIds = []
        };
    }

    private Action? PrepareVisitorSettlement(BattleResult result, BattleRewardSummary rewards)
    {
        BattlePartyResult[] participants = result.Party.Where(member => member.MagicPointsAfter.HasValue).ToArray();
        if (participants.Length == 0)
        {
            return null;
        }
        VisitingWorlds worlds = visitingWorlds ?? throw new InvalidOperationException("The visiting party lost its source worlds.");
        CombinedSessionSave state = worlds.Read() ?? throw new InvalidOperationException("The visiting party lost its suspended campaign.");
        CharacterAppearanceMapping[] mappings = state.MappingsFor(SessionGame.Ff8);
        using CrossoverFf9Guest? nine = mappings.Any(mapping => mapping.AppearanceGame == SessionGame.Ff9 && participants.Any(member => member.CharacterId == mapping.StoryCharacter))
            ? new(worlds.Ff9GameDirectory, state.Ff9Payload!) : null;
        Ff7Installation? installation = null;
        Ff7SessionSave? seven = state.Ff7;
        IReadOnlySet<byte> departed = result.DepartedPartyRows;
        foreach (BattlePartyResult participant in participants)
        {
            CharacterAppearanceMapping mapping = mappings.Single(mapping => mapping.StoryCharacter == participant.CharacterId);
            int experience = rewards.CharacterExperience.GetValueOrDefault(participant.Row);
            int points = !departed.Contains(participant.Row) && (participant.StatusAfter & 5) == 0 ? rewards.VisitorAbilityPoints : 0;
            int mp = participant.MagicPointsAfter!.Value;
            if (mapping.AppearanceGame == SessionGame.Ff7)
            {
                CrossoverFf7Guest guest = new(installation ??= worlds.OpenFf7(), seven!, mapping.AppearanceCharacter);
                seven = guest.Apply(seven!, participant.HitPointsAfter, mp, experience, points, participant.GaugeAfter);
            }
            else
            {
                BattleCondition statuses = CrossoverFf9Affinity.FromEight(participant.StatusAfter, 0);
                nine!.Apply(mapping.AppearanceCharacter, participant.HitPointsAfter, mp, experience, points, statuses, CrossoverFf9Affinity.FromEight(byte.MaxValue, 0), participant.GaugeAfter);
            }
        }
        if (result.TechniqueDebits.Count != 0)
        {
            (nine ?? throw new InvalidDataException("The originating inventory is unavailable.")).Spend(result.TechniqueDebits);
        }
        CombinedSessionSave updated = state with { Ff7 = seven, Ff9Payload = nine?.Capture() ?? state.Ff9Payload };
        updated.Validate();
        return () => worlds.Commit(updated);
    }
}
