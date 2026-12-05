using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class ExpandedBattleEffectMatrixTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void Installed_expanded_automatic_guardian_dispatches_from_the_original_entry_roll(ushort id)
    {
        string directory = TestResources.GameDirectory;
        using BattleAssets assets = new(directory);
        BattleNativeAction action = Assert.Single(assets.NativeActions, action => action is { KernelSection: 9, Command: 245 } && action.ActionId == id);
        (string status, string detail) = RunExpandedAutomaticGuardian(directory, PrepareField(directory), action);
        Assert.True(status == "logical", detail);
    }

    private static (string Status, string Detail) RunExpandedAutomaticGuardian(string directory, GameState field, BattleNativeAction action)
    {
        const byte odinUnlock = 2;
        const byte gilgameshUnlock = 8;
        // The original enemy banks and active roster size determine how far entry advances the RNG lane.
        ushort formation = action.ActionId == 9 ? (ushort)89 : (ushort)71;
        bool masamune = action.ActionId == 9;
        int allies = masamune ? 9 : 11;
        using GameAssets game = new(directory);
        NativeSavedBattleFlags flags = field.SavedBattleFlags ?? game.ReadNewGameSavedBattleFlags();
        Assert.Equal(0x0A, flags.EffectiveKnownMask & 0x0A);
        byte selectedUnlock = action.ActionId == 0 ? odinUnlock : gilgameshUnlock;
        field = field with
        {
            SavedBattleFlags = flags with { Value = (byte)((flags.Value & ~0x0A) | selectedUnlock) },
            CharacterVitals = field.CharacterVitals!.AcquireGuardianForce(0)
        };
        if (masamune)
        {
            NativeCharacterVitals vitals = field.CharacterVitals.AcquireGuardianForce(3).TeachGuardianForceAbility(3, 78).SetGuardianForcePassiveAbilityEnabled(3, 78, true);
            Assert.Equal(1, vitals.GetEncounterAbilityFlags() & 1);
            field = field with { CharacterVitals = vitals };
        }

        // These seeds cover the original rolls after the formation's party and enemy entry draws.
        byte[] seeds = action.ActionId switch
        {
            0 => [14, 31, 3, 15],
            7 => [41, 42, 121],
            8 => [174, 192, 104],
            9 => [47],
            10 => [129, 144, 55],
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        foreach (byte seed in seeds)
        {
            using GameWorld world = StartBattle(directory, field, formation, requireMaximumParty: !masamune, nativeSeed: seed, allies: allies);
            BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
            ExpandedBattleInstalledEntry.WaitForEntry(world, battle);
            BattleAttackCommand? queued = battle.QueuedActions.FirstOrDefault(command => command is { NativeQueuedCommand: 245, NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian });
            if (queued?.NativeAction?.ActionId != action.ActionId)
            {
                continue;
            }

            Assert.Equal(action.MagicId, queued.NativeAction.MagicId);
            Assert.Equal("party-0", queued.ActorId);
            Assert.IsNotType<NativeBattleTargetRequestAdapter.DeferredOperands>(queued.TargetRequest.Selection);
            Assert.Null(queued.ExpandedAiCallback);
            Assert.True(battle.CaptureForContinuation().NativeSupport!.EntryInitialized);
            string[] targets = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).Select(actor => actor.Id).ToArray();
            Assert.True(targets.Length > NativeBattleSlots.EnemyCount);
            BattleSession fork = battle.ForkForContinuation();
            BattleAttackCommand continued = Assert.Single(fork.QueuedActions, command => command is { NativeQueuedCommand: 245, NativePlayerReaction: BattleNativePlayerReaction.AutomaticGuardian });
            Assert.Equal(queued.ActorId, continued.ActorId);
            Assert.Equal(queued.NativeAction, continued.NativeAction);
            Assert.Equal(queued.TargetRequest, continued.TargetRequest);
            Assert.Equal(battle.CaptureForContinuation().NativeSupport, fork.CaptureForContinuation().NativeSupport);
            return ("logical", $"Formation {formation}, seed {seed}, original automatic {action.Name}, {targets.Length} active enemies and preserved queued admission.");
        }

        return ("blocked", $"No original entry seed selected automatic guardian {action.Name} in formation {formation}.");
    }
}
