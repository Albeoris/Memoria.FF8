using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledReflectBarrierTests
{
    [Theory]
    [InlineData(false, 359)]
    [InlineData(true, 359)]
    [InlineData(true, 361)]
    [InlineData(true, 362)]
    public void InstalledStatusBarrierShattersOnItsSelectedContact(bool charged, int effect)
    {
        string? profile = Environment.GetEnvironmentVariable(charged ? "MEMORIA_FF8_BARRIER_PROFILE_ROOT" : "MEMORIA_FF8_REFLECT_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profile), "Configure the optional installed barrier profile.");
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
        BattleDefinition definition = battle.ReadDefinition();
        Assert.Equal(!charged, definition.Tuning.ConsumeReflectOnBounce);
        if (charged)
        {
            Assert.Equal(new NativeBattleBarrierLimits(3, 3, 1), definition.NativeDamageStages!.BarrierLimits);
        }
        NativeBattleStatusBarrier barrier = Assert.Single(assets.ReadNativeBattleGraphicsRules().StatusBarriers, candidate => candidate.ImpactEffect == effect);
        Assert.Equal(charged, barrier.ImpactOnBreakOnly);
        Assert.Equal(effect == 359, barrier.ShowDome);
        const string caster = "party-0";
        WaitForCommand();
        BattleCombatant actor;
        uint mask = 1u << barrier.BattleStatusBit;
        if (effect == 359)
        {
            BattlePartyModelOwner owner = battle.ReadBattlePresentationRoster().Owners.OfType<BattlePartyActorModel>().First();
            actor = battle.Combatants.Single(combatant => combatant.Id == caster);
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
            Assert.NotEqual(0u, actor.NativeStatus1 & mask);
            Assert.NotNull(battle.Presentation!.Graphics.ActorModels.Get(owner).StatusBarrierAngles);
            battle.QueueAction(caster, caster, BattleAbility.Magic, fire);
        }
        else
        {
            // Begin on the last charge and stop the enemy so the physical contact is guaranteed.
            actor = battle.Combatants.First(combatant => !combatant.IsPlayer && combatant.IsActive && combatant.IsAlive);
            actor.NativeStatus1 |= mask | 8;
            actor.NativeBarrierHits = effect == 361 ? new(2, 0, 0) : new(0, 2, 0);
            if (effect == 361)
            {
                battle.QueueAttack(caster, actor.Id);
            }
            else
            {
                battle.QueueAction(caster, actor.Id, BattleAbility.Magic, fire);
            }
        }
        BattleSession? restored = null;
        bool shards = false;
        for (int tick = 0; tick < 2000; tick++)
        {
            battle.Tick();
            restored?.Tick();
            var graphics = battle.Presentation!.Graphics;
            shards |= graphics.PrimitiveFrame!.LastCommands.Any(item => item.Command.PilotGeometry?.Identity.Effect == effect);
            if (restored is null && shards)
            {
                restored = battle.ForkForContinuation();
            }
            if (restored is not null && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.Presentation.CaptureSnapshot().EntityShatters.IsEmpty)
            {
                break;
            }
        }
        Assert.True(shards, $"Expected shatter {effect} on {actor.Id}, status {actor.NativeStatus1:X8}, counters {actor.NativeBarrierHits}.");
        Assert.NotNull(restored);
        Assert.Equal(0u, actor.NativeStatus1 & mask);
        if (effect == 359)
        {
            Assert.Single(battle.Events, entry => entry.Kind == "Reflect" && entry.TargetId == caster);
        }
        Assert.DoesNotContain(battle.Presentation!.Graphics.ModuleDraws, draw => draw is { Kind: NativeBattleModuleDrawKind.Defensive, Phase: 7, Scale: 5120 });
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
