using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed partial class NativeBattleSpecialActionTests
{
    [Fact]
    public void CardAcquiresAtInvocationAndRetainsItsPreparedResultAcrossWindupRestore()
    {
        BattleSession battle = Create(17);
        battle.QueueNativePlayerCommand("party-0", "enemy", 29, 10);
        Assert.Equal(-1, battle.Capture().NativeCards!.AvailableCount(4));
        StartHostedAction(battle);
        Assert.Equal(1, battle.Capture().NativeCards!.AvailableCount(4));
        Assert.Equal(1, battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0)).ReadContactCount());
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);
        Assert.Equal(1, battle.Capture().NativeCards!.AvailableCount(4));
        Assert.Contains(battle.Events, item => item.Kind == "NativeText" && item.Message.Contains("Card4", StringComparison.Ordinal));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void AFullCardStockFailsConversionWithoutRemovingTheEnemy()
    {
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        for (int count = 0; count < 100; count++)
        {
            cards = cards.Acquire(4, out _);
        }
        BattleSession battle = Create(17, cards);
        battle.QueueNativePlayerCommand("party-0", "enemy", 29, 10);
        Complete(battle);
        Assert.Equal(BattleOutcome.Active, battle.Outcome);
        Assert.Equal(100, battle.Capture().NativeCards!.AvailableCount(4));
        Assert.True(battle.Combatants.Single(actor => actor.Id == "enemy").IsAlive);
    }

    [Fact]
    public void DevourUsesOwnedGrowthBytesAndRollsOnceAtItsSynchronousFormula()
    {
        BattleSession battle = Create(19);
        NativeBattleRandomState before = battle.Capture().Random!;
        NativeBattleRandomState expected = before.Draw(out _);
        battle.QueueNativePlayerCommand("party-0", "enemy", 7, 9);
        Assert.Equal(before, battle.Capture().Random);
        StartHostedAction(battle, expectedHeaderCount: 2);
        NativeBattleActionHeaderSlot[] headers = battle.Presentation!.ActionPackets.PublishedHeaders().Select(entry => entry.Slot).ToArray();
        Assert.Equal(new (byte Command, ushort Action)[] { (7, 9), (0, 10) }, headers.Select(header => (header.Command, header.Action)));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(0, battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp);
        BattleNativeCharacterGrowth growth = battle.Combatants[0].NativeGrowth!;
        Assert.Equal(9999, growth.HitPointBonus);
        Assert.Equal(new byte[] { 255, 2, 3, 4, 5, 6 }, growth.StatBonuses.ToArray());
        Assert.Contains(battle.Events, item => item.Kind == "NativeText" && item.Message == "Devour effect");
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(3, 17, true)]
    [InlineData(3, 16, false)]
    [InlineData(2, 17, false)]
    public void Card_equipment_changes_the_threshold_without_replacing_either_draw(int model, int weapon, bool converts)
    {
        NativeBattleRandomState random = Enumerable.Range(0, 256).Select(phase => NativeBattleRandomState.ForecastPhase((byte)phase)).First(candidate =>
        {
            candidate.Draw(out byte roll);
            return roll is > 27 and <= 54;
        });
        BattleSession battle = Create(17, configure: source => source with
        {
            InitialRandom = random,
            Tuning = new() { CardRate = new(3, 17, 2) },
            Combatants = [source.Combatants[0] with { ModelId = model, WeaponId = weapon }, source.Combatants[1] with { CurrentHp = 900 }]
        });
        random = battle.Capture().Random!;
        NativeBattleRandomState expected = random.Draw(out byte actualRoll);
        Assert.InRange(actualRoll, (byte)28, (byte)54);
        if (converts)
        {
            expected = expected.Draw(out _);
        }
        battle.QueueNativePlayerCommand("party-0", "enemy", 29, 10);
        Complete(battle);
        Assert.Equal(converts ? 1 : -1, battle.Capture().NativeCards!.AvailableCount(4));
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
    }

    [Theory]
    [InlineData(0, 0u, 4, 0, 3000, false)]
    [InlineData(1, 0u, 4, 1, 3000, true)]
    [InlineData(2, 1u, 4, 1, 3000, true)]
    [InlineData(2, 256u, 4, 1, 3000, false)]
    [InlineData(3, 0u, 3, 10, 5000, false)]
    [InlineData(3, 65536u, 3, 10, 5000, true)]
    [InlineData(0, 0u, 3, 10, 5000, true)]
    public void Devour_uses_enemy_slot_recipe_byte_and_preserves_no_draw_on_hp_rejection(int position, uint recipes, int savedWeapon, int model, int targetHp, bool devours)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals.Records[0] = vitals.Records[0] with { Weapon = (byte)savedWeapon };
        NativeBattleRandomState random = Enumerable.Range(0, 256).Select(phase => NativeBattleRandomState.ForecastPhase((byte)phase)).First(candidate =>
        {
            candidate.Draw(out byte roll);
            return roll < 60;
        });
        BattleSession battle = Create(19, configure: source => source with
        {
            MagicVitals = vitals,
            NativeWeaponRecipeBits = recipes,
            InitialRandom = random,
            Tuning = new() { DevourHp = new(2, 4, 4, 10, 8), PermanentStatIncrement = 5 },
            NativeDevourEffects = [source.NativeDevourEffects[0] with { StatFlags = 0x3F }],
            Combatants = [source.Combatants[0] with { ModelId = model }, .. Enumerable.Range(0, position).Select(index => new BattleCombatantDefinition { Id = $"other-{index}", Name = "Other enemy", Speed = 1 }), source.Combatants[1] with { CurrentHp = targetHp, MaximumHp = targetHp }]
        });
        random = battle.Capture().Random!;
        random.Draw(out byte actualRoll);
        Assert.InRange(actualRoll, (byte)0, (byte)59);
        battle.QueueNativePlayerCommand("party-0", "enemy", 7, 9);
        Complete(battle);
        Assert.Equal(devours, (battle.Combatants.Single(actor => actor.Id == "enemy").NativeStatus1 & 0x10000) != 0);
        BattleNativeCharacterGrowth growth = battle.Combatants[0].NativeGrowth!;
        Assert.Equal(devours ? new byte[] { 255, 7, 8, 9, 10, 11 } : new byte[] { 255, 2, 3, 4, 5, 6 }, growth.StatBonuses.ToArray());
        NativeBattleRandomState expected = devours ? random.Draw(out _) : random;
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        BattleNativeCharacterGrowth restored = JsonSerializer.Deserialize<BattleNativeCharacterGrowth>(JsonSerializer.Serialize(growth))!;
        Assert.True(growth.SameSources(restored));
    }

    [Theory]
    [InlineData(1, 0u, 1)]
    [InlineData(5, 0u, 5)]
    [InlineData(5, 0x100u, 0)]
    public void Shared_permanent_increment_applies_to_unsuppressed_level_abilities_without_rewriting_others(int increment, uint suppress, int expected)
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals = vitals with { Definitions = vitals.Definitions with { SuppressedLevelUpBonusFlags = suppress } };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { Abilities = 58 } };
        ushort points = checked((ushort)NativeStatDefinitions.ExperienceForLevel(2, vitals.Definitions.Characters[0]));
        NativeBattleExperienceDefinition definition = new(vitals.KernelSha256, [0x100u, .. new uint[19]]);
        NativeCharacterVitals after = vitals.AwardBattleExperience(new Dictionary<byte, ushort> { [0] = points }, new Dictionary<byte, ushort>(), definition, permanentStatIncrement: increment);
        Assert.Equal(2, after.CharacterLevel(after.Records[0]));
        Assert.Equal(new byte[] { (byte)expected, 0, 0, 0, 0, 0 }, after.Records[0].StatBonuses);
        Assert.Equal(vitals.Records[0].HitPointBonus, after.Records[0].HitPointBonus);
    }

    [Theory]
    [InlineData(64, " found")]
    [InlineData(125, " was found")]
    public void AngeloSearchUsesTheSelectedSuccessTextAndRetainsBothOriginalRandomOwners(byte suffixIndex, string suffix)
    {
        BattleSession battle = Create(23, configure: source => source with { Tuning = source.Tuning with { AngeloSearchSuccessText = suffixIndex } });
        NativeCrtRandomState expectedCrt = NativeCrtRandomState.FromColdProcess().Draw(out ushort category);
        Assert.Equal((ushort)41, category);
        NativeBattleRandomState expectedBattle = battle.Capture().Random!.Draw(out byte roll);
        int item = (roll & 7) + 1;
        QueueSearch(battle);
        StartHostedAction(battle);
        Complete(battle);
        Assert.Equal(expectedCrt, battle.Capture().NativeCrtRandom);
        Assert.Equal(expectedBattle.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        Assert.Equal(1, Assert.Single(battle.Items).Count);
        Assert.Equal(item, Assert.Single(battle.Items).Id);
        Assert.Contains(battle.Events, entry => entry.Kind == "NativeText" && entry.Message == $"Item{item}{suffix}");
    }

    [Fact]
    public void AngeloSearchConsumesTwoSuccessiveCrtValuesWhenBattleRandomSharesTheCrt()
    {
        BattleSession battle = Create(23, configure: source => source with { Tuning = source.Tuning with { UseCrtBattleRandom = true } });
        NativeBattleRandomState table = battle.Capture().Random!;
        NativeCrtRandomState first = NativeCrtRandomState.FromColdProcess().Draw(out ushort category);
        NativeCrtRandomState expected = first.Draw(out ushort roll);
        Assert.Equal((ushort)41, category);

        QueueSearch(battle);
        StartHostedAction(battle);
        Complete(battle);

        Assert.Equal(expected, battle.Capture().NativeCrtRandom);
        DetachedExpandedAiFixture.AssertSameRandom(table, battle.Capture().Random);
        Assert.Equal((roll & 7) + 1, Assert.Single(battle.Items).Id);
    }

    [Theory]
    [InlineData(32, "friendship")]
    [InlineData(65, "mogs_amulet")]
    [InlineData(100, "ribbon")]
    [InlineData(165, "chocobos_tag")]
    public void ExtendedSearchRestoresLedgerAndDoesNotRerollAcquiredRewards(int expectedItem, string rewardId)
    {
        NativeCrtRandomState initial = Enumerable.Range(0, 100000).Select(seed => new NativeCrtRandomState((uint)seed)).First(seed =>
        {
            NativeCrtRandomState next = seed.Draw(out ushort category);
            next.Draw(out ushort item);
            return ChocoboAngeloSearch.Select(category, item, 258) == expectedItem;
        });
        NativeCrtRandomState expectedCrt = initial.Draw(out _).Draw(out _);
        BattleSession battle = Create(23, mode: ChocoboWorldMode.AngeloSearch, crt: initial);
        NativeBattleRandomState expectedBattle = battle.Capture().Random!;
        QueueSearch(battle);
        StartHostedAction(battle);
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal(expectedCrt, battle.Capture().NativeCrtRandom);
        Assert.Equal(expectedBattle.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        Assert.Contains(rewardId, battle.Capture().ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Equal(expectedItem, Assert.Single(battle.Items).Id);
        Assert.Equal(1, Assert.Single(battle.Items).Count);

        BattleSession already = Create(23, mode: ChocoboWorldMode.AngeloSearch, crt: initial, ledger: battle.Capture().ChocoboRewards);
        QueueSearch(already);
        Complete(already);
        Assert.Empty(already.Items);
        Assert.Equal(expectedCrt, already.Capture().NativeCrtRandom);
        Assert.Contains(already.Events, item => item.Kind == "NativeText" && item.Message.Contains("already obtained", StringComparison.Ordinal));
    }
    [Theory]
    [InlineData(ChocoboWorldMode.NativeImport)]
    [InlineData(ChocoboWorldMode.AngeloSearch)]
    public void LegacyBattleMigrationAlignsInitialReceiptWithoutLosingCurrentAcquisitions(ChocoboWorldMode mode)
    {
        BattleSnapshot legacy = Create(23).Capture();
        NativeEconomy economy = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = new string('0', 64),
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
        economy = economy.AddItem(100, 1, out _);
        ChocoboImportReceipt receipt = new("world", 2, 1, 0, [1, 0, 0, 0], "batch");
        BattleEncounterOccurrence encounter = new("legacy-chocobo-ledger", 1, new string('a', 64), SceneKind.Field, 74, 0, new string('b', 64), null);
        GameState source = new()
        {
            Scene = SceneKind.Field,
            FieldId = 74,
            CharacterVitals = MagicSystemFixture.Create(),
            PendingBattleEncounter = encounter,
            Economy = economy,
            GlobalSoundProcess = legacy.NativeGlobalSoundProcess,
            ChocoboRewards = new() { NativeImportSources = ImmutableDictionary<string, ChocoboImportReceipt>.Empty.Add(receipt.SourceId, receipt) },
            Battle = legacy with { Definition = legacy.Definition with { EncounterId = 1 }, ChocoboRewards = new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("friendship") } }
        };
        GameState migrated = ChocoboRewardTransactions.MigrateLegacyBattle(source, mode);
        Assert.Contains("ribbon", migrated.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.DoesNotContain("friendship", migrated.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.True(migrated.ChocoboRewards.AcquiredUniqueRewardIds.SetEquals(migrated.Battle!.Definition.ChocoboRewards.AcquiredUniqueRewardIds));
        Assert.Contains("friendship", migrated.Battle.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Contains("ribbon", migrated.Battle.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Equal(JsonSerializer.Serialize(receipt), JsonSerializer.Serialize(migrated.Battle.ChocoboRewards.NativeImportSources[receipt.SourceId]));
        Assert.Equal(mode, migrated.Battle.Definition.ChocoboWorldMode);
        Assert.Equal(JsonSerializer.Serialize(legacy.Random), JsonSerializer.Serialize(migrated.Battle.Random));
        Assert.Same(source.Economy, migrated.Economy);
        Assert.Empty(source.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Same(migrated, ChocoboRewardTransactions.MigrateLegacyBattle(migrated, mode == ChocoboWorldMode.NativeImport ? ChocoboWorldMode.AngeloSearch : ChocoboWorldMode.NativeImport));
        BattleSession restored = BattleSession.Restore(JsonSerializer.Deserialize<BattleSnapshot>(JsonSerializer.Serialize(migrated.Battle))!);
        Assert.Contains("friendship", restored.Capture().ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Equal(mode, restored.Capture().Definition.ChocoboWorldMode);
        GameSession session = new(migrated);
        session.CommitBattleResult(encounter, session.State.CharacterVitals!, session.State.Economy!, null, chocoboRewardsBefore: restored.Capture().Definition.ChocoboRewards, chocoboRewardsAfter: restored.Capture().ChocoboRewards);
        Assert.Contains("friendship", session.State.ChocoboRewards.AcquiredUniqueRewardIds);
        Assert.Equal(JsonSerializer.Serialize(receipt), JsonSerializer.Serialize(session.State.ChocoboRewards.NativeImportSources[receipt.SourceId]));
    }

    private static void QueueSearch(BattleSession battle)
    {
        InitializeNativeSupportCallbacks(battle);
        QueueExpandedAngelo(battle, battle.Combatants[0], battle.Combatants[0], BattleNativePlayerReaction.AngeloPeriodic, 14);
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void InitializeNativeSupportCallbacks(BattleSession battle);

    [UnsafeAccessor(UnsafeAccessorKind.Method)]
    private static extern void QueueExpandedAngelo(BattleSession battle, BattleCombatant actor, BattleCombatant target, BattleNativePlayerReaction reaction, byte id);

    private static void StartHostedAction(BattleSession battle, int expectedHeaderCount = 1)
    {
        for (int frame = 0; frame < 20 && battle.Presentation!.NativeActionPackets.ActionCount == 0; frame++)
        {
            StepHosted(battle);
        }
        Assert.Equal(expectedHeaderCount, battle.Presentation!.NativeActionPackets.ActionCount);
    }

    private static void Complete(BattleSession battle)
    {
        for (int frame = 0; frame < 40 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
        }
    }

    private static BattleSession Create(byte type, NativeCardInventory? cards = null, ChocoboWorldMode? mode = null, NativeCrtRandomState? crt = null, ChocoboRewardLedger? ledger = null, Func<BattleDefinition, BattleDefinition>? configure = null)
    {
        byte command = type == 17 ? (byte)29 : type == 19 ? (byte)7 : (byte)240;
        ushort id = type == 17 ? (ushort)10 : type == 19 ? (ushort)9 : (ushort)14;
        byte flags = type == 23 ? (byte)0x19 : (byte)0x50;
        BattleNativeAction action = new(command, id, type == 23 ? 9 : 10, id) { MagicId = type == 17 ? (ushort)182 : type == 19 ? (ushort)62 : (ushort)92, AttackType = type, Power = 0, HitCount = 1, TargetFlags = flags, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [1], SupplementalRecord = [] };
        string?[] messages = new string?[126];
        messages[9] = "Converted";
        messages[11] = " ";
        messages[16] = "card";
        messages[50] = "Card cannot be used";
        messages[64] = " found";
        messages[71] = "";
        messages[112] = "Cannot devour";
        messages[125] = " was found";
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        // Explicit component source records exercise the native algorithms without declaring an installed encounter.
        //48FE20 LABEL83 prepares240's level from acquired GF rows before dispatch, even for Search; this fixture owns one acquired level5 GF.
        BattleDefinition definition = new() { NativeCommandSequences = NativeBattleCommandSequenceFixture.Values, GuardianForces = type == 23 ? [new(0, 100, 100, true)] : [], ActionDefinitions = type == 23 ? [new(BattleAbility.GuardianForce, 0, "Explicit level5 GF", BattleActionEffect.Native, 0, false, Level: 5), new(BattleAbility.NativeCommand, command << 16 | id, "Angelo Search", BattleActionEffect.Native, 0, true) { NativeAction = action }] : [new(BattleAbility.NativeCommand, command << 16 | id, "Special", BattleActionEffect.Native, 0, false) { NativeAction = action }], NativeActions = [action], NativeCards = cards ?? NativeCardInventory.CreateNewGame(), ChocoboWorldMode = mode, ChocoboRewards = ledger ?? new(), NativeCrtRandom = crt ?? NativeCrtRandomState.FromColdProcess(), NativeSupportRules = type == 23 ? new(100) : null, NativeSavedBattleFlags = type == 23 ? (byte)0 : null, NativeSavedBattleFlagsKnownMask = type == 23 ? (byte)0x1A : (byte)0, LimitProgress = type == 23 ? new(NativeInputConfiguration.OriginalInitHash, 0, 0, 0x18, 0, [.. new byte[8]]) : null, NativeMessageSpeed = 1, NativeGlobalMessages = messages, NativeCardNames = Enumerable.Range(0, 110).Select(index => (string?)$"Card{index}").ToArray(), NativeItemNames = Enumerable.Range(0, 256).Select(index => (string?)$"Item{index}").ToArray(), NativeDevourEffects = [new(30, 0, 0, 0, 1, 10, "Devour effect")], Combatants = [new() { Id = "party-0", Name = "Squall", IsPlayer = true, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, InitialAtb = BattleSession.AtbMaximum, NativeGrowth = new(9995, ImmutableArray.Create<byte>(255, 2, 3, 4, 5, 6)), NativeCommands = [new(command, "Special", flags, (byte)id)] }, new() { Id = "enemy", Name = "Enemy", ModelId = 22, MaximumHp = 1000, CurrentHp = 1, Speed = 1, NativeAi = ai, NativeSpecial = new(4, 4, [0, 0, 0], 10) }] };
        BattleSession battle = CreateHosted(configure?.Invoke(definition) ?? definition, BattleAtbMode.Normal);
        for (int tick = 0; tick < 8 && battle.QueuedActions.Count != 0; tick++)
        {
            Assert.All(battle.QueuedActions, queued => Assert.Equal<byte?>(0, queued.ExpandedAiCallback?.Stage));
            StepHosted(battle);
        }
        Assert.Empty(battle.QueuedActions);
        Assert.Null(battle.ActiveAction);
        return battle;
    }
}
