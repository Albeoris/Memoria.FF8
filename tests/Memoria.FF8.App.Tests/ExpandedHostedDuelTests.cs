using System.Reflection;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class ExpandedHostedDuelTests
{
    private const string ZellId = "party-1";
    private const int CallbackBudget = 1600;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Installed_Duel_keeps_one_attached_event_across_moves_and_closing(bool timeout)
    {
        RunInstalledScenario(world => RunDuel(world, timeout));
    }

    [Fact]
    public void Flagged_ordinary_Duel_move_keeps_its_target_and_closes_after_the_hit()
    {
        RunInstalledScenario(world => RunDuel(world, timeout: false, ordinaryFinisher: true), ordinaryFinisher: true);
    }

    [Fact]
    public void Initial_Duel_resource_preflight_failure_preserves_the_fifo_and_live_battle()
    {
        RunInstalledScenario(VerifyRejectedOpening);
    }

    [Fact]
    public void Installed_Duel_queues_with_a_vitality_ignoring_finisher()
    {
        string directory = TestResources.GameDirectory;
        GameState state = GameSession.Load(TestResources.FixturePath("App.Tests.ExpandedHostedDuelTests.1"));
        string output = TestResources.ArtifactFile("duel-admission");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods));
        GameSession session = new(state);
        using GameWorld world = new(session, directory, resources: resources.Resources, modelOverrides: resources, applyEncounterMods: resources.ApplyEncounterMods);
        BattleNativeAction finisher = Assert.Single(world.BattleResources.NativeActions, action => action is { Command: 239, ActionId: 8 });
        Assert.True(finisher.UsesPhysicalDamageFormula);
        Assert.Equal((byte)36, finisher.AttackType);
        Assert.Equal((byte)0x50, finisher.TargetFlags);

        world.EnsureField();
        string program = world.Events.Capture().GetProperty("ProgramHash").GetString()!;
        RandomEncounterSessionState encounters = state.RandomEncounters!;
        session.SetRandomEncounters(encounters with { Pending = new(SceneKind.Field, state.FieldId, world.Events.Frame, 140, program) });
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattleCombatant zell = Assert.Single(battle.Combatants, actor => actor.Id == ZellId);
        BattleCombatant target = Assert.Single(battle.Combatants, IsAvailableEnemy);
        Assert.Equal(23, target.ModelId);
        zell.Atb = BattleSession.AtbMaximum;
        zell.CurrentHp = 1;
        zell.NativeStatus1 |= 1u << ((int)NativeStatusId.Aura - 16);
        Assert.NotEqual((byte)0, battle.RefreshNativeLimit(ZellId));

        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: ZellId, TargetId: target.Id, Ability: BattleAbility.LimitBreak, ActionId: 11 << 16));

        BattleAttackCommand queued = Assert.Single(battle.QueuedActions, command => command.ActorId == ZellId);
        Assert.NotNull(queued.NativeDuel);
        Assert.Equal(target.Id, queued.TargetId);
    }

    private static void RunInstalledScenario(Action<GameWorld> run, bool ordinaryFinisher = false)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameSession session = new(ExpandedBattleEffectMatrixTests.PrepareField(directory, assets.ReadColdProcessNativeBattleMemory()) with { GlobalRandom = new(917) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        if (ordinaryFinisher)
        {
            GameplayTuning tuning = session.State.GameplayPreferences.Tuning with { HonorDuelFinisherFlag = true, DisablePauseDuringDuel = true };
            session.ConfigureGameplayTuning(tuning, tuning);
        }
        GameWorld world = new(session, directory, sharedAssets: assets, applyEncounterMods: ordinaryFinisher ? (definition, _) => definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.Id == ZellId ? actor with
            {
                NativeLimit = actor.NativeLimit is { Command: 11 } limit ? WithEmptyRows(limit) : actor.NativeLimit,
                NativeLimitFamilies = actor.NativeLimitFamilies?.Select(family => family.Definition.Command == 11 ? family with { Definition = WithEmptyRows(family.Definition) } : family).ToArray()
            } : actor).ToArray(),
            NativeActions = definition.NativeActions.Select(action => action is { Command: 241, ActionId: < 6 }
                ? action with { RawRecord = action.RawRecord.SetItem(17, (byte)(action.RawRecord[17] | 1)) }
                : action).ToArray()
        } : null);
        try
        {
            ExpandedBattleInstalledEntry.Prepare(world, session, current =>
            {
                NativeCharacterVitals vitals = (current.State.CharacterVitals! with { CombatParty = [0, 2, 3] }).WithGuestBattleRecords().Rest();
                NativeCharacterVital[] records = vitals.Records.ToArray();
                foreach (int ally in new[] { 0, 2, 3 })
                {
                    records[ally] = records[ally] with { MemberFlags = (ushort)(records[ally].MemberFlags | 1), HitPoints = new(0, 0), Status = 1 };
                }
                records[1] = records[1] with { MemberFlags = (ushort)(records[1].MemberFlags | 1), HitPoints = new(1, 1), Status = 0 };
                current.SetCharacterVitals((vitals with { Records = records }).WithBattleParty([0, 2, 3, 1], 4));
            });
            run(world);
        }
        catch (Exception failure)
        {
            try
            {
                world.Dispose();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(failure, cleanup);
            }
            throw;
        }
        world.Dispose();

        static BattleNativeLimitDefinition WithEmptyRows(BattleNativeLimitDefinition source)
        {
            var moves = source.DuelMoveSets.ToBuilder();
            for (int row = 3; row < moves.Count; row += 4)
            {
                moves[row] = NativeBattleDuelRules.EmptySuccessor;
            }
            return source with { DuelMoveSets = moves.ToImmutable() };
        }
    }

    private static void VerifyRejectedOpening(GameWorld world)
    {
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        for (int frame = 0; frame < CallbackBudget && (battle.QueuedActions.Count != 0 || battle.ActiveAction is not null || process.ActiveActionToken is not null); frame++)
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
        }
        Assert.Empty(battle.QueuedActions);
        Assert.Null(battle.ActiveAction);
        Assert.Null(process.ActiveActionToken);
        BattleCombatant zell = Assert.Single(battle.Combatants, actor => actor.Id == ZellId);
        BattleCombatant target = battle.Combatants.Where(IsAvailableEnemy).MaxBy(actor => actor.CurrentHp)!;
        zell.Atb = BattleSession.AtbMaximum;
        Assert.NotEqual((byte)0, battle.RefreshNativeLimit(ZellId));
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: ZellId, TargetId: target.Id, Ability: BattleAbility.LimitBreak, ActionId: 11 << 16));
        BattleAttackCommand head = Assert.Single(battle.QueuedActions);
        Assert.NotNull(head.NativeDuel);
        Assert.True(zell.IsBusy);
        Assert.Equal(0, zell.Atb);
        int[] hp = battle.Combatants.Select(actor => actor.CurrentHp).ToArray();
        BattleSnapshot before = battle.Capture();
        NativeBattleActionPacketsState packets = process.ActionPackets;
        NativeBattleDescriptorState descriptors = process.Graphics.Descriptors;
        const string reason = "Injected failure while reading the original Duel opening resource.";
        List<ushort> requests = [];
        battle.AttachNativeEffectResourceResolver(effect =>
        {
            requests.Add(effect);
            throw new InvalidDataException(reason);
        });

        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => world.ApplyBattleInput(new(BattleInputKind.Tick)));

        Assert.Equal(reason, failure.Message);
        Assert.Equal((ushort)274, Assert.Single(requests));
        Assert.Same(head, Assert.Single(battle.QueuedActions));
        Assert.True(zell.IsBusy);
        Assert.Equal(0, zell.Atb);
        Assert.Null(battle.GetNativeDuel(ZellId));
        Assert.Null(battle.ActiveAction);
        Assert.Equal(hp, battle.Combatants.Select(actor => actor.CurrentHp));
        Assert.Equal(before.Random, battle.Capture().Random);
        Assert.Same(process, battle.Presentation);
        Assert.Null(process.ActiveActionToken);
        Assert.Same(packets, process.ActionPackets);
        Assert.Same(descriptors, process.Graphics.Descriptors);
    }

    private static void RunDuel(GameWorld world, bool timeout, bool ordinaryFinisher = false)
    {
        BattleSession battle = ExpandedBattleInstalledEntry.Start(world);
        BattlePresentationProcess process = Assert.IsType<BattlePresentationProcess>(battle.Presentation);
        BattleCombatant zell = Assert.Single(battle.Combatants, actor => actor.Id == ZellId);
        BattleModelOwner owner = battle.ReadPresentationModelOwner(ZellId);
        Assert.False(process.ActionPackets.ModelAliases.TryEncodeExact(owner, out _));
        Assert.Equal(4, battle.Combatants.Count(actor => actor.IsPlayer));
        int originalEnemies = world.BattleResources.LoadEncounter(ExpandedBattleInstalledEntry.Formation).Slots.Count(placement => placement.Enabled);
        int addedEnemies = new GameplayPreferences { AdditionalEnemies = 4 }.GetEffectiveAdditionalEnemies(4);
        Assert.Equal(originalEnemies + addedEnemies, battle.Combatants.Count(actor => !actor.IsPlayer && actor.IsActive));
        BattleCombatant target = battle.Combatants.Where(IsAvailableEnemy).MaxBy(actor => actor.CurrentHp)!;
        zell.Atb = BattleSession.AtbMaximum;
        Assert.NotEqual((byte)0, battle.RefreshNativeLimit(ZellId));
        zell.CurrentHp = zell.MaximumHp;
        zell.NativeStatus0 |= 2;
        int start = battle.Events.Count;
        List<(long Token, byte Command, ushort Action)> headers = [];
        List<NativeBattlePresentationReceipt> receipts = [];
        Assert.True(battle.CanTogglePause(paused: false));
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: ZellId, TargetId: target.Id, Ability: BattleAbility.LimitBreak, ActionId: 11 << 16));
        AdvanceUntil(() => ReadyForChoice() && headers.Any(header => header.Command == 241));
        Assert.Equal(ordinaryFinisher, battle.ReadDefinition().Tuning.DisablePauseDuringDuel);
        Assert.Equal(0x4AF840u, process.Graphics.UiServices?.Windows?.Rows[6].Update0);
        Assert.Equal(!ordinaryFinisher, battle.CanTogglePause(paused: false));
        Assert.True(battle.CanTogglePause(paused: true));
        Assert.Equal((byte)11, headers[0].Command);
        Assert.Equal((ushort)65531, headers[0].Action);
        Assert.Single(receipts.OfType<NativeBattleDuelReadinessReached>(), receipt => receipt.Callback == 0x48E5A0);
        BattleActionPresentation mirror = Assert.IsType<BattleActionPresentation>(battle.ActiveAction);
        Assert.Equal((byte?)11, mirror.NativeQueuedCommand);
        AssertNoAftercare();

        if (ordinaryFinisher)
        {
            AdvanceUntil(() => process.ActiveActionToken is null);
            IReadOnlyList<BattleNativeDuelChoice> choices = battle.GetNativeDuelChoices(ZellId);
            Assert.Equal(2, choices.Count);
            BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { });
            Assert.Equal(choices.Where(choice => choice.Learned).Select(choice => choice.MoveSetId), hud.NativeDuelChoices.Select(choice => choice.MoveSetId));
            BattleNativeDuelChoice move = choices.First(choice => choice.Finisher && choice.ActionId < 6);
            int priorHeaders = headers.Count;
            PostChoice(move);
            BattleNativeDuelState pendingClose = Assert.IsType<BattleNativeDuelState>(battle.GetNativeDuel(ZellId));
            Assert.Equal((byte)255, pendingClose.Selection1D28DEF);
            Assert.Equal(target.Id, ReadDuelTarget(pendingClose).ActorId);
            BattleSession cold = battle.ForkForContinuation();
            BattleNativeDuelState restoredClose = Assert.IsType<BattleNativeDuelState>(cold.GetNativeDuel(ZellId));
            Assert.Equal(pendingClose.Selection1D28DEF, restoredClose.Selection1D28DEF);
            Assert.Equal(ReadDuelTarget(pendingClose), ReadDuelTarget(restoredClose));

            AdvanceUntil(() => battle.GetNativeDuel(ZellId) is null && battle.ActiveAction is null && process.ActiveActionToken is null);
            for (int callback = 0; callback < CallbackBudget && cold.GetNativeDuel(ZellId) is not null; callback++)
            {
                cold.Tick();
            }
            Assert.Null(cold.GetNativeDuel(ZellId));
            Assert.Null(cold.ActiveAction);
            Assert.Equal(target.CurrentHp, cold.Combatants.Single(actor => actor.Id == target.Id).CurrentHp);
            Assert.Equal(new (byte Command, ushort Action)[] { (241, move.ActionId), (241, 65532) }, headers.Skip(priorHeaders).Where(header => header.Command is 239 or 241).Select(header => (header.Command, header.Action)));
            Assert.DoesNotContain(receipts.OfType<NativeBattleDuelReadinessReached>(), receipt => receipt.Callback == 0x48E5E0);
            Assert.True(battle.CanTogglePause(paused: false));
        }

        else if (timeout)
        {
            AdvanceUntil(() => battle.GetNativeDuel(ZellId)?.Phase == BattleNativeDuelPhase.Finisher);
        }
        else
        {
            BattleNativeDuelChoice move = battle.GetNativeDuelChoices(ZellId).First(choice => !choice.Finisher);
            // The widget may answer after 104 retired on an earlier frame.
            AdvanceUntil(() => process.ActiveActionToken is null);
            PostChoice(move);
            AdvanceUntil(ReadyForChoice);
            Assert.Same(mirror, battle.ActiveAction);
            Assert.Contains(receipts.OfType<NativeBattleDuelReadinessReached>(), receipt => receipt.Callback == 0x48E5E0);
            AssertNoAftercare();
            BattleNativeDuelChoice[] route = FindGroupFinisher(battle.ReadDefinition(), zell.NativeLimit!, battle.GetNativeDuel(ZellId)!.MoveSetId);
            foreach (BattleNativeDuelChoice choice in route)
            {
                PostChoice(choice);
                if (!choice.Finisher)
                {
                    AdvanceUntil(ReadyForChoice);
                    Assert.Same(mirror, battle.ActiveAction);
                    AssertNoAftercare();
                }
            }
        }

        AdvanceUntil(() => battle.GetNativeDuel(ZellId) is null && battle.ActiveAction is null && process.ActiveActionToken is null);
        Assert.Contains(headers, header => header.Command == 241 && header.Action == (timeout || ordinaryFinisher ? 65532 : 65530));
        Assert.Equal(!timeout && !ordinaryFinisher, headers.Any(header => header.Command == 239));
        NativeBattleDuelSelectionReached[] selections = receipts.OfType<NativeBattleDuelSelectionReached>().ToArray();
        Assert.NotEmpty(selections);
        Assert.Equal(selections.Length, selections.Select(receipt => receipt.Frame.Poll).Distinct().Count());
        Assert.Single(receipts.OfType<NativeBattlePresentationCompletionRequested>(), receipt => receipt.Callback == 0x47DE70 && receipt.ActorId == ZellId);
        Assert.Single(battle.Events.Skip(start), entry => entry is { Kind: "ActionComplete", ActorId: ZellId });
        Assert.Single(battle.Events.Skip(start), entry => entry is { Kind: "EffectDamage", TargetId: ZellId } && entry.Message.Contains("Poison", StringComparison.OrdinalIgnoreCase));
        Assert.False(zell.IsBusy);
        BattleCombatant survivor = battle.Combatants.First(IsAvailableEnemy);
        zell.Atb = BattleSession.AtbMaximum;
        int attack = battle.Events.Count;
        world.ApplyBattleInput(new(BattleInputKind.Attack, ActorId: ZellId, TargetId: survivor.Id));
        AdvanceUntil(() => battle.Events.Skip(attack).Any(entry => entry is { Kind: "ActionComplete", ActorId: ZellId }));

        bool ReadyForChoice() => battle.GetNativeDuel(ZellId) is { Phase: BattleNativeDuelPhase.Ready, Selection1D28DEF: 254, WidgetPhase: 4 };

        static BattleEnemyActorReference ReadDuelTarget(BattleNativeDuelState state)
        {
            return Assert.IsType<BattleEnemyActorReference>(Assert.Single(Assert.IsType<BattleTargetSelection.Explicit>(state.TargetRequest.Selection).Actors));
        }

        void PostChoice(BattleNativeDuelChoice choice)
        {
            Assert.Contains(battle.GetNativeDuelChoices(ZellId), current => current.MoveSetId == choice.MoveSetId);
            int previous = receipts.Count;
            foreach (ushort button in choice.Buttons)
            {
                battle.SubmitNativeDuelInput(button);
                AdvanceOne();
                battle.SubmitNativeDuelInput(0);
            }
            AdvanceUntil(() => receipts.Skip(previous).OfType<NativeBattleDuelSelectionReached>().Any());
            Assert.Equal(choice.MoveSetId, Assert.Single(receipts.Skip(previous).OfType<NativeBattleDuelSelectionReached>()).Frame.Widget.Selection1D28DEF);
            Assert.DoesNotContain(battle.QueuedActions, command => command.ActorId == ZellId);
        }

        void AssertNoAftercare()
        {
            Assert.DoesNotContain(receipts.OfType<NativeBattlePresentationCompletionRequested>(), receipt => receipt.ActorId == ZellId);
            Assert.DoesNotContain(battle.Events.Skip(start), entry => entry is { Kind: "ActionComplete", ActorId: ZellId });
        }

        void AdvanceOne()
        {
            world.ApplyBattleInput(new(BattleInputKind.Tick));
            Assert.Same(process, battle.Presentation);
            if (process.LastStepActionToken is long token && headers.All(header => header.Token != token) &&
                process.Graphics is { ActionGraphics: { Header: { } reference } action } graphics && action.ResolveActor(graphics) == owner)
            {
                NativeBattleActionHeaderSlot header = process.ActionPackets.ReadHeader(reference);
                headers.Add((token, header.Command, header.Action));
            }
            if (process.LastFrameServices is { } frame)
            {
                receipts.AddRange(frame.ReadOrderedReceipts());
            }
        }

        void AdvanceUntil(Func<bool> expected)
        {
            for (int callback = 0; callback < CallbackBudget && !expected(); callback++)
            {
                AdvanceOne();
            }
            if (!expected())
            {
                NativeBattleGraphicsState graphics = process.Graphics;
                NativeBattleGraphicsModel model = graphics.ActorModels.Get(owner);
                string queue = string.Join(", ", graphics.Descriptors.Queue.Select(slot => $"{graphics.Descriptors.Packets[slot].Command}/{graphics.Descriptors.Packets[slot].PriorityState:X2}"));
                string effect = graphics.OriginalEffect is { } current ? $"{current.Binding.Effect}/{current.ReturnedDescriptor:X}" : "none";
                Assert.Fail($"Duel did not reach the expected boundary. Widget={battle.GetNativeDuel(ZellId)?.Phase}; token={process.ActiveActionToken}; descriptor queue={queue}; callback={graphics.ActionGraphics?.Callback:X}; effect={effect}; module tasks={graphics.ModuleEffects.PublishedCount}; caster flags={model.Flags0:X}/{model.ResourceFlags44:X}; sequence={model.Sequence}, frame={model.SequenceFrame}, offset={model.SequenceState?.Offset46:X}; headers={string.Join(",", headers)}.");
            }
        }
    }

    private static BattleNativeDuelChoice[] FindGroupFinisher(BattleDefinition battle, BattleNativeLimitDefinition rules, byte initial)
    {
        Queue<(byte Set, BattleNativeDuelChoice[] Choices)> pending = new();
        pending.Enqueue((initial, []));
        HashSet<byte> visited = [];
        while (pending.TryDequeue(out var branch))
        {
            if (!visited.Add(branch.Set))
            {
                continue;
            }
            foreach (BattleNativeDuelChoice choice in NativeBattleDuelRules.Choices(rules, branch.Set, 0, battle.NativeActions))
            {
                if (choice.Finisher)
                {
                    BattleNativeAction native = Assert.Single(battle.NativeActions, action => action.Command == 239 && action.ActionId == choice.ActionId);
                    if ((native.TargetFlags!.Value & 0x30) == 0)
                    {
                        return [.. branch.Choices, choice];
                    }
                }
                else
                {
                    pending.Enqueue((choice.MoveSetId, [.. branch.Choices, choice]));
                }
            }
        }
        throw new InvalidDataException("The installed Duel moves do not reach a group finisher from this input set.");
    }

    private static bool IsAvailableEnemy(BattleCombatant actor) => !actor.IsPlayer && actor.IsActive && actor.IsAlive && !actor.Untargetable && !actor.IsEjected;
}
