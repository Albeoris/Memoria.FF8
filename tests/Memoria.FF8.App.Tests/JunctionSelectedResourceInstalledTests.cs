using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionSelectedResourceInstalledTests(ITestOutputHelper output)
{
    private sealed record ArchiveFixture(string Archive, int SelectedCount, int FieldMetadataCount, int UnmatchedFieldCount, string[] InvalidData, string[] InvalidFields, string[] ArchiveOnlyFields, string[] BattleTextureFallbacks, Dictionary<string, int> FieldModelFallbacks, GameplayFixture? Gameplay, CompatibilityFixture? Companion, bool ReplayStoryBattle, bool CheckAuthoredWeaponComposition, string? FireCavernEntrance, bool CheckCardRefinement, int? WorldTerrainUvSegment, string? DormitoryBeforeParty, string? FireCavernAfterTimer, FireCavernApproachFixture? FireCavernApproach, FireCavernBattleFixture? FireCavernBattle, FireCavernRewardFixture? FireCavernReward);
    private sealed record CompatibilityFixture(string Mods, string Catalog, string[] RequiredFeatures, ActionFormulaFixture? ActionFormula, int? PrimaryDamageLimit, NativeBattleDamageStages? DamageStages, string[]? DisabledFeatures, Dictionary<string, bool>? Notices);
    private sealed record ActionFormulaFixture(byte Command, ushort Id, byte AttackType, BattleActionFormula Formula);
    private sealed record GameplayFixture(WorldEncounterFixture Area, int ChangedFormation, int[] EnemyCounts, int WorldMessage, string WorldMessageHex, WorldDepartureFixture? WorldDeparture, Dictionary<int, Dictionary<int, int[]>>? BattleCorpus, Dictionary<int, string>? StoryBattleSources, Dictionary<int, string>? EntryOnlyReasons);
    private sealed record WorldDepartureFixture(string Source, PlayerAction Action);
    private sealed record FireCavernApproachFixture(string Source, string? BeforeBattle, string? SelectedKernel = null);
    private sealed record FireCavernRewardFixture(string Source, string? AfterReward, bool ResumeAfterReward = false);
    private sealed record FireCavernBattleFixture(string Source, string? AfterVictory, byte Seed = 1, string? RestoredColdPresentation = null, int[]? RecoveryItems = null, int[]? GuardianForces = null, bool CheckGunbladeContact = false, int? GunbladeDamage = null);
    private sealed record WorldEncounterFixture(int X, int RawZ, int[] GroundTypes, ushort[] Formations);

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void InstalledArchiveAccountsForSelectedResources(int difficulty, bool remastered)
    {
        string? fixturePath = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        Assert.SkipUnless(File.Exists(fixturePath), "Configure the optional fixture catalog.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixturePath!))!;
        Assert.SkipUnless(fixtures.TryGetValue("junction-selected-resource-archive", out string? configured), "Configure the optional Junction resource archive.");
        string configuration = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixturePath!))!);
        ArchiveFixture fixture = JsonSerializer.Deserialize<ArchiveFixture>(File.ReadAllText(configuration)) ?? throw new InvalidDataException("Fixture must describe an archive and its expected selected-resource outcome.");
        string archive = Path.GetFullPath(fixture.Archive, Path.GetDirectoryName(configuration)!);
        Assert.SkipUnless(File.Exists(archive), "The optional Junction resource archive is unavailable.");
        string fixtureDirectory = Path.GetDirectoryName(configuration)!;
        using IsolatedFieldGame? game = remastered ? null : new();
        string? gameDirectory = game?.GameDirectory ?? Environment.GetEnvironmentVariable("MEMORIA_FF8_REMASTERED_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(gameDirectory) && (!remastered || fixture.Companion is not null), "Configure the installed edition and its verified compatibility fixture.");
        string temporary = Directory.CreateTempSubdirectory("ff8-junction-resource-").FullName;
        try
        {
            string mods = Directory.CreateDirectory(Path.Combine(temporary, "Mods")).FullName;
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(mods, "Junction")).FullName, "selected.iroj");
            File.Copy(archive, path);
            string[] disabledFeatures = fixture.Companion?.DisabledFeatures ?? [];
            File.WriteAllText(path + ".ini", $"enabled = 1\noption.Difficulty = {difficulty}\n" + string.Concat(disabledFeatures.Select(feature => $"compatibility.{feature} = 0\n")));
            string? compatibilityCatalog = null;
            if (fixture.Companion is { } companion)
            {
                string source = Path.Combine(Path.GetFullPath(companion.Mods, fixtureDirectory), "Compatibility");
                foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(mods, "Compatibility", Path.GetRelativePath(source, file));
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    File.Copy(file, destination);
                }
                compatibilityCatalog = Path.GetFullPath(companion.Catalog, fixtureDirectory);
            }
            if (fixture.CheckAuthoredWeaponComposition)
            {
                AddIndependentWeaponRules(mods);
            }
            ModDirectories modLocations = new(mods, [], mods, mods);
            using GameResourceHost host = new(gameDirectory!, applicationBaseDirectory: temporary, watch: false, modLocations: modLocations, compatibilityCatalogDirectory: compatibilityCatalog);
            Assert.Equal(remastered ? GameDataEdition.Remastered : GameDataEdition.Classic, host.Resources.Source.Edition);
            const string packageId = "Junction/selected.iroj";
            JunctionModPackage selected = JunctionModImporter.Open(archive, new Dictionary<string, int> { ["Difficulty"] = difficulty });
            Assert.Equal(difficulty, selected.Manifest.Options["Difficulty"]);
            Assert.Equal(fixture.SelectedCount, selected.Files.Count);
            Assert.Equal(fixture.FieldMetadataCount, selected.Files.Count(file => JunctionEncodedResources.IsFieldMetadata(file.RelativePath)));
            Assert.Equal(fixture.UnmatchedFieldCount, selected.Files.Count(file => JunctionEncodedResources.IsUnusedFieldMember(file.RelativePath)));
            var mounted = selected.Files.Where(file => !JunctionEncodedResources.IsFieldMetadata(file.RelativePath) && !JunctionEncodedResources.IsUnusedFieldMember(file.RelativePath)).Select(file => (File: file, Key: JunctionEncodedResources.Address(file.RelativePath))).ToArray();
            Assert.All(mounted, item => Assert.True(item.Key.HasValue, $"No runtime address for {item.File.RelativePath}."));
            Assert.Equal(mounted.Length, mounted.Select(item => item.Key).Distinct().Count());
            string[] dataFailures = host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidEncodedResource" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] fieldFailures = host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidFieldResource" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] archiveOnly = host.Mods.Diagnostics.Where(item => item.Code == "Junction.ArchiveOnlyFieldModel" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] battleFallbacks = host.Mods.Diagnostics.Where(item => item.Code == "Junction.BattleTextureFallback" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] fieldFallbacks = host.Mods.Diagnostics.Where(item => item.Code == "Junction.FieldModelFallback" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            Assert.True(fixture.InvalidData.Order().SequenceEqual(dataFailures) && fixture.InvalidFields.Order().SequenceEqual(fieldFailures), string.Join(Environment.NewLine, host.Mods.Diagnostics.Where(item => item.Code is "Junction.InvalidEncodedResource" or "Junction.InvalidFieldResource").Distinct()));
            Assert.Equal(fixture.ArchiveOnlyFields.Order(), archiveOnly);
            Assert.Equal(fixture.BattleTextureFallbacks.Order(), battleFallbacks);
            Assert.Equal(fixture.FieldModelFallbacks.Keys.Order(), fieldFallbacks);
            if (dataFailures.Length > 0)
            {
                Assert.Equal(ModUpdateOutcome.Failed, host.Mods.View.Outcome);
                Assert.DoesNotContain(host.Resources.CaptureEncodedResources(), item => item.Content.Provenance.StartsWith(packageId + ":", StringComparison.Ordinal));
                return;
            }
            ModPackage package = Assert.Single(host.Mods.Catalog.Packages, candidate => candidate.Id == packageId);
            Assert.True(package.Status == ModEffectiveStatus.Active, string.Join(Environment.NewLine, host.Mods.Diagnostics.Select(item => $"{item.Code} {item.PackageId} {item.RelativePath} {item.Message}")));
            if (fixture.Companion is { } requested)
            {
                var features = package.Compatibility!.Features;
                Assert.True(requested.RequiredFeatures.Order().SequenceEqual(features.Where(feature => feature.EffectiveEnabled).Select(feature => feature.Id).Order()),
                    string.Join(Environment.NewLine, features.Select(feature => $"{feature.Id}: {feature.EffectiveEnabled}, {feature.UnavailableReason}")));
                foreach ((string id, bool equivalent) in requested.Notices ?? [])
                {
                    CompatibilityFeatureState notice = Assert.Single(features, feature => feature.Id == id);
                    Assert.True(notice.IsNotice);
                    Assert.False(notice.EffectiveEnabled);
                    Assert.Equal(equivalent, notice.IsReviewedEquivalent);
                    Assert.NotNull(notice.NoticeTranslations);
                }
                output.WriteLine($"{host.Resources.Source.Edition} profile {difficulty} published the exact {requested.RequiredFeatures.Length} enabled compatibility features and verified {requested.Notices?.Count ?? 0} expected notices.");
            }
            Assert.Equal(difficulty, package.JunctionMetadata?.Options["Difficulty"]);
            using GameAssets assets = new(gameDirectory!, resources: host.Resources);
            using GameAssets baseGame = new(gameDirectory!);
            Dictionary<ResourceKey, ResourceContent> publishedResources = host.Resources.CaptureEncodedResources().ToDictionary(item => item.Key, item => item.Content);
            List<string> failures = [];
            foreach (var item in mounted)
            {
                JunctionReplacement file = item.File;
                ResourceKey key = item.Key!.Value;
                if (fieldFailures.Contains(ModCatalogSnapshot.NormalizePath(file.RelativePath)) || archiveOnly.Contains(ModCatalogSnapshot.NormalizePath(file.RelativePath)))
                {
                    continue;
                }
                using Stream source = file.OpenRead();
                ResourceContent? published = publishedResources.GetValueOrDefault(key);
                if (published is null || published.Provenance != $"{package.Id}:{file.RelativePath}")
                {
                    failures.Add($"{key} fell back to {published?.Provenance ?? "missing"}.");
                    continue;
                }
                using Stream winner = published.OpenRead();
                string pathKey = ModCatalogSnapshot.NormalizePath(file.RelativePath);
                if (battleFallbacks.Contains(pathKey))
                {
                    AssertWholeTextureFallback(Read(source), Read(winner), baseGame.ReadResource(key));
                    continue;
                }
                if (fixture.FieldModelFallbacks.TryGetValue(pathKey, out int model))
                {
                    string field = key.Path.Split('/')[1];
                    FieldAssets installed = baseGame.LoadField(baseGame.ReadFieldLogicResources(field).Id);
                    FieldAssets selectedField = assets.LoadField(assets.ReadFieldLogicResources(field).Id);
                    Assert.Equal(installed.Models[model].Name, selectedField.Models[model].Name);
                    Assert.NotEqual(installed.NativeRegistration?.One.Sha256, selectedField.NativeRegistration?.One.Sha256);
                    continue;
                }
                if (!SHA256.HashData(winner).AsSpan().SequenceEqual(SHA256.HashData(source)))
                {
                    failures.Add($"{key} contains different bytes than the selected entry.");
                }
            }
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidFieldResource").Select(item => item.Message).Distinct().Concat(failures)));
            output.WriteLine($"{host.Resources.Source.Edition} profile {difficulty} accounted for {selected.Files.Count} archive members and verified {mounted.Length - fieldFailures.Length - archiveOnly.Length} runtime resource winners.");
            _ = assets.ReadNativeShopDefinitions();
            _ = assets.ReadNativeWeaponShopDefinitions();
            _ = assets.ReadNativeChocoboWorldTransferTable();
            NativeRefinementDefinitions refinements = assets.ReadNativeRefinementDefinitions();
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
            if (fixture.CheckCardRefinement)
            {
                AssertSelectedCardRefinement(assets, refinements, menu, temporary);
            }
            Assert.Equal(6, menu.MagicSortChoices().Count);
            Assert.Equal(Hash(host.Resources.Read(new("main/init.out"))), assets.ReadNewGameCharacterVitals().InitOutSha256);
            using BattleAssets battle = new(gameDirectory!, host.Resources);
            Assert.Equal(Hash(host.Resources.Read(new("battle/scene.out"))), battle.EncounterSourceHash);
            if (fixture.CheckAuthoredWeaponComposition)
            {
                AssertComposedWeaponRules(battle);
            }
            if (fixture.Companion is { } expected)
            {
                Assert.Equal(expected.PrimaryDamageLimit, battle.NativePrimaryDamageLimit);
                Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(expected.DamageStages), JsonSerializer.SerializeToElement(battle.NativeDamageStages)));
                if (expected.ActionFormula is { } formula)
                {
                    BattleNativeAction selectedAction = Assert.Single(battle.NativeActions, action => action.Command == formula.Command && action.ActionId == formula.Id);
                    Assert.Equal(formula.AttackType, selectedAction.AttackType);
                    Assert.Equal(formula.Formula, selectedAction.Formula);
                }
            }
            using WorldAssets world = new(gameDirectory!, host.Resources);
            Assert.Equal(Hash(host.Resources.Read(new("world/wmsetus.obj"))), world.AllocationProgramSha256);
            if (fixture.WorldTerrainUvSegment is int segment)
            {
                AssertOriginalWorldTerrainCoordinates(host.Resources, world, segment);
            }
            if (fixture.ReplayStoryBattle)
            {
                ExpandedHostedEffect301Tests.AssertStoryInitialization(gameDirectory!, host.Resources, repeat: true);
            }
            if (fixture.FireCavernEntrance is not null)
            {
                string? afterTimer = fixture.FireCavernAfterTimer is null ? null : Path.GetFullPath(fixture.FireCavernAfterTimer, fixtureDirectory);
                AssertSelectedFireCavernEntrance(assets, baseGame, Path.GetFullPath(fixture.FireCavernEntrance, fixtureDirectory), afterTimer);
            }
            if (fixture.DormitoryBeforeParty is not null)
            {
                AssertSelectedGardenPartyReward(assets, Path.GetFullPath(fixture.DormitoryBeforeParty, fixtureDirectory), temporary);
            }
            if (fixture.FireCavernApproach is { } cavern)
            {
                AssertSelectedFireCavernApproach(assets, host, cavern, fixtureDirectory);
            }
            if (fixture.FireCavernBattle is { } ifrit)
            {
                AssertSelectedFireCavernBattle(assets, host, ifrit, fixtureDirectory);
            }
            if (fixture.FireCavernReward is { } reward)
            {
                AssertSelectedFireCavernReward(assets, host, reward, fixtureDirectory);
            }
            if (fixture.Gameplay is { } gameplay)
            {
                List<string> gameplayErrors = [];
                if (difficulty == 2 && gameplay.WorldDeparture is { } departure)
                {
                    try
                    {
                        AssertSelectedWorldDeparture(assets, baseGame, world, Path.GetFullPath(departure.Source, fixtureDirectory), departure.Action, temporary);
                    }
                    catch (Exception exception)
                    {
                        gameplayErrors.Add($"Selected world departure: {exception.Message}");
                    }
                }
                try
                {
                    AssertGameplayConsumers(assets, menu, world, battle, gameplay, difficulty, fixtureDirectory, temporary, host.GameplayPolicy);
                }
                catch (Exception exception)
                {
                    gameplayErrors.Add(exception.Message);
                }
                Assert.True(gameplayErrors.Count == 0, string.Join(Environment.NewLine, gameplayErrors));
            }
        }
        finally
        {
            Directory.Delete(temporary, true);
        }
    }

    private static void AddIndependentWeaponRules(string mods)
    {
        string package = Path.Combine(mods, "Memoria", "independent-weapon-rules");
        string directory = Directory.CreateDirectory(Path.Combine(package, "tables", "weapon-damage")).FullName;
        File.WriteAllText(Path.Combine(package, "mod.json"), """{"id":"independent-weapon-rules","package":"Test","name":"Authored weapon rules","description":{"en":"Independent weapon values."}}""");
        File.WriteAllText(Path.Combine(directory, "magic.json"), """
            {"schemaVersion":1,"rules":{"magicBasePower":[
              {"equipped":{"character":2,"weapon":13},"element":8,"addPower":6},
              {"equipped":{"character":5,"weapon":27},"command":4,"minimumPower":10,"addPower":1,"statusChance":253}
            ]}}
            """);
    }

    private static void AssertComposedWeaponRules(BattleAssets battle)
    {
        NativeBattleWeaponDamageRules rules = Assert.IsType<NativeBattleWeaponDamageRules>(battle.NativeWeaponDamage);
        Assert.Equal(new NativeBattleWeaponSelector(1, 9), Assert.Single(rules.IgnorePhysicalZombieMitigation!));
        Assert.Equal(new NativeBattleWeaponMagicPowerRule(new(2, 13), 6, Element: 8), Assert.Single(rules.MagicBasePower!, rule => rule.Equipped == new NativeBattleWeaponSelector(2, 13)));
        Assert.Equal(new NativeBattleWeaponMagicPowerRule(new(5, 27), 18, Command: 4, MinimumPower: 10, StatusChance: 254), Assert.Single(rules.MagicBasePower!, rule => rule.Equipped == new NativeBattleWeaponSelector(5, 27)));
        Assert.Equal(new byte[] { 9, 10, 11, 12 }, rules.TriggerPower!.Select(rule => rule.ResultPower));
    }

    private static void AssertSelectedCardRefinement(GameAssets assets, NativeRefinementDefinitions definitions, LiveMenuCatalog names, string temporary)
    {
        const int quistis = 103;
        const int cardMod = 115;
        Assert.Equal("Quistis", names.CardName(quistis));
        int index = definitions.FindRecipeIndex(cardMod, quistis);
        Assert.True(index >= 0);
        NativeRefinementRecipe recipe = definitions.Recipe(cardMod, index);
        Assert.Equal("Doc's Code", names.ItemName(recipe.Output)?.Replace('’', '\''));
        Assert.Equal((1, 1), ((int)recipe.IngredientCount, (int)recipe.OutputCount));

        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { Flags = 1, LearnedBank = new(0, 1UL << (cardMod - 64)) };
        NativeCardInventory cards = NativeCardInventory.CreateNewGame().Acquire(quistis, out int result);
        Assert.Equal(0, result);
        GameSession session = new(new GameState
        {
            Scene = SceneKind.Field, FieldId = 114, CharacterVitals = vitals, Economy = assets.ReadNewGameEconomy(), CardInventory = cards,
            LimitProgress = assets.ReadNewGameLimitProgress(), ShotAvailability = assets.ReadNewGameShotAvailability(), SalaryPresentation = NativeSalaryPresentation.FromColdProcess(), WorldControls = NativeWorldControlState.CreateNewGame()
        });
        FieldAssets field = assets.LoadField(114);
        EventEngine engine = CreateMenuEngine(session);
        MenuController menu = new(() =>
        {
            MenuData data = LiveMenuData.Build(session.State, catalog: names);
            NativeRefinementMenuProjection.Augment(data, session.State, definitions, names);
            return data;
        }, action => Assert.True(engine.Apply(NativeRefinementMenuProjection.PlayerAction(action)).Accepted));
        int before = ItemStock(session);
        menu.Open("ability-refine");
        menu.Execute(new MenuAction("select-recipe", $"native-refine-{cardMod}-{index}"));
        MenuAction refine = Assert.Single(menu.Entries, entry => entry is { Id: "1", Enabled: true }).Action!;
        menu.Execute(refine);
        Assert.Equal(0, session.CardInventory!.AvailableCount(quistis));
        Assert.Equal(before + 1, ItemStock(session));

        string save = Path.Combine(temporary, "card-refinement.json");
        session.Save(save);
        GameSession restored = new(GameSession.Load(save));
        EventEngine afterRestore = CreateMenuEngine(restored);
        Assert.Equal(0, definitions.MaximumBatches(restored.CharacterVitals!, restored.Economy!, restored.CardInventory, cardMod, index, 0));
        Assert.Throws<InvalidOperationException>(() => afterRestore.Apply(NativeRefinementMenuProjection.PlayerAction(refine)));
        Assert.Equal(0, restored.CardInventory!.AvailableCount(quistis));
        Assert.Equal(before + 1, ItemStock(restored));

        int ItemStock(GameSession owner) => owner.Economy!.Items.SingleOrDefault(stock => stock.ItemId == recipe.Output)?.Count ?? 0;

        EventEngine CreateMenuEngine(GameSession owner)
        {
            EventEngine events = new(owner) { ResolveNativeRefinementDefinitions = () => definitions };
            events.LoadField(field.Id, field.Jsm, field.Messages);
            return events;
        }
    }

    private void AssertOriginalWorldTerrainCoordinates(ResourceService resources, WorldAssets assets, int id)
    {
        using Stream terrain = resources.Get(new ResourceKey("world/wmx.obj")).OpenRead();
        byte[] bytes = new byte[WorldAssets.SegmentBytes];
        terrain.Seek((long)id * bytes.Length, SeekOrigin.Begin);
        terrain.ReadExactly(bytes);
        WorldSegment segment = assets.GetSegment(id);
        int differentUvs = 0;
        foreach (WorldTriangle triangle in segment.Triangles)
        {
            int block = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4 + triangle.NativeBlockIndex * 4)));
            int start = block + 4 + triangle.NativePolygonIndex * 16 + 6;
            Vector2 expectedA = ReadTexelCenter(start);
            Vector2 expectedB = ReadTexelCenter(start + 2);
            Vector2 expectedC = ReadTexelCenter(start + 4);
            Assert.Equal((expectedA, expectedB, expectedC), (triangle.UvA, triangle.UvB, triangle.UvC));
            if (expectedA != expectedB && expectedA != expectedC && expectedB != expectedC)
            {
                differentUvs++;
            }
        }
        Assert.True(differentUvs > 0);
        output.WriteLine($"World terrain {id} preserved the six packed UV bytes for {segment.Triangles.Count} polygons ({differentUvs} with three distinct UV corners), followed by texel-center sampling.");

        Vector2 ReadTexelCenter(int offset) => (new Vector2(bytes[offset], bytes[offset + 1]) + new Vector2(0.5f)) / 256;
    }

    private void AssertGameplayConsumers(GameAssets assets, LiveMenuCatalog menu, WorldAssets worldAssets, BattleAssets battleAssets, GameplayFixture fixture, int difficulty, string fixtureDirectory, string temporary, GameplayTuningPolicy policy)
    {
        WorldEncounterFixture area = fixture.Area;
        ushort[] formations = area.GroundTypes.SelectMany(ground => Assert.IsType<NativeWorldEncounterDefinition>(worldAssets.ReadRandomEncounterDefinition(area.X, area.RawZ, checked((byte)ground), 1)).Formations).Distinct().Order().ToArray();
        Assert.Equal(area.Formations, formations);
        Assert.Equal(fixture.WorldMessageHex, Convert.ToHexString(worldAssets.ReadWorldMessageBytes(fixture.WorldMessage)));
        Assert.Equal(fixture.EnemyCounts[difficulty - 1], battleAssets.LoadEncounter(fixture.ChangedFormation).Enemies.Count);

        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        using GameWorld game = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, readGameplayPolicy: () => policy);
        Assert.True(game.EnsureField());
        FieldAssets field = Assert.IsType<FieldAssets>(game.Field);
        NativeCharacterVitals vitals = Assert.IsType<NativeCharacterVitals>(session.State.CharacterVitals);
        IReadOnlyList<byte> order = menu.MagicSortOrder(1);
        byte row = vitals.GetBattlePartyRows(3).First(row => row != 255);
        byte[] chosenSpells = order.Take(2).ToArray();
        vitals = vitals.ChangeMagicStock(row, chosenSpells[1], 3, MagicOperationReason.DrawStock, out _).ChangeMagicStock(row, chosenSpells[0], 4, MagicOperationReason.DrawStock, out _);
        vitals = vitals.RearrangeMagicStock(row, order);
        Assert.Equal(chosenSpells, vitals.GetMagicInventory(row).Take(2).Select(stock => stock.SpellId));
        session.SetCharacterVitals(vitals, updateFieldCheckpoints: true);
        string save = Path.Combine(temporary, "field.json");
        session.Save(save);
        GameSession resumed = new(GameSession.Load(save));
        using GameWorld resumedGame = new(resumed, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, readGameplayPolicy: () => policy);
        Assert.True(resumedGame.EnsureField());
        Assert.Equal(field.Id, resumedGame.Field!.Id);
        Assert.Equal(vitals.GetMagicInventory(row), resumed.State.CharacterVitals!.GetMagicInventory(row));
        Assert.Equal(game.Events.Frame, resumedGame.Events.Frame);

        NativeBattleMusicEntryResources music = new NativeMusicCatalog(assets.GameDirectory).ReadBattleEntryResources();
        List<string> failures = [];
        Dictionary<int, int[]> corpus = fixture.BattleCorpus?.GetValueOrDefault(difficulty) ?? [];
        HashSet<int> loaded = [];
        HashSet<int> played = [];
        int ready = 0;
        int[] encounters = formations.Select(id => (int)id).Append(fixture.ChangedFormation).Concat(corpus.Keys).Distinct().ToArray();
        foreach (int formation in encounters)
        {
            try
            {
                BattleDefinition definition = CreateEncounter(formation);
                NativeBattleMusicEntryPreparation entry = NativeBattleMusicEntry.Prepare52CE30(checked((ushort)formation), definition.NativeFlags, new(1, null, null, null, 0, null), 5, -1, NativeGlobalSoundProcess.FromBufferlessColdProcess(), music);
                BattleSession battle = GameWorld.CreateLiveBattleSession(definition with { NativeMusicProcess = entry.MusicProcess, NativeGlobalSoundProcess = entry.SoundProcess }, new GameplayPreferences { AtbMode = BattleAtbMode.Normal }, assets, resumedGame.BattleResources);
                for (int callback = 0; callback < 1200 && !battle.NativeEntryReady; callback++)
                {
                    battle.Tick();
                }
                Assert.True(battle.NativeEntryReady, "Native entry did not complete within 1,200 callbacks.");
                ready++;
                BattleCombatant[] enemies = battle.Combatants.Where(actor => !actor.IsPlayer && actor.IsActive && actor.NativeAi is not null).ToArray();
                loaded.UnionWith(enemies.Select(enemy => enemy.ModelId));
                int[] targets = corpus.TryGetValue(formation, out int[]? selected) ? selected : [enemies[0].ModelId];
                if (fixture.EntryOnlyReasons?.GetValueOrDefault(formation) is { } entryOnly)
                {
                    Assert.All(targets, model => Assert.Contains(enemies, enemy => enemy.ModelId == model));
                    output.WriteLine($"Formation {formation} entered with enemy models [{string.Join(", ", targets)}]. {entryOnly}");
                    continue;
                }
                foreach (int model in targets)
                {
                    try
                    {
                        BattleSession turn = targets.Length == 1 ? battle : battle.ForkForContinuation();
                        BattleCombatant enemy = turn.Combatants.First(actor => !actor.IsPlayer && actor.IsActive && actor.NativeAi is not null && actor.ModelId == model);
                        foreach (BattleCombatant other in turn.Combatants.Where(other => !other.IsPlayer))
                        {
                            other.Atb = other == enemy ? BattleSession.AtbMaximum : 0;
                        }
                        bool completedTurn = false;
                        turn.DiagnosticCounterCallbackObserved += receipt => completedTurn |= receipt.Actor.Id == enemy.Id && receipt.AiStage == 1 && receipt.Phase == BattleDiagnosticCounterCallbackPhase.AiExited;
                        for (int callback = 0; callback < 600 && !completedTurn; callback++)
                        {
                            turn.Tick();
                        }
                        Assert.True(completedTurn, "No enemy turn callback completed within 600 callbacks.");
                        BattleSession continued = turn.ForkForContinuation();
                        turn.Tick();
                        continued.Tick();
                        Assert.Equal(turn.EncounterId, continued.EncounterId);
                        Assert.Equal(turn.NativeHostCallbacks, continued.NativeHostCallbacks);
                        BattleSnapshot actual = turn.Capture();
                        BattleSnapshot reproduced = continued.Capture();
                        Assert.Equal(actual.NativeCrtRandom, reproduced.NativeCrtRandom);
                        Assert.Equal(actual.Random!.Indexes.ToArray(), reproduced.Random!.Indexes.ToArray());
                        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(turn.QueuedActions.Select(DescribeQueuedAction)), JsonSerializer.SerializeToElement(continued.QueuedActions.Select(DescribeQueuedAction))));
                        played.Add(model);
                    }
                    catch (Exception exception)
                    {
                        failures.Add($"Formation {formation}, enemy {model}: {exception}");
                    }
                }
            }
            catch (Exception exception)
            {
                failures.Add($"Formation {formation}: {exception}");
            }
        }
        string coverage = $"{assets.Resources.Source.Edition} profile {difficulty}. Native-ready {ready}/{encounters.Length}. Initialized enemies [{string.Join(", ", loaded.Order())}]. Executed turns [{string.Join(", ", played.Order())}].";
        output.WriteLine(coverage);
        Assert.True(failures.Count == 0, $"{coverage}{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");

        BattleDefinition CreateEncounter(int formation)
        {
            if (fixture.StoryBattleSources?.GetValueOrDefault(formation) is not { } entrySource)
            {
                return resumedGame.CreateEncounterBattle(formation);
            }
            GameState source = AutoPlayCheckpointStore.Load(Path.GetFullPath(entrySource, fixtureDirectory));
            BattleEncounterOccurrence pending = Assert.IsType<BattleEncounterOccurrence>(source.PendingBattleEncounter);
            Assert.Equal(formation, pending.Formation);
            ScriptedBattleOwner owner = Assert.IsType<ScriptedBattleOwner>(pending.ScriptedOwner);
            NativeCharacterVitals stock = Assert.IsType<NativeCharacterVitals>(source.CharacterVitals);
            NativeCharacterVitals previous = resumed.State.CharacterVitals!;
            NativeCharacterVitals entry = previous with { CombatParty = stock.CombatParty.ToArray() };
            resumed.SetCharacterVitals(entry);
            try
            {
                return resumedGame.CreateEncounterBattle(formation, activeFlags: checked((ushort)owner.Flags));
            }
            finally
            {
                resumed.SetCharacterVitals(previous);
            }
        }
    }

    private static object DescribeQueuedAction(BattleAttackCommand action)
    {
        BattleTargetRequest request = action.TargetRequest;
        return new
        {
            Action = action,
            Request = JsonSerializer.SerializeToElement(request.Selection, request.Selection.GetType()),
            request.Eligibility,
            request.AllowsKnockedOutAllies,
            request.Replacement,
            DeathCallbackActor = request.DeathCallbackSelf?.ActorId,
            CallbackActor = action.ExpandedAiCallback?.Actor.ActorId,
            CallbackStage = action.ExpandedAiCallback?.Stage
        };
    }

    private static void AssertSelectedWorldDeparture(GameAssets assets, GameAssets original, WorldAssets selectedWorld, string departure, PlayerAction action, string temporary)
    {
        GameState originalState = AutoPlayCheckpointStore.Load(departure, original.ReadNewGameLimitProgress);
        GameState compatible = NativeCharacterInitialization.RestoreMissingStatusPassiveFlags(originalState, original.ReadNewGameCharacterVitals());
        string migratedDeparture = Path.Combine(temporary, "world-departure-with-status-flags.json");
        GameSession migration = new(compatible);
        using (GameWorld source = new(migration, original.GameDirectory, resources: original.Resources, sharedAssets: original, validateWorldPresentation: false))
        {
            Assert.True(source.EnsureField());
            Assert.Equal(originalState.EventState!.Value.GetProperty("Frame").GetInt64(), source.Events.Frame);
            migration.Save(migratedDeparture);
        }
        GameSession departing = new(GameSession.Load(migratedDeparture));
        using GameWorld active = new(departing, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false);
        Assert.True(active.EnsureField());
        Assert.True(active.Apply(action).Accepted);
        Assert.Equal(SceneKind.WorldMap, departing.State.Scene);
        Assert.Equal(selectedWorld.AllocationProgramSha256, active.WorldScene!.AllocationProgramSha256);

        string save = Path.Combine(temporary, "world.json");
        departing.Save(save);
        GameSession resumed = new(GameSession.Load(save));
        using GameWorld restored = new(resumed, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false);
        Assert.True(restored.EnsureField());
        Assert.Equal(selectedWorld.AllocationProgramSha256, restored.WorldScene!.AllocationProgramSha256);
        PlayerAction next = new(PlayerActionKind.Wait);
        Assert.Equal(active.Apply(next), restored.Apply(next));
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(departing.State.World), JsonSerializer.SerializeToElement(resumed.State.World)));
    }

    private void AssertSelectedFireCavernEntrance(GameAssets assets, GameAssets original, string source, string? afterTimer)
    {
        const int beforeGuards = 136;
        const int timerChoice = 129;
        GameState checkpoint = AutoPlayCheckpointStore.Load(source, original.ReadNewGameLimitProgress);
        Assert.Equal(beforeGuards, checkpoint.FieldId);
        Assert.Equal(checkpoint.EventState!.Value.GetProperty("ProgramHash").GetString(), assets.ReadFieldProgramHash(beforeGuards));
        GameSession session = new(NativeCharacterInitialization.RestoreMissingStatusPassiveFlags(checkpoint, original.ReadNewGameCharacterVitals()));
        using GameWorld active = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false);
        Assert.True(active.EnsureField());
        Assert.Equal(checkpoint.EventState.Value.GetProperty("Frame").GetInt64(), active.Events.Frame);
        IfritCausalRecreationTests.WalkGateway(active, session, timerChoice);
        Assert.Equal(timerChoice, session.State.FieldId);
        IfritCausalRecreationTests.WalkDirectToInteraction(active, session, 10);
        Assert.True(active.Apply(new(PlayerActionKind.Interact, 10)).Accepted);
        for (int callback = 0; callback < 600 && active.Events.ExamTimer?.TimerMemoryActivated != true; callback++)
        {
            if (active.Events.CurrentDialogue is { MessageId: 4 or 9, ObjectId: 11, ScriptId: 66 } dialogue)
            {
                SelectWhenReady(active, dialogue, 0);
            }
            else
            {
                AdvanceStoryPrompt(active);
            }
        }
        Assert.Equal(assets.ReadFieldProgramHash(timerChoice), active.Events.Capture().GetProperty("ProgramHash").GetString());
        Assert.True(active.Events.DialogueOutcomes.Any(receipt => receipt is { FieldId: timerChoice, ObjectId: 11, ScriptId: 66, MessageId: 9, Choice: 0 }),
            $"The shortest choice did not complete at {active.NextTrigger}. Current dialogue: {active.Events.CurrentDialogue}. Choices: {string.Join(", ", active.Events.DialogueOutcomes.Where(receipt => receipt.FieldId == timerChoice).Select(receipt => $"{receipt.MessageId}/{receipt.Choice}"))}.");
        Assert.Equal(1, session.State.Variables.GetValueOrDefault(554));
        Assert.InRange(active.Events.ExamTimer!.RequireRemaining(), 598, 600);
        output.WriteLine($"Selected Fire Cavern shortest timer armed at field {timerChoice}, frame {active.Events.Frame}, with {active.Events.ExamTimer.RequireRemaining()} seconds and reward eligibility byte {session.State.Variables[554]}.");
        if (afterTimer is not null)
        {
            Assert.NotEqual(Path.GetFullPath(source), afterTimer);
            session.Save(afterTimer, compact: true);
            GameState restored = GameSession.Load(afterTimer);
            Assert.Equal(session.State.Variables[554], restored.Variables[554]);
            Assert.Equal(active.Events.ExamTimer.RequireRemaining(), restored.ExamTimer!.RequireRemaining());
            Assert.Equal(active.Events.Frame, restored.EventState!.Value.GetProperty("Frame").GetInt64());
        }
    }

    private void AssertSelectedGardenPartyReward(GameAssets assets, string source, string temporary)
    {
        const int dorm = 241;
        const int party = 221;
        const int agreement = 730;
        const int commonReward = 175;
        const int earlyReward = 125;
        GameSession session = new(GameplaySaveSessionLoader.Load(source, assets.GameDirectory, sharedAssets: assets));
        using GameWorld active = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false);
        Assert.True(active.EnsureField());
        Assert.Equal(dorm, session.State.FieldId);
        Assert.Equal(0, session.State.Variables[agreement] & 1);
        int commonBefore = ItemStock(commonReward);
        int earlyBefore = ItemStock(earlyReward);
        AutoPlayController controller = new(session, () => active, session.Restore, temporary);
        controller.StartFromCurrentState();
        HashSet<int> fields = [dorm];
        HashSet<int> partyMessages = [];
        bool spokeToSelphie = false;
        for (int step = 0; step < 650 && controller.Error is null && (session.State.Variables[agreement] & 1) == 0; step++)
        {
            DialogueState? dialogue = active.Events.CurrentDialogue;
            if (session.State.FieldId == party && dialogue is not null)
            {
                partyMessages.Add(dialogue.MessageId);
            }
            if (session.State.FieldId == party && !spokeToSelphie && active.Events.NextTrigger.Kind == PlayerTriggerKind.Playable)
            {
                IfritCausalRecreationTests.WalkRoutedToInteraction(active, session, 2);
                Assert.True(active.Apply(new(PlayerActionKind.Interact, 2)).Accepted);
                spokeToSelphie = true;
            }
            else if (session.State.FieldId == party && dialogue is { MessageId: 15, FirstChoice: not null })
            {
                SelectWhenReady(active, dialogue, 0);
            }
            else
            {
                controller.Advance(1);
            }
            fields.Add(session.State.FieldId);
        }
        Assert.Null(controller.Error);
        Assert.Contains(243, fields);
        Assert.Equal(party, session.State.FieldId);
        Assert.Equal(assets.ReadFieldProgramHash(party), active.Events.Capture().GetProperty("ProgramHash").GetString());
        Assert.True((session.State.Variables[agreement] & 1) != 0, $"Festival agreement did not occur at {active.NextTrigger}. Current dialogue: {active.Events.CurrentDialogue}. Observed party messages: {string.Join(", ", partyMessages)}.");
        for (int callback = 0; callback < 360 && ItemStock(commonReward) == commonBefore; callback++)
        {
            AdvanceStoryPrompt(active);
        }
        Assert.True(ItemStock(commonReward) == commonBefore + 1, $"The Festival item was not granted at {active.NextTrigger}.");
        Assert.Equal(earlyBefore, ItemStock(earlyReward));
        output.WriteLine($"Selected SeeD party's late-join branch granted item {commonReward} once at field {party}, frame {active.Events.Frame}.");

        int ItemStock(int item) => session.Economy!.Items.SingleOrDefault(stock => stock.ItemId == item)?.Count ?? 0;
    }

    private void AssertSelectedFireCavernApproach(GameAssets assets, GameResourceHost host, FireCavernApproachFixture fixture, string fixtureDirectory)
    {
        string source = Path.GetFullPath(fixture.Source, fixtureDirectory);
        GameState checkpoint = GameSession.Load(source);
        if (fixture.SelectedKernel is { } selectedPath)
        {
            NativeCharacterVitals saved = Assert.IsType<NativeCharacterVitals>(checkpoint.CharacterVitals);
            NativeCharacterVitals installed = GameplaySaveGuardianForceDefinitions.Select(assets.ReadNewGameCharacterVitals(), host);
            NativeCharacterVitals selected = GameplaySaveCharacters.Capture(saved).Restore(installed);
            Assert.Equal(installed.KernelSha256, selected.KernelSha256);
            Assert.Equal(saved.CombatParty, selected.CombatParty);
            Assert.Equal(saved.Records.Select(row => (row.HitPoints, row.Experience)), selected.Records.Select(row => (row.HitPoints, row.Experience)));
            string migrated = Path.GetFullPath(selectedPath, fixtureDirectory);
            Assert.NotEqual(source, migrated);
            GameState reprojection = checkpoint with
            {
                CharacterVitals = selected,
                Economy = GameplaySaveEconomy.Capture(checkpoint.Economy!).Restore(assets.ReadNewGameEconomy()),
                LimitProgress = GameplaySaveLimitProgress.Capture(checkpoint.LimitProgress!).Restore(assets.ReadNewGameLimitProgress()),
                CharacterAppearance = checkpoint.CharacterAppearance is { } appearance ? assets.ReadNewGameCharacterAppearance() with { Records = appearance.Records } : null,
                ShotAvailability = checkpoint.ShotAvailability is { } shots ? assets.ReadNewGameShotAvailability() with { Flags770 = shots.Flags770 } : null,
                ShopHistory = checkpoint.ShopHistory is { } shops ? assets.ReadNewGameShopHistory() with { Bytes = shops.Bytes } : null,
                WeaponRecipes = checkpoint.WeaponRecipes is { } recipes ? assets.ReadNewGameWeaponRecipes() with { Bits = recipes.Bits, ObtainedWeaponsBits = recipes.ObtainedWeaponsBits, MagazineRecipeBits = recipes.MagazineRecipeBits } : null
            };
            JsonObject field = JsonNode.Parse(checkpoint.EventState!.Value.GetRawText())!.AsObject();
            field[nameof(GameState.CharacterVitals)] = JsonSerializer.SerializeToNode(reprojection.CharacterVitals);
            field[nameof(GameState.Economy)] = JsonSerializer.SerializeToNode(reprojection.Economy);
            field[nameof(GameState.LimitProgress)] = JsonSerializer.SerializeToNode(reprojection.LimitProgress);
            field[nameof(GameState.CharacterAppearance)] = JsonSerializer.SerializeToNode(reprojection.CharacterAppearance);
            field[nameof(GameState.ShotAvailability)] = JsonSerializer.SerializeToNode(reprojection.ShotAvailability);
            field[nameof(GameState.ShopHistory)] = JsonSerializer.SerializeToNode(reprojection.ShopHistory);
            field[nameof(GameState.WeaponRecipes)] = JsonSerializer.SerializeToNode(reprojection.WeaponRecipes);
            new GameSession(reprojection with { EventState = JsonSerializer.SerializeToElement(field) }).Save(migrated, compact: true);
            checkpoint = GameSession.Load(migrated);
        }
        GameSession session = new(checkpoint);
        Assert.Equal(129, session.State.FieldId);
        Assert.Equal(600, session.State.ExamTimer!.RequireRemaining());
        Assert.Equal(1, session.State.Variables[554]);
        using GameWorld active = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
        Assert.True(active.EnsureField());
        active.ApplyBattleInput(new(BattleInputKind.ConfigurePlaythrough, FullCombat: true));
        List<int> fields = [129];
        List<int> fled = [];
        for (int input = 0; input < 1600 && active.Events.PendingInteractiveBattle is not { Encounter: 94 }; input++)
        {
            if (fields[^1] != session.State.FieldId)
            {
                fields.Add(session.State.FieldId);
            }
            if (session.State.RandomEncounters?.Pending is { } encounter)
            {
                EscapeRandomBattle(encounter.Formation);
                continue;
            }
            if (active.NextTrigger.Kind != PlayerTriggerKind.Playable)
            {
                if (active.Events.Scene.NativeTutorial is not null || active.Events.Scene.NativeMenuTutorial is not null)
                {
                    active.Apply(new(active.Tutorial is null ? PlayerActionKind.Cancel : PlayerActionKind.Confirm));
                }
                else
                {
                    AdvanceStoryPrompt(active);
                }
                continue;
            }
            IReadOnlyList<AutoPlayTarget> targets = active.DiscoverAutoPlayTargets();
            int story = active.Events.Variables.GetValueOrDefault(256);
            string? passage = session.State.FieldId == 130 ? "130:line:10" : AutoPlayTraversalPolicy.FireCavernExamPassage(session.State.FieldId, story, active.Events.ExamTimer, targets, id => targets.Any(candidate => candidate.CoverageId == id));
            if (passage is null || targets.FirstOrDefault(candidate => candidate.CoverageId == passage) is not { } target)
            {
                AdvanceStoryPrompt(active);
                continue;
            }
            int from = session.State.FieldId;
            AutoPlayWalkResult step = active.WalkAutoPlayApproach(target, () => { });
            if (step.Arrived && session.State.FieldId == from && !step.ContactTriggered && !step.Interrupted)
            {
                active.WalkAutoPlayContact(target, () => { });
            }
        }
        if (fields[^1] != session.State.FieldId)
        {
            fields.Add(session.State.FieldId);
        }
        Assert.True(active.Events.PendingInteractiveBattle is { Encounter: 94, Flags: 4 }, $"The Ifrit approach did not reach formation 94 at {active.NextTrigger}, after fields {string.Join(", ", fields)} and escapes {string.Join(", ", fled)}.");
        Assert.Equal(130, session.State.FieldId);
        Assert.Equal(1, session.State.Variables[554]);
        Assert.InRange(session.State.ExamTimer!.RequireRemaining(), 1, 600);
        Assert.Equal(assets.ReadFieldProgramHash(130), active.Events.Capture().GetProperty("ProgramHash").GetString());
        if (fixture.BeforeBattle is { } outputPath)
        {
            string destination = Path.GetFullPath(outputPath, fixtureDirectory);
            Assert.NotEqual(source, destination);
            session.Save(destination, compact: true);
            GameState restored = GameSession.Load(destination);
            Assert.Equal(session.State.PendingBattleEncounter, restored.PendingBattleEncounter);
            Assert.Equal(session.State.ExamTimer!.RequireRemaining(), restored.ExamTimer!.RequireRemaining());
        }
        output.WriteLine($"Selected Fire Cavern reached formation 94/4 at field 130, frame {active.Events.Frame}, with {session.State.ExamTimer!.RequireRemaining()} seconds and reward eligibility byte {session.State.Variables[554]}. Fields [{string.Join(", ", fields)}]. Escaped formations [{string.Join(", ", fled)}].");

        void EscapeRandomBattle(int formation)
        {
            active.ApplyBattleInput(new(BattleInputKind.StartEncounter, NativeSeed: 1));
            BattleSession battle = Assert.IsType<BattleSession>(active.Battle);
            Assert.Equal(formation, battle.EncounterId);
            Assert.False(battle.EscapeDisabled);
            for (int callback = 0; callback < 2400 && active.Battle is not null && battle.Outcome == BattleOutcome.Active; callback++)
            {
                battle.PublishNativeEscapeButtons(3);
                active.ApplyBattleInput(new(BattleInputKind.Tick));
            }
            Assert.Equal(BattleOutcome.Escaped, battle.Outcome);
            if (active.Battle is not null)
            {
                active.ApplyBattleInput(new(BattleInputKind.Return));
            }
            fled.Add(formation);
        }
    }

    private void AssertSelectedFireCavernBattle(GameAssets assets, GameResourceHost host, FireCavernBattleFixture fixture, string fixtureDirectory)
    {
        string source = Path.GetFullPath(fixture.Source, fixtureDirectory);
        GameState checkpoint = GameSession.Load(source);
        if (fixture.RestoredColdPresentation is { } restoredPath)
        {
            Assert.Empty(checkpoint.AppliedBattleResultIds);
            NativeBattleRetainedMemory memory = Assert.IsType<NativeBattleRetainedMemory>(checkpoint.NativeBattleMemory);
            NativeBattleEffectMemory effect = Assert.IsType<NativeBattleEffectMemory>(memory.EffectMemory);
            NativeBattleGeometryRegisters geometry = Assert.IsType<NativeBattleGeometryRegisters>(effect.GeometryRegisters);
            Assert.All(geometry.AnchorScratch8, Assert.Null);
            Assert.Null(effect.ModuleSpriteBillboard21DFED0);
            NativeBattleEffectMemory cold = assets.ReadColdProcessNativeBattleMemory().EffectMemory!;
            var anchor = cold.GeometryRegisters!.AnchorScratch8;
            NativeBattlePackedMatrix32 billboard = Assert.IsType<NativeBattlePackedMatrix32>(cold.ModuleSpriteBillboard21DFED0);
            Assert.All(anchor, value => Assert.NotNull(value));
            JsonObject field = JsonNode.Parse(checkpoint.EventState!.Value.GetRawText())!.AsObject();
            JsonNode fieldEffect = field["Scene"]!["NativeEyeProcess"]!["Memory"]![nameof(NativeBattleRetainedMemory.EffectMemory)]!;
            JsonNode fieldGeometry = fieldEffect[nameof(NativeBattleEffectMemory.GeometryRegisters)]!;
            Assert.All(fieldGeometry[nameof(NativeBattleGeometryRegisters.AnchorScratch8)]!.AsArray(), Assert.Null);
            Assert.Null(fieldEffect[nameof(NativeBattleEffectMemory.ModuleSpriteBillboard21DFED0)]);
            fieldGeometry[nameof(NativeBattleGeometryRegisters.AnchorScratch8)] = JsonSerializer.SerializeToNode(anchor);
            fieldEffect[nameof(NativeBattleEffectMemory.ModuleSpriteBillboard21DFED0)] = JsonSerializer.SerializeToNode(billboard);
            GameState restored = checkpoint with
            {
                EventState = JsonSerializer.SerializeToElement(field),
                NativeBattleMemory = memory with { EffectMemory = effect with { GeometryRegisters = geometry with { AnchorScratch8 = anchor }, ModuleSpriteBillboard21DFED0 = billboard } }
            };
            string migrated = Path.GetFullPath(restoredPath, fixtureDirectory);
            Assert.NotEqual(source, migrated);
            new GameSession(restored).Save(migrated, compact: true);
            checkpoint = GameSession.Load(migrated);
        }
        GameSession session = new(checkpoint);
        using GameWorld active = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
        Assert.True(active.EnsureField());
        Assert.True(active.Events.PendingInteractiveBattle is { Encounter: 94, Flags: 4 });
        Assert.Equal(130, session.State.FieldId);
        Assert.Equal(1, session.State.Variables[554]);
        int initialTimer = session.State.ExamTimer!.RequireRemaining();
        string[] applied = session.State.AppliedBattleResultIds;
        active.ApplyBattleInput(new(BattleInputKind.StartEncounter, NativeSeed: fixture.Seed));
        BattleSession fight = Assert.IsType<BattleSession>(active.Battle);
        if (fixture.CheckGunbladeContact)
        {
            AssertSelectedGunbladeContact(active, fight, fixture.GunbladeDamage);
            return;
        }
        int commands = 0;
        int recoveries = 0;
        HashSet<int> summons = [];
        for (int input = 0; input < 5000 && active.Battle is not null && fight.Outcome != BattleOutcome.Defeat; input++)
        {
            BattleInput action = fight.GunbladeTriggerWindowOpen ? new(BattleInputKind.GunbladeTrigger) : AutoPlayController.PlanBattleInput(fight);
            if (action.Kind == BattleInputKind.Action)
            {
                commands++;
                BattleCombatant caster = fight.Combatants.Single(actor => actor.Id == action.ActorId);
                BattleCombatant? injured = fight.Combatants.Where(actor => actor.IsPlayer && actor.IsAlive && actor.CurrentHp * 2 <= actor.MaximumHp).MinBy(actor => (double)actor.CurrentHp / actor.MaximumHp);
                int recovery = injured is not null && caster.Abilities.Contains(BattleAbility.Item) ? (fixture.RecoveryItems ?? []).FirstOrDefault(id => fight.Items.Any(item => item.Id == id && item.Count > 0) && fight.ActionDefinitions.Any(choice => choice.Available && choice.Ability == BattleAbility.Item && choice.Id == id)) : 0;
                if (injured is not null && recovery != 0)
                {
                    action = action with { Ability = BattleAbility.Item, ActionId = recovery, TargetId = injured.Id };
                    recoveries++;
                }
                else if (caster.Abilities.Contains(BattleAbility.GuardianForce) && (fixture.GuardianForces ?? []).Where(id => !summons.Contains(id) && fight.CanSelectExpandedGuardianForce(caster.Id, id)).Select(id => (int?)id).FirstOrDefault() is int guardian)
                {
                    action = action with { Ability = BattleAbility.GuardianForce, ActionId = guardian };
                    summons.Add(guardian);
                }
            }
            active.ApplyBattleInput(action.Kind == BattleInputKind.Tick && fight.ActiveAction is null ? action with { Frames = 8 } : action);
        }
        Assert.True(fight.Outcome == BattleOutcome.Victory, $"Ifrit ended in {fight.Outcome} with {commands} ordinary commands ({recoveries} recovery items and GF choices [{string.Join(", ", summons)}]), after {fight.NativeHostCallbacks} callbacks and {session.State.ExamTimer?.RequireRemaining()} seconds remaining. Remaining HP [{string.Join(", ", fight.Combatants.Select(actor => $"{actor.Name} {actor.CurrentHp}/{actor.MaximumHp}"))}].");
        Assert.Null(active.Battle);
        Assert.True(commands > 0);
        Assert.Single(session.State.AppliedBattleResultIds.Except(applied));
        int time = session.State.ExamTimer!.RequireRemaining();
        Assert.InRange(time, 1, initialTimer);
        if (fixture.AfterVictory is { } outputPath)
        {
            string destination = Path.GetFullPath(outputPath, fixtureDirectory);
            Assert.NotEqual(source, destination);
            session.Save(destination, compact: true);
            GameState restored = GameSession.Load(destination);
            Assert.Equal(session.State.AppliedBattleResultIds, restored.AppliedBattleResultIds);
            Assert.Equal(time, restored.ExamTimer!.RequireRemaining());
        }
        output.WriteLine($"Selected Ifrit victory applied once after {commands} ordinary commands ({recoveries} recovery items and GF choices [{string.Join(", ", summons)}]) and {fight.NativeHostCallbacks} native callbacks. Field {session.State.FieldId}, frame {active.Events.Frame}, timer {time}, reward eligibility {session.State.Variables.GetValueOrDefault(554)}.");
    }

    private void AssertSelectedGunbladeContact(GameWorld active, BattleSession fight, int? expectedDamage)
    {
        fight.SetGunbladeMode(BattleGunbladeMode.Manual);
        BattleCombatant caster = Assert.Single(fight.Combatants, actor => actor.IsPlayer && actor.ModelId == 0);
        BattleCombatant recipient = Assert.Single(fight.Combatants, actor => !actor.IsPlayer && actor.IsActive);
        for (int callback = 0; callback < 1600 && !fight.GunbladeTriggerWindowOpen; callback++)
        {
            BattleInput action = AutoPlayController.PlanBattleInput(fight);
            if (action.Kind == BattleInputKind.Action)
            {
                action = new(BattleInputKind.Attack, ActorId: action.ActorId, TargetId: recipient.Id);
            }
            active.ApplyBattleInput(action);
        }
        Assert.True(fight.GunbladeTriggerWindowOpen, "The installed attack did not reach its native R1 input window.");
        BattleSession restored = fight.ForkForContinuation();
        int before = fight.Events.Count;
        int restoredBefore = restored.Events.Count;
        Assert.True(fight.TriggerGunblade());
        Assert.True(restored.TriggerGunblade());
        int[] actual = [];
        for (int callback = 0; callback < 240 && actual.Length == 0; callback++)
        {
            active.ApplyBattleInput(new(BattleInputKind.Tick));
            restored.Tick();
            actual = ReadDamage(fight, before);
        }
        int amount = Assert.Single(actual);
        Assert.True(amount > 0);
        Assert.Equal(actual, ReadDamage(restored, restoredBefore));
        if (expectedDamage is int expected)
        {
            Assert.Equal(expected, amount);
        }
        Assert.Equal(recipient.CurrentHp, restored.Combatants.Single(actor => actor.Id == recipient.Id).CurrentHp);
        Assert.Equal(fight.Capture().Random!.Indexes.ToArray(), restored.Capture().Random!.Indexes.ToArray());
        output.WriteLine($"Normal Ifrit R1 contact dealt {amount} HP at callback {fight.NativeHostCallbacks}. Shared formula {fight.Capture().Definition.NativeDamageStages?.GunbladeSharedPhysical is not null}. Pre-input restore agreed.");

        int[] ReadDamage(BattleSession battle, int start) => battle.Events.Skip(start).Where(item => item.Kind == "Damage" && item.ActorId == caster.Id && item.TargetId == recipient.Id).Select(item => item.Amount).ToArray();
    }

    private static void SelectWhenReady(GameWorld active, DialogueState dialogue, int selection)
    {
        if (dialogue.CanConfirm && active.Events.CanReceiveDialogueInput(dialogue))
        {
            Assert.True(active.Apply(new(PlayerActionKind.Choose, selection)).Accepted);
        }
        else
        {
            active.AdvanceAutoPlayInputFrame();
        }
    }

    private void AssertSelectedFireCavernReward(GameAssets assets, GameResourceHost host, FireCavernRewardFixture fixture, string fixtureDirectory)
    {
        const int Reward = 89;
        string source = Path.GetFullPath(fixture.Source, fixtureDirectory);
        GameState checkpoint = GameSession.Load(source);
        if (fixture.ResumeAfterReward)
        {
            Assert.Equal(129, checkpoint.FieldId);
            Assert.Equal(30, checkpoint.Variables[256]);
            Assert.InRange(checkpoint.Variables[732], 1, 600);
            Assert.False(checkpoint.ExamTimer!.DisplayEnabled);
            Assert.Equal(1, CountReward(checkpoint));
            Assert.Single(checkpoint.AppliedBattleResultIds);
            GameSession resumed = new(checkpoint);
            using GameWorld restored = new(resumed, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
            Assert.True(restored.EnsureField());
            Assert.Equal(assets.ReadFieldProgramHash(129), restored.Events.Capture().GetProperty("ProgramHash").GetString());
            long initialFrame = restored.Events.Frame;
            for (int input = 0; input < 90; input++)
            {
                AdvanceRewardInput(restored, resumed);
            }
            Assert.Equal(1, CountReward(resumed.State));
            Assert.Equal(checkpoint.AppliedBattleResultIds, resumed.State.AppliedBattleResultIds);
            output.WriteLine($"Restored the earned Fire Cavern reward in field 129 at frame {initialFrame} and continued through frame {restored.Events.Frame} with one item {Reward}.");
            return;
        }
        Assert.Equal(130, checkpoint.FieldId);
        Assert.Equal(1, checkpoint.Variables[554]);
        Assert.Single(checkpoint.AppliedBattleResultIds);
        int before = CountReward(checkpoint);
        GameSession session = new(checkpoint);
        using GameWorld active = new(session, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
        Assert.True(active.EnsureField());
        List<int> fields = [130];
        int routeVariant = 0;
        string? routeDiagnostic = null;
        for (int input = 0; input < 1600 && CountReward(session.State) == before; input++)
        {
            int field = session.State.FieldId;
            if (fields[^1] != field)
            {
                fields.Add(field);
                routeVariant = 0;
            }
            Assert.False(active.Events.PendingInteractiveBattle is not null || session.State.RandomEncounters?.Pending is not null, $"The exit route encountered a battle in field {field} at {active.NextTrigger}.");
            if (active.NextTrigger.Kind != PlayerTriggerKind.Playable)
            {
                AdvanceRewardInput(active, session);
                continue;
            }
            IReadOnlyList<AutoPlayTarget> targets = active.DiscoverAutoPlayTargets();
            int destination = field switch
            {
                130 => 135,
                >= 132 and <= 135 => field - 1,
                131 => 129,
                _ => -1
            };
            AutoPlayTarget[] candidates = field == 129
                ? targets.Where(candidate => candidate.CoverageId is "129:talk:9" or "129:talk:10").ToArray()
                : targets.Where(candidate => candidate.DestinationField == destination).ToArray();
            if (candidates.Length == 0)
            {
                routeDiagnostic = $"No exit target to {destination}; map jump disabled {active.Events.Scene.MapJumpDisabled}; targets [{string.Join(", ", targets.Select(candidate => candidate.CoverageId).Distinct())}].";
                AdvanceRewardInput(active, session);
                continue;
            }
            AutoPlayTarget target = candidates[routeVariant++ % candidates.Length];
            AutoPlayWalkResult step = active.WalkAutoPlayApproach(target, () => { });
            routeDiagnostic = $"{target.Id}: {step}; native player {active.Events.Scene.NativePlayerPosition}.";
            if (step.Arrived && session.State.FieldId == field && !step.ContactTriggered && !step.Interrupted)
            {
                if (target.Kind == AutoPlayTargetKind.Talk)
                {
                    active.Apply(new(PlayerActionKind.Interact, Value: target.ObjectId));
                }
                else
                {
                    active.WalkAutoPlayContact(target, () => { });
                }
            }
        }
        Assert.True(CountReward(session.State) == before + 1, $"The selected reward did not arrive at {active.NextTrigger}, after fields [{string.Join(", ", fields)}]. State field {session.State.FieldId}, frame {active.Events.Frame}, story {session.State.Variables.GetValueOrDefault(256)}, timer word {session.State.Variables.GetValueOrDefault(732)}. {routeDiagnostic}");
        Assert.Equal(129, session.State.FieldId);
        Assert.Equal(30, session.State.Variables[256]);
        Assert.InRange(session.State.Variables[732], 1, 600);
        Assert.False(session.State.ExamTimer!.DisplayEnabled);
        Assert.Equal(checkpoint.AppliedBattleResultIds, session.State.AppliedBattleResultIds);
        if (fixture.AfterReward is { } outputPath)
        {
            string destination = Path.GetFullPath(outputPath, fixtureDirectory);
            Assert.NotEqual(source, destination);
            session.Save(destination, compact: true);
            GameSession fork = new(GameSession.Load(destination));
            using GameWorld restored = new(fork, assets.GameDirectory, resources: assets.Resources, sharedAssets: assets, validateWorldPresentation: false, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy);
            Assert.True(restored.EnsureField());
            for (int input = 0; input < 90; input++)
            {
                AdvanceRewardInput(active, session);
                AdvanceRewardInput(restored, fork);
            }
            Assert.Equal(before + 1, CountReward(fork.State));
            Assert.Equal(CountReward(session.State), CountReward(fork.State));
            Assert.Equal(session.State.Variables[256], fork.State.Variables[256]);
            Assert.Equal(session.State.AppliedBattleResultIds, fork.State.AppliedBattleResultIds);
        }
        output.WriteLine($"Selected Fire Cavern exit granted item {Reward} once in field 129 at frame {active.Events.Frame}, story 30, timer word {session.State.Variables[732]}, through fields [{string.Join(", ", fields)}].");

        static int CountReward(GameState state) => Assert.IsType<NativeEconomy>(state.Economy).Items.Where(item => item.ItemId == Reward).Sum(item => item.Count);

        static void AdvanceRewardInput(GameWorld world, GameSession game)
        {
            if (world.PendingEntityName is not null || world.Events.CurrentDialogue is { IsNamePrompt: true })
            {
                PlayerActionResult name = world.Apply(new(PlayerActionKind.EnterName));
                Assert.True(name.Accepted, name.Detail);
            }
            else if (world.Events.Scene.NativeTutorial is not null || world.Events.Scene.NativeMenuTutorial is not null)
            {
                world.Apply(new(world.Tutorial is null ? PlayerActionKind.Cancel : PlayerActionKind.Confirm));
            }
            else
            {
                Assert.True(game.State.Scene == SceneKind.Field && world.Events.PartyMenu is null && world.Events.PendingHostedBattle is null, $"Field input owner is {game.State.Scene} / {world.NextTrigger}; party menu {world.Events.PartyMenu is not null}; hosted battle {world.Events.PendingHostedBattle is not null}.");
                AdvanceStoryPrompt(world);
            }
        }
    }

    private static void AdvanceStoryPrompt(GameWorld active)
    {
        if (active.Events.CurrentDialogue is { FirstChoice: null, CanConfirm: true, IsNamePrompt: false } dialogue && active.Events.CanReceiveDialogueInput(dialogue))
        {
            PlayerActionResult result = active.Apply(new(PlayerActionKind.Confirm));
            Assert.True(result.Accepted, result.Detail);
        }
        else
        {
            active.AdvanceAutoPlayInputFrame();
        }
    }

    private static void AssertWholeTextureFallback(byte[] selected, byte[] published, byte[] installed)
    {
        int selectedTexture = LastTexture(selected);
        int installedTexture = LastTexture(installed);
        Assert.Equal(selected.AsSpan(0, selectedTexture).ToArray(), published.AsSpan(0, selectedTexture).ToArray());
        Assert.Equal(installed.AsSpan(installedTexture).ToArray(), published.AsSpan(selectedTexture).ToArray());
    }

    private static int LastTexture(byte[] bytes)
    {
        int directory = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(44));
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(directory));
        return directory + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(directory + count * 4));
    }

    private static byte[] Read(Stream input)
    {
        using MemoryStream data = new();
        input.CopyTo(data);
        return data.ToArray();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
