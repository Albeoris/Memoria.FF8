using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledRefinementUnlockResultTests
{
    [Fact]
    public void InstalledRuleShowsTwoDistinctRecipeRowsAfterRestoringTheVictory()
    {
        string? profileDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_REFINEMENT_UNLOCK_PROFILE_ROOT");
        Assert.SkipUnless(Directory.Exists(profileDirectory), "Configure a verified installed refinement-unlock profile.");
        string directory = TestResources.GameDirectory;
        string mods = Path.Combine(profileDirectory!, "Mods");
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(directory, applicationBaseDirectory: profileDirectory, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(profileDirectory!, "Official"));
        Assert.True(host.GameplayPolicy.MenuRules.RequireLearnedGuardianRefinementLevel);
        NativeRefinementUnlockRule rule = Assert.IsType<NativeRefinementUnlockRule>(host.GameplayPolicy.MenuRules.RefinementUnlockNotification);
        Assert.Equal(2, rule.MaximumNoticesPerGuardian);
        using GameAssets assets = new(directory, resources: host.Resources);
        const int thunderRefine = 97;
        const int guardian = 0;
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(guardian);
        if ((vitals.Records[0].Junction.GuardianForces & (1 << guardian)) == 0)
        {
            vitals = vitals.ToggleGuardianForceJunction(0, guardian);
        }
        NativeCharacterVital owner = vitals.Records[0];
        vitals.Records[0] = owner with { Experience = NativeStatDefinitions.ExperienceForLevel(25, vitals.Definitions.Characters[owner.CharacterId]) };
        vitals = vitals.RebuildParty().Rest();
        uint threshold = NativeStatDefinitions.ExperienceForLevel(18, vitals.Definitions.GuardianForces[guardian]);
        vitals.GuardianForces[guardian] = vitals.GuardianForces[guardian] with
        {
            Experience = threshold - 1,
            LearnedBank = vitals.GuardianForces[guardian].LearnedBank.Add(thunderRefine)
        };
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld setup = new(session, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        setup.EnsureField();
        session.SetCharacterVitals(vitals);
        const ushort formation = 512;
        BattleSession active = setup.PrepareBattleEntry(formation, 0, 0, BattleAtbMode.Normal).Battle;
        Assert.Equal(rule, active.ReadDefinition().RefinementUnlockNotification);
        active.ConfigureDiagnosticScheduling(holdEnemyCommands: true);
        for (int frame = 0; frame < 1200 && active.Outcome == BattleOutcome.Active; frame++)
        {
            BattleCombatant? player = active.ReadyPlayerCommandOrder.FirstOrDefault();
            BattleCombatant? enemy = active.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
            if (player is not null && enemy is not null)
            {
                enemy.CurrentHp = 1;
                active.QueueAttack(player.Id, enemy.Id);
            }
            active.Tick();
        }
        Assert.Equal(BattleOutcome.Victory, active.Outcome);
        BattleSnapshot completed = active.CaptureForContinuation();
        BattleEncounterOccurrence occurrence = new("refinement-unlock-result", formation, setup.BattleResources.FormationSourceHash(formation), SceneKind.Field, session.State.FieldId, 0, new string('A', 64), null);
        session.SetPendingBattleEncounter(occurrence);
        session.SetLiveBattle(active);
        GameState settlement = session.State with { Battle = completed, NativeBattleMemory = active.CaptureRetainedBattleMemory(completed, assets.NativeExecutableHash) };
        GameSession continued = new(settlement);
        using GameWorld world = new(continued, directory, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
        BattleSession restored = Assert.IsType<BattleSession>(world.Battle);
        BattleRewardSummary preview = world.PreviewBattleRewards();
        Assert.Equal(new[]
        {
            new BattleRefinementUnlock(guardian, thunderRefine, 1, 0, 8),
            new BattleRefinementUnlock(guardian, thunderRefine, 2, 0, 8)
        }, preview.RefinementUnlocks);
        Assert.Equal(JsonSerializer.Serialize(preview), JsonSerializer.Serialize(world.PreviewBattleRewards()));
        Assert.Null(world.LastBattleRewards);

        LiveMenuCatalog names = LiveMenuCatalog.ReadInstalled(assets);
        BattleHudController hud = new(restored, (_, _) => { }, () => { }, () => { }, previewRewards: world.PreviewBattleRewards, guardianForceName: id => names.GuardianForceName(id)!, itemName: id => names.ItemName(id)!);
        hud.ConfigureResults(world.BattleResources.ReadNativeGlobalBattleMessages(), magicName: id => names.MagicName(id)!, language: () => "en");
        for (int page = 0; page < 12 && hud.ResultRefinementUnlockNotice() is null; page++)
        {
            hud.AdvancePresentation(TimeSpan.FromSeconds(10));
            hud.ConfirmResult();
        }
        Assert.Equal("Quezacotl can now refine Thundara!", hud.ResultRefinementUnlockNotice());
        hud.AdvancePresentation(TimeSpan.FromSeconds(1));
        hud.ConfirmResult();
        Assert.Equal("Quezacotl can now refine Thundara!", hud.ResultRefinementUnlockNotice());

        BattleResult result = world.CaptureBattleOutcome(restored, occurrence);
        world.ApplyBattleResult(occurrence, result);
        Assert.Equal(JsonSerializer.Serialize(preview), JsonSerializer.Serialize(world.LastBattleRewards));
        Assert.True(continued.State.CharacterVitals!.GuardianForces[guardian].Experience >= threshold);
        Assert.Throws<InvalidOperationException>(() => world.ApplyBattleResult(occurrence, result));
    }
}
