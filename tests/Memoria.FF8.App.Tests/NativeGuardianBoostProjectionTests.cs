using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class NativeGuardianBoostProjectionTests
{
    [Fact]
    public void InstalledBoostProfileRetainsItsInputAndWindowAcrossAnActiveContinuation()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods) && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mods))!, "Official")), "Requires an installed compatibility fixture with an offline release index.");
        string root = Path.GetDirectoryName(Path.GetFullPath(mods!))!;
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, root, watch: false, resourceLanguage: "en", modLocations: new(mods!, [], mods!, mods!), compatibilityCatalogDirectory: Path.Combine(root, "Official"));
        NativeGuardianBoostProfile? profile = NativeGuardianBoostResources.Read(host.Resources);
        Assert.SkipUnless(profile is not null, "Fixture must include the authenticated Boost profile.");
        if (profile.StepsPerSecond == 30)
        {
            Assert.Equal((byte)45, profile.Start);
            Assert.Equal((short)15, profile.MinimumSafe);
            Assert.Equal((short)14, profile.MinimumRed);
            Assert.Equal((byte)10, profile.WarningSteps);
            Assert.True(profile.FadeWarning);
            Assert.Equal(new byte?[] { 12, 10, 10, 9, 9, 9, 9, 10 }, profile.Tiers.Select(tier => tier.WarningSteps).ToArray());
        }
        else
        {
            Assert.Equal(15, profile.StepsPerSecond);
            Assert.Equal((byte)40, profile.Start);
            Assert.Equal((short)4, profile.MinimumSafe);
            Assert.Equal((short)6, profile.MinimumRed);
            Assert.Equal(9, profile.Tiers.Length);
            Assert.False(profile.FadeWarning);
        }
        Assert.Equal((byte)40, profile.Reset);
        Assert.Equal((byte)250, profile.Maximum);
        Assert.Equal((byte)100, profile.Unused);
        Assert.True(profile.ShowBase);
        using GameAssets game = new(directory, resources: host.Resources);
        using BattleAssets assets = new(directory, host.Resources, host);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 0, 116, out NativeBattleGraphicsDefinition graphics);
        definition = definition with { GuardianBoostProfile = profile, ActionDefinitions = [definition.ActionDefinitions[0] with { NativeGuardianBoostAvailable = true }] };
        BattleSession live = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        for (int callback = 0; callback < 400 && (!live.NativeEntryReady || !live.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
        {
            live.Tick();
        }
        live.QueueAction("party", "enemy", BattleAbility.GuardianForce, 0);
        live.PublishNativeGuardianBoostMappedButtons(0x100);
        for (int callback = 0; callback < 1200 && live.NativeGuardianBoost is not { Phase: 4, InputGrace: > 1 }; callback++)
        {
            live.Tick();
        }
        Assert.Equal(30, live.Presentation!.HostRate);
        NativeBattleGuardianBoost before = Assert.IsType<NativeBattleGuardianBoost>(live.NativeGuardianBoost);
        Assert.Equal((byte)4, before.Phase);
        Assert.Equal((sbyte)1, before.Window);
        Assert.Equal((ushort)profile.Start, before.DisplayPercent);
        Assert.Equal(profile.StepsPerSecond == 30 ? (byte?)12 : null, before.WarningSteps);
        Assert.Equal((ushort)0, before.Percent);
        Assert.True(live.PressNativeGuardianBoost());
        BattleSession restored = live.ForkForContinuation();
        Assert.True(restored.NativeGuardianBoost!.PendingPress);
        live.Tick();
        restored.Tick();
        Assert.Equal((ushort)(profile.Start + 1), live.NativeGuardianBoost!.Percent);
        Assert.Equal(live.NativeGuardianBoost, restored.NativeGuardianBoost);
        Assert.Equal(live.Capture().NativeBattleUiRandom, restored.Capture().NativeBattleUiRandom);
    }

    [Fact]
    public void Boost_uses_the_selected_guardians_learned_modifier_flag_and_original_kernel_timers()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        using BattleAssets resources = new(assets.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        int bit = Assert.Single(Enumerable.Range(19, 9), index => (vitals.Definitions.GuardianForceModifiers[index - 19].Flags & 1) != 0);
        NativeGuardianForceVital gf = vitals.GuardianForces[0];
        vitals.GuardianForces[0] = gf with { LearnedBank = gf.LearnedBank with { High = gf.LearnedBank.High & ~(1UL << bit) } };
        BattleActionDefinition before = Assert.Single(BattlePartyProjection.CreateActions(vitals, resources.ActionDefinitions), action => action.Ability == BattleAbility.GuardianForce && action.Id == 0);
        Assert.False(before.NativeGuardianBoostAvailable);
        vitals.GuardianForces[0] = gf with { LearnedBank = gf.LearnedBank with { High = gf.LearnedBank.High | (1UL << bit) } };
        BattleActionDefinition after = Assert.Single(BattlePartyProjection.CreateActions(vitals, resources.ActionDefinitions), action => action.Ability == BattleAbility.GuardianForce && action.Id == 0);
        Assert.True(after.NativeGuardianBoostAvailable);
        BattleNativeAction native = after.NativeAction!;
        NativeBattleGuardianBoost widget = NativeBattleGuardianBoost.Register(native.RawRecord[128], native.RawRecord[129], after.NativeGuardianBoostAvailable!.Value);
        Assert.Equal(15 * native.RawRecord[128], widget.WindowRemaining);
        Assert.Equal(15 * native.RawRecord[129], widget.Remaining);
        Assert.True(widget.Enabled);
        Assert.Equal(before.NativeAction, after.NativeAction);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(gf), System.Text.Json.JsonSerializer.Serialize(assets.ReadNewGameCharacterVitals().GuardianForces[0]));
    }
}
