using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Memoria.FF8.Mods.Tests;

public sealed class EnemyStatusProtectionModsTests
{
    [Fact]
    public void HigherPriorityPackageOwnsOnlyItsDeclaredStatusAndReadsItsOwnTable()
    {
        (ModPackage higher, ModFile rule1, ModFile table1) = Source("higher", 2, "0002 # higher priority");
        (ModPackage lower, ModFile rule2, ModFile table2) = Source("lower", 6, "3\n004");
        ModCatalogSnapshot catalog = new(1, [higher, lower], [rule1, rule2, table1, table2]);
        Assert.True(BattleStatusTimingMods.TryPrepare(catalog, out var selected, out var diagnostics), string.Join("\n", diagnostics));
        var rules = selected.Policy!.EnemyStatusProtections;
        Assert.Equal(new[] { 2 }, Assert.Single(rules, rule => rule.BattleStatusMask == 2).ExceptModels);
        Assert.Equal(new[] { 3, 4 }, Assert.Single(rules, rule => rule.BattleStatusMask == 4).ExceptModels);
        Assert.Equal(2, selected.PackageIds.Count);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("12.5")]
    [InlineData("03\n3")]
    public void InvalidModelTablesRejectTheSelectedPolicy(string rows)
    {
        (ModPackage owner, ModFile rule, ModFile table) = Source("table-source", 2, rows);
        Assert.False(BattleStatusTimingMods.TryPrepare(new(1, [owner], [rule, table]), out var rejected, out var problems));
        Assert.Null(rejected.Policy);
        Assert.Single(problems);
    }

    [Fact]
    public void OfflineValidationChecksDeclarationsAndActivationRequiresTheMatchingTable()
    {
        (ModPackage owner, ModFile rule, ModFile table) = Source("table-source", 2, "4");
        ModCatalogSnapshot offline = new(1, [owner], [rule]);
        Assert.True(BattleStatusTimingMods.ValidateCompatibilityDocuments(offline, out _));
        Assert.False(BattleStatusTimingMods.TryPrepare(offline, out _, out _));
        ModFile changed = new(owner.Id, ModFormat.Memoria, table.RelativePath, 1, () => "5"u8.ToArray());
        Assert.False(BattleStatusTimingMods.TryPrepare(new(1, [owner], [rule, changed]), out _, out var diagnostics));
        Assert.Contains("differs", Assert.Single(diagnostics).Message);
    }

    private static (ModPackage Owner, ModFile Rule, ModFile Table) Source(string id, uint mask, string rows)
    {
        const string path = "tables/models.csv";
        byte[] source = Encoding.UTF8.GetBytes(rows);
        byte[] rules = JsonSerializer.SerializeToUtf8Bytes(new { schemaVersion = 1, enemyStatusProtection = new { battleStatusMask = mask, exceptModelsPath = path, exceptModelsSha256 = Convert.ToHexString(SHA256.HashData(source)) } });
        var descriptor = NativeModDescriptor.Read(JsonSerializer.SerializeToUtf8Bytes(new { id, name = id, package = "Test", description = new { en = "Enemy models." } }));
        ModPackage owner = new(id, id, ModFormat.Memoria, null, true, ModEffectiveStatus.Active, ".") { Descriptor = descriptor };
        return (owner, new(id, ModFormat.Memoria, BattleStatusTimingMods.PayloadPath, 1, () => rules), new(id, ModFormat.Memoria, path, 1, () => source));
    }
}
