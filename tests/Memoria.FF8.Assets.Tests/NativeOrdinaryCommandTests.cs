using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeOrdinaryCommandTests
{
    [Fact]
    public void OrdinaryCommandSubmissionClearsDefendAndChargedWhileGfSubmissionPreservesThem()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = Create(assets, game, 23);
        BattleSession attack = StartInstalled(game, assets, definition);
        attack.Combatants[0].NativeStatus1 |= 0x880000;

        attack.QueueAttack("actor", "enemy");

        Assert.Equal(0u, attack.Capture().Combatants[0].NativeStatus!.Battle & 0x880000);
        BattleNativeAction gf = assets.NativeActions.Single(action => action.Command == 254 && action.ActionId == 64);
        BattleActionDefinition summonAction = assets.ActionDefinitions.Single(action => action.Ability == BattleAbility.GuardianForce && action.NativeAction?.MagicId == gf.MagicId);
        definition = definition with
        {
            Combatants = [definition.Combatants[0] with { Abilities = [BattleAbility.GuardianForce], EquipmentIds = [summonAction.Id], GuardianForceCompatibility = new ushort[16] }, .. definition.Combatants.Skip(1)],
            ActionDefinitions = [summonAction],
            GuardianForces = [new(summonAction.Id, 500, 1000, true)]
        };
        BattleSession summon = StartInstalled(game, assets, definition);
        summon.Combatants[0].NativeStatus1 |= 0x880000;

        summon.QueueAction("actor", "enemy", BattleAbility.GuardianForce, summonAction.Id);

        Assert.Equal(0x880000u, summon.Capture().Combatants[0].NativeStatus!.Battle & 0x880000);
        Assert.Single(summon.Events, entry => entry.Kind == "GuardianForceCharging" && entry.ActorId == "actor");
    }

    [Fact]
    public void InstalledAbsorbDamagesItsRecipientAndHealsItsCommandOwner()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = Create(assets, game, 32);
        definition = definition with { Combatants = [definition.Combatants[0] with { CurrentHp = 500 }, .. definition.Combatants.Skip(1)] };
        BattleSession battle = StartInstalled(game, assets, definition);
        QueueAndHit(battle, "enemy", 32, assets.ReadNativeCommand(32).ActionId);

        Assert.True(battle.Combatants[0].CurrentHp > 500);
        Assert.True(battle.Combatants.Single(actor => actor.Id == "enemy").CurrentHp < 1000000);
    }

    [Theory]
    [InlineData(33, 20, 10, false)]
    [InlineData(34, 20, 40, false)]
    [InlineData(34, 79, 100, false)]
    [InlineData(33, 100, 50, false)]
    [InlineData(34, 100, 100, false)]
    [InlineData(33, 1, 1, false)]
    [InlineData(33, 20, 20, true)]
    [InlineData(34, 20, 20, true)]
    public void InstalledLevelCommandsRebindOriginalEnemyStatisticsAndPublishNativeText(byte command, int previousLevel, int expectedLevel, bool immune)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition source = Create(assets, game, command);
        NativeBattleEnemyTemplate template = assets.ReadEnemyTemplate(0, 20);
        NativeBattleEnemyLevel level = template.Levels[previousLevel];
        BattleCombatantDefinition enemy = source.Combatants[2] with { ModelId = 0, Level = previousLevel, NativeCombatantFlags = immune ? (ushort)0x8000 : (ushort)0, MaximumHp = level.MaximumHp, CurrentHp = level.MaximumHp / 2, NativeTemplate = template, NativeAi = assets.ReadEnemyAi(0, previousLevel) with { Scripts = [[0], [0], [0], [0], [0]] } };
        ExpandedEnemyLevelProfile levels = new([.. template.Levels.Skip(1).Select(row => new ExpandedEnemyLevel(row.MaximumHp, row.BaseStatistics.ToImmutableArray(), row.AiLevelBand))], [.. template.NativeDrawTables!.Select(band => band.ToImmutableArray())]);
        BattleDefinition definition = source with { Combatants = [source.Combatants[0], source.Combatants[1], enemy], ExpandedEnemyLevels = ImmutableSortedDictionary<int, ExpandedEnemyLevelProfile>.Empty.Add(enemy.ModelId, levels) };
        BattleSession battle = StartInstalled(game, assets, definition);
        QueueAndHit(battle, "enemy", command, assets.ReadNativeCommand(command).ActionId, until: item => item.Kind is "LevelChanged" or "Miss");

        BattleCombatant changed = battle.Combatants.Single(actor => actor.Id == "enemy");
        Assert.Equal(expectedLevel, changed.Level);
        Assert.Equal(template.Levels[expectedLevel].MaximumHp, changed.MaximumHp);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        for (int tick = 0; tick < 600 && process.NativeActionPackets.ActiveHeader is null; tick++)
        {
            battle.Tick();
        }
        NativeBattleActionPacketsState packets = process.NativeActionPackets;
        BattleActionHeaderReference active = Assert.IsType<BattleActionHeaderReference>(packets.ActiveHeader);
        NativeBattleActionHeaderSlot header = packets.ReadHeader(active);
        Assert.Equal(command, header.Command);
        NativeBattleContactHalf contact = packets.ReadContact(header.FirstContact).Primary;
        Assert.Equal(0, contact.PresentedAmount);
        Assert.Equal(new BattleEnemyActorModel(new("enemy")), contact.Recipient);
        NativeBattleEffectsState text = NativeBattleEffectsState.Clear(BattleContactTaskStorageContract.OriginalArena).PrependDamageText(contact.Recipient, contact.ContactFlags, contact.PresentedAmount, packets.Roster);
        if (immune)
        {
            Assert.Equal(4, contact.HitFlags & 4);
            Assert.Equal(new byte[] { 16, 0 }, text.Slots[text.Head!.Value].Glyphs.ToArray());
            Assert.Equal(level.MaximumHp / 2, changed.CurrentHp);
        }
        else
        {
            Assert.Equal(1, contact.Flags2 & 1);
            Assert.Null(text.Head);
            int expectedHp = command == 34 ? changed.MaximumHp - (level.MaximumHp - level.MaximumHp / 2) : Math.Min(level.MaximumHp / 2, changed.MaximumHp);
            Assert.Equal(expectedHp, changed.CurrentHp);
        }
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 1500 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(battle.Frame, restored.Frame);
        Assert.Equal(battle.Events, restored.Events);
        Assert.DoesNotContain(battle.Events, entry => entry.Kind == "Damage" && entry.Amount != 0);
        if (immune)
        {
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "NativeText");
        }
        else
        {
            BattleEvent message = Assert.Single(battle.Events, entry => entry.Kind == "NativeText" && entry.LevelChange is not null);
            Assert.Equal(new BattleLevelChange(previousLevel, expectedLevel), message.LevelChange);
            Assert.Equal(message.LevelChange!.Format(), message.Message);
        }
        BattleCombatant restoredEnemy = restored.Combatants.Single(actor => actor.Id == changed.Id);
        Assert.Equal((changed.Level, changed.MaximumHp, changed.CurrentHp), (restoredEnemy.Level, restoredEnemy.MaximumHp, restoredEnemy.CurrentHp));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DarksidePaysItsOriginalFixedHpCostAfterTheAttackAndBeforePoison(bool poison)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = Create(assets, game, 28);
        if (poison)
        {
            definition = definition with { Combatants = [definition.Combatants[0] with { NativeStatus0 = 2 }, .. definition.Combatants.Skip(1)] };
        }
        BattleSession battle = StartInstalled(game, assets, definition);
        QueueAndHit(battle, "enemy", 28, 0, until: item => item.Kind == "Damage" && item.TargetId == "enemy");
        Assert.Contains(battle.Events, entry => entry.Kind == "Damage" && entry.TargetId == "enemy");
        Assert.Equal(1000, battle.Combatants[0].CurrentHp);
        Assert.DoesNotContain(battle.Events, entry => entry.Message.StartsWith("Darkside cost:", StringComparison.Ordinal) || entry.Message.StartsWith("Poison:", StringComparison.Ordinal));
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 1500 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(100, Assert.Single(battle.Events, entry => entry.Kind == "Damage" && entry.Message.StartsWith("Darkside cost:", StringComparison.Ordinal)).Amount);
        if (poison)
        {
            BattleEvent cost = Assert.Single(battle.Events, entry => entry.Message.StartsWith("Darkside cost:", StringComparison.Ordinal));
            BattleEvent poisonHit = Assert.Single(battle.Events, entry => entry.Message.StartsWith("Poison:", StringComparison.Ordinal));
            Assert.InRange(poisonHit.Amount, 50, 90);
            Assert.True(battle.Events.ToList().IndexOf(cost) < battle.Events.ToList().IndexOf(poisonHit));
            Assert.Equal(900 - poisonHit.Amount, battle.Combatants[0].CurrentHp);
        }
        else
        {
            Assert.Equal(900, battle.Combatants[0].CurrentHp);
            Assert.DoesNotContain(battle.Events, entry => entry.Message.StartsWith("Poison:", StringComparison.Ordinal));
        }
        Assert.Equal((ushort)0, battle.Combatants[0].NativeDeathCount);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void KamikazeCommitsItsNativeSelfEjectionAndDeathCounterAndSurvivesRestore()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleNativeCommandBinding binding = assets.ReadNativeCommand(31);
        BattleSession battle = StartInstalled(game, assets, Create(assets, game, 31));
        QueueAndHit(battle, "enemy", 31, binding.ActionId);

        BattleCombatant actor = battle.Combatants[0];
        Assert.Equal(0, actor.CurrentHp);
        Assert.False(actor.IsActive);
        Assert.Equal((ushort)1, actor.PersistentStatus);
        Assert.Equal((ushort)1, actor.NativeDeathCount);
        Assert.True(battle.Combatants.Single(member => member.Id == "ally").IsAlive);
        BattleSession restored = battle.ForkForContinuation();
        battle.Tick();
        restored.Tick();
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Equal((ushort)1, restored.Combatants[0].NativeDeathCount);
    }

    [Theory]
    [InlineData(23, 0x80000)]
    [InlineData(24, 0x22)]
    [InlineData(30, 0x400)]
    public void InstalledStatusCommandsUseTheirActualAdditionalKernelRows(byte command, uint statuses)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = StartInstalled(game, assets, Create(assets, game, command));
        QueueAndHit(battle, command == 30 ? "enemy" : "actor", command, assets.ReadNativeCommand(command).ActionId);

        BattleCombatant affected = battle.Combatants.Single(actor => actor.Id == (command == 30 ? "enemy" : "actor"));
        Assert.Equal(statuses, battle.Capture().Combatants.Single(actor => actor.Id == affected.Id).NativeStatus!.Battle & statuses);
        if (command == 24)
        {
            Assert.NotEqual(0, battle.Capture().Combatants.Single(actor => actor.Id == affected.Id).NativeStatus!.Saved & 0x20);
        }
    }

    [Theory]
    [InlineData(0x0D, 2400, false, null, null, false)]
    [InlineData(0x0D, 2400, true, null, null, false)]
    [InlineData(0x0D, 2399, false, 53, null, false)]
    [InlineData(0x01, 2400, false, 72, null, false)]
    [InlineData(0x0F, 2400, false, 72, null, false)]
    [InlineData(0x00, 2400, false, null, ChocoboWorldMode.Memoria, true)]
    [InlineData(0x01, 2400, false, null, ChocoboWorldMode.AngeloSearch, true)]
    [InlineData(0x00, 2400, false, 72, ChocoboWorldMode.NativeImport, true)]
    [InlineData(0x00, 2400, false, 72, ChocoboWorldMode.Memoria, false)]
    [InlineData(0x03, 2400, false, 72, ChocoboWorldMode.Memoria, true)]
    [InlineData(0x05, 2400, false, 72, ChocoboWorldMode.AngeloSearch, true)]
    [InlineData(0x0D, 2500, false, null, null, false, true)]
    [InlineData(0x0D, 2500, true, null, null, false, true)]
    [InlineData(0x0D, 2499, true, 53, null, false, true)]
    [InlineData(0x0F, 2500, false, 72, null, false, true)]
    [InlineData(0x00, 2500, false, null, ChocoboWorldMode.Memoria, true, true)]
    [InlineData(0x0D, 2500, false, null, null, false, true, true)]
    public void InstalledMiniMogSelectionRunsItsNativeCommandAndRestoresAcrossAdmission(byte flags, uint selectedGil, bool dream, int? failureMessage, ChocoboWorldMode? mode, bool amulet, bool expanded = false, bool cancel = false)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleNativeCommandBinding binding = assets.ReadNativeCommand(38);
        BattleNativeAction dance = assets.NativeActions.Single(action => action.Command == 240 && action.ActionId == 6);
        Assert.Equal((byte)255, binding.ActionId);
        Assert.Equal(9, dance.KernelSection);
        Assert.Equal(6, dance.KernelIndex);
        Assert.Equal((ushort)96, dance.MagicId);
        NativeBattleGil gil = dream ? new(7777, selectedGil) : new(selectedGil, 7777);
        byte[] pocket = new byte[64];
        pocket[0] = flags;
        pocket[1] = 10;
        BattleCombatantDefinition actor = new() { Id = "actor", Name = "Squall", ModelId = 0, IsPlayer = true, Level = 11, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, InitialAtb = BattleSession.AtbMaximum, EquipmentIds = [0, 1], NativeCommands = [binding], NativeStatusResistances = new byte[40] };
        BattleCombatantDefinition ally = new() { Id = "ally", Name = "Ally", ModelId = 1, IsPlayer = true, Level = 24, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, NativeStatusResistances = new byte[40] };
        BattleCombatantDefinition ko = new() { Id = "ko", Name = "KO", ModelId = 2, IsPlayer = true, Level = 38, MaximumHp = 1000, CurrentHp = 0, NativeStatus0 = 1, Speed = 1, EquipmentIds = [2], NativeStatusResistances = new byte[40] };
        BattleCombatantDefinition enemy = new() { Id = "enemy", Name = "Enemy", ModelId = 0, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, NativeStatusResistances = new byte[40], InitialSuspended = expanded };
        BattleCombatantDefinition[] roster = expanded ? [actor, ally, ko, ally with { Id = "ally-3", ModelId = 3, Level = 28 }, enemy, .. Enumerable.Range(1, 5).Select(index => enemy with { Id = $"enemy-{index}" })] : [actor, ally, ko, enemy];
        BattleSession battle = StartInstalled(game, assets, new BattleDefinition
        {
            NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(),
            NativeCommandSequences = game.ReadNativeBattleCommandSequences(),
            NativeFieldBattleRules = 0,
            NativeActions = assets.NativeActions.ToArray(),
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(),
            NativeMessageSpeed = 1,
            NativeSavedBattleFlags = dream ? (byte)1 : (byte)0,
            NativeSavedBattleFlagsKnownMask = 255,
            NativePocketStation = new(NativeInputConfiguration.OriginalInitHash, pocket.ToImmutableArray()),
            ChocoboWorldMode = mode,
            ChocoboRewards = amulet ? new() { AcquiredUniqueRewardIds = ImmutableHashSet.Create("mogs_amulet") } : new(),
            NativeGil = gil,
            GuardianForces = [new(0, 500, 1000), new(1, 960, 1000), new(2, 500, 1000)],
            NativeStatusRules = expanded ? assets.ReadNativeStatusRules(0) : null,
            Combatants = roster
        });

        Assert.Empty(battle.GetNativePlayerActionChoices("ally", false));
        BattleActionDefinition choice = Assert.Single(battle.GetNativePlayerActionChoices("actor", false));
        Assert.Equal(binding.Name, choice.DisplayName ?? choice.Name);
        Assert.Equal((38 << 16) | 255, choice.Id);
        Assert.True(choice.Allies);
        Assert.True(choice.Available);
        Assert.Equal(dance.MagicId, choice.NativeAction!.MagicId);
        Assert.Equal(dance.AttackType, choice.NativeAction.AttackType);
        battle.QueueAction("actor", "actor", choice.Ability, choice.Id);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal((byte)38, queued.NativeQueuedCommand);
        Assert.Equal(choice.Id, queued.ActionId);
        Assert.Equal(binding.ActionId, queued.NativeAction!.ActionId);
        Assert.Equal(dance.KernelIndex, queued.NativeAction.KernelIndex);
        Assert.Equal(dance.MagicId, queued.NativeAction.MagicId);
        Assert.Equal(gil, battle.Capture().NativeGil);
        if (expanded)
        {
            Assert.Null(queued.TargetRequest.OriginalProjection);
        }

        BattleSession restored = battle.ForkForContinuation();
        for (int tick = 0; tick < 600 && battle.Presentation!.NativeActionPackets.ActiveHeader is null; tick++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.NotNull(battle.Presentation!.NativeActionPackets.ActiveHeader);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.NotNull(battle.ActiveAction);
        NativeBattleGil admittedGil = failureMessage is not null ? gil : dream ? new(7777, 0) : new(0, 7777);
        Assert.Equal(admittedGil, battle.Capture().NativeGil);
        NativeBattleActionPacketsState packets = battle.Presentation!.NativeActionPackets;
        NativeBattleActionHeaderSlot header = packets.ReadHeader(packets.ActiveHeader!.Value);
        Assert.Equal(failureMessage is null ? (byte)38 : (byte)0, header.Command);
        Assert.Equal(failureMessage is null ? (byte)14 : (byte)10, header.Sequence);
        Assert.Equal(failureMessage is null ? (ushort)6 : (ushort)9, header.Action);
        Assert.Equal(failureMessage is null ? (ushort)96 : (ushort)0, header.Effect);
        Assert.Equal(failureMessage is null ? 0x495050u : 0x47EBD0u, header.Data!.ProducerAddress);
        Assert.Equal(failureMessage is null ? dance.Name : binding.Name, header.Data.FormattedText);
        if (failureMessage is not null)
        {
            Assert.Equal(0, header.ReadContactCount());
        }
        if (cancel)
        {
            Assert.Throws<InvalidOperationException>(battle.InstantDefeat);
            Assert.Equal(admittedGil, battle.Capture().NativeGil);
            return;
        }

        restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 1500 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        if (failureMessage is int message)
        {
            Assert.Equal(gil, battle.Capture().NativeGil);
            Assert.Equal(assets.ReadNativeGlobalBattleMessages()[message], Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
            Assert.DoesNotContain(battle.Events, entry => entry.Kind == "GuardianForceHealing");
            Assert.Equal(new ushort[] { 500, 960, 500 }, battle.GuardianForces.Select(gf => gf.HitPoints));
        }
        else
        {
            Assert.Equal(dream ? new NativeBattleGil(7777, 0) : new NativeBattleGil(0, 7777), battle.Capture().NativeGil);
            Assert.Equal(assets.ReadNativeGlobalBattleMessages()[54], Assert.Single(battle.Events, entry => entry.Kind == "NativeText").Message);
            Assert.Equal(new[] { 100, 40 }, battle.Events.Where(entry => entry.Kind == "GuardianForceHealing").Select(entry => entry.Amount));
            Assert.Equal(new ushort[] { 600, 1000, 500 }, battle.GuardianForces.Select(gf => gf.HitPoints));
            if (expanded)
            {
                Assert.Equal(roster.Where(member => member.IsPlayer && member.Id != "ko").Select(member => member.Id), battle.Events.Where(entry => entry.Kind == "EffectContact").Select(entry => entry.TargetId));
            }
        }
    }

    [Theory]
    [InlineData(25, 500, 0x7E, 500)]
    [InlineData(26, 100, 0, 1000)]
    [InlineData(27, 0, 1, 1000)]
    public void InstalledTreatmentRecoverAndReviveApplyTheirActualCurativeEffects(byte command, int hp, ushort status, int expectedHp)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleSession battle = StartInstalled(game, assets, Create(assets, game, command, hp, status));
        QueueAndHit(battle, "ally", command, assets.ReadNativeCommand(command).ActionId);

        BattleCombatant ally = battle.Combatants.Single(actor => actor.Id == "ally");
        Assert.Equal(expectedHp, ally.CurrentHp);
        Assert.Equal(0, ally.PersistentStatus & 0x7F);
        Assert.Equal((ushort)0, ally.NativeDeathCount);
    }

    [Theory]
    [InlineData(23, "actor", 1000, 0)]
    [InlineData(24, "actor", 1000, 0)]
    [InlineData(25, "ally-3", 500, 0x7E)]
    [InlineData(26, "ally-3", 100, 0)]
    [InlineData(27, "ally-3", 0, 1)]
    [InlineData(30, "enemy-5", 1000, 0)]
    [InlineData(31, "enemy-5", 1000, 0)]
    [InlineData(32, "enemy-5", 1000, 0)]
    public void ExpandedEquippedCommandsPreserveEffectsAndTheirLogicalRecipients(byte command, string targetId, int allyHp, ushort allyStatus)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition original = Create(assets, game, command, allyHp, allyStatus);
        BattleCombatantDefinition caster = original.Combatants[0] with { CurrentHp = command == 32 ? 500 : 1000, NativeCommands = [.. original.Combatants[0].NativeCommands, assets.ReadNativeCommand(29)] };
        BattleCombatantDefinition ally = original.Combatants[1] with { Id = "ally-3", ModelId = 3 };
        BattleCombatantDefinition enemy = original.Combatants[2];
        if (command == 31)
        {
            const int model = 46;
            const byte level = 100;
            enemy = enemy with { ModelId = model, Level = level, NativeAi = assets.ReadEnemyAi(model, level) with { Scripts = [[0], [0], [0], [0], [0]] } };
        }
        BattleCombatantDefinition[] enemies = Enumerable.Range(0, 6).Select(index => enemy with { Id = $"enemy-{index}" }).ToArray();
        BattleSession battle = StartInstalled(game, assets, original with
        {
            Combatants = [caster, ally with { Id = "ally-1", ModelId = 1, CurrentHp = 1000, NativeStatus0 = 0 }, ally with { Id = "ally-2", ModelId = 2, CurrentHp = 1000, NativeStatus0 = 0 }, ally, .. enemies]
        });

        BattleActionDefinition action = Assert.Single(battle.GetNativePlayerActionChoices(caster.Id, limits: false));
        Assert.Equal((command << 16) | assets.ReadNativeCommand(command).ActionId, action.Id);
        Assert.Empty(battle.GetNativePlayerActionChoices(caster.Id, limits: false, command: 29));
        Assert.Throws<NotSupportedException>(() => battle.QueueNativePlayerCommand(caster.Id, enemies[^1].Id, 29, assets.ReadNativeCommand(29).ActionId));
        battle.QueueAction(caster.Id, targetId, BattleAbility.NativeCommand, action.Id);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions, queuedAction => queuedAction.ActorId == caster.Id);
        Assert.Equal(targetId, queued.TargetId);
        Assert.Null(queued.TargetRequest.OriginalProjection);
        Assert.Equal(command, queued.NativeQueuedCommand);
        BattleSession restored = battle.ForkForContinuation();
        for (int frame = 0; frame < 1500 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); frame++)
        {
            battle.Tick();
            restored.Tick();
        }
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
        BattleEvent primary = Assert.Single(battle.Events, entry => entry.Kind == "EffectContact" && entry.ActorId == caster.Id && entry.TargetId == targetId && entry.Message == action.NativeAction!.Name);
        Assert.Contains(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == caster.Id && entry.TargetId == targetId && entry.Frame >= primary.Frame);
        BattleCombatant recipient = battle.Combatants.Single(actor => actor.Id == targetId);
        BattleCombatantSnapshot saved = battle.Capture().Combatants.Single(actor => actor.Id == targetId);
        switch (command)
        {
            case 23:
                Assert.Equal(0x80000u, saved.NativeStatus!.Battle & 0x80000);
                break;
            case 24:
                Assert.Equal(0x22u, saved.NativeStatus!.Battle & 0x22);
                Assert.Equal(0x20, saved.NativeStatus.Saved & 0x20);
                break;
            case 25:
                Assert.Equal(500, recipient.CurrentHp);
                Assert.Equal(0, recipient.PersistentStatus & 0x7F);
                break;
            case 26:
            case 27:
                Assert.Equal(1000, recipient.CurrentHp);
                Assert.True(recipient.IsAlive);
                break;
            case 30:
                Assert.Equal(0x400u, saved.NativeStatus!.Battle & 0x400);
                break;
            case 31:
                Assert.Equal(5000, recipient.MaximumHp - recipient.CurrentHp);
                BattleCombatant sacrificed = battle.Combatants.Single(actor => actor.Id == caster.Id);
                Assert.False(sacrificed.IsActive);
                Assert.Equal(0, sacrificed.CurrentHp);
                Assert.Equal((ushort)1, sacrificed.PersistentStatus);
                Assert.Equal((ushort)1, sacrificed.NativeDeathCount);
                BattleSession completed = battle.ForkForContinuation();
                completed.Tick();
                Assert.Equal((ushort)1, completed.Combatants.Single(actor => actor.Id == caster.Id).NativeDeathCount);
                break;
            case 32:
                Assert.True(recipient.CurrentHp < recipient.MaximumHp);
                Assert.True(battle.Combatants.Single(actor => actor.Id == caster.Id).CurrentHp > 500);
                Assert.Single(battle.Events, entry => entry.Kind == "SecondaryEffectContact" && entry.TargetId == caster.Id);
                break;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExpandedInstalledCardCommitsAtContactAndRestoresWithoutReplay(bool succeeds)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition original = Create(assets, game, 29);
        BattleNativeEnemySpecial special = assets.ReadNativeEnemySpecial(4);
        Assert.InRange(special.CommonCard, (byte)0, (byte)109);
        BattleCombatantDefinition caster = original.Combatants[0];
        BattleCombatantDefinition ally = original.Combatants[1];
        BattleCombatantDefinition enemy = original.Combatants[2] with { ModelId = 4, MaximumHp = 1000, CurrentHp = succeeds ? 1 : 1000, NativeSpecial = special };
        NativeCardInventory cards = NativeCardInventory.CreateNewGame();
        BattleSession battle = StartInstalled(game, assets, original with
        {
            NativeCards = cards,
            NativeCardNames = Enumerable.Range(0, 110).Select(id => (string?)$"Card {id}").ToArray(),
            InitialRandom = NativeBattleRandomState.ForecastPhase(0),
            Combatants = [caster, ally, ally with { Id = "ally-2", ModelId = 2 }, ally with { Id = "ally-3", ModelId = 3 },
                .. Enumerable.Range(0, 6).Select(index => enemy with { Id = $"enemy-{index}" })]
        });
        BattleActionDefinition action = Assert.Single(battle.GetNativePlayerActionChoices(caster.Id, limits: false));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction(caster.Id, ally.Id, BattleAbility.NativeCommand, action.Id));
        battle.QueueAction(caster.Id, "enemy-5", BattleAbility.NativeCommand, action.Id);
        battle.Tick();
        BattleSnapshot windup = battle.Capture();
        Assert.Null(windup.ActiveAction!.NativeSpecial);
        Assert.Equal(JsonSerializer.Serialize(cards), JsonSerializer.Serialize(windup.NativeCards));
        BattleSession restored = battle.ForkForContinuation();
        for (int tick = 0; tick < 1500 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); tick++)
        {
            battle.Tick();
            restored.Tick();
        }
        BattleCombatant target = battle.Combatants.Single(actor => actor.Id == "enemy-5");
        Assert.Equal(succeeds, target.IsEjected);
        Assert.Equal(!succeeds, target.IsAlive);
        Assert.Equal(succeeds ? Math.Max(0, cards.AvailableCount(special.CommonCard)) + 1 : cards.AvailableCount(special.CommonCard), battle.Capture().NativeCards!.AvailableCount(special.CommonCard));
        Assert.Single(battle.Events, item => item.Kind == "ActionComplete");
        Assert.Single(battle.Events, item => item.Kind == "EffectContact" && item.TargetId == target.Id);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    [Fact]
    public void ExpandedInstalledDevourUsesTheAllocatedBandAndOriginalGrowthEffect()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition original = Create(assets, game, 7);
        const int enemyModel = 46;
        const int enemyLevel = 32;
        NativeBattleAiDefinition program = assets.ReadEnemyAi(enemyModel, enemyLevel);
        BattleNativeEnemySpecial special = assets.ReadNativeEnemySpecial(enemyModel);
        int effectIndex = special.DevourEffects[program.LevelBand];
        BattleNativeDevourEffect[] effects = assets.ReadNativeDevourEffects();
        BattleNativeDevourEffect effect = effects[effectIndex];
        Assert.Equal(30, effect.Effect);
        Assert.NotEqual(0, effect.StatFlags);

        BattleNativeCharacterGrowth growth = new(0, [0, 0, 0, 0, 0, 0]);
        BattleCombatantDefinition caster = original.Combatants[0] with { NativeGrowth = growth };
        BattleCombatantDefinition ally = original.Combatants[1];
        BattleCombatantDefinition enemy = original.Combatants[2] with
        {
            ModelId = enemyModel, Level = enemyLevel, MaximumHp = 1000, CurrentHp = 1, NativeSpecial = special, NativeAi = program
        };
        BattleSession battle = StartInstalled(game, assets, original with
        {
            NativeDevourEffects = effects,
            InitialRandom = NativeBattleRandomState.ForecastPhase(0),
            Combatants = [caster, ally, ally with { Id = "ally-2", ModelId = 2 }, ally with { Id = "ally-3", ModelId = 3 },
                .. Enumerable.Range(0, 6).Select(index => enemy with { Id = $"enemy-{index}" })]
        });
        BattleActionDefinition action = Assert.Single(battle.GetNativePlayerActionChoices(caster.Id, limits: false));
        battle.QueueAction(caster.Id, "enemy-5", BattleAbility.NativeCommand, action.Id);
        battle.Tick();
        BattleSession restored = battle.ForkForContinuation();
        for (int tick = 0; tick < 1500 && !(battle.ActiveAction is null && battle.QueuedActions.Count == 0); tick++)
        {
            battle.Tick();
            restored.Tick();
        }
        BattleCombatant target = battle.Combatants.Single(actor => actor.Id == "enemy-5");
        Assert.True(target.IsEjected);
        BattleNativeCharacterGrowth after = battle.Combatants.Single(actor => actor.Id == caster.Id).NativeGrowth!;
        Assert.Equal(effect.HitPointBonus, after.HitPointBonus);
        Assert.Equal(Enumerable.Range(0, 6).Select(index => (byte)((effect.StatFlags >> index) & 1)), after.StatBonuses);
        Assert.Single(battle.Events, entry => entry.Kind == "NativeText" && entry.Message == effect.Description);
        Assert.Equal(JsonSerializer.Serialize(battle.Capture()), JsonSerializer.Serialize(restored.Capture()));
    }

    private static void QueueAndHit(BattleSession battle, string target, byte command, ushort id, Func<BattleEvent, bool>? until = null)
    {
        battle.QueueNativePlayerCommand("actor", target, command, id);
        for (int frame = 0; frame < 1500 && (battle.ActiveAction is not null || battle.QueuedActions.Count != 0); frame++)
        {
            battle.Tick();
            if (until is not null && battle.Events.Any(until))
            {
                return;
            }
        }
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        Assert.Null(until);
    }

    internal static BattleSession StartInstalled(GameAssets game, BattleAssets assets, BattleDefinition authored)
    {
        int party = authored.Combatants.Count(actor => actor.IsPlayer);
        int enemies = authored.Combatants.Length - party;
        int originalEnemies = Math.Min(4, enemies);
        var (entry, selected, originalGraphics) = ExpandedBattlePresentationProcessEntryTests.CreateDefinitions(game, assets, party, enemies, originalEnemies, expanded: enemies > 4 || party > 3);
        BattleCombatantDefinition[] actors = authored.Combatants.Select((actor, index) =>
        {
            BattleCombatantDefinition placed = entry.Combatants[index];
            int level = actor.Level;
            int maximumHp = actor.MaximumHp;
            int hp = actor.CurrentHp;
            NativeBattleEnemyTemplate? template = actor.NativeTemplate;
            if (!actor.IsPlayer && entry.UsesOriginalEnemySlots)
            {
                level = level < 1 ? 100 : level;
                template ??= assets.ReadEnemyTemplate(actor.ModelId, checked((byte)level)) with { NativeDrawTables = null };
                maximumHp = template.Levels[level].MaximumHp;
                hp = actor.CurrentHp == actor.MaximumHp ? maximumHp : Math.Min(actor.CurrentHp, maximumHp);
            }
            return actor with
            {
                Level = level,
                MaximumHp = maximumHp,
                CurrentHp = hp,
                NativeTemplate = template,
                SceneSlot = placed.SceneSlot,
                WeaponId = actor.IsPlayer ? actor.WeaponId ?? assets.WeaponDefinitions.First(weapon => weapon.CharacterId == actor.ModelId).Id : null,
                NativeDeathCount = actor.IsPlayer ? actor.NativeDeathCount ?? 0 : null,
                Information246 = actor.IsPlayer ? null : assets.ReadEnemyNativeInformation246(actor.ModelId),
                Information254 = actor.IsPlayer ? null : assets.ReadEnemyNativeEntryFlags(actor.ModelId)
            };
        }).ToArray();
        Dictionary<int, NativeBattleGraphicsResource> enemyResources = [];
        ImmutableArray<NativeBattleGraphicsBinding> bindings = actors.Select((actor, index) =>
        {
            NativeBattleGraphicsBinding existing = originalGraphics.Bindings.Single(binding => binding.ActorId == entry.Combatants[index].Id);
            NativeBattleGraphicsResource resource = actor.IsPlayer ? assets.ReadNativeGraphicsResource(actor)
                : enemyResources.TryGetValue(actor.ModelId, out NativeBattleGraphicsResource? cached) ? cached
                : enemyResources[actor.ModelId] = assets.ReadEnemyNativeGraphicsResource(actor.ModelId);
            return new NativeBattleGraphicsBinding(actor.Id, checked((byte)(actor.IsPlayer ? actor.ModelId : actor.ModelId + 16)), resource) { InitialPosition = existing.InitialPosition };
        }).ToImmutableArray();
        NativeBattleGraphicsDefinition graphics = originalGraphics with { Bindings = bindings, InitialLoadOrder = [.. actors.Where(actor => !actor.IsPlayer).Select(actor => actor.Id), .. actors.Where(actor => actor.IsPlayer).Select(actor => actor.Id)], LimitPresentations = [] };
        BattleDefinition logical = authored with
        {
            Combatants = actors,
            EncounterId = entry.EncounterId,
            StageId = entry.StageId,
            UsesOriginalEnemySlots = entry.UsesOriginalEnemySlots,
            AddedEnemySources = entry.AddedEnemySources,
            NativeFlags = entry.NativeFlags,
            NativeEntry = entry.NativeEntry,
            NativeGlobalRandom = entry.NativeGlobalRandom,
            NativeCrtRandom = entry.NativeCrtRandom,
            NativeBattleSpeed = entry.NativeBattleSpeed,
            NativeSavedOptions = entry.NativeSavedOptions,
            NativeStageCameraBank = entry.NativeStageCameraBank,
            NativeStageCameraSelectors = entry.NativeStageCameraSelectors,
            NativeStageCameraControl = entry.NativeStageCameraControl,
            NativeClockRules = entry.NativeClockRules,
            NativeMusicProcess = entry.NativeMusicProcess,
            NativeGlobalSoundProcess = entry.NativeGlobalSoundProcess,
            NativeVibrationProcess = entry.NativeVibrationProcess ?? NativeVibrationProcessState.FromColdProcess(),
            NativeCommandSequences = selected.NativeCommandSequences,
            PersistentAiVariables = entry.PersistentAiVariables
        };
        BattleSession battle = new(logical, BattleAtbMode.TurnBased);
        battle.AttachNativeEffectResourceResolver(effect => game.ReadNativeEffectCatalogForEffects([effect])[effect - 1]);
        selected = selected with
        {
            NativeActionCameraRules = game.ReadNativeActionCameraRules(),
            NativeMessageSpeed = authored.NativeMessageSpeed,
            NativeEffectMeshes = game.ReadNativeEffectMeshes(),
            NativeDefensiveResources = game.ReadNativeBattleDefensiveResources(),
            NativeCommonEffectTexture = game.ReadNativeCommonEffectTexture(),
            NativeEffectCatalog = game.ReadNativeEffectCatalog()
        };
        battle.AttachPresentation(new(selected, graphics, game.ReadNativeCinematicModelOperands));
        for (int tick = 0; tick < 600 && !battle.NativeEntryReady; tick++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        return battle;
    }

    private static BattleDefinition Create(BattleAssets assets, GameAssets game, byte command, int allyHp = 1000, ushort allyStatus = 0)
    {
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        return new BattleDefinition
        {
            NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeFieldBattleRules = 0,
            NativeActions = assets.NativeActions.ToArray(),
            NativeStatusRules = assets.ReadNativeStatusRules(0),
            NativeGlobalMessages = assets.ReadNativeGlobalBattleMessages(),
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeMessageSpeed = 1,
            Combatants =
            [
                new() { Id = "actor", Name = "Squall", ModelId = 0, WeaponId = vitals.Records[0].Weapon, IsPlayer = true, MaximumHp = 1000, CurrentHp = 1000, Speed = 1, Magic = 20, InitialAtb = BattleSession.AtbMaximum, NativeDeathCount = 0, NativeCommands = ImmutableArray.Create(assets.ReadNativeCommand(command)), NativeAttack = assets.ReadPlayerNativeAttackData(vitals, 0), NativeStatusResistances = new byte[40] },
                new() { Id = "ally", Name = "Ally", ModelId = 1, IsPlayer = true, MaximumHp = 1000, CurrentHp = allyHp, NativeStatus0 = allyStatus, Speed = 1, NativeDeathCount = 0, NativeStatusResistances = new byte[40] },
                new() { Id = "enemy", Name = "Enemy", ModelId = 1, MaximumHp = 1000000, CurrentHp = 1000000, Speed = 1, NativeStatusResistances = new byte[40] }
            ]
        };
    }
}
