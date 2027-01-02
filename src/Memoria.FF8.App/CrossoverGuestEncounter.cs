using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal readonly record struct CrossoverGuestDrawSource(int ActorSlot, byte Spell);

internal sealed record CrossoverGuestDrawPolicy([property: JsonRequired] BattleDrawPolicy? Rules, [property: JsonRequired] int Bonus)
{
    [JsonIgnore]
    public int MaximumQuantity => NativeBattleDrawRules.MaximumQuantity(Rules?.Quantity, Bonus);

    public int Quantity(CrossoverFf8BattleKit kit, NativeCharacterVitals vitals, int sourceLevel, int spellResistance, int slotResistance, int random)
    {
        BattleDrawQuantityRule? rule = Rules?.Quantity;
        bool assignedGuardianForce = rule?.AssignedGuardianForce is int gf && vitals.Records[kit.RecordRow].Junction.GuardianForceAssignments.Contains(gf);
        int quantity = NativeBattleDrawRules.Quantity(kit.Level, sourceLevel, kit.Stats.Magic, spellResistance, slotResistance, random, rule, assignedGuardianForce);
        return quantity > 0 ? Math.Min(100, quantity + Bonus) : 0;
    }

    public void Validate()
    {
        if (Bonus is < 0 or > 100)
        {
            throw new InvalidDataException("The saved guest Draw bonus is outside its supported range.");
        }
        Rules?.Validate();
    }
}

internal sealed record CrossoverGuestEncounterSnapshot(CrossoverBattleStockSnapshot Stock, NativeCrtRandomState? OriginCrtRandom, NativeCrtRandomState CrtRandom, long NextOrdinal, ImmutableArray<CrossoverGuestCommittedSpell>? CommittedSpells, bool LegacyBattleMaskContinuation, CrossoverGuestAudioState? Audio, CrossoverGuestItemInventory? Items)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<CrossoverGuestDrawSource>? ConsumedDrawSources { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestLimitLearningSettlement? LimitLearning { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> KnownDrawMagic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestDrawPolicy? DrawPolicy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestGuardianProgress? GuardianProgress { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CrossoverGuestGuardianCharge? GuardianCharge { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeBattleGil? MiniMogGil { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeVibrationProcessState? VibrationProcess { get; init; }
}

/// <summary>Owns the suspended FFVIII state shared by all mapped combatants in one host encounter.</summary>
internal sealed class CrossoverGuestEncounter
{
    private readonly CrossoverBattleRoster roster;
    private readonly List<CrossoverGuestHostActions> guests = [];
    private readonly NativeCharacterVital[] originalRecords;
    private readonly List<byte> pendingTriggerVibrationPatterns = new(4);
    private static readonly NativeVibrationProcessState ColdVibrationProcess = NativeVibrationProcessState.FromColdProcess();

    public VibrationProfileCatalog VibrationProfiles { get; init; } = VibrationProfileCatalog.BuiltIn;
    public NativeVibrationProcessState? VibrationProcess { get; private set; }

    internal NativeVibrationProcessState ReadVibrationProcess() => VibrationProcess ?? ColdVibrationProcess;

    internal void AdoptEffectVibration(NativeVibrationProcessState? vibration)
    {
        if (vibration is not null)
        {
            VibrationProcess = vibration;
        }
    }

    internal void QueueTriggerVibration(byte pattern)
    {
        if (pendingTriggerVibrationPatterns.Count >= 4)
        {
            throw new InvalidDataException("The guest trigger vibration buffer holds at most four requests per source callback.");
        }
        pendingTriggerVibrationPatterns.Add(pattern);
    }

    internal void PublishVibration(long previousTick, Ff7BattleSession host)
    {
        if (host.Outcome != Ff7BattleOutcome.Fighting)
        {
            StopVibration();
            return;
        }
        if (VibrationProcess is null && pendingTriggerVibrationPatterns.Count == 0)
        {
            return;
        }
        long callbacks = SourceCallbacks(host.Tick) - SourceCallbacks(previousTick);
        for (long callback = 0; callback < callbacks; callback++)
        {
            NativeVibrationProcessState vibration = ReadVibrationProcess();
            VibrationProcess = vibration.PublishBattle(VibrationProfiles, pendingTriggerVibrationPatterns, paused: false, resumed: false);
            pendingTriggerVibrationPatterns.Clear();
        }

        static long SourceCallbacks(long tick)
        {
            long time = checked(tick * TimeSpan.TicksPerSecond) / Ff7BattleSession.LogicUpdatesPerSecond;
            return BattlePresentationTiming.Advance(0, false, TimeSpan.FromTicks(time)).Callbacks;
        }
    }

    internal void StopVibration()
    {
        pendingTriggerVibrationPatterns.Clear();
        VibrationProcess = null;
    }

    public NativeCharacterVitals Working { get; set; }
    public NativeBattleGil? OriginalGil { get; }
    public NativeCardInventory? OriginCards { get; init; }
    public uint? WeaponRecipeBits { get; init; }
    public bool HasCompleteSavedBattleFlags { get; init; }
    public bool PhoenixUnlockedByPinion => Items?.PhoenixUnlockedByPinion == true;
    public uint? CardImmunityMask { get; init; }
    public uint? DevourImmunityMask { get; init; }
    public NativeBattleGil? CurrentGil { get; set; }
    public NativePocketStationState? PocketStation { get; init; }
    public ChocoboRewardLedger OriginalChocoboRewards { get; }
    public ChocoboRewardLedger ChocoboRewards => Items?.SearchLedger ?? OriginalChocoboRewards;
    public NativeGlobalRandomState GlobalRandom { get; set; }
    public NativeCrtRandomState? OriginCrtRandom { get; }
    public NativeCrtRandomState CrtRandom { get; set; }
    public long NextOrdinal { get; set; }
    public ImmutableArray<CrossoverGuestCommittedSpell> CommittedSpells { get; set; }
    public bool LegacyBattleMaskContinuation { get; }
    public CrossoverGuestAudioState Audio { get; set; }
    public CrossoverGuestItemInventory? Items { get; set; }
    public IReadOnlyList<byte>? ItemOrder { get; }
    public GameplayPreferences Preferences { get; }
    public GameplayTuning Tuning { get; init; }
    public CrossoverAngelWingRules? AngelWingRules { get; init; }
    public CrossoverGuestDrawPolicy DrawPolicy { get; }
    public NativeKnownMagic? OriginKnownMagic { get; init; }
    public ImmutableArray<CrossoverGuestDrawSource> ConsumedDrawSources { get; private set; }
    public ImmutableArray<byte> KnownDrawMagic { get; private set; }
    public byte? OriginBattleSpeed { get; init; }
    public CrossoverGuestLimitLearningSettlement LimitLearning { get; set; }
    public CrossoverGuestGuardianProgress GuardianProgress { get; set; }
    public Func<int, string>? ReadGuardianName { get; init; }
    public CrossoverGuestGuardianCharge? GuardianCharge { get; set; }
    public BattleSummonTimingRule? GuardianTiming { get; init; }
    public CrossoverGuardianDamageLimits? GuardianDamageLimits { get; init; }
    public ImmutableArray<int>? AutoPotionHighMissingHpItems { get; init; }
    public bool InclusiveLowHitPointThreshold { get; init; }
    public bool GuardianOncePerBattle { get; init; }

    public CrossoverGuestEncounter(CrossoverBattleRoster roster, NativeCharacterVitals origin, Ff7BattleSession host, NativeGlobalRandomState globalRandom, NativeCrtRandomState? crt, GameplaySaveEconomy? economy, CrossoverGuestEncounterSnapshot? saved, GameplayPreferences? preferences = null, CrossoverGuestDrawPolicy? openingDrawPolicy = null, ChocoboRewardLedger? chocoboRewards = null)
    {
        this.roster = roster;
        originalRecords = origin.Records.ToArray();
        OriginalGil = economy is null ? null : new(economy.Gil, economy.PastGil);
        CurrentGil = saved?.MiniMogGil ?? OriginalGil;
        if (CurrentGil is { } current && (OriginalGil is not { } entry || current.Gil > entry.Gil || current.PastGil > entry.PastGil ||
            (origin.DreamEnabled ? current.Gil != entry.Gil : current.PastGil != entry.PastGil)))
        {
            throw new InvalidDataException("Guest MiniMog Gil disagrees with its original story wallet.");
        }
        Preferences = preferences ?? new();
        Tuning = Preferences.Tuning;
        DrawPolicy = saved?.DrawPolicy ?? (saved is null ? openingDrawPolicy : null) ?? new(null, Preferences.Tuning.DrawBonus);
        DrawPolicy.Validate();
        ConsumedDrawSources = saved?.ConsumedDrawSources ?? [];
        if (ConsumedDrawSources.IsDefault || !Preferences.DrawOncePerSpell && ConsumedDrawSources.Length != 0 || ConsumedDrawSources.Distinct().Count() != ConsumedDrawSources.Length || ConsumedDrawSources.Any(source => source.ActorSlot is < 4 or > 9 || source.Spell is < 1 or > 56 || host.EnemyExtension(source.ActorSlot)?.DrawSlots.Any(slot => slot.MagicId == source.Spell) != true))
        {
            throw new InvalidDataException("The saved guest Draw sources disagree with the current formation.");
        }
        LimitLearning = saved?.LimitLearning ?? new(roster.EncounterId);
        LimitLearning.Validate(roster.EncounterId);
        KnownDrawMagic = saved is { KnownDrawMagic.IsDefault: false } ? saved.KnownDrawMagic : [];
        if (KnownDrawMagic.Any(spell => spell is < 1 or > 56) || KnownDrawMagic.Distinct().Count() != KnownDrawMagic.Length)
        {
            throw new InvalidDataException("The saved guest Draw discoveries exceed the native spell table or repeat an identity.");
        }
        CrossoverBattleParticipant[] participants = roster.Guests.ToArray();
        int[] slots = participants.Select(guest => guest.HostSlot).ToArray();
        GlobalRandom = globalRandom;
        OriginCrtRandom = crt;
        CrtRandom = saved?.CrtRandom ?? crt ?? NativeCrtRandomState.FromColdProcess();
        NextOrdinal = saved?.NextOrdinal ?? 1;
        Audio = saved?.Audio ?? CrossoverGuestAudioState.Create();
        Audio.Validate(roster.EncounterId, host.Tick);
        VibrationProcess = host.Outcome == Ff7BattleOutcome.Fighting ? saved?.VibrationProcess : null;
        VibrationProcess?.Validate();
        ItemOrder = economy?.ItemOrder?.ToArray();
        OriginalChocoboRewards = chocoboRewards ?? new();
        Items = economy is null ? null : saved?.Items?.Restore(economy, host.RequestId, slots, host.Tick, OriginalChocoboRewards) ?? CrossoverGuestItemInventory.Begin(economy);
        if (saved?.Items is not null && Items is null)
        {
            throw new InvalidDataException("The saved guest item stock has no suspended origin economy.");
        }

        Working = saved?.Stock.Restore(roster, origin) ?? origin.DeepCopy();
        string encounter = $"mixed:{roster.EncounterId:N}";
        LegacyBattleMaskContinuation = saved?.LegacyBattleMaskContinuation == true || NextOrdinal > 1 && Working.MagicSystem.EncounterId != encounter;
        Working = NextOrdinal == 1 ? MagicCastingService.BeginEncounter(Working, encounter) : Working with { MagicSystem = Working.MagicSystem with { EncounterId = encounter } };
        if (NextOrdinal < 1 || saved is not null && saved.OriginCrtRandom != crt)
        {
            throw new InvalidDataException("The guest action ordinals or CRT state disagree with the suspended origin.");
        }

        int[] rows = participants.Select(guest => host.GuestVitalsBindings.SingleOrDefault(binding => binding.HostSlot == guest.HostSlot)?.OriginRow ?? CrossoverGuestRecord.FindOriginalRow(origin, guest.Combat.NativeId)).ToArray();
        if (participants.Where((guest, index) => !CrossoverGuestRecord.OwnsBattleRow(origin, rows[index], guest.Combat.NativeId)).Any())
        {
            throw new InvalidDataException("Mixed combat requires the admitted FFVIII owner for each guest.");
        }
        GuardianProgress = saved?.GuardianProgress ?? CrossoverGuestGuardianProgress.Empty;
        if (saved?.GuardianProgress is not null)
        {
            GuardianProgress.Apply(origin, rows).Validate();
            if (!GuardianProgress.Drawn.IsDefaultOrEmpty && GuardianProgress.Drawn.Any(draw => draw.FormationId == host.Formation.FormationId && !HasAuthoredGuardianDraw(host.EnemyExtension(draw.SourceSlot), draw.Id)))
            {
                throw new InvalidDataException("The saved Guardian Force Draw does not belong to an authored enemy in the current formation.");
            }
        }
        GuardianCharge = saved?.GuardianCharge;
        if (GuardianCharge is { } charge && (!slots.Contains(charge.Caster) || charge.Tick < 0 || charge.Tick > host.Tick || charge.Remaining > charge.Initial || charge.Queued && charge.Remaining != 0 || charge.Ability < 0xFE40 || charge.Ability - 0xFE40 >= origin.GuardianForces.Length || charge.Targets == 0 || (charge.Targets & ~0x3F7) != 0))
        {
            throw new InvalidDataException("A mixed battle Guardian Force charge has a different caster or target occurrence.");
        }
        if (GuardianCharge is { AttackIndex: not 0 } active)
        {
            GuardianDefinition? definition = origin.GetGuardianDefinition(active.Ability - 0xFE40);
            if (definition is null || active.AttackIndex < 0 || active.AttackIndex >= definition.Effects.Length || active.Remaining != 0 || definition.Mode == GuardianEffectMode.Random && !active.Queued)
            {
                throw new InvalidDataException("A mixed battle Guardian Force attack cursor contradicts its summon list.");
            }
        }
        CommittedSpells = saved?.CommittedSpells ?? (NextOrdinal == 1 ? [] : Enumerable.Range(1, checked((int)(NextOrdinal - 1))).Select(ordinal => new CrossoverGuestCommittedSpell(ordinal, 1, rows.Single())).ToImmutableArray());
        int maximumDraw = DrawPolicy.MaximumQuantity;
        if (CommittedSpells.IsDefault || CommittedSpells.Length != NextOrdinal - 1 || CommittedSpells.Where((cost, index) => cost is null || cost.Ordinal != index + 1 || cost.Spell == 0 || cost.Spell >= Working.MagicSystem.SharedBattleMasks.Length || cost.DrawQuantity < 0 || cost.DrawQuantity > maximumDraw || cost.DrawQuantity > 0 && cost.Spell > 56 || !rows.Contains(cost.OriginRow)).Any() || CommittedSpells.Count(cost => cost.DrawQuantity == 0) > Working.MagicSystem.CommittedActionIds.Length)
        {
            throw new InvalidDataException("The guest spell cost ledger contradicts its action ordinals or origin characters.");
        }
    }

    public void Register(CrossoverGuestHostActions guest) => guests.Add(guest);

    public CrossoverGuestHostActions? GuestAt(int slot) => guests.SingleOrDefault(guest => guest.ActorSlot == slot);

    public void ReprojectKits(int caster)
    {
        foreach (CrossoverGuestHostActions guest in guests)
        {
            if (guest.ActorSlot == caster || Working.MagicSystem.SharedMagicStock)
            {
                guest.ReprojectWorkingKit();
            }
        }
    }

    public bool CanDraw(int sourceSlot, byte spell) => !ConsumedDrawSources.Contains(new(sourceSlot, spell));

    private static bool HasAuthoredGuardianDraw(Ff7ResolvedEnemyExtension? source, int id)
    {
        int selection = 64 + id;
        return source?.DrawSlots.Any(slot => slot.MagicId == selection) == true ||
            source?.LevelProfile?.DrawTiers?.Any(tier => tier?.Slots?.Any(slot => slot?.MagicId == selection) == true) == true;
    }

    public bool KnowsMagic(byte spell) => KnownDrawMagic.Contains(spell) || OriginKnownMagic?.Contains(spell) == true;

    public void DiscoverOccupiedMagicStocks(IEnumerable<int> rows)
    {
        if (OriginKnownMagic is null)
        {
            return;
        }
        foreach (byte spell in rows.SelectMany(row => Working.GetMagicInventory(row)).Where(stock => stock.Count > 0).Select(stock => stock.SpellId).Distinct().Order())
        {
            if (spell is >= 1 and <= 56 && !KnowsMagic(spell))
            {
                DiscoverDrawMagic(spell);
            }
        }
    }

    public void ConsumeDrawSource(int sourceSlot, byte spell)
    {
        if (Preferences.DrawOncePerSpell && CanDraw(sourceSlot, spell))
        {
            ConsumedDrawSources = ConsumedDrawSources.Add(new(sourceSlot, spell));
        }
    }

    public void DiscoverDrawMagic(byte spell)
    {
        if (!KnownDrawMagic.Contains(spell))
        {
            KnownDrawMagic = KnownDrawMagic.Add(spell);
        }
    }

    public CrossoverGuestEncounterSnapshot Capture() => new(CrossoverBattleStockSnapshot.Capture(roster, StockWithoutMealGrowth()), OriginCrtRandom, CrtRandom, NextOrdinal, CommittedSpells, LegacyBattleMaskContinuation, Audio, Items is null ? null : Items with { Slots = Items.Slots.ToArray() })
    {
        ConsumedDrawSources = ConsumedDrawSources.IsEmpty ? null : ConsumedDrawSources,
        LimitLearning = LimitLearning.HasChanges ? LimitLearning : null,
        KnownDrawMagic = KnownDrawMagic.IsEmpty ? default : KnownDrawMagic,
        DrawPolicy = DrawPolicy,
        GuardianProgress = GuardianProgress.HasChanges ? GuardianProgress : null,
        GuardianCharge = GuardianCharge,
        MiniMogGil = CurrentGil != OriginalGil ? CurrentGil : null,
        VibrationProcess = VibrationProcess
    };

    private NativeCharacterVitals StockWithoutMealGrowth()
    {
        // The FFVII defeat receipts own Devour growth. Keep the magic stock snapshot independent.
        NativeCharacterVital[] records = Working.Records.Select((record, row) =>
        {
            NativeCharacterVital original = originalRecords[row];
            return record with { HitPointBonus = original.HitPointBonus, StatBonuses = original.StatBonuses, BonusSources = original.BonusSources };
        }).ToArray();
        return Working with { Records = records };
    }
}
