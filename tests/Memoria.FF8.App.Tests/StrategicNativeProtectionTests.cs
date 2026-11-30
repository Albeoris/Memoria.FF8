using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class StrategicNativeProtectionTests
{
    [Fact]
    public void ProtectSavesAnAllyFromTheNextNativeHitAndTheOriginalPartyWins()
    {
        string manifest = TestResources.FixturePath("App.Tests.StrategicNativeProtectionTests.1");
        AutoPlayRunState saved = JsonSerializer.Deserialize<AutoPlayRunState>(File.ReadAllBytes(manifest), AutoPlayController.JsonOptions)!;
        string snapshot = Path.Combine(Path.GetDirectoryName(manifest)!, saved.Snapshot!);
        AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshot, saved.SnapshotIndexSha256);
        GameState original = AutoPlayCheckpointStore.Load(snapshot);
        BattleEncounterOccurrence occurrence = Assert.IsType<BattleEncounterOccurrence>(original.PendingBattleEncounter);
        Assert.Equal(175, occurrence.Formation);
        Assert.Null(original.Battle);

        string directory = TestResources.GameDirectory;
        string output = TestResources.ArtifactFile("selected-strategic-protection");
        string mods = Path.Combine(output, "mods");
        Directory.CreateDirectory(mods);
        File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        using GameResourceHost resources = new(directory, applicationBaseDirectory: output, watch: false, resourceLanguage: "en", modLocations: new ModDirectories(mods, [mods], mods, mods), connectEncounterMods: true);
        using GameAssets selected = new(directory, resources: resources.Resources);
        Assert.Equal(original.CharacterVitals!.KernelSha256, selected.ReadNewGameCharacterVitals().KernelSha256);
        GameSession session = new(original);
        using GameWorld world = new(session, directory, resources: resources.Resources, readSceneMods: () => resources.SceneMods, modelOverrides: resources, readGameplayPolicy: () => resources.GameplayPolicy, applyEncounterMods: resources.ApplyEncounterMods);
        world.EnsureField();
        NativeBattleCompletion owner = Assert.IsType<NativeBattleCompletion>(world.Events.PendingInteractiveBattle);
        Assert.Equal((769, 1062L, 21, 189, 3885), (owner.FieldId, owner.Frame, owner.ObjectId, owner.ScriptId, owner.Operation));
        Assert.Equal<long?>(4231028, owner.BattleClockCallsAtEntry);
        world.ApplyBattleInput(new(BattleInputKind.StartEncounter, Mode: saved.StrategicBattleAtbMode!.Value, NativeSeed: checked((byte)saved.Seed)));
        BattleSession battle = Assert.IsType<BattleSession>(world.Battle);
        BattleCombatant rinoa = Assert.Single(battle.Combatants, actor => actor.Id == "party-4");

        HashSet<int> uses = saved.StrategicCombatActions ?? [];
        TimeSpan elapsed = BattlePresentationTiming.ElapsedForCallbacks(1);
        List<BattleInput> protect = [];
        (long Frame, int Hp)? protectedRinoa = null;
        bool sawBio = false;
        for (int step = 0; step < 15000 && ReferenceEquals(world.Battle, battle); step++)
        {
            uses.UnionWith(battle.StrategicAutoPlayCompletedUses);
            BattleInput input = battle.PlanStrategicAutoPlayInput(uses);
            if (input.Kind != BattleInputKind.Tick)
            {
                if (input is { Ability: BattleAbility.Magic, ActionId: 29 })
                {
                    protect.Add(input);
                }
                world.ApplyBattleInput(input);
            }
            if (battle.Outcome == BattleOutcome.Active || input.Kind == BattleInputKind.Tick)
            {
                battle.AdvanceNativeGraphicsPresentation(elapsed);
                if ((rinoa.NativeStatus1 & 0x20) != 0)
                {
                    protectedRinoa ??= (battle.Frame, rinoa.CurrentHp);
                }
                sawBio |= battle.Presentation?.Graphics?.OriginalEffect?.Binding.Effect == 22;
                world.SynchronizeBattlePresentation();
            }
        }

        Assert.Equal(BattleOutcome.Victory, battle.Outcome);
        Assert.Null(world.Battle);
        Assert.True(sawBio);
        Assert.True(protectedRinoa.HasValue);
        BattleEvent blow = battle.Events.First(entry => entry.Frame > protectedRinoa.Value.Frame && entry is { Kind: "Damage", ActorId: "enemy-1", TargetId: "party-4", ProtectMitigatesDamage: true });
        Assert.InRange(protectedRinoa.Value.Hp - blow.Amount, 1, blow.Amount);
        Assert.Equal(new[] { "party-3", "party-5" }, protect.Select(input => input.ActorId));
        foreach (int row in new[] { 3, 5 })
        {
            Assert.Equal(original.CharacterVitals.GetMagicCount(row, 29) - 1, session.State.CharacterVitals!.GetMagicCount(row, 29));
        }
        Assert.All(battle.Combatants.Where(actor => actor.IsPlayer && actor.IsActive), actor => Assert.True(actor.IsAlive));
        Assert.Equal(new NativeLastBattle(occurrence.OccurrenceId, 175, 4), session.State.LastNativeBattle);
        Assert.Equal(original.AppliedBattleResultIds.Append(occurrence.OccurrenceId), session.State.AppliedBattleResultIds);
        Xunit.TestContext.Current.TestOutputHelper?.WriteLine($"Victory at {battle.Frame}. Rinoa received Protect at {protectedRinoa.Value.Frame} and survived the next Leader hit with {protectedRinoa.Value.Hp - blow.Amount} HP.");
    }
}
