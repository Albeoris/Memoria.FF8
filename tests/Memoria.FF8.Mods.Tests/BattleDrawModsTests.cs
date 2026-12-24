using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class BattleDrawModsTests : IDisposable
{
    private const string PackageId = "Memoria/draw-example";
    private readonly string root = Path.Combine(Path.GetTempPath(), "battle-draw-mods-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NativePackageCanMoveResistanceBeforeDivisionAndRejectConflictingRules()
    {
        string package = Path.Combine(root, "Mods", "Memoria", "Draw Example");
        string rulesPath = Path.Combine(package, BattleDrawMods.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(rulesPath)!);
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"draw-example","name":"Draw Example","package":"Memoria","description":{"en":"Modify battle Draw quantity."}}""");
        File.WriteAllText(rulesPath, """{"schemaVersion":1,"quantity":{"numerator":1,"divisor":5,"maximum":9,"subtractSlotResistance":true}}""");
        using ModRuntime runtime = new(root, watch: false);
        Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
        Assert.True(runtime.CommitPending());
        Assert.True(BattleDrawMods.TryPrepare(runtime.Catalog, out BattleDrawMods defaults, out _));
        Assert.False(defaults.Policy!.Quantity!.SubtractSlotResistanceBeforeDivision);
        Assert.Equal(0, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 7, 0, defaults.Policy.Quantity));

        File.WriteAllText(rulesPath, """{"schemaVersion":1,"quantity":{"numerator":1,"divisor":5,"maximum":9,"subtractSlotResistance":true,"subtractSlotResistanceBeforeDivision":true}}""");
        runtime.RequestRefresh();
        Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
        Assert.True(runtime.CommitPending());
        ModCatalogSnapshot committed = runtime.Catalog;
        Assert.True(BattleDrawMods.TryPrepare(committed, out BattleDrawMods enabled, out _));
        Assert.Equal(PackageId, Assert.Single(enabled.PackageIds));
        Assert.True(enabled.Policy!.Quantity!.SubtractSlotResistanceBeforeDivision);
        Assert.Equal(1, NativeBattleDrawRules.Quantity(10, 10, 20, 13, 7, 0, enabled.Policy.Quantity));

        File.WriteAllText(rulesPath, """{"schemaVersion":1,"quantity":{"numerator":1,"divisor":5,"maximum":9,"subtractSlotResistance":false,"subtractSlotResistanceBeforeDivision":true}}""");
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.Same(committed, runtime.Catalog);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "Memoria.InvalidBattleDrawRules" && diagnostic.PackageId == PackageId && diagnostic.RelativePath == BattleDrawMods.PayloadPath);
    }

    [Fact]
    public void ZeroMaskCanOptOutOfRandomConsumptionAndInvalidRefreshKeepsTheSelectedRule()
    {
        string package = Path.Combine(root, "Mods", "Memoria", "Draw Example");
        string path = Path.Combine(package, BattleDrawMods.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"draw-example","name":"Draw Example","package":"Memoria","description":{"en":"Modify Draw Cast."}}""");
        File.WriteAllText(path, """{"schemaVersion":1,"cast":{"randomMask":0,"randomBias":127,"divisor":160,"consumeRandom":false}}""");
        using ModRuntime runtime = new(root, watch: false);
        Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
        Assert.True(runtime.CommitPending());
        ModCatalogSnapshot committed = runtime.Catalog;
        Assert.True(BattleDrawMods.TryPrepare(committed, out BattleDrawMods enabled, out _));
        Assert.Equal(new BattleDrawCastRule(0, 127, 160) { ConsumeRandom = false }, enabled.Policy!.Cast);

        File.WriteAllText(path, """{"schemaVersion":1,"cast":{"randomMask":1,"randomBias":127,"divisor":160,"consumeRandom":false}}""");
        runtime.RequestRefresh();
        Assert.False(runtime.PreparePending(force: true));
        Assert.Same(committed, runtime.Catalog);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.Code == "Memoria.InvalidBattleDrawRules" && diagnostic.PackageId == PackageId && diagnostic.RelativePath == BattleDrawMods.PayloadPath);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
