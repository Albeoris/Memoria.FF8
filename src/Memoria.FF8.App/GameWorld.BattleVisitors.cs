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
                SessionGame.Ff9 => nine!.Read(mapping.AppearanceCharacter),
                _ => throw new InvalidDataException("Unknown source of the visiting party member.")
            };
            party[index] = BindVisitor(party[index], guest, BattleResources.ActionDefinitions, BattleResources.ReadNativeCommand);
        }
        return party;
    }

    internal static BattleCombatantDefinition BindVisitor(BattleCombatantDefinition resident, CrossoverVisitor guest, IEnumerable<BattleActionDefinition> actions, Func<byte, BattleNativeCommandBinding> command)
    {
        static int ByteStat(int value) => Math.Clamp(value, 0, byte.MaxValue);
        Ff7EquipmentEffects equipment = guest.Equipment;
        byte attack = Ff7GuestBattleElements.ToOrigin(equipment.AttackElements);
        byte percent = attack == 0 ? (byte)0 : (byte)100;
        int[] defenses = new int[8];
        for (int bit = 0; bit < defenses.Length; bit++)
        {
            defenses[bit] = equipment.DefenseAgainst(Ff7GuestBattleElements.ToHost((byte)(1 << bit))) switch
            {
                Ff7BattleDamageAffinity.Double => 700,
                Ff7BattleDamageAffinity.Half => 850,
                Ff7BattleDamageAffinity.Nullify => 900,
                Ff7BattleDamageAffinity.Absorb => 1000,
                _ => 800
            };
        }
        ushort saved = (ushort)(Ff7GuestBattleStatuses.ToOrigin(equipment.InitialStatuses) | CrossoverFf9Affinity.ToEight(guest.NineStatuses, 0));
        uint statuses = Ff7GuestBattleStatuses.ToOriginBattle(equipment.InitialStatuses);
        if ((guest.NineStatuses & BattleCondition.Float) != 0)
        {
            statuses |= Ff7GuestBattleStatuses.OriginFloat;
        }
        byte[] resistances = new byte[40];
        for (int bit = 0; bit < resistances.Length; bit++)
        {
            uint mask = bit < 8 ? Ff7GuestBattleStatuses.ToHostStatuses((ushort)(1 << bit), 0) : Ff7GuestBattleStatuses.ToHostStatuses(0, 1u << (bit - 8));
            resistances[bit] = (equipment.ImmuneStatuses & mask) != 0 ? (byte)200 : (byte)100;
        }
        var matched = CrossoverGuestSpell.Match(guest.Spells, actions, CrossoverGuestSpell.FromFf8, action => action.Power).ToArray();
        BattleMagicPoints pool = new(guest.Mp, guest.MaxMp, matched.ToImmutableDictionary(pair => pair.Host.Id, pair => pair.Source.Cost))
        {
            Names = matched.ToImmutableDictionary(pair => pair.Host.Id, pair => pair.Source.Name),
            Unavailable = [.. guest.Unsupported, .. guest.Spells.Except(matched.Select(pair => pair.Source)).Select(spell => spell.Name)]
        };
        ImmutableArray<byte> slots = matched.Length == 0 && pool.Unavailable.IsEmpty ? [1, 4, 0, 0] : [1, 2, 4, 0];
        ImmutableArray<BattleNativeCommandBinding> commands = slots.Where(slot => slot != 0).Select(command).ToImmutableArray();
        BattleNativeAction? physical = resident.NativeAttack is { } weapon ? weapon with
        {
            Power = (byte)ByteStat(guest.Attack),
            Element = attack,
            ElementPercent = percent,
            Statuses0 = Ff7GuestBattleStatuses.ToOrigin(equipment.AttackStatuses),
            Statuses1 = Ff7GuestBattleStatuses.ToOriginBattle(equipment.AttackStatuses),
            StatusAttack = equipment.AttackStatuses == 0 ? (byte)100 : (byte)200,
            Hit = 100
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
            Hit = 100,
            NativeStatus0 = saved,
            NativeStatus1 = statuses,
            NativeStatusResistances = resistances,
            NativeRetainedStatusBits = 0,
            ElementAttack = attack,
            ElementAttackPercent = percent,
            ElementDefenses = defenses,
            NativePlayerStatRules = null,
            NativeAttack = physical,
            NativeLimitFamilies = null,
            NativeLimit = null,
            AutoRegen = false,
            AutoRevive = (guest.NineStatuses & BattleCondition.AutoLife) != 0,
            Hide = false,
            NativeStartsWithFullGauge = false,
            NativeCommands = commands,
            NativeCommandSlots = slots,
            Abilities = slots.Where(slot => slot != 0).Select(BattleCommandPresentation.AbilityFor).ToArray(),
            NativeMagicInventory = null,
            MagicStocks = [],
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
        foreach (BattlePartyResult participant in participants)
        {
            CharacterAppearanceMapping mapping = mappings.Single(mapping => mapping.StoryCharacter == participant.CharacterId);
            int experience = rewards.CharacterExperience.GetValueOrDefault(participant.Row);
            int points = (participant.StatusAfter & 5) == 0 ? rewards.VisitorAbilityPoints : 0;
            int mp = participant.MagicPointsAfter!.Value;
            if (mapping.AppearanceGame == SessionGame.Ff7)
            {
                CrossoverFf7Guest guest = new(installation ??= worlds.OpenFf7(), seven!, mapping.AppearanceCharacter);
                seven = guest.Apply(seven!, participant.HitPointsAfter, mp, experience, points);
            }
            else
            {
                BattleCondition statuses = CrossoverFf9Affinity.FromEight(participant.StatusAfter, 0);
                nine!.Apply(mapping.AppearanceCharacter, participant.HitPointsAfter, mp, experience, points, statuses, CrossoverFf9Affinity.FromEight(byte.MaxValue, 0));
            }
        }
        CombinedSessionSave updated = state with { Ff7 = seven, Ff9Payload = nine?.Capture() ?? state.Ff9Payload };
        updated.Validate();
        return () => worlds.Commit(updated);
    }
}
