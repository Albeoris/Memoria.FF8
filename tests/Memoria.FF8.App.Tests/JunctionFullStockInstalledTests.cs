using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionFullStockInstalledTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_DIR")]
    public void PackageChangesProjectedStatsWithoutChangingSavedMagic(string installationVariable)
    {
        string? configured = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(configured), $"Configure {installationVariable} to run this installed game check.");
        string directory = configured!;
        string root = Directory.CreateTempSubdirectory("ff8-junction-stock-").FullName;
        try
        {
            string mods = Path.Combine(root, "Mods");
            string package = Path.Combine(mods, "Memoria", "fixture-stock-rule");
            Directory.CreateDirectory(Path.Combine(package, "gameplay"));
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"fixture-stock-rule","name":"Fixture stock rule","package":"Gameplay","description":{"en":"A fixture for junction calculations."}}""");
            File.WriteAllText(Path.Combine(package, "gameplay", "battle-draw.json"), """{"schemaVersion":1,"junctionFullStockAt":90,"requireFieldMagicForSpell":true}""");
            File.WriteAllText(Path.Combine(package, "gameplay", "status-timing.json"), """
                {
                  "schemaVersion": 1,
                  "atb": { "gaugeSpeedBias": 3, "participantSpeedBias": 40 },
                  "statusDuration": { "speedBias": 2, "multiplier": 3 },
                  "inclusiveLowHitPointThreshold": true,
                  "hideCurseInJunctionDefense": true,
                  "suppressLevelUpBonusFlags": [128, 512],
                  "enemyFormationHp": [{ "originalFirstModel": 71, "specialEncounter": 924, "specialCoefficient": 18, "otherCoefficient": 0 }],
                  "readEnemyVitZeroResistance": true
                }
                """);
            using GameAssets originalAssets = new(directory);
            Assert.Null(originalAssets.ReadNewGameCharacterVitals().Definitions.JunctionFullStockAt);
            using GameResourceHost host = new(directory, applicationBaseDirectory: root, watch: false, modLocations: new ModDirectories(mods, [], mods, mods));
            const string id = "Memoria/fixture-stock-rule";
            Assert.Contains(host.Mods.Catalog.Packages, candidate => candidate.Id == id && candidate.Status == ModEffectiveStatus.Active);
            Assert.Equal(new BattleAtbTimingRule(3, 40), host.GameplayPolicy.StatusTimingPolicy?.Atb);
            Assert.Equal(new BattleStatusDurationRule(2, 3), host.GameplayPolicy.StatusTimingPolicy?.StatusDuration);
            Assert.True(host.GameplayPolicy.StatusTimingPolicy?.ReadEnemyVitZeroResistance == true);
            Assert.Equal((byte)18, host.GameplayPolicy.StatusTimingPolicy?.SelectEnemyFormationHpCoefficient(924, 71));
            Assert.Equal((byte)0, host.GameplayPolicy.StatusTimingPolicy?.SelectEnemyFormationHpCoefficient(923, 71));
            using GameAssets selectedAssets = new(directory, resources: host.Resources);
            NativeCharacterVitals vitals = selectedAssets.ReadNewGameCharacterVitals();
            Assert.Equal(90, vitals.Definitions.JunctionFullStockAt);
            Assert.True(vitals.Definitions.InclusiveLowHitPointThreshold);
            Assert.True(vitals.Definitions.HideCurseInJunctionDefense);
            Assert.Equal(0x280u, vitals.Definitions.SuppressedLevelUpBonusFlags);
            BattlePlayerStatReader reader = new(selectedAssets.ReadResource(new ResourceKey("main/kernel.bin")));
            BattleNativePlayerStatRules selected = reader.ReadRules(vitals, 0);
            const byte spell = 1;
            selected = selected with { MagicJunctions = [.. Enumerable.Repeat(spell, 19), (byte)0] };
            BattleNativePlayerStatRules original = selected with { SavedDefinitions = selected.SavedDefinitions with { JunctionFullStockAt = null } };
            NativeMagicStock[] ninety = [new(spell, 90)];
            NativeMagicStock[] eightyNine = [new(spell, 89)];
            NativeMagicStock[] full = [new(spell, 100)];
            BattleNativeCharacterGrowth growth = vitals.Records[0].Growth;
            BattleNativePlayerStatistics expected = original.Project(full, growth);
            BattleNativePlayerStatistics selectedStats = selected.Project(ninety, growth);
            Assert.Equal(expected, selectedStats with { ElementDefenses = expected.ElementDefenses });
            Assert.Equal(expected.ElementDefenses.AsSpan().ToArray(), selectedStats.ElementDefenses.AsSpan().ToArray());
            Assert.Equal(original.Project(eightyNine, growth).MaximumHp, selected.Project(eightyNine, growth).MaximumHp);
            Assert.NotEqual(original.Project(ninety, growth).MaximumHp, selectedStats.MaximumHp);
            Assert.Equal(original.ProjectStatusResistances(full).AsSpan().ToArray(), selected.ProjectStatusResistances(ninety).AsSpan().ToArray());
            Assert.Equal(90, ninety[0].Count);
            AssertFieldMagicGate(vitals, reader);

            Assert.True(host.Mods.SetEnabled(id, false).Success);
            Assert.False(host.Mods.PreparePending(force: true));
            Assert.Contains(host.Mods.Diagnostics, diagnostic => diagnostic.Code == "resource-reload-required");
            Assert.Equal(90, selectedAssets.ReadNewGameCharacterVitals().Definitions.JunctionFullStockAt);
            using GameResourceHost reopened = new(directory, applicationBaseDirectory: root, watch: false, modLocations: new ModDirectories(mods, [], mods, mods));
            using GameAssets restoredAssets = new(directory, resources: reopened.Resources);
            NativeStatDefinitions restored = restoredAssets.ReadNewGameCharacterVitals().Definitions;
            Assert.Null(restored.JunctionFullStockAt);
            Assert.False(restored.RequireFieldMagicForSpell);
            Assert.False(restored.InclusiveLowHitPointThreshold);
            Assert.False(restored.HideCurseInJunctionDefense);
            Assert.Equal(0u, restored.SuppressedLevelUpBonusFlags);
            Assert.Null(reopened.GameplayPolicy.StatusTimingPolicy);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void AssertFieldMagicGate(NativeCharacterVitals vitals, BattlePlayerStatReader reader)
    {
        const int cure = 21;
        const int curaga = 23;
        Assert.True(vitals.Definitions.RequireFieldMagicForSpell);
        vitals = vitals.ChangeMagicStock(0, cure, 1, MagicOperationReason.ScriptReward, out _);
        vitals = vitals.ChangeMagicStock(0, curaga, 1, MagicOperationReason.ScriptReward, out _);
        vitals.Records[0] = vitals.Records[0] with { HitPoints = new NativeHpWord(1, 1) };
        BattleNativePlayerStatRules rules = reader.ReadRules(vitals, 0);
        Assert.True(vitals.QuoteFieldMagic(0, cure, rules).Allowed);
        Assert.False(vitals.QuoteFieldMagic(0, curaga, rules).Allowed);
        Assert.Same(vitals, vitals.CastFieldMagic(0, curaga, 0, rules, out bool blocked));
        Assert.False(blocked);
        NativeCharacterVitals healed = vitals.CastFieldMagic(0, cure, 0, rules, out bool cast);
        Assert.True(cast);
        Assert.True(healed.Records[0].HitPoints.Minimum > 1);
        Assert.Equal(0, healed.GetMagicCount(0, cure));
        Assert.Equal(1, healed.GetMagicCount(0, curaga));
    }
}
