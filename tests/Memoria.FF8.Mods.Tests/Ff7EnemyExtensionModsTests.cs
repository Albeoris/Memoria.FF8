using Memoria.FF7.Runtime;
using System.Text;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff7EnemyExtensionModsTests
{
    private static ModFile GuestDocument(string? json = null)
    {
        return new(json is null ? ModRuntime.Ff7EnemyIntegrationPackageId : "Memoria/Custom", ModFormat.Memoria, Ff7EnemyExtensionMods.GuestBalancePath, 1,
            () => json is null ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Ff7GuestBalance.json")) : Encoding.UTF8.GetBytes(json));
    }

    [Fact]
    public void ShippedContentPreparesAllIdentitiesWithoutNativeReplacementFields()
    {
        byte[] payload = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Ff7EnemyIntegration.json"));
        ModFile file = new("Memoria/FF7EnemyIntegration", ModFormat.Memoria, Ff7EnemyExtensionMods.PayloadDirectory + "enemies.json", 1, () => payload);
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [file, GuestDocument()]), out Ff7EnemyExtensionCatalog catalog, out Ff7GuestBalance? balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.NotNull(balance);
        Assert.Equal(1, balance.LevelAllowance);
        Assert.Equal(new Ff7GuestExperienceCurve(0, 1), balance.ExperienceCurve);
        Assert.Equal(new Ff7GuardianExperienceCurve(0, 500), balance.GuardianExperienceCurve);
        Assert.True(balance.ScaleWeaponUpgrade);
        Assert.True(balance.BaseOnlyOffensivePercent);
        Assert.Equal(50, balance.OffensiveBonusPercent);
        Assert.Equal([0, 5, 5, 10, 15, 25, 35, 45, 70, 25, 45, 35, 55, 45, 55, 70, 85, 70, 70, 25, 70, 15, 70, 55, 55, 55, 85, 85, 100, 85, 70, 70], balance.ArmorRanks);
        Assert.Equal([4800, 100, 82, 100, 80, 50, 15, 30, 30], balance.JunctionMaxima);
        Assert.Equal([6000, 100, 82, 100, 95, 70, 60, 150, 60], balance.SourceMaxima);
        Assert.Equal([2m, 1.25m, 1m, 1.25m, 1m, 1m, 1m, 1m, 1m], balance.RankExponents);
        Assert.Equal([new(0, 0, 0), new(15, 1, 1), new(35, 2, 1), new(55, 2, 2), new(85, 3, 3), new(100, 4, 4)], balance.DefenseTiers);
        Assert.Equal(352, catalog.Count);
        Assert.StartsWith("A small, furious ember", catalog.Find(105)!.ScanDescription);
        Assert.NotEmpty(catalog.Find(0)!.Growth!);
        Assert.True(catalog.Find(0)!.ScaleLevel);
        Assert.False(catalog.Find(332)!.ScaleLevel);
        Assert.Null(catalog.Find(332)!.DrawTiers);
        Assert.NotEmpty(catalog.Find(49)!.DrawTiers!);
        Assert.NotEmpty(catalog.Find(105)!.DrawTiers!);
        Assert.Equal(219, catalog.Cards.Count);
        Assert.Equal("uncatalogued", catalog.Find(49)!.Removal!.Disposition);
        Assert.Equal("protected", catalog.Find(332)!.Removal!.Disposition);
        Assert.Null(catalog.Find(332)!.Card);
        Assert.Equal("protected", catalog.Find(81)!.Removal!.Disposition);
        Assert.Null(catalog.Find(81)!.Card);
        Assert.Equal(8, catalog.Find(105)!.Devour!.EffectFor(1));
        Assert.NotNull(catalog.Find(79)!.Devour);
        Assert.Equal(9, catalog.Find(16)!.Devour!.EffectFor(1));
        Assert.Equal(6, catalog.Find(21)!.Devour!.EffectFor(50));
        Assert.Equal(new("ff8", 120, 3, 1), catalog.Find(187)!.Card!.Recipe);
        Assert.Equal(new("ff8", 148, 2, 1), catalog.Find(140)!.Card!.Recipe);
        Assert.Equal(new("ff7", 78, 5, 1), catalog.Find(197)!.Card!.Recipe);
        Assert.NotNull(catalog.Find(197)!.Card!.DefeatRate);
        Assert.Null(catalog.Find(197)!.Devour);
        Ff7EnemyExtensionCatalog monsterOnly = catalog.MonsterActionsOnly();
        Assert.Null(monsterOnly.Find(105)!.Growth);
        Assert.Null(monsterOnly.Find(105)!.DrawTiers);
        Assert.Equal(catalog.Find(105)!.Devour, monsterOnly.Find(105)!.Devour);
    }

    [Theory]
    [InlineData(false, 100)]
    [InlineData(true, 50)]
    public void GuestProfileWithoutOffensiveBonusSettingInheritsOrKeepsFullPercentageBonuses(bool includeBundled, int expectedPercent)
    {
        JsonObject profile = JsonNode.Parse(GuestDocument().ReadBytes())!.AsObject();
        profile.Remove("offensiveBonusPercent");
        profile["rankExponents"]!["str"] = 1;
        profile["rankExponents"]!["mag"] = 1;
        ModFile original = GuestDocument(profile.ToJsonString());
        ModFile[] files = includeBundled ? [original, GuestDocument()] : [original];
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], files), out _, out var balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.NotNull(balance);
        Assert.Equal(expectedPercent, balance.OffensiveBonusPercent);
        Assert.Equal([2m, 1m, 1m, 1m, 1m, 1m, 1m, 1m, 1m], balance.RankExponents);
    }

    [Fact]
    public void GuestProfileWithoutExperienceCurvesKeepsExperienceConversionDisabled()
    {
        JsonObject profile = JsonNode.Parse(GuestDocument().ReadBytes())!.AsObject();
        profile.Remove("experienceCurve");
        profile.Remove("guardianExperienceCurve");
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [GuestDocument(profile.ToJsonString())]), out _, out var balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.NotNull(balance);
        Assert.Null(balance.ExperienceCurve);
        Assert.Null(balance.GuardianExperienceCurve);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1}""", true)]
    [InlineData("""{"schemaVersion":1,"experienceCurve":null}""", false)]
    public void GuestExperienceCurveInheritsOrExplicitlyDisablesLowerPriorityCurve(string json, bool inherit)
    {
        ModFile lower = GuestDocument("""{"schemaVersion":1,"experienceCurve":{"characterId":8,"levelOffset":0}}""");
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [GuestDocument(json), lower, GuestDocument()]), out _, out var balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.NotNull(balance);
        Assert.Equal(inherit ? new Ff7GuestExperienceCurve(8, 0) : null, balance.ExperienceCurve);
        Assert.Equal(new Ff7GuardianExperienceCurve(0, 500), balance.GuardianExperienceCurve);
    }

    [Theory]
    [InlineData("""{"schemaVersion":1}""", 65535)]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":null}""", null)]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":8,"baseExperience":1}}""", 1)]
    public void GuardianExperienceCurveInheritsDisablesOrReplacesIndependently(string json, int? expectedBase)
    {
        ModFile lower = GuestDocument("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":8,"baseExperience":65535}}""");
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [GuestDocument(json), lower, GuestDocument()]), out _, out var balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.NotNull(balance);
        Assert.Equal(new Ff7GuestExperienceCurve(0, 1), balance.ExperienceCurve);
        Assert.Equal(expectedBase is int value ? new Ff7GuardianExperienceCurve(8, value) : null, balance.GuardianExperienceCurve);
    }

    [Fact]
    public void GuestOverridesComposeByPropertyAndSelectorInCatalogPriorityOrder()
    {
        ModFile highest = GuestDocument("""
            {
              "schemaVersion": 1,
              "levelAllowance": 0,
              "scaleWeaponUpgrade": false,
              "baseOnlyOffensivePercent": false,
              "offensiveBonusPercent": 0,
              "armorRanks": { "4": 42 },
              "junctionMaxima": { "hit": 0 },
              "sourceMaxima": { "eva": 75 },
              "rankExponents": { "hp": 1, "str": 1.5 },
              "defenseTiers": [{ "rank": 0, "elementalSlots": 2, "statusSlots": 3 }]
            }
            """);
        ModFile lower = GuestDocument("""{"schemaVersion":1,"levelAllowance":7,"offensiveBonusPercent":100,"armorRanks":{"4":60,"8":88},"rankExponents":{"str":1,"vit":1.375}}""");
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [highest, lower, GuestDocument()]), out var enemies, out var balance, out var diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal(0, enemies.Count);
        Assert.NotNull(balance);
        Assert.Equal(0, balance.LevelAllowance);
        Assert.False(balance.ScaleWeaponUpgrade);
        Assert.False(balance.BaseOnlyOffensivePercent);
        Assert.Equal(0, balance.OffensiveBonusPercent);
        Assert.Equal(42, balance.ArmorRanks[4]);
        Assert.Equal(88, balance.ArmorRanks[8]);
        Assert.Equal(100, balance.ArmorRanks[28]);
        Assert.Equal(0, balance.JunctionMaxima[7]);
        Assert.Equal(75, balance.SourceMaxima[6]);
        Assert.Equal([1m, 1.5m, 1.375m, 1.25m, 1m, 1m, 1m, 1m, 1m], balance.RankExponents);
        Assert.Equal(new Ff7GuestDefenseTier(0, 2, 3), Assert.Single(balance.DefenseTiers));
    }

    [Theory]
    [InlineData("""{"schemaVersion":2}""")]
    [InlineData("""{"schemaVersion":1,"unknown":true}""")]
    [InlineData("""{"schemaVersion":1,"levelAllowance":-1}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":-1,"levelOffset":0}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":9,"levelOffset":0}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":0,"levelOffset":-1}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":0,"levelOffset":2}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":0}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"levelOffset":1}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":{"characterId":0,"levelOffset":1,"unknown":true}}""")]
    [InlineData("""{"schemaVersion":1,"experienceCurve":null,"experienceCurve":{"characterId":0,"levelOffset":1}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":-1,"baseExperience":500}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":9,"baseExperience":500}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":0,"baseExperience":0}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":0,"baseExperience":65536}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":0,"baseExperience":1.5}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":0}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"baseExperience":500}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":{"characterId":0,"baseExperience":500,"levelOffset":1}}""")]
    [InlineData("""{"schemaVersion":1,"guardianExperienceCurve":null,"guardianExperienceCurve":{"characterId":0,"baseExperience":500}}""")]
    [InlineData("""{"schemaVersion":1,"offensiveBonusPercent":-1}""")]
    [InlineData("""{"schemaVersion":1,"offensiveBonusPercent":101}""")]
    [InlineData("""{"schemaVersion":1,"offensiveBonusPercent":50.5}""")]
    [InlineData("""{"schemaVersion":1,"armorRanks":{"32":20}}""")]
    [InlineData("""{"schemaVersion":1,"armorRanks":{"1":25,"1":40}}""")]
    [InlineData("""{"schemaVersion":1,"armorRanks":{"0":101}}""")]
    [InlineData("""{"schemaVersion":1,"sourceMaxima":{"hp":0}}""")]
    [InlineData("""{"schemaVersion":1,"junctionMaxima":{"speed":99}}""")]
    [InlineData("""{"schemaVersion":1,"junctionMaxima":{"vit":256}}""")]
    [InlineData("""{"schemaVersion":1,"junctionMaxima":{"vit":83}}""")]
    [InlineData("""{"schemaVersion":1,"rankExponents":{"hp":3}}""")]
    [InlineData("""{"schemaVersion":1,"rankExponents":{"str":0.99}}""")]
    [InlineData("""{"schemaVersion":1,"rankExponents":{"mag":2.01}}""")]
    [InlineData("""{"schemaVersion":1,"defenseTiers":[{"rank":15,"elementalSlots":1,"statusSlots":1}]}""")]
    [InlineData("""{"schemaVersion":1,"defenseTiers":[{"rank":0,"elementalSlots":5,"statusSlots":4}]}""")]
    [InlineData("""{"schemaVersion":1,"defenseTiers":[{"rank":0,"elementalSlots":0}]}""")]
    [InlineData("""{"schemaVersion":1,"defenseTiers":[{"rank":0,"elementalSlots":0,"statusSlots":0},{"rank":0,"elementalSlots":1,"statusSlots":1}]}""")]
    public void InvalidGuestDocumentRejectsEnemyPublicationWithPackageAndPath(string json)
    {
        ModFile scan = new("Memoria/Scan", ModFormat.Memoria, Ff7EnemyExtensionMods.PayloadDirectory + "scan.json", 1,
            () => """{"schemaVersion":1,"documentId":"scan","enemies":[{"enemyId":1,"scanDescription":"A test."}]}"""u8.ToArray());
        Assert.False(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [scan, GuestDocument(json), GuestDocument()]), out var enemies, out var balance, out var diagnostics));
        Assert.Equal(0, enemies.Count);
        Assert.Null(balance);
        ModDiagnostic failure = Assert.Single(diagnostics);
        Assert.Equal("Memoria.InvalidFf7GuestBalance", failure.Code);
        Assert.Equal("Memoria/Custom", failure.PackageId);
        Assert.Equal(Ff7EnemyExtensionMods.GuestBalancePath, failure.RelativePath);
    }

    [Fact]
    public void AbsentGuestProfileIsOptionalButIncompleteOverridesCannotProvideAProfile()
    {
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], []), out _, out var balance, out var diagnostics));
        Assert.Null(balance);
        Assert.Empty(diagnostics);
        ModFile partial = GuestDocument("""{"schemaVersion":1,"armorRanks":{"2":60}}""");
        Assert.False(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [partial]), out _, out balance, out diagnostics));
        Assert.Null(balance);
        Assert.Contains("levelAllowance", Assert.Single(diagnostics).Message);
    }

    [Fact]
    public void Ff8PayloadsAreNotInterpretedAsFf7Extensions()
    {
        ModFile unrelated = new("Memoria/Other", ModFormat.Memoria, "gameplay/encounters/encounter.json", 1, () => "not FF7 JSON"u8.ToArray());
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [unrelated]), out var catalog, out var diagnostics));
        Assert.Equal(0, catalog.Count);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CompetingPropertyWritersRejectTheWholeCandidateWithBothOwners()
    {
        ModFile Make(string id) => new(id, ModFormat.Memoria, Ff7EnemyExtensionMods.PayloadDirectory + "scan.json", 1, () => Encoding.UTF8.GetBytes($$"""{"schemaVersion":1,"documentId":"{{id}}","enemies":[{"enemyId":105,"scanDescription":"A restless ember."}]}"""));
        Assert.False(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [Make("first"), Make("second")]), out var catalog, out var diagnostics));
        Assert.Equal(0, catalog.Count);
        string message = Assert.Single(diagnostics).Message;
        Assert.Contains("first", message);
        Assert.Contains("second", message);
        Assert.Contains("105", message);
    }

    [Theory]
    [InlineData("ff7", 319, 99, true)]
    [InlineData("ff7", 320, 1, false)]
    [InlineData("ff7", 319, 100, false)]
    [InlineData("ff8", 198, 100, true)]
    [InlineData("ff8", 0, 1, false)]
    [InlineData("ff8", 199, 1, false)]
    public void Card_recipes_require_a_supported_world_and_quantity(string world, int item, int quantity, bool supported)
    {
        string payload = $$"""
            {"schemaVersion":1,"documentId":"card-recipe","enemies":[{
                "enemyId":105,
                "card":{"name":"Ember","level":4,"top":6,"right":4,"bottom":2,"left":7,"element":"fire",
                    "recipe":{"world":"{{world}}","itemId":{{item}},"cards":3,"quantity":{{quantity}}
                    }
                }
            }]}
            """;
        ModFile file = new("Memoria/Recipe", ModFormat.Memoria, Ff7EnemyExtensionMods.PayloadDirectory + "recipes.json", 1, () => Encoding.UTF8.GetBytes(payload));
        Assert.Equal(supported, Ff7EnemyExtensionMods.TryPrepare(new(1, [], [file]), out Ff7EnemyExtensionCatalog catalog, out var diagnostics));
        Assert.Equal(supported ? 1 : 0, catalog.Cards.Count);
        Assert.Equal(supported ? 0 : 1, diagnostics.Count);
    }
}
