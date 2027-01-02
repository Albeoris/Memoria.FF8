using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using System.Reflection;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudCursorMemoryTests
{
    [Theory]
    [InlineData(BattleAbility.Attack)]
    [InlineData(BattleAbility.Magic)]
    [InlineData(BattleAbility.Item)]
    [InlineData(BattleAbility.Draw)]
    [InlineData(BattleAbility.GuardianForce)]
    [Trait("Category", "GameplayRegression")]
    public void PlayerSubmissionDuringDamageCallbackKeepsInternalWorkAndConsumesOneTurn(BattleAbility ability)
    {
        BattleSession battle = Create();
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "second");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", flags)!.Invoke(battle, [actor, 2, null]);
        BattleAttackCommand callback = Assert.Single(battle.QueuedActions);
        Assert.True(battle.CanChoosePlayerCommand(actor.Id));

        battle.QueueAction(actor.Id, "enemy", ability, ability == BattleAbility.Attack ? 0 : 1);

        Assert.Contains(callback, battle.QueuedActions);
        Assert.False(battle.CanChoosePlayerCommand(actor.Id));
        Assert.Throws<InvalidOperationException>(() => battle.QueueAction(actor.Id, "enemy", ability, ability == BattleAbility.Attack ? 0 : 1));
        actor.Atb = BattleSession.AtbMaximum;
        Assert.False(battle.CanChoosePlayerCommand(actor.Id));
    }

    [Theory]
    [InlineData(1, 0u)]
    [InlineData(4, 0u)]
    [InlineData(0x20, 0u)]
    [InlineData(0, 1u)]
    [InlineData(0, 8u)]
    [InlineData(0, 0x4000u)]
    [InlineData(0, 0x10000u)]
    [Trait("Category", "GameplayRegression")]
    public void ActualLostEligibilityStillRelinquishesFocusDuringDamageCallback(ushort saved, uint status)
    {
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle, _ => { });
        hud.SelectParty("second");
        OpenCommand(hud, BattleAbility.Magic);
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "second");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(BattleSession).GetMethod("QueueExpandedAiCallback", flags)!.Invoke(battle, [actor, 2, null]);
        actor.NativeStatus0 = saved;
        actor.NativeStatus1 = status;

        hud.AdvancePresentation(TimeSpan.Zero);

        Assert.False(battle.CanChoosePlayerCommand(actor.Id));
        Assert.Equal("first", hud.SelectedActor?.Id);
        Assert.False(hud.SelectingAction);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void DamageCallbackDoesNotConsumeReadyCommandOwnership(bool targeting)
    {
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle, _ => { });
        hud.SelectParty("second");
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.AdvancePresentation(TimeSpan.Zero);
        OpenCommand(hud, BattleAbility.Magic);
        hud.Navigate(MenuInput.Down);
        if (targeting)
        {
            hud.Choose(1);
        }
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "second");
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(BattleSession).GetMethod("BeginNativeReactionBatch", flags)!.Invoke(battle, null);
        typeof(BattleSession).GetMethod("QueueNativeReaction", flags)!.Invoke(battle, [actor, 2]);
        typeof(BattleSession).GetMethod("FlushExpandedEnemyReactions", flags)!.Invoke(battle, null);
        Assert.Equal((byte)2, Assert.Single(battle.QueuedActions).ExpandedAiCallback!.Stage);
        Assert.Equal(BattleSession.AtbMaximum, actor.Atb);

        hud.AdvancePresentation(TimeSpan.Zero);
        hud.BuildView();

        Assert.Equal("second", hud.SelectedActor?.Id);
        Assert.True(hud.SelectingAction);
        Assert.Equal(targeting, hud.SelectingTarget);
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        Assert.Equal(2, hud.SelectedAction?.Id);
        Assert.Single(sounds, sound => sound == MenuSound.BattleCommandCursor);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(true, false, true, true)]
    public void InstalledEnemyHitKeepsPendingCommandThroughCallbackRetirement(bool submitDuringCallback, bool holdEscape, bool submitInFlight, bool counter)
    {
        string directory = TestResources.GameDirectory;
        using GameAssets game = new(directory);
        using GameWorld world = ExpandedBattleEffectMatrixTests.StartBattle(directory, ExpandedBattleEffectMatrixTests.PrepareField(directory), 513, requireMaximumParty: false, allies: 3, additionalEnemies: 0, prepareVitals: vitals =>
        {
            NativeCharacterVital[] records = vitals.Records.ToArray();
            int command = vitals.MenuDefinitions.CommandAbilityCommands.IndexOf((byte)2);
            records[1] = records[1] with { Junction = records[1].Junction with { Commands = checked((uint)(20 + command)) } };
            return (vitals with { Records = records }).ChangeMagicStock(1, 1, 10, MagicOperationReason.ScriptReward, out _).ChangeMagicStock(1, 2, 10, MagicOperationReason.ScriptReward, out _);
        });
        BattleSession battle = world.Battle!;
        if (holdEscape || counter)
        {
            BattleDefinition definition = battle.ReadDefinition();
            BattleCombatantDefinition[] actors = definition.Combatants.Select(actor => counter && actor.Id == "party-1"
                ? actor with { NativePlayerStatRules = actor.NativePlayerStatRules! with { NativeStatusPassiveFlags = actor.NativePlayerStatRules!.NativeStatusPassiveFlags!.Value | 4 } }
                : actor).ToArray();
            battle = GameWorld.CreateLiveBattleSession(definition with { Combatants = actors, NativeFlags = (ushort)(definition.NativeFlags | (holdEscape ? 1 : 0)) }, new GameplayPreferences { AtbMode = BattleAtbMode.TurnBased }, game, world.BattleResources);
        }
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int callback = 0; callback < 1600 && (!battle.NativeEntryReady || battle.ActiveAction is not null || battle.QueuedActions.Count != 0); callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "party-1");
        BattleModelOwner owner = battle.ReadPresentationModelOwner(actor.Id);
        if (holdEscape)
        {
            Assert.True(battle.EscapeDisabled);
            battle.PublishNativeEscapeButtons(3);
            for (int callback = 0; callback < 120 && battle.Presentation!.Graphics.ActorModels.Get(owner).Sequence != 16; callback++)
            {
                battle.Tick();
            }
            Assert.Equal((byte)16, battle.Presentation!.Graphics.ActorModels.Get(owner).Sequence);
        }
        foreach (BattleCombatant member in battle.Combatants.Where(actor => actor.IsPlayer))
        {
            member.Atb = BattleSession.AtbMaximum;
        }
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, execute: input => GameWorld.ExecuteBattleCommand(battle, input));
        hud.SelectParty(actor.Id);
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.AdvancePresentation(TimeSpan.Zero);
        OpenCommand(hud, BattleAbility.Magic);
        hud.Choose(1);
        Assert.True(hud.SelectingTarget);
        string? target = hud.SelectedTarget?.Id;
        BattleCombatant enemy = battle.Combatants.First(actor => !actor.IsPlayer && actor.IsActive);
        NativeBattleAiDefinition ai = enemy.NativeAi!;
        NativeBattleAiAbility ability = ai.Abilities[16 * ai.LevelBand];
        BattleNativeAction native = battle.ReadDefinition().NativeActions.Single(action => action.Command == ability.Command && action.ActionId == ability.Id);
        enemy.LastAttackerId = actor.Id;
        enemy.Atb = BattleSession.AtbMaximum;
        BattleDiagnosticEnemyAbility selection = new(enemy.ModelId, enemy.SceneSlot!.Value, ai.LevelBand, 0, ability.Command, ability.Id, ability.Sequence, 203);
        int hp = actor.CurrentHp;
        battle.SubmitDiagnosticEnemyAbility(enemy.Id, selection, native.MagicId);
        bool observedCallback = false;
        bool observedHitReaction = false;
        bool observedCounterInvocation = false;
        bool submitted = false;
        PropertyInfo invocationProperty = typeof(BattleSession).GetProperty("CurrentExpandedHostedInvocation", BindingFlags.Instance | BindingFlags.NonPublic)!;
        for (int callback = 0; callback < 1600 && (!observedCallback || battle.ActiveAction is not null || battle.QueuedActions.Count != 0); callback++)
        {
            battle.Tick();
            if (holdEscape)
            {
                NativeBattleGraphicsModel model = battle.Presentation!.Graphics.ActorModels.Get(owner);
                Assert.Equal(0x1000000u, model.Flags8!.Value & 0x1000000);
                observedHitReaction |= model.Sequence is >= 4 and <= 6;
            }
            hud.AdvancePresentation(TimeSpan.Zero);
            hud.BuildView();
            if (!observedCallback)
            {
                Assert.Equal(actor.Id, hud.SelectedActor?.Id);
                Assert.True(hud.SelectingTarget);
                Assert.Equal(2, hud.SelectedAction?.Id);
                Assert.Equal(target, hud.SelectedTarget?.Id);
            }
            if (!observedCallback && battle.QueuedActions.Any(command => command.ActorId == actor.Id && command.ExpandedAiCallback?.Stage == 2))
            {
                observedCallback = true;
                Assert.InRange(actor.CurrentHp, 1, hp - 1);
                BattleSession restored = battle.ForkForContinuation();
                Assert.True(restored.CanChoosePlayerCommand(actor.Id));
            }
            BattleSession.ExpandedHostedInvocation? invocation = (BattleSession.ExpandedHostedInvocation?)invocationProperty.GetValue(battle);
            bool counterInFlight = invocation is { Command.NativePlayerReaction: BattleNativePlayerReaction.Counter } && invocation.Command.ActorId == actor.Id && battle.Presentation!.HasActiveAction;
            observedCounterInvocation |= counterInFlight;
            bool submissionBoundary = !submitInFlight || counterInFlight;
            if (observedCallback && submitDuringCallback && !submitted && submissionBoundary)
            {
                hud.SelectTarget(enemy.Id, true);
                submitted = true;
                Assert.False(battle.CanChoosePlayerCommand(actor.Id));
                if (submitInFlight)
                {
                    Assert.Equal(actor.Id, battle.ActiveAction?.ActorId);
                    if (counter)
                    {
                        Assert.Same(invocation, invocationProperty.GetValue(battle));
                        Assert.Equal(BattleNativePlayerReaction.Counter, invocation!.Command.NativePlayerReaction);
                        Assert.True(battle.Presentation!.HasActiveAction);
                    }
                    else
                    {
                        Assert.Equal((byte)2, battle.ActiveAction?.ExpandedAiCallback?.Stage);
                    }
                }
                else
                {
                    Assert.Contains(battle.QueuedActions, command => command.ActorId == actor.Id && command.ExpandedAiCallback?.Stage == 2);
                }
                Assert.Contains(battle.QueuedActions, command => command.ActorId == actor.Id && command.Ability == BattleAbility.Magic);
                Assert.Throws<InvalidOperationException>(() => battle.QueueAction(actor.Id, enemy.Id, BattleAbility.Magic, 2));
                _ = battle.ForkForContinuation();
            }
        }
        Assert.True(observedCallback);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.QueuedActions);
        if (counter)
        {
            Assert.True(observedCounterInvocation);
            Assert.Contains(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == actor.Id);
        }
        if (holdEscape)
        {
            Assert.True(observedHitReaction);
            for (int callback = 0; callback < 240 && battle.Presentation!.Graphics.ActorModels.Get(owner).Sequence != 16; callback++)
            {
                battle.Tick();
            }
            Assert.True(battle.Escape.Held);
            Assert.True(battle.Escape.PresentationHeld);
            Assert.Equal((byte)16, battle.Presentation!.Graphics.ActorModels.Get(owner).Sequence);
        }
        if (!submitDuringCallback)
        {
            Assert.Equal(actor.Id, hud.SelectedActor?.Id);
            Assert.True(hud.SelectingTarget);
            Assert.Single(sounds, sound => sound == MenuSound.BattleCommandCursor);
        }
        else
        {
            Assert.True(submitted);
            Assert.Contains(battle.Events, entry => entry.Kind == "ActionComplete" && entry.ActorId == actor.Id);
            actor.Atb = BattleSession.AtbMaximum;
            hud.SelectParty(actor.Id);
            Assert.True(battle.CanChoosePlayerCommand(actor.Id));
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [Trait("Category", "GameplayRegression")]
    public void NonlethalPresentedContactKeepsPendingCommandAndCursor(int depth, bool hideDuringContact)
    {
        BattleSession battle = Create();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (BattleCombatant member in battle.Combatants.Where(actor => actor.IsPlayer))
        {
            member.NativePresentationStatus = new(member.NativeStatus0, member.NativeStatus1);
        }
        typeof(BattleSession).GetMethod("InitializeExpandedPartyPresentation", flags)!.Invoke(battle, null);
        bool hidden = false;
        BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, execute: _ => { }, readPresentationUi: () => new(hidden, true, false, false));
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.SelectParty("second");
        hud.AdvancePresentation(TimeSpan.Zero);
        Assert.Single(sounds, sound => sound == MenuSound.BattleCommandCursor);
        if (depth == 0)
        {
            hud.Navigate(MenuInput.Down);
        }
        else
        {
            OpenCommand(hud, BattleAbility.Magic);
            hud.Navigate(MenuInput.Down);
            if (depth == 2)
            {
                hud.Choose(1);
                hud.SelectTarget("first", false);
            }
        }
        BattleAbility command = hud.SelectedCommand;
        int? action = hud.SelectedAction?.Id;
        string? target = hud.SelectedTarget?.Id;
        int cursor = hud.ChoiceIndex;
        BattleCombatant actor = battle.Combatants.Single(actor => actor.Id == "second");
        NativeBattleContactHalf contact = new(battle.ReadPresentationModelOwner(actor.Id), 4, 0, 0, 0, 200, 0);
        hidden = hideDuringContact;
        typeof(BattleSession).GetMethod("PublishExpandedReadyContact", flags)!.Invoke(battle, [battle.ReadBattlePresentationRoster(), contact, "enemy"]);
        hud.AdvancePresentation(TimeSpan.Zero);
        hud.BuildView();
        Assert.Equal(800, battle.ReadPresentedVital(actor.Id).HitPoints);
        Assert.True(battle.CanChoosePlayerCommand(actor.Id));
        hidden = false;
        hud.AdvancePresentation(TimeSpan.Zero);
        hud.BuildView();
        Assert.Equal("second", hud.SelectedActor?.Id);
        Assert.Equal(command, hud.SelectedCommand);
        Assert.Equal(action, hud.SelectedAction?.Id);
        Assert.Equal(target, hud.SelectedTarget?.Id);
        Assert.Equal(cursor, hud.ChoiceIndex);
        Assert.Equal(depth > 0, hud.SelectingAction);
        Assert.Equal(depth == 2, hud.SelectingTarget);
        Assert.Single(sounds, sound => sound == MenuSound.BattleCommandCursor);
    }

    [Theory]
    [InlineData(BattleAbility.Magic, false)]
    [InlineData(BattleAbility.Magic, true)]
    [InlineData(BattleAbility.Item, false)]
    [InlineData(BattleAbility.Item, true)]
    [InlineData(BattleAbility.GuardianForce, false)]
    [InlineData(BattleAbility.GuardianForce, true)]
    public void DrawCastPageDoesNotLeakIntoOtherCommands(BattleAbility ability, bool submitDraw)
    {
        List<BattleInput> inputs = [];
        BattleSession battle = Create();
        BattleHudController hud = Hud(battle, input =>
        {
            input.Validate();
            if (input.Ability != BattleAbility.Draw)
            {
                GameWorld.ExecuteBattleCommand(battle, input);
            }
            inputs.Add(input);
        });
        OpenDraw(hud);
        hud.Navigate(MenuInput.Right);
        Assert.True(hud.DrawCast);
        hud.Choose(0);
        if (submitDraw)
        {
            hud.SelectTarget("enemy", true);
        }
        else
        {
            hud.Navigate(MenuInput.Cancel);
            hud.Navigate(MenuInput.Cancel);
        }
        Submit(hud, ability, 0);
        BattleInput command = inputs.Last();
        Assert.Equal(ability, command.Ability);
        Assert.False(command.DrawCast);
        Assert.Null(command.DrawCastTargetId);
        BattleAttackCommand queued = ability == BattleAbility.GuardianForce ? Assert.Single(battle.GuardianForceCasts).Command : Assert.Single(battle.QueuedActions);
        Assert.Equal(ability, queued.Ability);
        Assert.Equal("enemy", queued.TargetId);
        Assert.False(queued.DrawCast);
        if (ability is BattleAbility.Magic or BattleAbility.Item)
        {
            BattleSession restored = BattleSession.Restore(NativeBattleStorageSnapshots.Capture(battle.Capture()));
            BattleAttackCommand restoredCommand = Assert.Single(restored.QueuedActions);
            Assert.Equal(queued.Ability, restoredCommand.Ability);
            Assert.Equal(queued.ActionId, restoredCommand.ActionId);
            Assert.Equal(queued.TargetId, restoredCommand.TargetId);
            Assert.False(restoredCommand.DrawCast);
            Assert.Null(restoredCommand.DrawCastTargetId);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawRemembersSubmittedBlizzardAndReopensOnStockPage(bool cast)
    {
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(Create(), inputs.Add);
        OpenDraw(hud);
        if (cast)
        {
            hud.Navigate(MenuInput.Right);
        }
        hud.Choose(1);
        if (cast)
        {
            hud.SelectTarget("enemy", true);
        }
        BattleInput input = Assert.Single(inputs);
        Assert.Equal(2, input.ActionId);
        Assert.Equal(cast, input.DrawCast);
        Assert.Equal(BattleAbility.Draw, hud.SelectedCommand);
        OpenDraw(hud);
        Assert.Equal(2, hud.SelectedAction!.Id);
        Assert.Equal(1, hud.ChoiceIndex);
        Assert.False(hud.DrawCast);
        Assert.False(hud.SelectingTarget);
    }

    [Fact]
    public void InitialCursorResetsSubmittedCommandSpellAndDrawPage()
    {
        BattleHudController hud = new(Create(), (_, _) => { }, () => { }, () => { }, execute: _ => { }, readPresentationUi: BattleHudTestPresentation.Visible);
        Assert.False(hud.CursorMemory);
        OpenDraw(hud);
        hud.Navigate(MenuInput.Right);
        hud.Choose(1);
        hud.SelectTarget("enemy", true);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        OpenDraw(hud);
        Assert.Equal(1, hud.SelectedAction!.Id);
        Assert.Equal(0, hud.ChoiceIndex);
        Assert.False(hud.DrawCast);
    }

    [Fact]
    public void CharacterSwitchingRestoresEachAcceptedCommandAndAction()
    {
        BattleHudController hud = Hud(Create(), _ => { });
        Submit(hud, BattleAbility.Magic, 1);
        hud.SelectParty("second");
        Submit(hud, BattleAbility.Item, 0);
        hud.SelectParty("first");
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.CycleCommandActor();
        Assert.Equal("second", hud.SelectedActor!.Id);
        Assert.Equal(BattleAbility.Item, hud.SelectedCommand);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(1, hud.SelectedAction!.Id);
        hud.SelectParty("first");
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
    }

    [Fact]
    public void EachCommandRestoresItsOwnAcceptedAction()
    {
        BattleHudController hud = Hud(Create(), _ => { });
        Submit(hud, BattleAbility.Magic, 1);
        Submit(hud, BattleAbility.Item, 0);
        Submit(hud, BattleAbility.GuardianForce, 1);
        OpenCommand(hud, BattleAbility.Magic);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Cancel);
        OpenCommand(hud, BattleAbility.Item);
        Assert.Equal(1, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Cancel);
        OpenCommand(hud, BattleAbility.GuardianForce);
        Assert.Equal(new[] { "First GF", "Second GF" }, hud.ChoiceLabels);
        Assert.Equal(2, hud.SelectedAction!.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelledOrRejectedActionDoesNotReplaceAcceptedMemory(bool reject)
    {
        bool rejecting = false;
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(Create(), input =>
        {
            if (rejecting)
            {
                throw new InvalidOperationException("Unavailable");
            }
            inputs.Add(input);
        });
        Submit(hud, BattleAbility.Magic, 1);
        OpenCommand(hud, BattleAbility.Magic);
        hud.Choose(0);
        if (reject)
        {
            rejecting = true;
            hud.SelectTarget("enemy", true);
            Assert.True(hud.SelectingTarget);
        }
        hud.Navigate(MenuInput.Cancel);
        hud.Navigate(MenuInput.Cancel);
        Assert.Single(inputs);
        OpenCommand(hud, BattleAbility.Magic);
        Assert.Equal(2, hud.SelectedAction!.Id);
    }

    [Fact]
    public void CancelledDrawCastDoesNotReplaceAcceptedSpellMemory()
    {
        BattleHudController hud = Hud(Create(), _ => { });
        OpenDraw(hud);
        hud.Choose(1);
        OpenDraw(hud);
        hud.Navigate(MenuInput.Right);
        hud.Choose(0);
        Assert.True(hud.SelectingDrawCastRecipient);
        hud.Navigate(MenuInput.Cancel);
        hud.Navigate(MenuInput.Cancel);
        OpenDraw(hud);
        Assert.Equal(2, hud.SelectedAction!.Id);
        Assert.Equal(1, hud.ChoiceIndex);
        Assert.False(hud.DrawCast);
    }

    [Fact]
    public void NewCharacterAndSameCharacterReselectionUseTheirOwnMemory()
    {
        BattleHudController hud = Hud(Create(), _ => { });
        Submit(hud, BattleAbility.Magic, 1);
        hud.SelectParty("first");
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        hud.SelectParty("second");
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        OpenCommand(hud, BattleAbility.Magic);
        Assert.Equal(1, hud.SelectedAction!.Id);
        hud.SelectParty("first");
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(2, hud.SelectedAction!.Id);
    }

    [Fact]
    public void RealQueuedActionKeepsMemoryWithItsSubmittingActorThroughHandoff()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleActionDefinition[] spells = [.. assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && action.Id is 1 or 2).OrderBy(action => action.Id)];
        BattleSession battle = CreateHosted(game, assets, spells);
        BattleHudController hud = Hud(battle, input => battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId));
        Submit(hud, BattleAbility.Magic, 1);
        hud.BuildView();
        Assert.Equal("second", hud.SelectedActor!.Id);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        WaitForNextCommand(battle);
        Assert.Equal(9, battle.Combatants.Single(actor => actor.Id == "first").MagicStocks.Single(stock => stock.Id == spells[1].Id).Count);
        hud.SelectParty("first");
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(spells[1].Id, hud.SelectedAction!.Id);
    }

    [Fact]
    public void DrawRestoresAcceptedSpellAcrossDuplicateSourceEntries()
    {
        BattleSession battle = Create(definition => definition with
        {
            Combatants =
            [
                .. definition.Combatants,
                definition.Combatants[2] with { Id = "reordered", NativeDrawSlots = [new(2, 0), new(1, 0), new(0, 0), new(0, 0)] },
                definition.Combatants[2] with { Id = "missing", NativeDrawSlots = [new(1, 0), new(0, 0), new(0, 0), new(0, 0)] }
            ]
        });
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(battle, inputs.Add);
        OpenDraw(hud);
        Assert.Equal(new[] { "Fire", "Blizzard" }, hud.ChoiceLabels);
        hud.Choose(1);
        Assert.Equal(2, Assert.Single(inputs).ActionId);
        OpenDraw(hud);
        Assert.Equal(2, hud.SelectedAction!.Id);
        Assert.Equal(1, hud.ChoiceIndex);
        hud.Navigate(MenuInput.Up);
        Assert.Equal(1, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Down);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Cancel);
        OpenDraw(hud);
        Assert.Equal(2, hud.SelectedAction!.Id);
        Assert.Equal(1, hud.ChoiceIndex);
    }

    [Fact]
    public void ExtendedItemMenuCompactsPhysicalHolesInSavedRankOrderBeforeAdditionalItems()
    {
        NativeItemStock[] slots = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ExtendedItemSlotCount).ToArray();
        slots[2] = new(200, 1);
        slots[11] = new(1, 2);
        slots[25] = new(18, 0);
        slots[34] = new(199, 1);
        slots[47] = new(2, 1);
        slots[210] = new(33, 1);
        byte[] ranks = Enumerable.Range(0, 32).Select(id => (byte)id).ToArray();
        (ranks[0], ranks[1]) = (ranks[1], ranks[0]);
        BattleSession battle = Create(definition => definition with
        {
            ActionDefinitions = new[] { 200, 33, 1, 199, 18, 2 }.Select(id => BattleHudTestActions.WithNativeRecord(new(BattleAbility.Item, id, $"Item {id}", BattleActionEffect.Damage, 10, false))).ToArray(),
            NativeItemInventory = slots,
            NativeBattleItemOrder = [.. ranks]
        });
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(battle, inputs.Add);
        OpenCommand(hud, BattleAbility.Item);
        Assert.Equal(new[] { 2, 1, 199, 200 }, hud.ActionChoices.Select(action => action.Id));
        hud.Choose(2);
        hud.SelectTarget("enemy", true);
        Assert.Equal(199, Assert.Single(inputs).ActionId);
        Assert.Equal(slots, battle.Capture().NativeItemInventory);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "GameplayRegression")]
    public void ArrangedBattleItemsStayCompactForBothItemCommandsAndPreserveSelections(bool multiItem)
    {
        NativeItemStock[] slots = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ExtendedItemSlotCount).ToArray();
        slots[4] = new(1, 2);
        slots[21] = new(2, 1);
        slots[35] = new(199, 1);
        slots[202] = new(200, 0);
        BattleSession battle = Create(definition => definition with
        {
            Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor with
            {
                Abilities = [BattleAbility.Attack, BattleAbility.Item, BattleAbility.NativeCommand],
                NativeCommands = [new(1, "Attack", 0x82, 0), new(4, "Item", 0x82, 0), new(13, "W-Item", 0x82, 0)]
            } : actor).ToArray(),
            Tuning = definition.Tuning with { MultiItemCommand = 13 },
            ActionDefinitions = new[] { 200, 1, 199, 2 }.Select(id => BattleHudTestActions.WithNativeRecord(new(BattleAbility.Item, id, $"Item {id}", BattleActionEffect.Damage, 10, false))).ToArray(),
            NativeItemInventory = slots,
            ArrangedBattleItems = [199, 2, 200, 1, .. Enumerable.Range(3, 30).Select(id => (byte)id)]
        });
        List<BattleInput> inputs = [];
        BattleHudController hud = Hud(battle, inputs.Add);
        hud.SelectParty("first");
        if (multiItem)
        {
            hud.Choose(hud.ChoiceLabels.ToList().IndexOf("W-Item"));
            Assert.Equal(new[] { "Single", "Double" }, hud.ChoiceLabels);
            hud.Choose(1);
        }
        else
        {
            OpenCommand(hud, BattleAbility.Item);
        }
        Assert.Equal(new[] { 199, 2, 1 }, hud.ActionChoices.Select(action => action.Id));
        hud.Choose(0);
        hud.SelectTarget("enemy", true);
        if (multiItem)
        {
            Assert.Empty(inputs);
            Assert.Equal(new[] { 2, 1 }, hud.ActionChoices.Select(action => action.Id));
            hud.Choose(1);
            hud.SelectTarget("enemy", true);
            Assert.Equal(new[] { 199, 1 }, Assert.Single(inputs).MultiItem!.Picks.Select(pick => pick.ItemId));
        }
        Assert.Equal(199, Assert.Single(inputs).ActionId);
        Assert.Equal(slots, battle.Capture().NativeItemInventory);
    }

    [Fact]
    public void DepletedAcceptedItemFallsBackToFirstRemainingChoiceAndNavigatesFromIt()
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleActionDefinition[] items = [.. assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Item && action.Available && !action.Allies && action.NativeAction is { AttackType: 2, Power: > 0 } native && ExpandedBattleActionRules.SupportsPlayerAction(action.Ability, native)).OrderBy(action => action.Id).Take(3)];
        BattleSession battle = CreateHosted(game, assets, items);
        BattleHudController hud = Hud(battle, input => battle.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId));
        Submit(hud, BattleAbility.Item, 1);
        Assert.DoesNotContain(battle.Items, stock => stock.Id == items[1].Id);
        WaitForNextCommand(battle);
        hud.SelectParty("first");
        OpenCommand(hud, BattleAbility.Item);
        Assert.Equal(new[] { items[0].Name, items[2].Name }, hud.ChoiceLabels);
        Assert.Equal(items[0].Id, hud.SelectedAction!.Id);
        Assert.Equal(0, hud.ChoiceIndex);
        hud.Navigate(MenuInput.Down);
        Assert.Equal(items[2].Id, hud.SelectedAction!.Id);
        Assert.Equal(1, hud.ChoiceIndex);
        hud.Navigate(MenuInput.Up);
        Assert.Equal(items[0].Id, hud.SelectedAction!.Id);
        Assert.Equal(0, hud.ChoiceIndex);
    }

    [Fact]
    public void CursorPreferenceChangesApplyToNewSelectionsBetweenAcceptedTurns()
    {
        BattleHudController hud = Hud(Create(), _ => { });
        Submit(hud, BattleAbility.Magic, 1);
        hud.CursorMemory = false;
        Submit(hud, BattleAbility.Item, 1);
        Assert.Equal(BattleAbility.Attack, hud.SelectedCommand);
        OpenCommand(hud, BattleAbility.Magic);
        Assert.Equal(1, hud.SelectedAction!.Id);
        hud.Navigate(MenuInput.Cancel);
        hud.CursorMemory = true;
        OpenCommand(hud, BattleAbility.Magic);
        Assert.Equal(2, hud.SelectedAction!.Id);
        hud.Choose(0);
        hud.SelectTarget("enemy", true);
        Assert.Equal(BattleAbility.Magic, hud.SelectedCommand);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(1, hud.SelectedAction!.Id);
    }

    private static BattleHudController Hud(BattleSession battle, Action<BattleInput> execute)
    {
        return new(battle, (_, _) => { }, () => { }, () => { }, execute: execute, readPresentationUi: BattleHudTestPresentation.Visible) { CursorMemory = true };
    }

    private static void OpenCommand(BattleHudController hud, BattleAbility command)
    {
        hud.Choose(hud.Commands.ToList().IndexOf(command));
        Assert.True(hud.SelectingAction);
        Assert.Equal(command, hud.SelectedCommand);
    }

    private static void OpenDraw(BattleHudController hud)
    {
        hud.Choose(hud.Commands.ToList().IndexOf(BattleAbility.Draw));
        Assert.True(hud.SelectingAction);
        Assert.False(hud.SelectingTarget);
        Assert.False(hud.DrawCast);
    }

    private static void Submit(BattleHudController hud, BattleAbility command, int index)
    {
        OpenCommand(hud, command);
        hud.Choose(index);
        Assert.True(hud.SelectingTarget);
        hud.SelectTarget("enemy", true);
        Assert.False(hud.SelectingTarget);
    }

    private static BattleSession Create(Func<BattleDefinition, BattleDefinition>? transform = null)
    {
        BattleCombatantDefinition Player(string id) => new()
        {
            Id = id,
            Name = id,
            IsPlayer = true,
            MaximumHp = 1000,
            CurrentHp = 1000,
            InitialAtb = BattleSession.AtbMaximum,
            Speed = 100,
            Abilities = [BattleAbility.Attack, BattleAbility.Magic, BattleAbility.Item, BattleAbility.GuardianForce, BattleAbility.Draw],
            MagicStocks = [new(1, 10), new(2, 10)],
            EquipmentIds = [1, 2],
            GuardianForceCompatibility = new ushort[16]
        };
        BattleDefinition definition = new()
        {
            Combatants =
            [
                Player("first"),
                Player("second"),
                new() { Id = "enemy", Name = "Enemy", MaximumHp = 10000, CurrentHp = 10000, Speed = 1, NativeDrawSlots = [new(1, 0), new(2, 0), new(0, 0), new(0, 0)] }
            ],
            Items = [new(1, 10), new(2, 10)],
            NativeBattleSpeed = 0,
            NativeKnownMagic = BattleHudTestActions.KnownMagic,
            GuardianForces = [new(1, 1000, 1000, true), new(2, 1000, 1000, true)],
            ActionDefinitions =
            [
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, 1, "Fire", BattleActionEffect.Damage, 10, false)),
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, 2, "Blizzard", BattleActionEffect.Damage, 10, false)),
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.Item, 1, "First item", BattleActionEffect.Damage, 10, false)),
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.Item, 2, "Second item", BattleActionEffect.Damage, 10, false)),
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.GuardianForce, 1, "First GF", BattleActionEffect.Damage, 10, false, AllTargets: true)),
                BattleHudTestActions.WithNativeRecord(new(BattleAbility.GuardianForce, 2, "Second GF", BattleActionEffect.Damage, 10, false, AllTargets: true))
            ]
        };
        return new(transform is null ? definition : transform(definition), BattleAtbMode.TurnBased);
    }

    private static BattleSession CreateHosted(GameAssets game, BattleAssets assets, BattleActionDefinition[] actions)
    {
        Assert.InRange(actions.Length, 2, 3);
        BattleDefinition source = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 2, 201, out _);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals();
        BattleStock[] magic = actions.Where(action => action.Ability == BattleAbility.Magic).Select(action => new BattleStock(action.Id, 10)).ToArray();
        BattleStock[] items = actions.Where(action => action.Ability == BattleAbility.Item).Select((action, index) => new BattleStock(action.Id, index == 1 ? 1 : 10)).ToArray();
        BattleCombatantDefinition first = source.Combatants[0] with { Id = "first", Speed = 100, Abilities = [BattleAbility.Attack, actions[0].Ability], MagicStocks = magic, EquipmentIds = [] };
        BattleCombatantDefinition second = first with { Id = "second", Name = "Quistis", ModelId = 3, WeaponId = vitals.Records[3].Weapon, NativeAttack = assets.ReadPlayerNativeAttackData(vitals, 3) };
        BattleCombatantDefinition enemy = source.Combatants[1] with { NativeCombatantFlags = 8 };
        BattleCombatantDefinition[] actors = [first, second, enemy];
        BattleDefinition definition = source with
        {
            Combatants = actors,
            ActionDefinitions = actions,
            Items = items,
            GuardianForces = [],
            NativeEffectCatalog = game.ReadNativeEffectCatalogForEffects(actions.Select(action => action.NativeAction!.MagicId).Distinct().ToArray())
        };
        NativeBattleGraphicsDefinition graphics = assets.ReadNativeGraphicsDefinition(actors, game.ReadNativeBattleGraphicsRules(), assets.LoadEncounter(definition.EncounterId!.Value));
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int frame = 0; frame < 400 && (!battle.CanChoosePlayerCommand("first") || !battle.CanChoosePlayerCommand("second")); frame++)
        {
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand("first"));
        Assert.True(battle.CanChoosePlayerCommand("second"));
        return battle;
    }

    private static void WaitForNextCommand(BattleSession battle)
    {
        for (int frame = 0; frame < 1200 && !battle.CanChoosePlayerCommand("first"); frame++)
        {
            if (battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.CanChoosePlayerCommand("second"))
            {
                battle.AdvanceTurn();
            }
            battle.Tick();
        }
        Assert.True(battle.CanChoosePlayerCommand("first"));
    }
}
