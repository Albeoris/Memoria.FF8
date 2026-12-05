using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;
using Memoria.FF8.Tests;

namespace Memoria.FF8.App.Tests;

public sealed class NativeBattleFixedVibrationTests
{
    [Fact]
    public void Installed_actor_director_81_plays_the_original_motor_sequence_and_retains_its_handle_through_phase_two()
    {
        using GameAssets game = OpenInstalledGame();
        using BattleAssets assets = new(game.GameDirectory);
        BattleNativeAction action = Assert.Single(assets.NativeActions, item => item is { Command: 8, ActionId: 335 });
        Assert.Equal((ushort)81, action.MagicId);
        NativeBattleAiDefinition original = assets.ReadEnemyAi(124, 10);
        Assert.True(original.Abilities[16 * original.LevelBand + 4] is { Command: 8, Id: 335, Sequence: 23 });
        BattleDefinition definition = NativeBattleRegionalMonsterPresentationTests.CreateDefinition(game, assets, 124, 10, 4, original, action, out NativeBattleGraphicsDefinition graphics);
        // The two-actor component retains the original model and placement in graphics, with one compact logical enemy slot.
        definition = definition with { Combatants = [definition.Combatants[0], definition.Combatants[1] with { SceneSlot = 0 }] };
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.Normal, graphics);
        BattlePresentationProcess presentation = battle.Presentation!;

        AdvanceUntil(battle, () => presentation.Memory.RequireActorDirector(81).Word(0x52) != 0, 2048);
        NativeBattleOriginalEffectState effect = Assert.IsType<NativeBattleOriginalEffectState>(presentation.Graphics.OriginalEffect);
        Assert.Equal(0x7A51B0u, effect.Binding.Entry);
        NativeBattleActorDirectorState director = presentation.Memory.RequireActorDirector(81);
        Assert.Equal((short)1, director.Word(0x40));
        Assert.Equal((short)32, director.Word(0x52));

        AssertSamples(battle, [192, 224, 224, 160, 136, 112, 98, 84, 70, 56, 42, 28, 14, 0, 0]);
        Assert.False(battle.NativeVibrationProcess!.IsPlaying(director.Word(0x52)));
        AdvanceUntil(battle, () => presentation.Memory.RequireActorDirector(81).Word(0x44) == 2, 128);
        Assert.Equal(director.Word(0x52), presentation.Memory.RequireActorDirector(81).Word(0x52));
        Assert.Equal(new NativeVibrationPort(0, 0, true), battle.NativeVibrationProcess!.Ports[0]);
    }

    [Fact]
    public void Installed_Shiva_uses_the_original_motor_sequence_and_releases_the_active_handle_at_counter_272()
    {
        using GameAssets game = OpenInstalledGame();
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 1, 185, out NativeBattleGraphicsDefinition graphics);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        BattlePresentationProcess presentation = battle.Presentation!;
        AdvanceUntil(battle, () => battle.NativeEntryReady && battle.Combatants.Single(actor => actor.Id == "party").IsReady, 400);
        battle.QueueAction("party", "enemy", BattleAbility.GuardianForce, 1);

        AdvanceUntil(battle, () => presentation.Memory.Shiva?.VibrationHandle is > 0, 2048);
        Assert.Equal((ushort)1, ShivaCounter(presentation));
        int handle = presentation.Memory.Shiva!.VibrationHandle;
        Assert.Equal(32, handle);
        AssertSamples(battle, [96, 92, 88, 86, 82, 80, 76, 72, 70, 66, 64, 60, 56, 54, 50, 48]);

        AdvanceUntil(battle, () => ShivaCounter(presentation) == 272, 384);
        Assert.True(battle.NativeVibrationProcess!.IsPlaying(handle));
        BattleSession fork = battle.ForkForContinuation();
        battle.Tick();
        fork.Tick();

        Assert.Equal((ushort)273, ShivaCounter(presentation));
        Assert.Equal((ushort)273, ShivaCounter(fork.Presentation!));
        Assert.Equal(handle, presentation.Memory.Shiva!.VibrationHandle);
        Assert.False(battle.NativeVibrationProcess!.IsPlaying(handle));
        Assert.Equal(new NativeVibrationPort(0, 0, true), battle.NativeVibrationProcess.Ports[0]);
        Assert.Equivalent(battle.NativeVibrationProcess, fork.NativeVibrationProcess, strict: true);
    }

    private static GameAssets OpenInstalledGame()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(directory is not null && Directory.Exists(directory), "Select installed original resources with MEMORIA_FF8_GAME_DIR.");
        return new(directory!);
    }

    private static void AdvanceUntil(BattleSession battle, Func<bool> reached, int maximumCallbacks)
    {
        for (int callback = 0; callback < maximumCallbacks && !reached(); callback++)
        {
            battle.Tick();
        }
        Assert.True(reached(), "The expected native callback boundary was not reached.");
    }

    private static void AssertSamples(BattleSession battle, ReadOnlySpan<byte> expected)
    {
        for (int sample = 0; sample < expected.Length; sample++)
        {
            NativeVibrationPort port = battle.NativeVibrationProcess!.Ports[0];
            Assert.Equal(new NativeVibrationPort(expected[sample], 0, true), port);
            if (sample < expected.Length - 1)
            {
                battle.Tick();
            }
        }
    }

    private static ushort ShivaCounter(BattlePresentationProcess presentation)
    {
        NativeBattleOriginalEffectState effect = Assert.IsType<NativeBattleOriginalEffectState>(presentation.Graphics.OriginalEffect);
        Assert.Equal(0x5C0D50u, effect.Binding.Entry);
        NativeBattleModulePoolTask primary = effect.Pools[1].Slots[0];
        Assert.Equal(0x5C0F30u, primary.Callback);
        return primary.ReadWord(0x0C);
    }
}
