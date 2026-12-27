using Memoria.Battle;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    internal string? Ff9GameDirectory { get; set; }
    private Ff7BattleSpell[]? visitorSpellCatalog;
    private byte[]? settlingVisitorPayload;

    private byte[] ReadVisitorPayload() => settlingVisitorPayload ?? envelope.Ff9Payload ?? throw new InvalidDataException("A visiting FFIX party requires its saved world.");

    private void PublishVisitorPayload(byte[] payload)
    {
        if (settlingVisitorPayload is not null)
        {
            settlingVisitorPayload = payload;
        }
        else
        {
            envelope = envelope with { Ff9Payload = payload };
        }
    }

    private IFf7GuestFieldVitals? FieldVisitors(IReadOnlyList<int> party, IFf7GuestFieldVitals? eight, Func<byte[]> read, Action<byte[]> publish)
    {
        CharacterAppearanceMapping[] mappings = envelope.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Where(mapping => party.Contains(mapping.StoryCharacter)).ToArray();
        return mappings.Length == 0 ? eight : new CrossoverFieldVisitors(mappings, eight, Ff9GameDirectory, read, publish);
    }

    private sealed class VisitorFieldEntry(Ff7Scene owner, IFf7GuestFieldEntry? eight, byte[] source) : IFf7GuestFieldEntry
    {
        private int[]? previousParty;
        private IFf7GuestFieldVitals? projection;
        private byte[]? changed;

        public IFf7GuestFieldVitals? ForParty(IReadOnlyList<int> party)
        {
            if (previousParty is null || !previousParty.SequenceEqual(party))
            {
                projection = owner.FieldVisitors(party, eight?.ForParty(party), () => changed ?? source, payload => changed = payload);
                previousParty = party.ToArray();
            }
            return projection;
        }

        public void Commit()
        {
            if (!ReferenceEquals(source, owner.ReadVisitorPayload()))
            {
                throw new InvalidOperationException("The visiting party changed during field entry.");
            }
            eight?.Commit();
            if (changed is not null)
            {
                owner.PublishVisitorPayload(changed);
            }
        }
    }

    private Ff7Session RestoreWithVisitors(CombinedSessionSave source, Ff7SessionSave save)
    {
        return Ff7Session.Restore(installation, save, save.Battle is null ? [] : ReadBattleVisitors(save.Progress.Party, source));
    }

    private IReadOnlyList<Ff7BattleVisitor> ReadBattleVisitors(int[] party) => ReadBattleVisitors(party, envelope);

    private IReadOnlyList<Ff7BattleVisitor> ReadBattleVisitors(int[] party, CombinedSessionSave source)
    {
        CharacterAppearanceMapping[] mappings = source.MappingsFor(SessionGame.Ff7, SessionGame.Ff9).Where(mapping => party.Contains(mapping.StoryCharacter)).ToArray();
        if (mappings.Length == 0)
        {
            return [];
        }
        if (mappings.Select(mapping => mapping.AppearanceCharacter).Distinct().Count() != mappings.Length)
        {
            throw new InvalidOperationException("Each FFIX party member may occupy only one active slot.");
        }
        using CrossoverFf9Guest visitors = new(Ff9GameDirectory, source.Ff9Payload ?? throw new InvalidDataException("A visiting FFIX party requires its saved world."));
        visitorSpellCatalog ??= Ff7NativeBattleSpells.Catalog(KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path))).ToArray();
        return mappings.Select(mapping => PrepareBattleVisitor(mapping.StoryCharacter, visitors, mapping.AppearanceCharacter, visitorSpellCatalog)).ToArray();
    }

    internal static Ff7BattleVisitor PrepareBattleVisitor(int story, CrossoverFf9Guest visitors, int slot, IReadOnlyList<Ff7BattleSpell> catalog)
    {
        CombatGaugeRules? gauge = visitors.Trance(slot);
        Ff7BattleVisitor visitor = PrepareBattleVisitor(story, visitors.Read(slot), catalog);
        return visitor with
        {
            Commands = visitor.Commands with { Theft = visitors.Theft(slot, false) },
            Gauge = gauge,
            ActiveCommands = gauge == null ? null : VisitorMenu(visitors.Read(slot, true), catalog) with { Theft = visitors.Theft(slot, true) }
        };
    }

    internal static Ff7BattleVisitor PrepareBattleVisitor(int story, CrossoverVisitor guest, IEnumerable<Ff7BattleSpell> catalog)
    {
        static byte ByteStat(int value) => (byte)Math.Clamp(value, 0, byte.MaxValue);
        Ff7BattleDamageActor actor = new(checked((ushort)guest.Level), ByteStat(guest.Strength + guest.Attack), ByteStat(guest.Magic), ByteStat(guest.Speed), ByteStat(guest.Luck), ByteStat(guest.Evade), ByteStat(guest.MagicEvade), checked((ushort)guest.Defense), checked((ushort)guest.MagicDefense), BackRow: guest.BackRow);
        Ff7EquipmentEffects equipment = Ff7BattleProfile.Equipment(guest.Equipment);
        Ff7BattleDamageAction attack = new(0x11, 16, ByteStat(guest.Accuracy), LongRange: guest.LongRange, CanBeBlinded: true, UsePhysicalStats: true) { NativeElements = equipment.AttackElements, NativePhysicalCategory = true };
        Ff7BattlePlayerStats stats = new(actor, attack, guest.LongRange ? (byte)0x13 : (byte)0x33, equipment.AttackElements) { Equipment = equipment, AttackFlags = 0xFFFB };
        return new(story, guest.Name, checked((ushort)guest.Hp), checked((ushort)guest.MaxHp), checked((ushort)guest.Mp), checked((ushort)guest.MaxMp), stats, VisitorMenu(guest, catalog))
        {
            WeaponStatusThreshold = Ff7BattleProfile.StatusThreshold(guest.Equipment.OnHitChance)
        };
    }

    private static Ff7VisitorMenu VisitorMenu(CrossoverVisitor guest, IEnumerable<Ff7BattleSpell> catalog)
    {
        var matches = CombatSpell.Bind(guest.Spells, catalog, spell => Ff7BattleProfile.DescribeSpell(spell.Attack)).ToArray();
        Ff7BattleSpell[] spells = matches.Select(pair => pair.Host with
        {
            Attack = pair.Host.Attack with
            {
                CastingCost = checked((ushort)pair.Source.Cost),
                TargetFlags = pair.Source.Targets is { } targets ? Ff7BattleProfile.Targets(targets, selectable: true) : pair.Host.Attack.TargetFlags
            }
        }).ToArray();
        return new(spells)
        {
            DoubleCastSpells = matches.Where(pair => pair.Source.DoubleCast).Select(pair => (ushort)pair.Host.AttackId).ToHashSet(),
            SpellNames = matches.ToDictionary(pair => pair.Host.AttackId, pair => pair.Source.Name),
            Unavailable = [.. guest.Unsupported, .. guest.Spells.Except(matches.Select(pair => pair.Source)).Select(spell => spell.Name)]
        };
    }

    private CombinedSessionSave WithSettledVisitors(CombinedSessionSave source, Ff7BattleSession battle)
    {
        Ff7BattleActorState[] participants = battle.Actors.Where(actor => battle.IsVisitor(actor.Actor.Slot)).ToArray();
        if (participants.Length == 0)
        {
            return source;
        }
        using CrossoverFf9Guest visitors = new(Ff9GameDirectory, source.Ff9Payload ?? throw new InvalidDataException("The visiting FFIX party lost its saved world."));
        CharacterAppearanceMapping[] mappings = source.MappingsFor(SessionGame.Ff7, SessionGame.Ff9);
        Ff7BattleReward? reward = battle.Outcome == Ff7BattleOutcome.Victory ? Session!.PreviewBattleVictory().Reward : null;
        foreach (Ff7BattleActorState participant in participants)
        {
            int slot = mappings.Single(mapping => mapping.StoryCharacter == participant.Identity).AppearanceCharacter;
            Ff7BattleAiActor actor = participant.Actor;
            BattleCondition statuses = (BattleCondition)CrossoverFf9Affinity.NineStatuses(actor.Statuses);
            BattleCondition transferred = (BattleCondition)CrossoverFf9Affinity.NineStatuses(uint.MaxValue);
            visitors.Apply(slot, checked((int)actor.HitPoints), actor.MagicPoints, checked((int)(reward?.Experience ?? 0)), checked((int)(reward?.AbilityPoints ?? 0)), statuses, transferred, participant.VisitorGauge);
        }
        return source with { Ff9Payload = visitors.Capture() };
    }

    private bool SettleVisitors(Ff7BattleSession battle)
    {
        if (!battle.Actors.Any(actor => battle.IsVisitor(actor.Actor.Slot)))
        {
            return false;
        }
        Ff7Session owner = Session ?? throw new InvalidOperationException("Battle visitors require the active FFVII session.");
        CombinedSessionSave settled = WithSettledVisitors(envelope, battle);
        settlingVisitorPayload = settled.Ff9Payload;
        try
        {
            owner.PrepareBattleResult(battle).Commit(() => envelope = settled with { Ff9Payload = settlingVisitorPayload });
        }
        finally
        {
            settlingVisitorPayload = null;
        }
        if (battle.Outcome == Ff7BattleOutcome.Defeat && !battle.ReturnsAfterDefeat)
        {
            Attach(null, envelope, suspendedGuests, retainedBattleAtbMode, originGameplayProfile);
        }
        else
        {
            envelope = CaptureNativeSession();
        }
        MixedCombatSettled?.Invoke(envelope);
        return true;
    }
}
