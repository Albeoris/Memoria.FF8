using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionCompatibilityInstalledTests
{
    [Theory]
    [InlineData("Classic", "MEMORIA_FF8_GAME_DIR")]
    [InlineData("Remastered", "MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void InstalledCompanionSuppliesGameplayRulesUsingSelectedEditionResources(string edition, string installationVariable)
    {
        string? fixtureCatalog = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        string? gameDirectory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(File.Exists(fixtureCatalog) && Directory.Exists(gameDirectory), "Configure the optional fixture catalog and corresponding installed game.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixtureCatalog!))!;
        Assert.SkipUnless(fixtures.TryGetValue("junction-compatibility-destinations", out string? configured), "Configure the optional verified companion fixture.");
        string configuration = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixtureCatalog!))!);
        Fixture fixture = JsonSerializer.Deserialize<Fixture>(File.ReadAllText(configuration)) ?? throw new InvalidDataException("A verified companion fixture requires Mods and catalog directories.");
        string directory = Path.GetDirectoryName(configuration)!;
        string mods = Path.GetFullPath(fixture.Mods, directory);
        string cache = Path.GetFullPath(fixture.Catalog, directory);
        ModDirectories locations = new(mods, [], mods, mods);
        using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: directory, watch: false, modLocations: locations, compatibilityCatalogDirectory: cache);
        Assert.Equal(edition, host.Resources.Source.Edition.ToString());
        ModPackage? package = host.Mods.Catalog.Packages.SingleOrDefault(package => package.Id == fixture.PackageId);
        Assert.True(package?.Status == ModEffectiveStatus.Active, $"{edition} update {host.Mods.View.Outcome}\n" + string.Join("\n", host.Mods.Diagnostics.Where(diagnostic => diagnostic.Code is not ("Junction.InvalidFieldResource" or "Junction.DynamicFieldTextReference" or "Junction.ArchiveOnlyFieldModel")).Take(20)));
        Assert.Equal(CompatibilitySupport.Partial, package.Compatibility!.Support);
        Assert.All(fixture.ActiveFeatures, feature => Assert.Contains(package.Compatibility.Features, entry => entry.Id == feature && entry.EffectiveEnabled));

        Assert.Contains(new CompelledCommandExclusion(NativeStatusId.Confuse, CompelledCommandKind.Magic), host.GameplayPolicy.CompelledCommandExclusions);
        AngelWingWeaponPolicy weighted = Assert.IsType<AngelWingWeaponPolicy>(host.GameplayPolicy.AngelWingWeaponPolicy);
        using BattleAssets battleAssets = new(gameDirectory!, host.Resources);
        weighted.ValidateBindings(battleAssets.WeaponDefinitions.Select(weapon => weapon.Id), battleAssets.NativeActions);
        AngelWingSingleDrawUsingSelectedKernel(weighted, battleAssets);
        if (fixture.DrawPoint is { } drawPoint)
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeDrawPointCatalog draws = assets.ReadNativeDrawPointCatalog();
            Assert.Equal(drawPoint.Record, draws.PointBytes[drawPoint.Index]);
            Assert.Equal(drawPoint.Spell, draws.MagicNames[drawPoint.Record & 0x3F]);
        }
    }

    private static void AngelWingSingleDrawUsingSelectedKernel(AngelWingWeaponPolicy weighted, BattleAssets assets)
    {
        AngelWingWeaponTable table = weighted.Tables[0];
        BattleNativeAction[] native = assets.NativeActions.Where(action => action.Command == 2 && table.Spells.Any(spell => spell.SpellId == action.ActionId)).ToArray();
        BattleNativeAction selected = native.First(action => action.TargetFlags is byte flags && (flags & 0x72) == 0x40);
        NativeBattleRandomState? seed = Enumerable.Range(0, 256).Select(phase => NativeBattleRandomState.ForecastPhase((byte)phase)).FirstOrDefault(candidate =>
        {
            candidate.Draw(out byte roll);
            return table.Select(roll) == selected.ActionId;
        });
        Assert.NotNull(seed);
        BattleDefinition definition = new()
        {
            Combatants = [
                new() { Id = "caster", Name = "Caster", ModelId = 1, IsPlayer = true, CurrentHp = 100, MaximumHp = 100, InitialAtb = BattleSession.AtbMaximum, NativeStatus1 = 0x2000000, WeaponId = table.WeaponId },
                new() { Id = "enemy", Name = "Enemy", ModelId = 2, CurrentHp = 100, MaximumHp = 100 }],
            ActionDefinitions = assets.ActionDefinitions.Where(action => action.Ability == BattleAbility.Magic && native.Any(record => record.ActionId == action.Id)).ToArray(),
            NativeActions = native,
            InitialRandom = seed,
            NativeCommandSequences = ImmutableArray.CreateRange(new byte[39]),
            AngelWingWeaponPolicy = weighted
        };
        BattleSession session = new(definition, BattleAtbMode.TurnBased);
        typeof(BattleSession).GetMethod("DispatchNativeCompelledActors", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(session, null);
        BattleAttackCommand queued = Assert.Single(session.QueuedActions);
        Assert.Equal(selected.ActionId, queued.ActionId);
        Assert.True(queued.FreeNativeMagic);
        Assert.Null(queued.MagicReservationId);
        NativeBattleRandomState expected = seed.Draw(out _);
        NativeBattleRandomState actual = session.Capture().Random!;
        Assert.Equal(expected.Lane, actual.Lane);
        Assert.Equal(expected.Indexes.ToArray(), actual.Indexes.ToArray());
        BattleSession restored = session.ForkForContinuation();
        Assert.Equal(queued.ActionId, Assert.Single(restored.QueuedActions).ActionId);
        Assert.Equal(actual.Indexes.ToArray(), restored.Capture().Random!.Indexes.ToArray());
    }

    private sealed record DrawPointFixture(int Index, byte Record, string Spell);
    private sealed record Fixture(string Mods, string Catalog, string PackageId, string[] ActiveFeatures, DrawPointFixture? DrawPoint);
}
