using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledReflectBarrierTests
{
    [Fact]
    public void CastingReflectAndFireShowsThenShattersTheTargetsBarrier()
    {
        string? profile = Environment.GetEnvironmentVariable("MEMORIA_FF8_REFLECT_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure a verified installed single-use reflection profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profile!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profile, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profile, "Official"));
        using GameAssets assets = new(directory, resources: host.Resources, modelOverrides: host);
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld world = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        world.EnsureField();
        var spells = world.BattleResources.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic).ToArray();
        int reflect = Assert.Single(spells, spell => spell.Name == "Reflect").Id;
        int fire = Assert.Single(spells, spell => spell.Name == "Fire").Id;
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(0);
        if ((vitals.Records[0].Junction.GuardianForces & 1) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(0, 0);
        }
        vitals = vitals.TeachGuardianForceAbility(0, 20).SetJunctionAbility(0, 0, 20, true).AddMagicUnit(0, reflect, out _).AddMagicUnit(0, fire, out _);
        session.SetCharacterVitals(vitals);
        BattleSession battle = world.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        battle.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        Assert.True(battle.ReadDefinition().Tuning.ConsumeReflectOnBounce);
        NativeBattleStatusBarrier barrier = Assert.Single(assets.ReadNativeBattleGraphicsRules().StatusBarriers);
        Assert.Equal((ushort)359, barrier.ImpactEffect);
        BattlePartyModelOwner owner = battle.ReadBattlePresentationRoster().Owners.OfType<BattlePartyActorModel>().First();
        const string caster = "party-0";
        BattleCombatant actor = battle.Combatants.Single(combatant => combatant.Id == caster);
        WaitForCommand();
        battle.QueueAction(caster, caster, BattleAbility.Magic, reflect);
        bool drawn = false;
        for (int tick = 0; tick < 2000; tick++)
        {
            battle.Tick();
            var graphics = battle.Presentation!.Graphics;
            drawn |= graphics.ModuleDraws.Any(draw => draw is { Kind: NativeBattleModuleDrawKind.Defensive, Phase: 7, Scale: 5120, Variant: 0 });
            if (drawn && battle.CanChoosePlayerCommand(caster))
            {
                break;
            }
        }
        Assert.True(drawn, "Reflect must produce the persistent resident barrier draw before impact.");
        Assert.NotEqual(0u, actor.NativeStatus1 & 0x80);
        Assert.NotNull(battle.Presentation!.Graphics.ActorModels.Get(owner).StatusBarrierAngles);
        battle.QueueAction(caster, caster, BattleAbility.Magic, fire);
        BattleSession? restored = null;
        bool shards = false;
        for (int tick = 0; tick < 2000; tick++)
        {
            battle.Tick();
            restored?.Tick();
            var graphics = battle.Presentation.Graphics;
            shards |= graphics.PrimitiveFrame!.LastCommands.Any(item => item.Command.PilotGeometry?.Identity.Effect == 359);
            if (restored is null && shards)
            {
                restored = battle.ForkForContinuation();
            }
            if (restored is not null && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation.CaptureSnapshot().EntityShatters.IsEmpty)
            {
                break;
            }
        }
        Assert.True(shards, "Actual reflector contact must publish the selected shatter mesh.");
        Assert.NotNull(restored);
        Assert.Equal(0u, actor.NativeStatus1 & 0x80);
        Assert.Single(battle.Events, entry => entry.Kind == "Reflect" && entry.TargetId == caster);
        Assert.DoesNotContain(battle.Presentation.Graphics.ModuleDraws, draw => draw is { Kind: NativeBattleModuleDrawKind.Defensive, Phase: 7, Scale: 5120 });
        Assert.Equal(battle.Events, restored.Events);
        Assert.Equal(battle.Combatants.Select(combatant => combatant.CurrentHp), restored.Combatants.Select(combatant => combatant.CurrentHp));

        void WaitForCommand()
        {
            for (int tick = 0; tick < 2000 && !battle.CanChoosePlayerCommand(caster); tick++)
            {
                battle.Tick();
            }
            Assert.True(battle.CanChoosePlayerCommand(caster));
        }
    }
}
