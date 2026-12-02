using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionCompatibilityInstalledTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_GAME_DIR")]
    [InlineData("MEMORIA_FF8_REMASTERED_GAME_DIR")]
    public void IndependentlyAuthoredTablesReachNamedSemanticTargets(string installationVariable)
    {
        string? gameDirectory = Environment.GetEnvironmentVariable(installationVariable);
        Assert.SkipUnless(Directory.Exists(gameDirectory), "Configure the corresponding installed game.");
        DirectoryInfo fixture = Directory.CreateTempSubdirectory("ff8-native-tables-");
        try
        {
            string mods = Path.Combine(fixture.FullName, "Mods");
            string package = Path.Combine(mods, "Memoria", "independent-table-rules");
            string tables = Directory.CreateDirectory(Path.Combine(package, "tables")).FullName;
            File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"independent-table-rules","package":"Test","name":"Authored tables","description":{"en":"Independent table values."}}""");
            File.WriteAllText(Path.Combine(tables, "scan-text.json"), """{"schemaVersion":1,"descriptions":[{"id":7,"text":"Fixture scan"}]}""");
            File.WriteAllText(Path.Combine(tables, "triple-triad-definitions.json"), """{"schemaVersion":1,"cards":[{"id":3,"top":10,"element":"Wind"}]}""");
            File.WriteAllText(Path.Combine(tables, "triple-triad-text.json"), """{"schemaVersion":1,"names":[{"id":4,"text":"Fixture name"}],"descriptions":[{"id":18,"text":"Fixture card"}]}""");
            File.WriteAllText(Path.Combine(tables, "seed-salary.json"), """{"schemaVersion":1,"salaries":[{"rank":4,"gil":7310}]}""");
            ModDirectories locations = new(mods, [], mods, mods);
            using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: fixture.FullName, watch: false, modLocations: locations, compatibilityCatalogDirectory: Path.Combine(fixture.FullName, "empty-cache"));
            Assert.Contains(host.Mods.Catalog.Packages, item => item.Id == "Memoria/independent-table-rules" && item.Status == ModEffectiveStatus.Active);
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeBattleScanTextResources scan = assets.ReadNativeScanTextResources();
            ReadOnlySpan<byte> scanRow = scan.DescriptionBytes.AsSpan()[scan.DescriptionOffsets[7]..];
            FF8Encoding encoding = NativeTextEncoding.Create(host.Resources.Source.Language);
            Assert.Equal("Fixture scan", encoding.GetString(scanRow[..scanRow.IndexOf((byte)0)]));
            Assert.Equal(7310, assets.ReadNativeSalaryTable().Pay(4));
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
            Assert.Equal("Fixture name", menu.CardName(4));
            Assert.Equal("Fixture card", menu.CardDescription(18));
            TripleTriadCard card = menu.CardDefinition(3)!;
            Assert.Equal((10, TripleTriadElement.Wind), (card.Top, card.Element));
        }
        finally
        {
            fixture.Delete(recursive: true);
        }
    }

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
        Assert.Equal(CompatibilitySupport.Partial, package!.Compatibility!.Support);
        Assert.All(fixture.ActiveFeatures, feature => Assert.Contains(package.Compatibility.Features, entry => entry.Id == feature && entry.EffectiveEnabled));

        Assert.Contains(new CompelledCommandExclusion(NativeStatusId.Confuse, CompelledCommandKind.Magic), host.GameplayPolicy.CompelledCommandExclusions);
        if (fixture.ActionCost is { } cost)
        {
            Assert.Contains(cost, host.GameplayPolicy.PostActionHpCosts);
        }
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
        if (fixture.Tables is { } tables)
        {
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            NativeBattleScanTextResources scan = assets.ReadNativeScanTextResources();
            Assert.Equal(tables.ScanByteLength, scan.DescriptionBytes.Length);
            Assert.Equal(160, scan.DescriptionOffsets.Length);
            Assert.Equal((byte)0, scan.DescriptionBytes[^1]);
            NativeBattleScanTextResources restored = JsonSerializer.Deserialize<NativeBattleScanTextResources>(JsonSerializer.SerializeToUtf8Bytes(scan))!;
            uint address = restored.DescriptionPointer(159);
            Assert.Equal(scan.DescriptionPointer(159), address);
            Assert.Equal(scan.ReadDescriptionByte(address), restored.ReadDescriptionByte(address));
            Assert.Equal((byte)0, restored.ReadDescriptionByte(0x18875B4u + (uint)tables.ScanByteLength - 1));
            Assert.Equal(tables.Salary, assets.ReadNativeSalaryTable().Pay(tables.Rank));
            var cards = TripleTriadCatalog.Load(NativeMenuTables.Read(host.Resources));
            Assert.Equal(tables.Element, cards.Cards[tables.Card].Element);
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
            Assert.Equal(tables.Element, menu.CardDefinition(tables.Card)!.Element);
            if (tables.NameByte is { } nameByte)
            {
                Assert.Equal(nameByte.Value, NativeTableResources.ReadCardNames(host.Resources)[nameByte.Offset]);
                Assert.True(host.Resources.HasEncodedReplacement(NativeTableResources.CardDescriptions));
                Assert.Equal(cards.Name(nameByte.Card), menu.CardName(nameByte.Card));
                Assert.False(string.IsNullOrEmpty(menu.CardDescription(nameByte.DescriptionCard)));
            }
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
    private sealed record CardTextFixture(int Offset, byte Value, int Card, int DescriptionCard);
    private sealed record TableFixture(int ScanByteLength, int Rank, int Salary, int Card, TripleTriadElement Element, CardTextFixture? NameByte);
    private sealed record Fixture(string Mods, string Catalog, string PackageId, string[] ActiveFeatures, DrawPointFixture? DrawPoint, PostActionHpCost? ActionCost, TableFixture? Tables);
}
