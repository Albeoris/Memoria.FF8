using System.Text.Json;
using Bitmap = SkiaSharp.SKBitmap;
using Color = SkiaSharp.SKColor;

using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleRewardPreviewTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    public void PreviewIsPureAndMatchesTheSingleConfirmedRewardCommit(int shivaHpBefore, int shivaHpAfter)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().AcquireGuardianForce(1).AcquireGuardianForce(2).ToggleGuardianForceJunction(0, 1).ToggleGuardianForceJunction(0, 2).RebuildParty().Rest();
        vitals.GuardianForces[1] = vitals.GuardianForces[1] with { HitPoints = checked((ushort)shivaHpBefore) };
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld setup = new(session, assets.GameDirectory, sharedAssets: assets);
        setup.EnsureField();
        session.SetCharacterVitals(vitals);
        BattleSession active = setup.PrepareBattleEntry(512, 0, 0, BattleAtbMode.Normal).Battle;
        string? evidence = Environment.GetEnvironmentVariable("MEMORIA_FF8_ENCOUNTER_FIX_EVIDENCE");
        if (evidence is not null)
        {
            Directory.CreateDirectory(evidence);
            File.WriteAllText(TestResources.ArtifactFile("App.Tests.BattleRewardPreviewTests.1.json"), JsonSerializer.Serialize(active.Capture(), new JsonSerializerOptions { WriteIndented = true }));
        }
        for (int frame = 0; frame < 1000 && active.Outcome == BattleOutcome.Active; frame++)
        {
            BattleCombatant? player = active.ReadyPlayerCommandOrder.FirstOrDefault();
            BattleCombatant? enemy = active.Combatants.FirstOrDefault(actor => !actor.IsPlayer && actor.IsAlive && !actor.Untargetable);
            if (player is not null && enemy is not null)
            {
                // Shorten the combat while earning the defeat and reward through the normal attack.
                enemy.CurrentHp = 1;
                active.QueueAttack(player.Id, enemy.Id);
            }
            active.Tick();
        }
        Assert.Equal(BattleOutcome.Victory, active.Outcome);
        // Preserve the original HP owner while supplying the completed component's death/revival state.
        BattleSnapshot completed = active.CaptureForContinuation();
        completed = completed with { GuardianForces = completed.GuardianForces.Select(gf => gf.Id == 1 ? gf with { HitPoints = checked((ushort)shivaHpAfter) } : gf).ToArray() };
        BattleEncounterOccurrence occurrence = new("reward-preview-component", 512, setup.BattleResources.FormationSourceHash(512), SceneKind.Field, session.State.FieldId, 0, new string('A', 64), null);
        session.SetPendingBattleEncounter(occurrence);
        session.SetLiveBattle(active);
        GameState settlement = session.State with
        {
            Battle = completed,
            NativeBattleMemory = active.CaptureRetainedBattleMemory(completed, assets.NativeExecutableHash)
        };
        session = new GameSession(settlement);
        using GameWorld world = new(session, assets.GameDirectory, sharedAssets: assets);
        active = Assert.IsType<BattleSession>(world.Battle);
        string before = JsonSerializer.Serialize(session.State);
        string preview = JsonSerializer.Serialize(world.PreviewBattleRewards());
        Assert.Equal(preview, JsonSerializer.Serialize(world.PreviewBattleRewards()));
        Assert.Equal(before, JsonSerializer.Serialize(session.State));
        Assert.NotEmpty(world.PreviewBattleRewards().CharacterExperience);
        Assert.NotEmpty(world.PreviewBattleRewards().GuardianForceAbilityPoints);
        Assert.Equal(shivaHpAfter > 0 ? new[] { 1, 2 } : new[] { 2 }, world.PreviewBattleRewards().GuardianForceAbilityPoints.Keys.Order());
        Assert.Null(world.LastBattleRewards);
        if (evidence is not null)
        {
            File.WriteAllText(Path.Combine(evidence, $"formation512-victory-frame{active.Frame}.json"), JsonSerializer.Serialize(active.Capture(), new JsonSerializerOptions { WriteIndented = true }));
            using BattleAssets battles = new(assets.GameDirectory);
            BattleDefinition display = active.Capture().Definition;
            BattleScenePresentation scene = new(battles, display);
            using Bitmap bitmap = new(1280, 896, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Unpremul);
            using (BattlePreviewCanvas canvas = new(bitmap, assets.GameDirectory))
            {
                canvas.DrawRgba(scene.Render(active, 1280, 896), 1280, 896, new UiRect(0, 0, 1280, 896));
                BattleHudController hud = new(active, active.QueueAttack, () => { }, () => active.AdvanceTurn(), previewRewards: world.PreviewBattleRewards, guardianForceName: id => id == 1 ? "Shiva" : "Ifrit", itemName: id => display.NativeItemNames[id]!, cardName: id => display.NativeCardNames[id]!);
                hud.ConfigureResults(battles.ReadNativeGlobalBattleMessages());
                hud.AdvancePresentation(TimeSpan.FromSeconds(16.0 / BattlePresentationTiming.CallbacksPerSecond + 0.000001));
                UiView view = hud.BuildView();
                view.Resize(1280, 896);
                view.Draw(canvas, new UiTheme());
            }
            bitmap.SavePng(TestResources.ArtifactFile("App.Tests.BattleRewardPreviewTests.2.png"));
        }
        BattleResult result = world.CaptureBattleOutcome(world.Battle!, occurrence);
        world.ApplyBattleResult(occurrence, result);
        Assert.Equal(shivaHpAfter, session.State.CharacterVitals!.GuardianForces[1].HitPoints);
        Assert.Equal(preview, JsonSerializer.Serialize(world.LastBattleRewards));
        string committed = JsonSerializer.Serialize(session.State);
        Assert.Throws<InvalidOperationException>(() => world.ApplyBattleResult(occurrence, result));
        Assert.Equal(committed, JsonSerializer.Serialize(session.State));
    }
}
