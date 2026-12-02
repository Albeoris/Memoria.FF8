using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleGaugeRegistrationPresentationTests
{
    [Theory]
    [InlineData(0x219u, 0x19u)]
    [InlineData(0x215u, 0x15u)]
    public void Installed_participant_deferred_ready_callback_is_consumed_once_in_bank_two_preserving_reaction_and_full_gauge(uint registeredFlags, uint consumedFlags)
    {
        string directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR") ?? TestResources.GameDirectory;
        Assert.SkipUnless(Directory.Exists(directory), "Installed original participant and native clock resources are required.");
        using GameAssets game = new(directory);
        using BattleAssets assets = new(directory);
        BattleDefinition definition = NativeBattleMusicSessionPresentationTests.CreateDefinition(game, assets, out NativeBattleGraphicsDefinition graphics);
        int enemyModel = definition.Combatants.Single(actor => !actor.IsPlayer).ModelId;
        NativeBattleAiDefinition noOpAi = assets.ReadEnemyAi(enemyModel, 1) with { Scripts = [[0], [0], [0], [0], [0]] };
        definition = definition with { Combatants = definition.Combatants.Select(actor => actor.IsPlayer ? actor : actor with { NativeAi = noOpAi }).ToArray() };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int callback = 0; callback < 200 && !battle.NativeEntryReady; callback++)
        {
            battle.Tick();
        }
        Assert.True(battle.NativeEntryReady);
        battle.SetMode(BattleAtbMode.Normal);
        BattleSnapshot source = battle.CaptureForContinuation();
        BattleCombatantSnapshot enemy = source.Combatants.Single(actor => actor.Id == "enemy");
        NativeBattleParticipantSnapshot participant = enemy.NativeParticipant!;
        NativeBattleAtbState gauge = enemy.NativeAtb!;
        //Explicit post-registration boundary from4842B0, with an unrelated pending reaction retained.
        // Keep the gauge paused while the hosted core publishes the queued callback.
        source = source with
        {
            NativeClock = source.NativeClock! with { ActionPause = 1 },
            NativeReactionOrder = 1,
            Combatants = source.Combatants.Select(actor => actor.Id == enemy.Id ? actor with { Atb = BattleSession.AtbMaximum, NativeAtb = gauge with { Current = gauge.Maximum }, NativeParticipant = participant with { NativeCombatantFlags = registeredFlags, PendingReaction = new(2, 0) } } : actor).ToArray()
        };
        BattleSession first = NativeBattleTypedFixture.RestoreBattle(source);
        BattleSession second = NativeBattleTypedFixture.RestoreBattle(source);
        TimeSpan callbackStep = BattlePresentationTiming.ElapsedForCallbacks(1);
        first.AdvanceNativeGraphicsPresentation(callbackStep);
        second.AdvanceNativeGraphicsPresentation(callbackStep);
        Assert.Equal(JsonSerializer.Serialize(first.Capture()), JsonSerializer.Serialize(second.Capture()));
        BattleSnapshot after = first.CaptureForContinuation();
        BattleCombatantSnapshot retained = after.Combatants.Single(actor => actor.Id == "enemy");
        Assert.Equal(consumedFlags, retained.NativeParticipant!.NativeCombatantFlags);
        Assert.Equal(new NativeBattlePendingReaction(2, 0), retained.NativeParticipant.PendingReaction);
        Assert.Equal(gauge.Maximum, retained.NativeAtb!.Current);
        BattleAttackCommand command = Assert.Single(after.QueuedActions);
        Assert.Equal(new BattleExpandedAiCallbackRequest(new BattleEnemyActorReference(enemy.Id), 1), command.ExpandedAiCallback);
        BattleSession restored = NativeBattleTypedFixture.RestoreBattle(after);
        first.AdvanceNativeGraphicsPresentation(callbackStep);
        restored.AdvanceNativeGraphicsPresentation(callbackStep);
        Assert.Equal(JsonSerializer.Serialize(first.Capture()), JsonSerializer.Serialize(restored.Capture()));
        Assert.Empty(first.QueuedActions);
        Assert.Equal(new NativeBattlePendingReaction(2, 0), first.Capture().Combatants.Single(actor => actor.Id == "enemy").NativeParticipant!.PendingReaction);
    }
}
