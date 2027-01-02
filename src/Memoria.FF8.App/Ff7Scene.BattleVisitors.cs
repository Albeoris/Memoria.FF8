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
        using CrossoverFf9Guest visitors = new(Ff9GameDirectory, source.Ff9Payload ?? throw new InvalidDataException("A visiting FFIX party requires its saved world."));
        visitorSpellCatalog ??= Ff7NativeBattleSpells.Catalog(KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path))).ToArray();
        int[] deployedSlots = mappings.Select(mapping => mapping.AppearanceCharacter).ToArray();
        return mappings.Select(mapping => PrepareBattleVisitor(mapping.StoryCharacter, visitors, mapping.AppearanceCharacter, visitorSpellCatalog, deployedSlots)).ToArray();
    }

    internal static Ff7BattleVisitor PrepareBattleVisitor(int story, CrossoverFf9Guest visitors, int slot, IReadOnlyList<Ff7BattleSpell> catalog, IReadOnlyList<int>? deployedSlots = null)
    {
        CombatGaugeRules? gauge = visitors.Trance(slot);
        Ff7BattleVisitor visitor = PrepareBattleVisitor(story, visitors.Read(slot, deployedSlots: deployedSlots), catalog);
        return visitor with
        {
            OriginSlot = slot,
            Gauge = gauge,
            ActiveCommands = gauge == null ? null : VisitorMenu(visitors.Read(slot, true, deployedSlots), catalog)
        };
    }

    internal static Ff7BattleVisitor PrepareBattleVisitor(int story, CrossoverVisitor guest, IEnumerable<Ff7BattleSpell> catalog)
    {
        static byte ByteStat(int value) => (byte)Math.Clamp(value, 0, byte.MaxValue);
        Ff7BattleDamageActor actor = new(checked((ushort)guest.Level), ByteStat(guest.Strength + guest.Attack), ByteStat(guest.Magic), ByteStat(guest.Speed), ByteStat(guest.Luck), ByteStat(guest.Evade), ByteStat(guest.MagicEvade), checked((ushort)guest.Defense), checked((ushort)guest.MagicDefense), BackRow: guest.BackRow);
        Ff7EquipmentEffects equipment = Ff7BattleProfile.Equipment(guest.Equipment);
        Ff7BattleDamageAction attack = new(0x11, 16, ByteStat(guest.Accuracy), LongRange: guest.LongRange, Healing: guest.HealsWithWeapon, CanBeBlinded: true, UsePhysicalStats: true) { NativeElements = equipment.AttackElements, NativePhysicalCategory = true };
        Ff7BattlePlayerStats stats = new(actor, attack, guest.LongRange ? (byte)0x13 : (byte)0x33, equipment.AttackElements) { Equipment = equipment, AttackFlags = 0xFFFB };
        return new(story, guest.Name, checked((ushort)guest.Hp), checked((ushort)guest.MaxHp), checked((ushort)guest.Mp), checked((ushort)guest.MaxMp), stats, VisitorMenu(guest, catalog))
        {
            WeaponStatusThreshold = Ff7BattleProfile.StatusThreshold(guest.Equipment.OnHitChance),
            UnmappedConditions = guest.Equipment.Initial & ~Ff7BattleProfile.Conditions.Supported
        };
    }

    private static Ff7VisitorMenu VisitorMenu(CrossoverVisitor guest, IEnumerable<Ff7BattleSpell> catalog)
    {
        Ff7BattleSpell[] templates = catalog.ToArray();
        List<Ff7BattleSpell> spells = [];
        Dictionary<byte, string> names = [];
        HashSet<ushort> doubleCasts = [];
        HashSet<CombatSpell> supported = [];
        var matches = CombatSpell.BindCommands(guest.Spells, templates, spell => Ff7BattleProfile.DescribeSpell(spell.Attack), spell => spell.AttackId, _ => Enumerable.Range(0, byte.MaxValue + 1).Reverse(), Ff7BattleProfile.Profile);
        foreach ((CombatSpell source, Ff7BattleSpell template, int slot) in matches)
        {
            byte key = checked((byte)slot);
            Ff7BattleAttack attack = template.Attack with
            {
                CastingCost = checked((ushort)source.Cost),
                TargetFlags = source.Targets is { } targets ? Ff7BattleProfile.Targets(targets, selectable: true) : template.Attack.TargetFlags
            };
            if (source.Contact is { } contact)
            {
                if (contact.Effect.Operation is CombatOperation.Damage or CombatOperation.Heal)
                {
                    attack = attack with { Power = checked((byte)contact.Power) };
                }
                if (contact.Effect.Conditions != 0 && contact.Effect.Operation == CombatOperation.Damage)
                {
                    attack = attack with { StatusChange = Ff7BattleProfile.StatusThreshold(contact.Chance) };
                }
            }
            if (source.DoubleCast)
            {
                doubleCasts.Add(key);
            }
            supported.Add(source);
            names.Add(key, source.Name);
            spells.Add(template with { AttackId = key, Attack = attack });
        }
        return new(spells)
        {
            Techniques = guest.Techniques,
            Theft = guest.Theft,
            DoubleCastSpells = doubleCasts,
            SpellNames = names,
            Unavailable = [.. guest.Unsupported, .. guest.Spells.Except(supported).Select(spell => spell.Name)]
        };
    }

    private CombinedSessionSave WithSettledVisitors(CombinedSessionSave source, Ff7BattleSession battle)
    {
        if (!battle.Actors.Any(actor => battle.IsVisitor(actor.Actor.Slot)))
        {
            return source;
        }
        Ff7BattleReward? reward = battle.Outcome == Ff7BattleOutcome.Victory ? Session!.PreviewBattleVictory().Reward : null;
        byte[] payload = source.Ff9Payload ?? throw new InvalidDataException("The visiting FFIX party lost its saved world.");
        return source with { Ff9Payload = SettledVisitorPayload(Ff9GameDirectory, payload, battle, reward) };
    }

    internal static byte[] SettledVisitorPayload(string? gameDirectory, byte[] payload, Ff7BattleSession battle, Ff7BattleReward? reward)
    {
        using CrossoverFf9Guest visitors = new(gameDirectory, payload);
        visitors.Spend(battle.VisitorStockSpent);
        visitors.Session.Progress.RecordSuccessfulThefts(battle.VisitorSuccessfulThefts);
        foreach (Ff7BattleActorState participant in battle.Actors.Where(actor => battle.IsVisitor(actor.Actor.Slot)))
        {
            int slot = participant.VisitorOriginSlot ?? throw new InvalidDataException("The visiting participant has no bound source party member.");
            Ff7BattleAiActor actor = participant.Actor;
            BattleCondition statuses = (BattleCondition)CrossoverFf9Affinity.NineStatuses(actor.Statuses);
            BattleCondition transferred = (BattleCondition)CrossoverFf9Affinity.NineStatuses(uint.MaxValue);
            visitors.Apply(slot, checked((int)actor.HitPoints), actor.MagicPoints, checked((int)(reward?.Experience ?? 0)), checked((int)(reward?.AbilityPoints ?? 0)), statuses, transferred, participant.VisitorGauge, participant.RemovedFromParty);
        }
        return visitors.Capture();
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
