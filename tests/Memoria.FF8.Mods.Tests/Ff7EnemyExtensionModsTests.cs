using Memoria.FF7.Runtime;
using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class Ff7EnemyExtensionModsTests
{
    [Fact]
    public void ShippedContentPreparesAllIdentitiesWithoutNativeReplacementFields()
    {
        byte[] payload = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Ff7EnemyIntegration.json"));
        ModFile file = new("Memoria/FF7EnemyIntegration", ModFormat.Memoria, Ff7EnemyExtensionMods.PayloadDirectory + "enemies.json", 1, () => payload);
        Assert.True(Ff7EnemyExtensionMods.TryPrepare(new(1, [], [file]), out Ff7EnemyExtensionCatalog catalog, out var diagnostics));
        Assert.Empty(diagnostics);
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
