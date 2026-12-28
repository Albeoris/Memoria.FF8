using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

/// <summary>One IX encounter may draw its actors from both suspended worlds.</summary>
internal sealed partial class CrossoverFf9Host : IBattleGuestProvider
{
    private readonly Dictionary<int, CharacterAppearanceMapping> mappings;
    private readonly CrossoverAppearance? appearance;
    private readonly LaunchOptions options;
    private readonly Ff9Session session;
    private readonly Dictionary<int, CrossoverFf7Guest> seven = [];
    private readonly Dictionary<int, CrossoverFf8BattleKit> eight = [];
    private readonly Dictionary<int, string> names = [];
    private GameplaySaveComponentDocument? document;
    private NativeCharacterVitals? working;
    private string? encounter;
    private int ordinal;

    internal CombinedSessionSave Current { get; private set; }

    internal static CrossoverFf9Host Attach(Ff9Session session, CombinedSessionSave save, LaunchOptions options, CrossoverAppearance? appearance)
    {
        CrossoverFf9Host host = new(session, save, options, appearance);
        session.BattleGuests = host.mappings.Count == 0 ? null : host;
        return host;
    }

    private CrossoverFf9Host(Ff9Session session, CombinedSessionSave save, LaunchOptions options, CrossoverAppearance? appearance)
    {
        this.session = session;
        this.options = options;
        this.appearance = appearance;
        Current = save;
        mappings = save.MappingsFor(SessionGame.Ff9).ToDictionary(mapping => mapping.StoryCharacter);
        if (mappings.Values.Select(mapping => (mapping.AppearanceGame, mapping.AppearanceCharacter)).Distinct().Count() != mappings.Count)
        {
            throw new InvalidDataException("A visiting character cannot occupy several FFIX slots.");
        }
        foreach ((int slot, CharacterAppearanceMapping mapping) in mappings)
        {
            int identity = mapping.AppearanceCharacter;
            if (mapping.AppearanceGame == SessionGame.Ff7 && save.Ff7 is { Battle: null } source && appearance?.Ff7 is { } installation)
            {
                names.Add(slot, Ff7CharacterDisplayName.Resolve(source.Progress.Characters, identity, installation: installation));
            }
            else if (mapping.AppearanceGame == SessionGame.Ff8 && appearance?.Ff8 != null)
            {
                document ??= CrossoverSaveAdapter.ReadFf8ForResume(save);
                names.Add(slot, CrossoverGuestFieldVitals.ReadGuestName(document, identity));
            }
            else
            {
                throw new InvalidDataException("A visiting FFIX party member requires a suspended world and its selected resources.");
            }
        }
    }

    public string? DefaultName(int storySlot) => names.GetValueOrDefault(storySlot);

    public string? Name(int storySlot) => names.TryGetValue(storySlot, out string? original) ? Current.CharacterNameOverride(SessionGame.Ff9, storySlot) ?? original : null;

    public void Rename(int storySlot, string name)
    {
        Current = CrossoverSaveAdapter.WithPresentationName(Current, SessionGame.Ff9, storySlot, name, names[storySlot]);
    }

    public BattleGuest? Enter(PartyMember story) => Enter(story, null, null);

    public BattleGuest? Enter(PartyMember story, BattleResources? scene, BattlePattern? formation)
    {
        if (!mappings.TryGetValue(story.Slot, out CharacterAppearanceMapping? mapping))
        {
            return null;
        }
        int identity = mapping.AppearanceCharacter;
        if (mapping.AppearanceGame == SessionGame.Ff7)
        {
            CrossoverFf7Guest member = new(appearance!.Ff7!, Current.Ff7!, identity);
            seven.Add(story.Slot, member);
            return FromSeven(story.Slot, member);
        }

        GameAssets game = appearance!.Ff8!;
        if (working == null)
        {
            Guid id = Guid.NewGuid();
            encounter = $"mixed:{id:N}";
            limitLearning = new CrossoverGuestLimitLearningSettlement(id, ShotBefore: document!.Progression?.Collections.ShotAvailability, SlotsBefore: document.Limits.SpecialMagicFlags);
            shotRequest++;
            shotTick = 0;
            slotsGlobal = document.Progression?.Clocks.GlobalRandom;
            working = MagicCastingService.BeginEncounter(EightVitals(game).DeepCopy(), encounter);
            ordinal = 0;
        }
        using BattleAssets resources = new(options.GameDirectory, game.Resources, appearance.Ff8Host);
        CrossoverFf8BattleKit kit = CrossoverFf8BattleKit.Read(working, resources, identity, source: document);
        eight.Add(story.Slot, kit);
        return FromEight(story.Slot, kit, resources, scene, formation);
    }

    public IReadOnlyDictionary<int, BattleMemberReward> Settle(IReadOnlyList<BattleGuestResult> results, bool victory)
    {
        if (results.Count != seven.Count + eight.Count || results.Select(result => result.StorySlot).Distinct().Count() != results.Count)
        {
            throw new InvalidOperationException("The guest party changed during the encounter.");
        }
        CombinedSessionSave next = Current;
        Dictionary<int, BattleMemberReward> earned = [];
        NativeCharacterVitals? updated = working?.DeepCopy();
        foreach (BattleGuestResult result in results)
        {
            int slot = result.StorySlot;
            if (seven.TryGetValue(slot, out CrossoverFf7Guest? member))
            {
                Ff7SessionSave settled = member.Apply(next.Ff7!, result.Hp, result.Mp, result.Experience, result.AbilityPoints, result.Gauge);
                Ff7CharacterState actor = settled.Progress.Characters.Single(character => character.Id == member.Character.Id);
                earned.Add(slot, new BattleMemberReward(checked((int)(actor.Experience - member.Character.Experience)), actor.Level - member.Character.Level, []));
                next = next with { Ff7 = settled };
                continue;
            }
            CrossoverFf8BattleKit kit = eight[slot];
            int row = kit.RecordRow;
            NativeCharacterVital saved = updated!.Records[row];
            ushort hp = checked((ushort)Math.Min(result.Hp, CrossoverGuestRecord.MaximumHitPoints(updated, row, kit.CharacterId, kit.MaximumHpWeapon)));
            updated.Records[row] = saved with { HitPoints = new(hp, hp), Status = CrossoverFf9Affinity.ToEight(result.Status, saved.Status) };
        }
        GameplaySaveComponentDocument? settledDocument = document;
        if (updated != null)
        {
            if (victory)
            {
                updated = AwardEight(updated, results, earned);
            }
            settledDocument = document! with { Characters = GameplaySaveCharacters.Capture(updated) };
            settledDocument = CrossoverBattleVitalsSettlement.ApplyDrawDiscoveries(settledDocument, [.. discoveries]);
            if (shotItems is { HasSettledChanges: true } inventory)
            {
                CrossoverGuestItemInventory restored = inventory.Restore(document!.Economy, shotRequest, eight.Keys.ToArray(), shotTick);
                settledDocument = settledDocument with { Economy = settledDocument.Economy with { Items = restored.Slots } };
            }
            if (slotsGlobal != null && settledDocument.Progression is { } progression && progression.Clocks.GlobalRandom != slotsGlobal)
            {
                settledDocument = settledDocument with { Progression = progression with { Clocks = progression.Clocks with { GlobalRandom = slotsGlobal } } };
            }
            if (limitLearning is { HasChanges: true } learned)
            {
                settledDocument = CrossoverBattleVitalsSettlement.ApplyLimitLearning(document!, settledDocument, learned, learned.EncounterId, eight.Values.Select(kit => (int)kit.CharacterId).ToArray());
            }
            next = CrossoverSaveAdapter.WithFf8(next, settledDocument);
        }
        // Publish both source worlds together. Menu and result repaints never run settlement.
        Current = next;
        document = settledDocument;
        field.Clear();
        working = null;
        encounter = null;
        limitLearning = null;
        shotItems = null;
        slotsGlobal = null;
        seven.Clear();
        eight.Clear();
        summoned.Clear();
        discoveries.Clear();
        exhausted.Clear();
        return earned;
    }

    private NativeCharacterVitals AwardEight(NativeCharacterVitals vitals, IReadOnlyList<BattleGuestResult> results, Dictionary<int, BattleMemberReward> earned)
    {
        GameplayTuning tuning = document!.Progression?.Rules.Preferences.Tuning ?? new();
        byte[] participants = eight.Values.Select(kit => checked((byte)kit.RecordRow)).ToArray();
        NativeHpWord[] initialHp = vitals.Records.Select(record => record.HitPoints).ToArray();
        BattleGuestResult[] guests = results.Where(result => eight.ContainsKey(result.StorySlot)).ToArray();
        NativeCharacterVitals initial = vitals;
        foreach (var group in guests.GroupBy(result => (result.Experience, result.AbilityPoints)))
        {
            byte[] owners = group.Select(result => checked((byte)eight[result.StorySlot].RecordRow)).ToArray();
            Ff7BattleReward bonus = new(0, (uint)group.Key.Experience, 0, []) { Ff8AbilityPoints = (uint)group.Key.AbilityPoints };
            CrossoverGuestBattleRewards rewards = CrossoverGuestBattleRewards.Project(bonus, false, document, tuning, vitals, owners, appearance!.Ff8Host?.GuardianRules.GrowthBonus);
            vitals = rewards.Apply(vitals, appearance!.Ff8!, owners, tuning.PermanentStatIncrement);
        }
        foreach (BattleGuestResult result in guests)
        {
            int row = eight[result.StorySlot].RecordRow;
            NativeCharacterVital before = initial.Records[row];
            int level = initial.CharacterLevel(before);
            NativeCharacterVital after = vitals.Records[row];
            earned.Add(result.StorySlot, new BattleMemberReward(checked((int)(after.Experience - before.Experience)), vitals.CharacterLevel(after) - level, []));
        }
        if (vitals.MagicSystem.HistoriesInitialized)
        {
            vitals = MagicCastingService.RecoverVictory(vitals, encounter!);
        }
        for (int i = 0; i < initialHp.Length; i++)
        {
            if (!participants.Contains((byte)i) && vitals.Records[i].HitPoints != initialHp[i])
            {
                vitals.Records[i] = vitals.Records[i] with { HitPoints = initialHp[i] };
            }
        }
        return vitals;
    }
}
