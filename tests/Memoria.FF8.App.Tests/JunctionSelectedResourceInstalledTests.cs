using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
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
    private sealed record ArchiveFixture(string Archive, int SelectedCount, int FieldMetadataCount, int UnmatchedFieldCount, string[] InvalidData, string[] InvalidFields, string[] ArchiveOnlyFields, string[] BattleTextureFallbacks, Dictionary<string, int> FieldModelFallbacks, GameplayFixture? Gameplay, CompatibilityFixture? Companion, bool ReplayStoryBattle, bool CheckAuthoredWeaponComposition);
    private sealed record CompatibilityFixture(string Mods, string Catalog, string[] RequiredFeatures, ActionFormulaFixture? ActionFormula, int? PrimaryDamageLimit, NativeBattleDamageStages? DamageStages);
    private sealed record ActionFormulaFixture(byte Command, ushort Id, byte AttackType, BattleActionFormula Formula);
    private sealed record GameplayFixture(WorldEncounterFixture Area, int ChangedFormation, int[] EnemyCounts, int WorldMessage, string WorldMessageHex, WorldDepartureFixture? WorldDeparture, Dictionary<int, Dictionary<int, int[]>>? BattleCorpus, Dictionary<int, string>? StoryBattleSources, Dictionary<int, string>? EntryOnlyReasons);
    private sealed record WorldDepartureFixture(string Source, PlayerAction Action);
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
            File.WriteAllText(path + ".ini", $"enabled = 1\noption.Difficulty = {difficulty}\n");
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
            _ = assets.ReadNativeRefinementDefinitions();
            LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(assets);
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
                Assert.Equal(expected.DamageStages, battle.NativeDamageStages);
                if (expected.ActionFormula is { } formula)
                {
                    BattleNativeAction selectedAction = Assert.Single(battle.NativeActions, action => action.Command == formula.Command && action.ActionId == formula.Id);
                    Assert.Equal(formula.AttackType, selectedAction.AttackType);
                    Assert.Equal(formula.Formula, selectedAction.Formula);
                }
            }
            using WorldAssets world = new(gameDirectory!, host.Resources);
            Assert.Equal(Hash(host.Resources.Read(new("world/wmsetus.obj"))), world.AllocationProgramSha256);
            if (fixture.ReplayStoryBattle)
            {
                ExpandedHostedEffect301Tests.AssertStoryInitialization(gameDirectory!, host.Resources, repeat: true);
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
