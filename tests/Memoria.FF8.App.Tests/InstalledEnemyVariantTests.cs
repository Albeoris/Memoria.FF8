using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledEnemyVariantTests
{
    [Fact]
    public void InstalledVariantUsesOneRollForDuplicateSpeciesAndRestoresWithoutReroll()
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods) && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mods))!, "Official")), "Requires an installed compatibility fixture with an offline release index.");
        string root = Path.GetDirectoryName(Path.GetFullPath(mods!))!;
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, root, watch: false, resourceLanguage: "en", modLocations: new(mods!, [], mods!, mods!), compatibilityCatalogDirectory: Path.Combine(root, "Official"));
        BattleEnemyVariantResources? authored = BattleEnemyVariantResources.Read(host.Resources);
        Assert.SkipUnless(authored is not null && authored.Rules.EligibleModels.Contains(18), "Fixture must include the authenticated enemy variants.");
        uint positiveSeed = Enumerable.Range(0, 10000).Select(seed => (uint)seed).First(seed =>
        {
            _ = BattleEnemyVariantRandom.Seed(seed).DrawPercent(out double sample);
            return sample < authored!.Rules.BaseChance;
        });
        GameState field = ExpandedBattleEffectMatrixTests.PrepareField(directory, selectedResources: host.Resources);
        GameSession session = new(field with { EnemyVariantRandom = BattleEnemyVariantRandom.Seed(positiveSeed) });
        session.SetExamTimer(session.ExamTimer!.SetRemaining(600));
        using GameWorld world = new(session, directory, resources: host.Resources, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
        ExpandedBattleInstalledEntry.Prepare(world, session, _ => { }, formation: 89, allies: 3, additionalEnemies: 0);
        BattleSession active = ExpandedBattleInstalledEntry.Start(world);

        BattleCombatant[] bats = active.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive).ToArray();
        Assert.Equal(4, bats.Length);
        Assert.All(bats, bat => Assert.Equal(18, bat.ModelId));
        Assert.True(active.IsEnemyVariant(18));
        Assert.Equal(2, active.EnemyVariants!.Random.NextIndex);
        Assert.Single(active.EnemyVariants.Selections);

        BattleSession restored = active.ForkForContinuation();
        Assert.True(restored.IsEnemyVariant(18));
        Assert.Equal(JsonSerializer.Serialize(active.EnemyVariants), JsonSerializer.Serialize(restored.EnemyVariants));
        Assert.Equal(JsonSerializer.Serialize(active.Capture().Random), JsonSerializer.Serialize(restored.Capture().Random));
    }
}
