using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleCardDevourAdmissionTests
{
    [Fact]
    public void AuthoredDevourChanceUsesExactGateFactorThresholdAndSingleDraw()
    {
        NativeDevourChanceRule rule = new(65, 5, 35, 5, 2, 90);
        int draws = 0;
        byte random = 50;
        byte Draw()
        {
            draws++;
            return random;
        }
        Assert.False(rule.Roll(66, 100, 4, 100, Draw));
        Assert.False(rule.Roll(65, 100, 4, 0, Draw));
        Assert.Equal(0, draws);
        Assert.True(rule.Roll(65, 100, 4, 100, Draw));
        random = 51;
        Assert.False(rule.Roll(65, 100, 4, 100, Draw));
        random = 25;
        Assert.True(rule.Roll(65, 100, 4, 50, Draw));
        random = 26;
        Assert.False(rule.Roll(65, 100, 4, 50, Draw));
        Assert.Equal(4, draws);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AuthoredDevourRewardUsesTargetModelAndPersistsOneOrderedVictoryRow(bool matched)
    {
        NativeDevourRules rules = new(new(65, 100, 0, 0, 100, 100),
            ImmutableSortedDictionary<int, NativeDevourEnemyRule>.Empty.Add(matched ? 22 : 23, new(130, 2, 100)),
            ImmutableSortedDictionary<int, byte>.Empty, null);
        BattleSession battle = Create(19, special: new(4, 4, [1, 1, 1], 10), keepOtherEnemy: true, devourRules: rules);
        Use(battle, 19);
        Complete(battle);
        BattleSnapshot snapshot = battle.Capture();
        BattleSession restored = BattleSession.Restore(snapshot);
        Assert.Equal(snapshot.NativeRewardItems!, restored.NativeRewardItems);
        if (matched)
        {
            Assert.Equal(new BattleStock(130, 2), Assert.Single(restored.NativeRewardItems));
            Assert.Equal(0, Assert.Single(snapshot.NativeVictoryOnlyRewardItemPositions!));
        }
        else
        {
            Assert.Empty(restored.NativeRewardItems);
            Assert.Null(snapshot.NativeVictoryOnlyRewardItemPositions);
        }
    }

    [Theory]
    [InlineData((byte)17, 0x40000000u, true)]
    [InlineData((byte)17, 0x80000000u, false)]
    [InlineData((byte)19, 0x80000000u, true)]
    [InlineData((byte)19, 0x40000000u, false)]
    public void SeparateEnemyImmunityBitsRejectOnlyTheMatchingCommandBeforeItsRoll(byte type, uint battleStatus, bool blocked)
    {
        BattleStatusTimingPolicy policy = new(CardImmunityMask: 0x40000000, DevourImmunityMask: 0x80000000);
        BattleSession battle = Create(type, statusTimingPolicy: policy, enemyBattleStatuses: battleStatus);
        NativeBattleRandomState before = battle.Capture().Random!;
        Use(battle, type);
        NativeBattleActionHeaderSlot header = battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal(blocked ? 0 : 1, header.ReadContactCount());
        if (blocked)
        {
            Assert.Equal(1, battle.Combatants[1].CurrentHp);
            Assert.Equal((ushort)(type == 17 ? 50 : 112), header.Data!.Argument);
            DetachedExpandedAiFixture.AssertSameRandom(before, battle.Capture().Random);
        }
        else
        {
            Assert.Equal(0, battle.Combatants[1].CurrentHp);
        }
    }

    [Theory]
    [InlineData(17, 0, 182)]
    [InlineData(19, 10, 62)]
    public void Successful_conversion_preserves_formula_amount_separate_from_status_removal(byte type, int amount, int effect)
    {
        BattleSession battle = Create(type);
        Use(battle, type);
        NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
        Assert.Equal((ushort)amount, contact.Amount6);
        Assert.Equal(1, contact.Flags2 & 1);
        Assert.Equal(0, contact.HitFlags & 4);
        Assert.Equal(0x10000u, contact.BattleStatuses8 & 0x10000);
        Assert.Equal(0, battle.Combatants[1].CurrentHp);
        Assert.Equal((byte)(amount == 0 ? 1 : 0), battle.Combatants[1].LastNativeHealing);
        Assert.Equal((ushort)effect, battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0)).Effect);
        if (type == 19)
        {
            NativeBattleWeaponSetupMemory memory = Assert.IsType<NativeBattleWeaponSetupMemory>(battle.Capture().NativeActionScratch!.WeaponSetupMemory);
            Assert.Equal((byte?)0, memory.DevourPublication);
            Assert.Equal((byte?)0, memory.DevourEffect);
            NativeBattleActionHeaderSlot followup = battle.Presentation.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(1));
            Assert.Equal((byte)0, followup.Command);
            Assert.Equal((ushort)10, followup.Action);
        }
        BattleSession restored = battle.ForkForContinuation();
        Complete(battle);
        Complete(restored);
        if (type == 19)
        {
            Assert.Equal((byte?)0, battle.Capture().NativeActionScratch!.WeaponSetupMemory!.DevourPublication);
        }
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CompletedDevourRetainsItsEffectForTheSharedR1Formula(bool shared)
    {
        BattleSession battle = Create(19, special: new(4, 4, [1, 1, 1], 10), keepOtherEnemy: true, sharedGunblade: shared);
        Use(battle, 19);
        Complete(battle);
        Assert.Equal((byte?)0, battle.Capture().NativeActionScratch!.WeaponSetupMemory!.DevourPublication);
        Assert.Equal((byte?)1, battle.Capture().NativeActionScratch!.WeaponSetupMemory!.DevourEffect);

        BattleCombatant actor = battle.Combatants[0];
        BattleCombatant target = battle.Combatants.Single(member => member.Id == "enemy-active");
        BattleNativeAction strike = new(253, 0, 4, 0)
        {
            AttackType = 10, HitCount = 1, Power = 80, Hit = 255, Critical = 0, AttackFlags = 0, DamagePresentation = 4,
            TargetFlags = 0x50, MagicId = 0, Element = 0, ElementPercent = 0, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        BattleActionPresentation contact = new(actor.Id, target.Id, BattleActionPhase.Windup, BattleTargetRequest.None, BattleAbility.Attack, 0) { NativeAction = strike, NativeQueuedCommand = 1, GunbladeTriggerTiming = 25 };
        BattleActionDefinition action = new(BattleAbility.Attack, 0, "R1", BattleActionEffect.Native, 80, false) { NativeAction = strike };
        NativeBattleRandomState before = battle.Capture().Random!;
        NativeBattleRandomState expectedRandom = before.Draw(out byte roll);
        int expected = shared ? target.RequireNativeActorIndex() : NativeGunbladeAttack.Damage(actor.Attack, target.Defense, 80, roll, 25, 2, 240);
        _ = DetachedExpandedAiFixture.InvokeBattle(battle, "BeginNativeReactionBatch");
        NativeBattleContactPacket result = Assert.IsType<NativeBattleContactPacket>(DetachedExpandedAiFixture.InvokeBattle(battle, "ResolveInstalledNativeHitWithContact", actor, target, contact, action, strike, null, false, null));
        Assert.Equal(expected, result.Primary.PresentedAmount);
        DetachedExpandedAiFixture.AssertSameRandom(expectedRandom, battle.Capture().Random);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Devour_formula_miss_keeps_eight_damage_and_exact_native_roll_admission(bool equalHp)
    {
        BattleSession battle = Create(19, actorHp: 400, targetHp: equalHp ? 400 : 600);
        NativeBattleRandomState before = battle.Capture().Random!;
        NativeBattleRandomState expected = equalHp ? before.Draw(out _) : before;
        Use(battle, 19);
        NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
        Assert.Equal((ushort)8, contact.Amount6);
        Assert.Equal(4, contact.HitFlags & 4);
        Assert.Equal(0, contact.Flags2 & 1);
        Assert.Equal(0u, contact.BattleStatuses8 & 0x10000);
        Assert.Equal((equalHp ? 400 : 600) - 8, battle.Combatants[1].CurrentHp);
        Assert.Equal((byte)0, battle.Combatants[1].LastNativeHealing);
        Assert.True(battle.Combatants[1].Atb > 0);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
        BattleEvent damage = Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "enemy");
        Assert.Equal(8, damage.Amount);
        Assert.Equal((ushort)62, battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0)).Effect);
        Complete(battle);
        Assert.Equal((equalHp ? 400 : 600) - 8, battle.Combatants[1].CurrentHp);
        Assert.Single(battle.Events, item => item.Kind == "Damage" && item.TargetId == "enemy");
    }

    [Fact]
    public void Explicit_special_source_uses_the_same_native_half_amount_tail()
    {
        BattleSession battle = Create(19, actorHp: 400, targetHp: 600);
        BattleCombatant actor = battle.Combatants[0];
        BattleCombatant target = battle.Combatants[1];
        BattleNativeAction native = battle.Capture().Definition.NativeActions[0];
        BattleTargetRequest request = NativeBattleTargetRequestAdapter.Decode(8, BattleTargetEligibility.SavedStatus, BattleTargetReplacement.UseCurrentBattlePolicy, samplesOriginalSlots: true);
        BattleAttackCommand input = new(actor.Id, target.Id, request, ActionId: 9) { NativeQueuedCommand = 7, NativeAction = native };
        MethodInfo prepare = typeof(BattleSession).GetMethod("PrepareNativeSpecialCommand", BindingFlags.NonPublic | BindingFlags.Instance)!;
        BattleAttackCommand prepared = (BattleAttackCommand)prepare.Invoke(battle, [actor, input])!;
        BattleActionPresentation command = new(actor.Id, target.Id, BattleActionPhase.Windup, request, ActionId: 9) { NativeQueuedCommand = 7, NativeAction = native, NativeSpecial = prepared.NativeSpecial };
        BattleActionDefinition action = new(BattleAbility.Attack, 9, "Explicit Devour formula", BattleActionEffect.Native, 0, false) { NativeAction = native };
        MethodInfo resolve = typeof(BattleSession).GetMethod("ResolveInstalledNativeHitWithContact", BindingFlags.NonPublic | BindingFlags.Instance)!;
        target.NativeRemainingHits = 1;
        typeof(BattleSession).GetField("nativeActionScratch", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(battle, new NativeBattleActionScratch { ActorIndex = 0, Command = 7, Action = 9, EventActorB0F = 0, EventLane = 2, DeferredEffectsE00 = false });
        NativeBattleRandomState before = battle.Capture().Random!;
        BattleModelOwner covered = battle.ReadBattlePresentationRoster().Owners.OfType<BattleEnemyModelOwner>().Single();
        NativeBattleContactPacket packet = (NativeBattleContactPacket)resolve.Invoke(battle, [actor, target, command, action, native, covered, false, null])!;
        Assert.Equal((ushort)4, packet.Primary.Amount6);
        Assert.Equal(4, packet.Primary.HitFlags & 4);
        Assert.Equal(0x08, packet.Primary.HitFlags & 0x08);
        Assert.Equal(596, target.CurrentHp);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(4, Assert.Single(battle.Events, item => item.Kind == "Damage").Amount);
    }

    [Fact]
    public void Native_eight_damage_can_KO_a_low_HP_target_without_Eject_even_when_the_formula_misses()
    {
        BattleSession battle = Create(19, actorHp: 4, targetHp: 8);
        NativeBattleRandomState before = battle.Capture().Random!;
        Use(battle, 19);
        NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
        Assert.Equal((ushort)8, contact.Amount6);
        Assert.Equal(4, contact.HitFlags & 4);
        Assert.Equal(0u, contact.BattleStatuses8 & 0x10000);
        Assert.Equal(0, battle.Combatants[1].CurrentHp);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(battle.Capture().Random));
        Assert.Equal(8, Assert.Single(battle.Events, item => item.Kind == "Damage").Amount);
    }

    [Fact]
    public void Ordinary_Card_chance_miss_retains_its_real_effect_and_miss_contact()
    {
        BattleSession battle = Create(17, targetHp: 1000);
        NativeBattleRandomState before = battle.Capture().Random!;
        NativeBattleRandomState expected = before.Draw(out byte roll);
        Assert.InRange(roll, (byte)2, byte.MaxValue);
        Use(battle, 17);
        NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
        Assert.Equal((ushort)0, contact.Amount6);
        Assert.Equal(4, contact.HitFlags & 4);
        Assert.Equal(1000, battle.Combatants[1].CurrentHp);
        Assert.Equal((ushort)182, battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0)).Effect);
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(battle.Capture().Random));
    }

    [Theory]
    [InlineData(17, false)]
    [InlineData(17, true)]
    [InlineData(19, false)]
    [InlineData(19, true)]
    public void Genuine_invocation_rejection_remaps_to_control_zero_without_publishing_conversion(byte type, bool alternate)
    {
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        if (type == 17 && alternate)
        {
            for (int count = 0; count < 100; count++)
            {
                cards = cards.Acquire(4, out _);
            }
        }
        BattleNativeEnemySpecial special = type == 17 && !alternate ? new(255, 255, [0, 0, 0], 10) : type == 19 && !alternate ? new(4, 4, [255, 255, 255], 10) : new(4, 4, [0, 0, 0], 10);
        BattleSession battle = Create(type, cards: cards, special: special, saved: type == 19 && alternate ? (ushort)4 : (ushort)0);
        int beforeHp = battle.Combatants[1].CurrentHp;
        battle.Combatants[1].LastNativeAction = new(1, 81, 82, 83, 84, 6);
        ImmutableArray<byte?> beforeMemory = battle.NativeActionMemory.Rows[3];
        Use(battle, type);
        NativeBattleActionHeaderSlot header = battle.Presentation!.NativeActionPackets.ReadHeader(new BattleActionHeaderReference(0));
        Assert.Equal((byte)0, header.Command);
        Assert.Equal((byte)10, header.Sequence);
        Assert.Equal((ushort)9, header.Action);
        Assert.Equal((ushort)0, header.Effect);
        Assert.Equal(0, header.ReadContactCount());
        Assert.Equal((uint)0x47EC70, header.Data!.ProducerAddress);
        Assert.Equal((ushort)(type == 17 ? 50 : 112), header.Data.Argument);
        Assert.Equal(beforeHp, battle.Combatants[1].CurrentHp);
        Assert.Equal(0u, battle.Combatants[1].NativeStatus1 & 0x10000);
        Assert.DoesNotContain(battle.Events, item => item.Kind == "Damage");
        Assert.DoesNotContain(battle.Events, item => item.Kind == "Miss");
        ImmutableArray<byte?> afterMemory = battle.NativeActionMemory.Rows[3];
        Assert.Equal((byte?)3, afterMemory[1]);
        Assert.Equal((byte?)1, afterMemory[6]);
        foreach (int offset in new[] { 0, 2, 3, 4, 5, 7 })
        {
            Assert.Equal(beforeMemory[offset], afterMemory[offset]);
        }
    }

    [Theory]
    [InlineData(17, 1000, 1, 0, false)]
    [InlineData(17, 1000, 1, 0x20, false)]
    [InlineData(19, 1000, 1, 0, false)]
    [InlineData(19, 1000, 1, 0x20, false)]
    [InlineData(19, 400, 600, 0, true)]
    [InlineData(19, 4, 8, 0, false)]
    [InlineData(19, 4, 8, 0x20, true)]
    public void Full_action_memory_follows_native_survival_death_and_Eject_gates_while_partial_fields_still_update(byte type, int actorHp, int targetHp, uint enemyFlags, bool fullMemory)
    {
        BattleSession battle = Create(type, actorHp: actorHp, targetHp: targetHp, enemyFlags: enemyFlags);
        BattleCombatant target = battle.Combatants[1];
        NativeBattleLastAction sentinel = new(1, 81, 82, 83, 84, 6);
        target.LastNativeAction = sentinel;
        target.LastNativeHealing = 1;
        ImmutableArray<byte?> before = battle.NativeActionMemory.Rows[3];
        bool success = targetHp == 1;
        Use(battle, type);
        NativeBattleContactHalf contact = battle.Presentation!.NativeActionPackets.ReadContact(new BattleContactOccurrence(0)).Primary;
        ImmutableArray<byte?> after = battle.NativeActionMemory.Rows[3];
        Assert.Equal((byte?)3, after[1]);
        Assert.Equal((byte?)(type == 17 ? 1 : 0), after[6]);
        Assert.Equal(before[2], after[2]);
        if (fullMemory)
        {
            Assert.Equal((byte?)0, after[0]);
            Assert.Equal((byte?)7, after[3]);
            Assert.Equal((byte?)0, after[4]);
            Assert.Equal((byte?)0, after[5]);
            Assert.Equal((byte?)9, after[7]);
        }
        else
        {
            foreach (int offset in new[] { 0, 3, 4, 5, 7 })
            {
                Assert.Equal(before[offset], after[offset]);
            }
        }
        Assert.Equal(success ? 0x10000u : 0u, contact.BattleStatuses8 & 0x10000);
        Assert.Equal(success ? 0 : 4, contact.HitFlags & 4);
        Assert.Equal(success || targetHp <= 8 ? 0 : targetHp - 8, target.CurrentHp);
        Assert.Equal(target.CurrentHp == 0 && enemyFlags == 0 ? 8 : 0, contact.Flags2 & 8);
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 1)]
    [InlineData(true, true, 0)]
    public void DevourTeachesOnSuccessfulContactThroughEitherCommandRoute(bool limit, bool immune, int expected)
    {
        BattleSession battle = Create(19, special: new(4, 4, immune ? [255, 255, 255] : [1, 1, 1], 10), keepOtherEnemy: true, devourRules: TeachingRules(), spells: 0);
        battle = RestoreHosted(battle.CaptureForContinuation() with { NativeLimits = [new("party-0", 4)] });
        Assert.False(battle.GetNativeLimitBranches("party-0")[0].Available);
        if (limit)
        {
            battle.QueueAction("party-0", "enemy", BattleAbility.LimitBreak, 7 << 16 | 9);
        }
        else
        {
            battle.QueueNativePlayerCommand("party-0", "enemy", 7, 9);
        }
        Complete(battle);
        NativeBlueMagicLearning? learning = battle.NativeScriptState.BlueMagicLearning;
        Assert.Equal(expected, learning?.After ?? 0);
        BattleSession resumed = RestoreHosted(battle.CaptureForContinuation() with { NativeLimits = [new("party-0", 4)] });
        Assert.Equal(learning, resumed.NativeScriptState.BlueMagicLearning);
        NativeBattleScriptState state = JsonSerializer.Deserialize<NativeBattleScriptState>(JsonSerializer.Serialize(resumed.NativeScriptState))!;
        state.Validate();
        Assert.Equal(learning, state.BlueMagicLearning);
        Assert.Equal(!immune, resumed.GetNativeLimitBranches("party-0")[0].Available);
        Assert.Equal(expected, resumed.GetNativePlayerActionChoices("party-0", true).Count);
        if (!immune)
        {
            Assert.Equal(0, learning!.Before);
            Assert.Equal("Spell", Assert.Single(resumed.GetNativePlayerActionChoices("party-0", true)).Name);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void AlternateCommandCanRequireAnEmptySpellListAndUnmappedSpellsRetainCrisis(int learned)
    {
        NativeDevourRules rules = TeachingRules() with
        {
            LimitMenu = new(3, [new(29, "unlearned"), new(15, "learned")]),
            Levels = null
        };
        BattleSession battle = Create(17, keepOtherEnemy: true, devourRules: rules, spells: (ushort)learned);
        battle = RestoreHosted(battle.CaptureForContinuation() with { NativeLimits = [new("party-0", 4)] });
        IReadOnlyList<BattleActionDefinition> choices = battle.GetNativeLimitBranches("party-0");
        Assert.Equal(learned == 0, choices[0].Available);
        Assert.Equal(learned == 1, choices[1].Available);
        if (learned != 0)
        {
            Assert.Throws<InvalidOperationException>(() => battle.QueueAction("party-0", "enemy", BattleAbility.LimitBreak, choices[0].Id));
            BattleActionDefinition spell = Assert.Single(battle.GetNativePlayerActionChoices("party-0", true));
            Assert.Equal((byte)4, spell.NativeAction!.CrisisLevel);
            Assert.Null(battle.GetLimitLevelChoice("party-0", spell.NativeAction, 1));
            return;
        }
        battle.QueueAction("party-0", "enemy", BattleAbility.LimitBreak, choices[0].Id);
        Assert.Equal(29, Assert.Single(battle.QueuedActions).NativeAction!.Command);
        Complete(battle);
        Assert.Null(battle.NativeScriptState.BlueMagicLearning);
    }

    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(3, 3, 3)]
    [InlineData(3, 1, 1)]
    [InlineData(3, 0, 0)]
    public void SelectedSpellRowSurvivesQueueAndSpendsOnlyWhenCast(int requested, int inventory, int spent)
    {
        BattleSession battle = Create(19, keepOtherEnemy: true, devourRules: TeachingRules(), spells: 1);
        battle = RestoreHosted(battle.CaptureForContinuation() with { NativeLimits = [new("party-0", 4)] });
        BattleInput input = new(BattleInputKind.Action, ActorId: "party-0", TargetId: "enemy-active", Ability: BattleAbility.LimitBreak, ActionId: 15 << 16) { LimitLevel = (byte)requested };
        battle.QueueAction(input);
        BattleNativeAction queued = Assert.Single(battle.QueuedActions).NativeAction!;
        Assert.Equal((byte)(requested + 1), queued.CrisisLevel);
        Assert.Equal(10 + requested, queued.Power);
        Assert.Equal(requested == 3 ? 8u : 0u, queued.Statuses1);
        Assert.Equal(3, Assert.Single(battle.Items).Count);
        BattleSnapshot snapshot = battle.CaptureForContinuation();
        NativeItemStock[] stock = snapshot.NativeItemInventory!.ToArray();
        stock[0] = new(109, (byte)inventory);
        battle = RestoreHosted(snapshot with { NativeItemInventory = stock, Items = inventory == 0 ? [] : [new(109, inventory)] });
        Complete(battle);
        Assert.Equal(inventory - spent, battle.Items.Sum(item => item.Count));
        BattleCombatant target = battle.Combatants.Single(actor => actor.Id == "enemy-active");
        Assert.True(target.CurrentHp < 1000);
        Assert.Equal(spent == 3 ? 8u : 0u, target.NativeStatus1 & 8u);
        BattleSession resumed = RestoreHosted(battle.CaptureForContinuation());
        StepHosted(resumed);
        Assert.Equal(inventory - spent, resumed.Items.Sum(item => item.Count));
    }

    [Fact]
    public void LearnedSpellJoinsSlotsProgressAtTheSingleResultCommit()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeEconomy economy = new()
        {
            Version = 1,
            Rule = NativeEconomy.InitializationRule,
            InitOutSha256 = vitals.InitOutSha256,
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(),
            Gil = 0,
            PastGil = 0,
            EventBankGil72 = 0,
            EventBankPastGil76 = 0
        };
        BattleEncounterOccurrence encounter = new("learn", 1, new string('A', 64), SceneKind.Field, 74, 0, new string('B', 64), null);
        NativeLimitProgress limits = new(vitals.InitOutSha256, 1, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]) { SpecialMagicFlags = 0 };
        GameSession game = new(new GameState { Scene = SceneKind.Field, FieldId = 74, CharacterVitals = vitals, Economy = economy, PendingBattleEncounter = encounter, LimitProgress = limits });
        Assert.Throws<InvalidDataException>(() => game.CommitBattleResult(encounter, vitals, economy, null, blueMagicLearning: new(0, 2)));
        Assert.Equal(1, game.State.LimitProgress!.BlueMagicFlags);
        game.CommitBattleResult(encounter, vitals, economy, null, limitSpecialFlagsBefore: 0, limitSpecialFlagsAfter: 2, limitSpecialSetMask: 2, blueMagicLearning: new(1, 3));
        Assert.Equal(3, game.State.LimitProgress!.BlueMagicFlags);
        Assert.Equal((byte)2, game.State.LimitProgress.SpecialMagicFlags);
    }

    private static NativeDevourRules TeachingRules()
    {
        return new(new(100, 100, 114, 0, 100, 100), ImmutableSortedDictionary<int, NativeDevourEnemyRule>.Empty, ImmutableSortedDictionary<int, byte>.Empty, null)
        {
            LimitMenu = new(3, [new(15, "learned"), new(7)]),
            Teaching = new(3, ImmutableSortedDictionary<int, byte>.Empty.Add(22, 0), "Learned {spell}", []),
            Levels = new(3, 3, ImmutableSortedDictionary<int, byte>.Empty.Add(0, 109), ImmutableSortedDictionary<int, NativeLimitLevelColor>.Empty, null)
        };
    }

    private static void Use(BattleSession battle, byte type)
    {
        int before = battle.Presentation!.NativeActionPackets.ActionCount;
        battle.QueueNativePlayerCommand("party-0", "enemy", type == 17 ? (byte)29 : (byte)7, type == 17 ? (ushort)10 : (ushort)9);
        for (int frame = 0; frame < 20 && battle.Presentation!.NativeActionPackets.ActionCount == before; frame++)
        {
            StepHosted(battle);
        }
        NativeBattleActionPacketsState packets = battle.Presentation!.NativeActionPackets;
        Assert.InRange(packets.ActionCount - before, 1, type == 19 ? 2 : 1);
    }

    private static void Complete(BattleSession battle)
    {
        for (int frame = 0; frame < 40 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            StepHosted(battle);
        }
    }


    private static BattleSession Create(byte type, int actorHp = 1000, int targetHp = 1, NativeCardInventory? cards = null, BattleNativeEnemySpecial? special = null, ushort saved = 0, uint enemyFlags = 0, BattleStatusTimingPolicy? statusTimingPolicy = null, uint enemyBattleStatuses = 0, bool keepOtherEnemy = false, bool sharedGunblade = false, NativeDevourRules? devourRules = null, ushort? spells = null)
    {
        byte command = type == 17 ? (byte)29 : (byte)7;
        ushort id = type == 17 ? (ushort)10 : (ushort)9;
        BattleNativeAction action = new(command, id, 10, id) { MagicId = type == 17 ? (ushort)182 : (ushort)62, AttackType = type, Power = 0, HitCount = 1, TargetFlags = 0x50, AttackFlags = 3, DamagePresentation = 0, Element = 0, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [1], SupplementalRecord = [] };
        string?[] messages = new string?[119];
        messages[9] = "Converted";
        messages[11] = " ";
        messages[16] = "card";
        messages[50] = "Card cannot be used";
        messages[71] = "";
        messages[112] = "Cannot devour";
        NativeBattleAiDefinition ai = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleCombatantDefinition[] combatants =
        [
            new() { Id = "party-0", Name = "Squall", IsPlayer = true, MaximumHp = 1000, CurrentHp = actorHp, Speed = 1, InitialAtb = BattleSession.AtbMaximum, NativeCommands = [new(command, "Special", 0x50, (byte)id)] },
            new() { Id = "enemy", Name = "Enemy", ModelId = 22, MaximumHp = 1000, CurrentHp = targetHp, Speed = 1, NativeStatus0 = saved, NativeStatus1 = enemyBattleStatuses, NativeCombatantFlags = enemyFlags, NativeAi = ai, NativeSpecial = special ?? new(4, 4, [0, 0, 0], 10) }
        ];
        if ((saved & 4) != 0 || keepOtherEnemy)
        {
            combatants = [.. combatants, new() { Id = "enemy-active", Name = "Active enemy", ModelId = 22, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, NativeAi = ai, NativeStatusResistances = new byte[40] }];
        }
        BattleNativeAction[] nativeActions = [action];
        if (spells.HasValue)
        {
            combatants[0] = combatants[0] with { ModelId = 3, Magic = 50, NativeLimit = new(3, 15, 0, 1, new byte[32].ToImmutableArray()) };
            nativeActions = [action with { DispatchCommand = command, Name = command == 7 ? "Devour" : "Card" }, .. Enumerable.Range(1, 4).Select(row => action with
            {
                Command = 15, ActionId = 0, DispatchCommand = 15, KernelSection = 19, KernelIndex = 0, CharacterId = 3,
                CrisisLevel = (byte)row, Name = "Spell", MagicId = 71, AttackType = 2, AttackFlags = 0x29, Power = (byte)(9 + row),
                Hit = 255, StatusAttack = 200, Statuses1 = row == 4 ? 8u : 0u, SupplementalKernelIndex = row - 1, SupplementalRecord = [1]
            })];
        }
        BattleSession battle = CreateHosted(new()
        {
            StatusTimingPolicy = statusTimingPolicy,
            LimitProgress = spells.HasValue ? new(new string('A', 64), spells.Value, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]) : null,
            NativeLimitsDisabled = false,
            NativeStatusRules = spells.HasValue ? new(0, Enumerable.Repeat((byte)30, 14).ToImmutableArray()) : null,
            Items = spells.HasValue ? [new(109, 3)] : [],
            NativeDamageStages = sharedGunblade ? new(null, null, null, null) { GunbladeSharedPhysical = new(4, 410) } : null,
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = nativeActions,
            ActionDefinitions = [new(BattleAbility.NativeCommand, command << 16 | id, "Special", BattleActionEffect.Native, 0, false) { NativeAction = nativeActions[0] }],
            NativeCards = cards ?? NativeCardInventory.CreateNewGame(),
            DevourRules = devourRules,
            NativeMessageSpeed = 1,
            NativeGlobalMessages = messages,
            NativeCardNames = Enumerable.Range(0, 110).Select(index => (string?)$"Card{index}").ToArray(),
            NativeDevourEffects = [new(30, 0, 0, 0, 0, 0, "Devour effect"), new(30, 0, 0, 0, 0, 0, "Devour effect")],
            Combatants = combatants
        }, BattleAtbMode.Normal);
        Assert.Equal(combatants.Length - 1, battle.QueuedActions.Count);
        for (int tick = 0; tick < 8 && battle.QueuedActions.Count != 0; tick++)
        {
            Assert.All(battle.QueuedActions, queued =>
            {
                Assert.NotNull(queued.ExpandedAiCallback);
                Assert.Equal(0, queued.ExpandedAiCallback.Stage);
            });
            StepHosted(battle);
            Assert.Equal(BattleOutcome.Active, battle.Outcome);
        }
        Assert.Empty(battle.QueuedActions);
        Assert.Null(battle.ActiveAction);
        Assert.Equal(3, battle.Combatants[1].RequireNativeActorIndex());
        Assert.Equal(saved, (ushort)(battle.Combatants[1].NativeStatus0 & 0xFCFF));
        return battle;
    }
}
