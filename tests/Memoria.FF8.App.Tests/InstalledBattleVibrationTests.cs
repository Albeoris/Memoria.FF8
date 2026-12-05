using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleVibrationTests
{
    [Theory]
    [InlineData(0, 116)]
    [InlineData(1, 185)]
    [InlineData(2, 201)]
    [InlineData(5, 325)]
    public void Ordinary_guardian_cast_runs_its_owned_vibration_callback_and_continues_the_same_samples_after_fork(int guardian, ushort effect)
    {
        using GameAssets game = new(TestResources.GameDirectory);
        using BattleAssets assets = new(game.GameDirectory);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, guardian, effect, out NativeBattleGraphicsDefinition graphics);
        BattleSession original = new(definition, BattleAtbMode.TurnBased);
        original.AttachPresentation(new(definition, graphics) { VibrationProfiles = game.ReadVibrationProfiles() });
        original.ConfigureDiagnosticScheduling(holdEnemyCommands: true, readinessActorId: "party");
        for (int callback = 0; callback < 400 && (!original.NativeEntryReady || !original.CanChoosePlayerCommand("party")); callback++)
        {
            original.Tick();
        }
        Assert.True(original.CanChoosePlayerCommand("party"));
        original.QueueAction("party", "enemy", BattleAbility.GuardianForce, guardian);

        VibrationProfileCatalog profiles = VibrationProfileCatalog.BuiltIn;
        NativeVibrationBank bank = Assert.IsType<NativeVibrationBank>(profiles.GetBattleEffect(effect));
        NativeVibrationProcessState expected = NativeVibrationProcessState.FromColdProcess().Enqueue(bank, 1, 128).State;
        NativeVibrationSlot started = expected.Slots[0];
        bool active = false;
        int handle = 0;
        for (int callback = 0; callback < 1200 && handle == 0; callback++)
        {
            original.Tick();
            active |= original.Presentation!.Graphics.OriginalEffect is { Binding.Effect: var selected, ReturnedDescriptor: > 0 } && selected == effect;
            NativeVibrationProcessState vibration = original.NativeVibrationProcess!;
            NativeVibrationSlot? slot = vibration.Slots.FirstOrDefault(slot => slot.Priority == 128);
            if (slot is not null)
            {
                Assert.True(active);
                Assert.Equal(started.A.Bytes.ToArray(), slot.A.Bytes.ToArray());
                if (started.B.Length > 0)
                {
                    Assert.Equal(started.B.Bytes.ToArray(), slot.B.Bytes.ToArray());
                }
                handle = slot.Generation * 16 | slot.Id;
            }
        }
        Assert.NotEqual(0, handle);
        BattleSession restored = original.ForkForContinuation();
        for (int sample = 0; sample < 8; sample++)
        {
            expected = expected.PublishBattle(profiles, [], paused: false, resumed: false);
            NativeVibrationProcessState actual = original.NativeVibrationProcess!;
            Assert.True(actual.IsPlaying(handle));
            Assert.Equal(expected.Ports[0], actual.Ports[0]);
            Assert.Equal(JsonSerializer.Serialize(actual), JsonSerializer.Serialize(restored.NativeVibrationProcess));
            if (sample < 7)
            {
                original.Tick();
                restored.Tick();
            }
        }
    }

    [Theory]
    [InlineData(327, 0)]
    [InlineData(328, 1)]
    [InlineData(329, 2)]
    [InlineData(330, 3)]
    public void Installed_gilgamesh_director_selects_its_retained_variant_vibration_bank(ushort effect, int variant)
    {
        string directory = TestResources.GameDirectory;
        GameSession session = GameWorld.CreateColdProcess(directory);
        session.StartNewGame();
        using GameWorld world = new(session, directory);
        BattleSession battle = NativeBattleComponentSourceTests.PrepareComponentSource(world, NativeBattleComponentSourceTests.CreateComponentRequest(effect));
        NativeVibrationBank bank = Assert.IsType<NativeVibrationBank>(VibrationProfileCatalog.BuiltIn.GetBattleEffect(effect, variant));
        NativeVibrationSlot expected = NativeVibrationProcessState.FromColdProcess().Enqueue(bank, 1, 128).State.Slots[0];
        for (int callback = 0; callback < 180; callback++)
        {
            battle.Tick();
            NativeBattleGilgameshProcess? director = battle.Presentation!.Memory.Gilgamesh;
            if (director?.VibrationHandle is int handle && battle.NativeVibrationProcess!.IsPlaying(handle))
            {
                Assert.Equal(variant, director.Variant);
                Assert.Equal(expected.A.Bytes.ToArray(), battle.NativeVibrationProcess.Slots[handle & 3].A.Bytes.ToArray());
                return;
            }
        }
        Assert.Fail("The installed Gilgamesh director did not reach its vibration start.");
    }
}
