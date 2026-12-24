using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class DevourRuleModsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "limit-rules-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void NativePackageCanSelectAnotherOwnerAndSeparateTheMenuFromLearningAndLevels()
    {
        WritePackage("""
            chance;hp;114
            devour;3;0;1;80
            teach;3;8
            ammo;8;127
            learn;127;10
            overload;{L1}/{R1} Boost {n}
            overloadcolor;2;FF0000;00FFFF
            scan;Magic
            learned;Learned {spell}
            """);
        using ModRuntime runtime = new(root, prepare: _ => new(true, []), watch: false);
        Publish(runtime);
        Assert.True(DevourRuleMods.TryPrepare(runtime.Catalog, out var prepared, out ModDiagnostic? failure), failure?.Message);
        using Stream content = prepared!.Value.Resource.Content.OpenRead();
        NativeDevourRules rules = JsonSerializer.Deserialize<NativeDevourRules>(content)!;
        rules.Validate();
        Assert.Equal(114, rules.Chance!.LowHpBonus);
        Assert.Equal(80, rules.Enemies[3].ChanceFactor);
        Assert.Equal(10, rules.BlueMagicLearningCosts[127]);
        Assert.Equal(2, rules.LimitMenu!.ActorModel);
        Assert.Equal(new byte[] { 15, 29 }, rules.LimitMenu.Branches.Select(branch => branch.Command));
        Assert.Equal(1, rules.Teaching!.ActorModel);
        Assert.Equal(8, rules.Teaching.Spells[3]);
        Assert.Equal(0, rules.Teaching.ScanLabel[^1]);
        Assert.Equal(4, rules.Levels!.ActorModel);
        Assert.Equal(127, rules.Levels.Items[8]);
        Assert.Equal(new NativeLimitLevelColor(0xFF0000, 0x00FFFF), rules.Levels.Colors[2]);

        Assert.True(runtime.SetEnabled("Memoria/limits", false).Success);
        Publish(runtime);
        Assert.True(DevourRuleMods.TryPrepare(runtime.Catalog, out var disabled, out failure), failure?.Message);
        Assert.Null(disabled);
    }

    [Theory]
    [InlineData("teach;2;16", "ammo;1;40")]
    [InlineData("teach;2;4", "ammo;1;40\nammo;1;41")]
    [InlineData("teach;2;4", "ammo;1;40\noverloadcolor;2;FF0")]
    [InlineData("teach;2;4", "ammo;1;0")]
    public void RejectsInvalidBindingsWithTheirPackageAndDocument(string teaching, string items)
    {
        WritePackage(teaching + "\n" + items);
        using ModRuntime runtime = new(root, prepare: _ => new(true, []), watch: false);
        Publish(runtime);
        Assert.False(DevourRuleMods.TryPrepare(runtime.Catalog, out var prepared, out ModDiagnostic? failure));
        Assert.Null(prepared);
        Assert.Equal("Memoria/limits", failure!.PackageId);
        Assert.Equal("gameplay/devour.json", failure.RelativePath);
    }

    [Fact]
    public void StandaloneMenuLeavesCombatRewardsTeachingAndCostsUnchanged()
    {
        string package = Path.Combine(root, "Mods", "Memoria", "limits");
        Directory.CreateDirectory(Path.Combine(package, "gameplay"));
        File.WriteAllText(Path.Combine(package, NativeModDescriptor.FileName), """{"id":"limits","name":"Limits","package":"Memoria","description":{"en":"Limit branches"}}""");
        File.WriteAllText(Path.Combine(package, "gameplay", "devour.json"), """
            {
              "schemaVersion": 2,
              "limitMenu": {
                "actorModel": 2,
                "branches": [
                  { "command": 29, "condition": "unlearned" },
                  { "command": 15, "condition": "learned" }
                ]
              }
            }
            """);
        using ModRuntime runtime = new(root, prepare: _ => new(true, []), watch: false);
        Publish(runtime);
        Assert.True(DevourRuleMods.TryPrepare(runtime.Catalog, out var prepared, out ModDiagnostic? failure), failure?.Message);
        using Stream content = prepared!.Value.Resource.Content.OpenRead();
        NativeDevourRules rules = JsonSerializer.Deserialize<NativeDevourRules>(content)!;
        Assert.Equal(2, rules.LimitMenu!.ActorModel);
        Assert.Empty(rules.Enemies);
        Assert.Empty(rules.BlueMagicLearningCosts);
        Assert.Null(rules.Chance);
        Assert.Null(rules.Teaching);
        Assert.Null(rules.Levels);
    }

    private void WritePackage(string csv)
    {
        string package = Path.Combine(root, "Mods", "Memoria", "limits");
        Directory.CreateDirectory(Path.Combine(package, "gameplay"));
        File.WriteAllText(Path.Combine(package, NativeModDescriptor.FileName), """{"id":"limits","name":"Limits","package":"Memoria","description":{"en":"Limit branches"}}""");
        byte[] data = Encoding.UTF8.GetBytes(csv);
        File.WriteAllBytes(Path.Combine(package, "table.csv"), data);
        string digest = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
        File.WriteAllText(Path.Combine(package, "gameplay", "devour.json"), $$"""
            {
              "schemaVersion": 2,
              "sourcePath": "table.csv",
              "sourceSha256": "{{digest}}",
              "limitMenu": {
                "actorModel": 2,
                "branches": [
                  { "command": 15, "condition": "learned" },
                  { "command": 29, "condition": "unlearned" }
                ]
              },
              "teachingActorModel": 1,
              "levels": { "actorModel": 4, "maximum": 2 }
            }
            """);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true), string.Join(Environment.NewLine, runtime.Diagnostics));
        Assert.True(runtime.CommitPending());
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
