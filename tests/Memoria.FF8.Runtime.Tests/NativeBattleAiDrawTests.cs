using System.Collections.Immutable;
using static Memoria.FF8.Runtime.Tests.NativeBattleLogicalHostFixture;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleAiDrawTests
{
    [Theory]
    [InlineData(0, 2, 2, 0, 0)]
    [InlineData(100, 2, 1, 1, 0)]
    [InlineData(0, 120, 1, 0, 1)]
    public void StrategicAuditObservesDrawBeforeTheCasterIsAvailable(int startingStock, int secondSpellResistance, int eligible, int capped, int resisted)
    {
        BattleSession battle = CreateStrategicDrawFixture(40, startingStock, secondSpellResistance);

        Assert.Equal(BattleInputKind.Tick, battle.PlanStrategicAutoPlayInput(null).Kind);

        BattleStrategicAutoPlayProgress progress = battle.ReadStrategicAutoPlayProgress();
        Assert.Equal(1, progress.DrawCommandOwners);
        Assert.Equal(2, progress.DrawEntries);
        Assert.Equal(eligible, progress.EligibleUnstocked);
        Assert.Equal(0, progress.Stocked);
        Assert.Equal(capped, progress.DrawStockCapped);
        Assert.Equal(resisted, progress.DrawNoSuccessfulRoll);
    }

    [Fact]
    public void StrategicDrawRechecksScanCapacityAfterTheCastDebitsStock()
    {
        const int scan = 50;
        BattleSession battle = CreateStrategicDrawFixture(scan, 100, secondSpellResistance: 120);
        BattleCombatant caster = battle.Combatants[0];
        Assert.Equal(BattleInputKind.Tick, battle.PlanStrategicAutoPlayInput(null).Kind);
        Assert.Equal(1, battle.ReadStrategicAutoPlayProgress().DrawStockCapped);

        caster.ConsumeMagic(scan);
        Assert.Equal(99, caster.MagicStocks.Single(stock => stock.Id == scan).Count);
        caster.IsBusy = false;
        caster.Atb = BattleSession.AtbMaximum;

        BattleInput draw = battle.PlanStrategicAutoPlayInput(null);
        Assert.Equal(BattleInputKind.Action, draw.Kind);
        Assert.Equal(BattleAbility.Draw, draw.Ability);
        Assert.Equal(scan, draw.ActionId);
        Assert.Equal(0, battle.ReadStrategicAutoPlayProgress().DrawStockCapped);
    }

    private static BattleSession CreateStrategicDrawFixture(byte firstSpell, int startingStock, int secondSpellResistance)
    {
        BattleNativeAction[] spells = [Spell(firstSpell), Spell(41)];
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeActions = spells,
            ActionDefinitions = [new(BattleAbility.Magic, firstSpell, spells[0].Name!, BattleActionEffect.Status, 0, false, DrawResist: 2) { NativeAction = spells[0] }, new(BattleAbility.Magic, 41, spells[1].Name!, BattleActionEffect.Status, 0, false, DrawResist: secondSpellResistance) { NativeAction = spells[1] }],
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, Level = 7, Magic = 12, Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Draw], MagicStocks = startingStock == 0 ? [] : [new(firstSpell, startingStock)] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 15, Level = 8, NativeDrawSlots = [new(firstSpell, 0), new(41, 0), new(0, 0), new(0, 0)] }
            ]
        };
        BattleSession battle = new(definition, BattleAtbMode.Normal);
        var (roster, aliases) = battle.ReadBattlePresentationPacketBindings();
        NativeBattleGraphicsState graphics = NativeBattleHostedTestFixture.Graphics(roster, aliases, _ => new(0));
        NativeBattleHostedTestFixture.BindProcess(battle, graphics with { EntryReady = true, UiServices = NativeBattleUiServices.Initialize() });
        battle.Combatants[0].IsBusy = true;
        return battle;
    }

    [Theory]
    [InlineData(41, "Drew 1 Spell2 stock")]
    [InlineData(46, "Party has Spell2 stocked")]
    public void DrawUsesPhysicalInventorySlotsAndThePreviousQueuedTarget(byte opcode, string expected)
    {
        NativeMagicStock[] slots = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        slots[5] = new(2, 3);
        slots[10] = new(1, 9);
        BattleSession battle = Create([4, 201, 3, 1, 6, 4, 200, opcode, 42, 0], slots, interpretDetached: true);

        BattleSnapshot snapshot = battle.Capture();
        BattleAttackCommand cast = snapshot.QueuedActions.Last();
        BattleTargetSelection.Explicit targets = Assert.IsType<BattleTargetSelection.Explicit>(cast.TargetRequest.Selection);
        Assert.Equal(new BattlePartyActorReference("party"), Assert.Single(targets.Actors));
        Assert.Equal(2, cast.ActionId);
        Assert.Equal((byte)11, cast.NativeSequence);
        Assert.Equal(expected, Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
        Assert.Equal((byte)2, snapshot.Combatants.Single(actor => actor.Id == "enemy").NativeParticipant!.DrawnSpell);
        Assert.Equal(slots, snapshot.Combatants.Single(actor => actor.Id == "party").NativeMagicInventory);
        Assert.Equal(slots, DetachedExpandedAiFixture.Restore(snapshot).Capture().Combatants.Single(actor => actor.Id == "party").NativeMagicInventory);
    }

    [Fact]
    public void MagicConsumptionClearsOnlyItsOriginalSlotAndDoesNotCompact()
    {
        NativeMagicStock[] slots = Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray();
        slots[5] = new(1, 1);
        slots[10] = new(2, 9);
        BattleSession battle = Create([0], slots);

        battle.QueueAction("party", "enemy", BattleAbility.Magic, 1);

        Assert.Equal(new NativeMagicStock(1, 1), battle.Capture().Combatants.Single(actor => actor.Id == "party").NativeMagicInventory![5]);
        for (int frame = 0; frame < 1200 && !(battle.Events.Any(item => item.Kind == "EffectContact")); frame++)
        {
            StepHosted(battle);
        }

        NativeMagicStock[] current = battle.Capture().Combatants.Single(actor => actor.Id == "party").NativeMagicInventory!;
        Assert.Equal(new NativeMagicStock(0, 0), current[5]);
        Assert.Equal(new NativeMagicStock(2, 9), current[10]);
        Assert.Equal(2, Assert.Single(battle.Combatants.Single(actor => actor.Id == "party").MagicStocks).Id);
    }

    [Fact]
    public void DrawFromAnEmptyInventoryStoresTheOriginalSentinelWithoutRandomConsumption()
    {
        BattleSession battle = Create([43, 0, 3, 1, 6, 41, 0], Enumerable.Repeat(new NativeMagicStock(0, 0), 32).ToArray());

        Assert.Equal((byte)255, battle.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeParticipant!.DrawnSpell);
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "NativeText");
        //Draw consumes no roll, while the preceding admitted Spell1 still performs its zero-power formula roll.
        NativeBattleRandomState expected = NativeBattleRandomState.Initialize(0).Draw(out _);
        Assert.Equal(expected.Indexes.ToArray(), battle.Capture().Random!.Indexes.ToArray());
        Assert.Equal(expected.Lane, battle.Capture().Random!.Lane);
    }

    [Theory]
    [InlineData(41, 1, false, false)]
    [InlineData(46, 3, false, false)]
    [InlineData(41, 1, true, false)]
    [InlineData(46, 3, false, true)]
    [InlineData(46, 0, false, false, 9)]
    [InlineData(46, 3, false, false, 10)]
    public void ExpandedDrawDebitsTheFirstActualContactAndUsesPreviousQueuedRecipient(byte opcode, int removed, bool miss, bool group, int protectedActor = -1)
    {
        BattleNativeAction attack = Spell(1) with
        {
            Command = 8, ActionId = 194, KernelSection = 3, KernelIndex = 194, Name = "No damage",
            AttackType = (byte)(miss ? 1 : 0), AttackFlags = (byte)(miss ? 0 : 3), Hit = (byte)(miss ? 0 : 255), TargetFlags = null, MagicId = 37,
            RawRecord = [.. new byte[20]]
        };
        NativeBattleAiAbility[] abilities = Enumerable.Repeat(new NativeBattleAiAbility(8, 12, 194), 48).ToArray();
        // Queue a hit on a different ally before selecting the stocked source. Only the second target
        // owns three stocks, but the first actual contact owns the debit.
        NativeBattleAiDefinition ai = new([[0], [4, group ? (byte)204 : (byte)9, 12, 0, 4, 10, 12, 0, 4, 200, opcode, 0], [0], [0], [0]], abilities, 0, []);
        string?[] messages = new string?[119];
        messages[11] = " 0123456789";
        messages[19] = "Drew";
        messages[27] = " has";
        messages[117] = "stocked";
        messages[118] = " stock";
        BattleCombatantDefinition[] allies = Enumerable.Range(0, 11).Select(index =>
        {
            BattleCombatantDefinition ally = new()
            {
                Id = $"ally-{index}", Name = $"Ally {index}", IsPlayer = true, ModelId = index, Speed = 1,
                NativeMagicInventory = BattleCombatant.ExpandMagicStocks(index switch { 0 or 9 => [new BattleStock(1, 5)], 10 => [new BattleStock(1, 3)], _ => [] })
            };
            if (protectedActor != index)
            {
                return ally;
            }
            BattleNativePlayerStatRules rules = StockProtectionStats(index);
            BattleNativeCharacterGrowth growth = new(0, [.. new byte[6]]);
            int hp = rules.Project([], growth).MaximumHp;
            return ally with
            {
                NativePlayerStatRules = rules,
                NativeGrowth = growth,
                NativeStatusResistances = rules.ProjectStatusResistances([]).ToArray(),
                CurrentHp = hp,
                MaximumHp = hp
            };
        }).ToArray();
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 11).Select(index => new BattleCombatantDefinition
        {
            Id = $"enemy-{index}", Name = $"Enemy {index}", ModelId = 45, Speed = 1,
            InitialAtb = index == 10 ? BattleSession.AtbMaximum : 0, NativeAi = index == 10 ? ai : null
        }).ToArray();
        BattleSession battle = new(new()
        {
            Combatants = [.. allies, .. enemies],
            NativeActions = [Spell(1), attack],
            DrawPolicy = protectedActor < 0 ? null : new() { StockPreservingPassiveMask = 0x40 },
            NativeSeed = 0,
            NativeGlobalMessages = messages,
            NativeMessageSpeed = 0
        }, BattleAtbMode.Normal);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        DetachedExpandedAiFixture.InterpretScalarCallback(battle, "enemy-10", 1);
        BattleSnapshot pending = battle.Capture();
        Assert.Equal(new BattlePendingEnemyDraw("enemy-10", 1, opcode == 41 ? (byte)1 : (byte)3), pending.PendingEnemyDraw);
        string firstRecipient = group ? "ally-0" : "ally-9";
        BattlePreviousTarget.Actor previous = Assert.IsType<BattlePreviousTarget.Actor>(Assert.Single(pending.Combatants, actor => actor.Id == "enemy-10").NativeParticipant!.PreviousTarget);
        Assert.Equal(new BattlePartyActorReference("ally-10"), previous.Reference);
        Assert.Equal("ally-10", pending.QueuedActions[1].TargetId);
        BattleSession restored = DetachedExpandedAiFixture.Restore(pending);
        var (prepared, invocation) = DetachedExpandedAiFixture.PrepareQueuedInvocation(restored);
        Assert.Equal(group ? "enemy-10" : firstRecipient, invocation.Command.TargetId);
        if (group)
        {
            BattleTargetSelection.SideGroup side = Assert.IsType<BattleTargetSelection.SideGroup>(invocation.Command.TargetRequest.Selection);
            Assert.Equal(BattleTargetSide.Allies, side.Side);
        }
        string[] expectedContacts = group ? allies.Select(ally => ally.Id).ToArray() : ["ally-9"];
        Assert.Equal(expectedContacts, invocation.Contacts.Select(entry => entry.RecipientId));
        if (miss)
        {
            Assert.Contains(prepared.Events, entry => entry.Kind == "Miss" && entry.TargetId == firstRecipient);
        }
        object?[] debit = [invocation.Contacts[0].RecipientId, invocation.EnemyDraw];
        DetachedExpandedAiFixture.InvokeBattle(prepared, "CommitExpandedEnemyDraw", debit);
        BattleEvent result = Assert.Single(prepared.Events, entry => entry.Kind == "EnemyDrawStock");
        Assert.Equal(firstRecipient, result.TargetId);
        Assert.Equal(removed, result.Amount);
        Assert.Equal(5 - removed, Assert.Single(prepared.Combatants.Single(actor => actor.Id == firstRecipient).MagicStocks).Count);
        Assert.Equal(3, Assert.Single(prepared.Combatants.Single(actor => actor.Id == "ally-10").MagicStocks).Count);
        Assert.Null(debit[1]);
    }

    private static BattleNativePlayerStatRules StockProtectionStats(int character)
    {
        byte[] record = new byte[36];
        for (int offset = 12; offset < 36; offset += 4)
        {
            record[offset + 1] = 1;
            record[offset + 3] = 1;
        }
        return new(character, 1, [.. record], [.. new byte[12]], [.. Enumerable.Repeat(ImmutableArray.CreateRange(new byte[60]), 57)],
            [.. Enumerable.Repeat(ImmutableArray.CreateRange(new byte[8]), 19)], [.. new byte[20]], 0, MagicSystemFixture.Create().Definitions)
        {
            NativeStatusPassiveFlags = 0x40
        };
    }

    [Theory]
    [InlineData(1, 0x54, 2, 1, BattleSide.Allies, 1)]
    [InlineData(16, 0x46, 2, 10, BattleSide.Allies, 11)]
    [InlineData(17, 0x44, 2, 1, BattleSide.Allies, 11)]
    [InlineData(21, 0x14, 3, 1, BattleSide.Enemies, 1)]
    [InlineData(24, 0x15, 5, 1, BattleSide.Enemies, 1)]
    [InlineData(54, 0x48, 2, 1, BattleSide.Allies, 11)]
    [InlineData(0, 0, 0, 0, BattleSide.Allies, 0)]
    public void ExpandedDrawCastUsesTheInstalledSpellTargetModeWithoutCasterStock(ushort id, byte flags, byte type, byte hits, BattleSide side, int queuedCount)
    {
        BattleNativeAction spell = Spell(id) with { AttackType = type, TargetFlags = flags, HitCount = hits };
        if (id == 54)
        {
            spell = spell with { AttackFlags = 0x23, Statuses1 = 0x10000, StatusAttack = 200 };
        }
        BattleNativeAction draw = Spell(1) with { Command = 8, ActionId = 194, KernelSection = 3, AttackType = 0, AttackFlags = 3, RawRecord = [.. new byte[20]] };
        NativeBattleAiDefinition ai = new([[0], [4, 10, 12, 0, 41, 42, 0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(8, 12, 194), 48).ToArray(), 0, []);
        Assert.Equal(ExpandedAiAdmission.Supported, NativeBattleExpandedAi.Evaluate(ai, [spell, draw], 0));
        string?[] messages = new string?[119];
        messages[11] = " 0123456789";
        messages[19] = "Drew";
        messages[118] = " stock";
        BattleCombatantDefinition[] allies = Enumerable.Range(0, 11).Select(index => new BattleCombatantDefinition
        {
            Id = $"ally-{index}", Name = $"Ally {index}", IsPlayer = true, ModelId = index, Speed = 1,
            NativeStatusResistances = new byte[40],
            NativeDeathCount = 0,
            NativeMagicInventory = BattleCombatant.ExpandMagicStocks(index == 10 && id != 0 ? [new BattleStock(id, 2)] : [])
        }).ToArray();
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 11).Select(index => new BattleCombatantDefinition
        {
            Id = $"enemy-{index}", Name = $"Enemy {index}", ModelId = 45, Speed = 1,
            InitialAtb = index == 10 ? BattleSession.AtbMaximum : 0, NativeAi = index == 10 ? ai : null
        }).ToArray();
        BattleSession battle = new(new()
        {
            Combatants = [.. allies, .. enemies], NativeActions = [spell, draw],
            NativeGlobalMessages = messages, NativeMessageSpeed = 0
        }, BattleAtbMode.Normal);
        DetachedExpandedAiFixture.InterpretLeadingInitializers(battle);
        DetachedExpandedAiFixture.InterpretScalarCallback(battle, "enemy-10", 1);
        BattleSnapshot snapshot = battle.Capture();
        Assert.Equal((byte?)8, snapshot.QueuedActions[0].NativeQueuedCommand);
        if (queuedCount == 0)
        {
            Assert.Single(snapshot.QueuedActions);
            Assert.Null(snapshot.PendingEnemyDraw);
            return;
        }
        BattleAttackCommand queued = Assert.Single(snapshot.QueuedActions.Skip(1));
        Assert.Equal(id, queued.ActionId);
        Assert.Equal((byte)11, queued.NativeSequence);
        Assert.Equal((byte)2, queued.NativeQueuedCommand);
        Assert.Equal(BattleTargetEligibility.DrawnMagic, queued.TargetRequest.Eligibility);
        if ((flags & 2) != 0)
        {
            Assert.Equal(side, Assert.IsType<BattleTargetSelection.RandomOnSide>(queued.TargetRequest.Selection).Side);
        }
        else
        {
            BattleTargetSelection.Explicit targets = Assert.IsType<BattleTargetSelection.Explicit>(queued.TargetRequest.Selection);
            Assert.Equal(queuedCount, targets.Actors.Length);
            Assert.All(targets.Actors, target => Assert.Equal(side, target.Side));
        }
        BattleSession restored = DetachedExpandedAiFixture.Restore(snapshot);
        var (afterDraw, drawInvocation) = DetachedExpandedAiFixture.PrepareQueuedInvocation(restored);
        Assert.Equal(new BattlePendingEnemyDraw("enemy-10", (byte)id, 1), drawInvocation.EnemyDraw);
        object?[] debit = [Assert.Single(drawInvocation.Contacts).RecipientId, drawInvocation.EnemyDraw];
        DetachedExpandedAiFixture.InvokeBattle(afterDraw, "CommitExpandedEnemyDraw", debit);
        Assert.Null(debit[1]);
        Assert.Equal(1, Assert.Single(afterDraw.Combatants.Single(actor => actor.Id == "ally-10").MagicStocks).Count);
        Assert.Single(afterDraw.Events, entry => entry.Kind == "EnemyDrawStock");
        var (afterCast, castInvocation) = DetachedExpandedAiFixture.PrepareQueuedInvocation(afterDraw);
        Assert.Equal((byte?)11, castInvocation.Command.NativeSequence);
        Assert.NotEmpty(castInvocation.Contacts);
        Assert.Null(castInvocation.EnemyDraw);
        Assert.Empty(afterCast.Combatants.Single(actor => actor.Id == "enemy-10").MagicStocks);
    }

    [Fact]
    public void ExpandedDrawCastAdmissionRejectsUnsupportedStockableKernelRows()
    {
        NativeBattleAiDefinition ai = new([[0], [42, 0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleNativeAction unsupported = Spell(1) with { TargetFlags = 0x30 };
        List<string> blockers = [];

        Assert.Equal(ExpandedAiAdmission.RequiresUnsupportedService, NativeBattleExpandedAi.Evaluate(ai, [unsupported], 0, blockers));
        Assert.Equal("drawn-magic-contract:2/1", Assert.Single(blockers));
    }

    private static BattleSession Create(byte[] initial, NativeMagicStock[] slots, bool interpretDetached = false)
    {
        NativeBattleAiDefinition ai = new([initial, [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        string?[] messages = new string?[119];
        messages[11] = " 0123456789";
        messages[19] = "Drew";
        messages[27] = " has";
        messages[117] = "stocked";
        messages[118] = " stock";
        BattleNativeAction[] spells = [Spell(1), Spell(2)];
        BattleDefinition definition = new()
        {
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            Name = "Native AI Draw component",
            NativeMessageSpeed = 0,
            NativeGlobalMessages = messages,
            NativeActions = spells,
            ActionDefinitions = spells.Select(spell => new BattleActionDefinition(BattleAbility.Magic, spell.ActionId, spell.Name!, BattleActionEffect.Native, 0, false) { NativeAction = spell }).ToArray(),
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, NativeMagicInventory = slots, Abilities = [BattleAbility.Attack, BattleAbility.Magic] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 1, NativeAi = ai }
            ]
        };
        if (interpretDetached)
        {
            BattleSession detached = new(definition, BattleAtbMode.Normal);
            DetachedExpandedAiFixture.InterpretLeadingInitializers(detached);
            return detached;
        }
        BattleSession battle = CreateHosted(definition, BattleAtbMode.Normal);
        StepHosted(battle);
        return battle;
    }

    private static BattleNativeAction Spell(ushort id)
    {
        return new(2, id, 1, id)
        {
            Name = $"Spell{id}",
            MagicId = id,
            AttackType = 2,
            Power = 0,
            HitCount = 1,
            TargetFlags = 0x50,
            AttackFlags = 1,
            DamagePresentation = 0,
            Element = 0,
            ElementPercent = null,
            StatusAttack = 0,
            Statuses0 = 0,
            Statuses1 = 0,
            Hit = null,
            Critical = null,
            PowerModifier = null,
            LevelModifier = null,
            RawRecord = [],
            SupplementalRecord = []
        };
    }
}
