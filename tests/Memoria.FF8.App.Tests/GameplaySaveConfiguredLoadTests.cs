using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GameplaySaveConfiguredLoadTests
{
    [Fact]
    public void Saving_the_active_world_retains_a_pending_difficulty_request()
    {
        string game = TestResources.GameDirectory;
        string folder = Directory.CreateTempSubdirectory("ff8-save-pending-profile-").FullName;
        try
        {
            using GameResourceHost host = new(game, folder, watch: false, modsDirectory: Path.Combine(folder, "Mods"), startupDifficulty: BattleDifficulty.Normal);
            using GameAssets assets = new(game, resources: host.Resources, modelOverrides: host);
            GameplaySaveComponentDocument initial = GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets);
            GameSession session = new(GameplaySaveSessionLoader.Restore(initial, game, assets, modelOverrides: host));
            using GameWorld world = new(session, game, resources: host.Resources, sharedAssets: assets, modelOverrides: host);
            world.EnsureField();
            Assert.True(world.Apply(new(PlayerActionKind.Wait)).Accepted);

            ModCatalogSnapshot published = host.Mods.Catalog;
            host.RequestGameplayDifficulty(BattleDifficulty.Hardcore);
            GameState restored = world.WriteGameplaySave(Path.Combine(folder, "slot.sav"));
            Assert.Equal(session.State.FieldId, restored.FieldId);
            Assert.Equal(BattleDifficulty.Normal, restored.GameplayPreferences.Difficulty);
            Assert.Same(published, host.Mods.Catalog);
            Assert.True(host.Mods.HardcoreModeRequested);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Hardcore_startup_prepares_enabled_encounter_layers_before_restoring_the_save()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, true);
        GameplaySaveProgression progress = document.Progression!;
        GameplayPreferences preferences = (progress.Rules.Preferences with { Difficulty = BattleDifficulty.Hardcore }).NormalizeForDifficulty();
        NativeCharacterVitals characters = document.Characters.Restore(assets.ReadNewGameCharacterVitals());
        characters = MagicModeCoordinator.Preview(characters, preferences).Vitals;
        document = document with { Characters = GameplaySaveCharacters.Capture(characters), Progression = progress with { Rules = progress.Rules with { Preferences = preferences } } };
        string folder = Path.Combine(Path.GetTempPath(), "Memoria.FF8-hardcore-encounter-startup-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(folder, "mods");
        string package = Path.Combine(mods, "Memoria", "Encounter");
        string definitions = Path.Combine(package, "gameplay", "encounters");
        Directory.CreateDirectory(definitions);
        try
        {
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled=1\n");
            File.WriteAllText(Path.Combine(definitions, "encounter.json"), """
                {
                  "schemaVersion": 1,
                  "documentId": "fixture.startup-encounter",
                  "encounter": "ff8.disc1.edea",
                  "atomic": true,
                  "operations": [
                    { "id": "hp", "kind": "SetActorProperty", "actor": "original", "property": "stats.maximumHpMultiplier", "expectedValue": 1.0, "value": 1.25 }
                  ]
                }
                """);
            string path = Path.Combine(folder, "slot.sav");
            using (FileStream destination = File.Create(path))
            {
                GameplaySaveCodec.Write(destination, document);
            }
            byte[] original = File.ReadAllBytes(path);
            GameState loaded = PlayerStateLoader.Parse(["--state", path, "--game-dir", directory, "--mods-dir", mods]).InitialState;
            Assert.Equal(BattleDifficulty.Hardcore, loaded.GameplayPreferences.Difficulty);
            Assert.Equal(document.Economy.Gil, loaded.Economy!.Gil);
            Assert.Equal(original, File.ReadAllBytes(path));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Publication_validates_current_selected_GF_layers_when_a_legacy_session_retains_an_older_layer()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets originals = new(directory);
        NativeCharacterVitals definitions = originals.ReadNewGameCharacterVitals();
        int original = definitions.ResolveGuardianForceTemplates()[0].First(entry => entry.RequiredPoints > 7).Ability;
        int[] replacements = Enumerable.Range(1, definitions.MenuDefinitions.AbilityPoints.Length - 1).Where(ability => definitions.ResolveGuardianForceTemplates()[0].All(entry => entry.Ability != ability) && definitions.MenuDefinitions.AbilityPoints[ability] > 7).Take(2).ToArray();
        GuardianForceAbilityPatchDocument Patch(string id, int replacement) => new()
        {
            DocumentId = id,
            Operations = [new() { Id = "replace", GuardianForce = 0, Kind = GuardianForceAbilityOperationKind.ReplaceAbility, Ability = original, Replacement = replacement }]
        };
        GuardianForceAbilityPatchDocument old = Patch("selected.previous", replacements[0]);
        GuardianForceAbilityPatchDocument current = Patch("selected.current", replacements[1]);
        string folder = Path.Combine(Path.GetTempPath(), "Memoria.FF8-current-gf-publication-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(folder, "mods");
        string package = Path.Combine(mods, "Memoria", "Selected");
        string payload = Path.Combine(package, GuardianForceAbilityMods.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        try
        {
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled=1\n");
            File.WriteAllBytes(payload, GuardianForceAbilityMods.Serialize(current));
            using GameResourceHost selected = new(directory, watch: false, modsDirectory: mods);
            using GameAssets assets = new(directory, resources: selected.Resources, modelOverrides: selected);
            GameState state = GameplaySaveSessionLoader.Restore(GameplaySaveSessionLoaderTests.Document(assets, true), directory, assets, selected.Resources, selected, () => selected.GameplayPolicy, initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, [new("Previous", old)]));
            Assert.Equal(old.DocumentId, Assert.Single(state.CharacterVitals!.GuardianForceProfile!.AppliedLayers).Document.DocumentId);
            GameSession session = new(state);
            using GameWorld world = new(session, directory, resources: selected.Resources, sharedAssets: assets, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy);
            world.EnsureField();
            string path = Path.Combine(folder, "slot.sav");
            GameState validated = world.WriteGameplaySave(path, candidate => Assert.Equal(current.DocumentId, Assert.Single(candidate.CharacterVitals!.GuardianForceProfile!.AppliedLayers).Document.DocumentId));
            GameState loaded = PlayerStateLoader.Parse(["--state", path, "--game-dir", directory, "--mods-dir", mods]).InitialState;
            Assert.Equal(current.DocumentId, Assert.Single(loaded.CharacterVitals!.GuardianForceProfile!.AppliedLayers).Document.DocumentId);
            Assert.Equal(JsonSerializer.Serialize(validated.CharacterVitals), JsonSerializer.Serialize(loaded.CharacterVitals));
            Assert.Equal(old.DocumentId, Assert.Single(session.CharacterVitals!.GuardianForceProfile!.AppliedLayers).Document.DocumentId);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Pending_GF_history_survives_live_publication_player_loading_and_a_second_cold_save()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets assets = new(directory);
        GameState initial = GameplaySaveSessionLoader.Restore(GameplaySaveSessionLoaderTests.Document(assets, true), directory, sharedAssets: assets);
        NativeCharacterVitals characters = initial.CharacterVitals!;
        int ability = characters.MenuDefinitions.ResolveLearning(0).Select(rule => (int)rule.Ability).First(ability => ability > 0 && !characters.GuardianForces[0].HasLearnedAbility(ability));
        GuardianForceProgression?[] history = new GuardianForceProgression?[16];
        history[0] = new(true, [new(ability, true, 17, ItemTaught: true, Active: false)]);
        characters = characters with { GuardianForceRecoveryProgression = history.ToImmutableArray() };
        string expected = JsonSerializer.Serialize(characters.GuardianForceRecoveryProgression);
        string folder = Path.Combine(Path.GetTempPath(), "Memoria.FF8-pending-gf-host-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string first = Path.Combine(folder, "first.sav");
            string second = Path.Combine(folder, "second.sav");
            GameSession session = new(initial with { CharacterVitals = characters });
            using (GameWorld source = new(session, directory, sharedAssets: assets))
            {
                source.EnsureField();
                _ = source.WriteGameplaySave(first);
            }
            byte[] original = File.ReadAllBytes(first);
            GameState loaded = PlayerStateLoader.Load(first, directory, sharedAssets: assets);
            Assert.Equal(expected, JsonSerializer.Serialize(loaded.CharacterVitals!.GuardianForceRecoveryProgression));
            Assert.False(loaded.CharacterVitals.GuardianForces[0].HasLearnedAbility(ability));
            GameSession resumed = new(loaded);
            using (GameWorld source = new(resumed, directory, sharedAssets: assets))
            {
                source.EnsureField();
                _ = source.WriteGameplaySave(second);
            }
            GameState again = PlayerStateLoader.Load(second, directory, sharedAssets: assets);
            Assert.Equal(expected, JsonSerializer.Serialize(again.CharacterVitals!.GuardianForceRecoveryProgression));
            Assert.False(again.CharacterVitals.GuardianForces[0].HasLearnedAbility(ability));
            Assert.Equal(original, File.ReadAllBytes(first));
            Assert.Equal(initial.Economy!.Gil, again.Economy!.Gil);
            Assert.Equal(initial.Playtime, again.Playtime);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Installed_GF_layers_are_composed_before_saved_learning_and_AP_are_restored()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets originals = new(directory);
        NativeCharacterVitals initial = originals.ReadNewGameCharacterVitals();
        initial.GuardianForces[0] = initial.GuardianForces[0] with { Flags = (byte)(initial.GuardianForces[0].Flags | 1) };
        NativeCharacterVitals available = initial.ApplyGuardianForceTemplates(initial.ResolveGuardianForceTemplates());
        int original = available.GuardianForceAbilities(0).First(entry => !entry.Learned && entry.RequiredPoints > 7).Ability;
        int replacement = Enumerable.Range(1, initial.MenuDefinitions.AbilityPoints.Length - 1).First(ability => initial.ResolveGuardianForceTemplates()[0].All(entry => entry.Ability != ability) && initial.MenuDefinitions.AbilityPoints[ability] > 7);
        GuardianForceAbilityPatchDocument patch = new()
        {
            DocumentId = "selected.gf-replacement",
            Operations = [new() { Id = "replace", GuardianForce = 0, Kind = GuardianForceAbilityOperationKind.ReplaceAbility, Ability = original, Replacement = replacement }]
        };
        string folder = Path.Combine(Path.GetTempPath(), "Memoria.FF8-selected-gf-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(folder, "mods");
        string package = Path.Combine(mods, "Memoria", "Selected");
        string payload = Path.Combine(package, GuardianForceAbilityMods.PayloadPath);
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        string path = Path.Combine(folder, "slot.sav");
        try
        {
            File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled=1\n");
            File.WriteAllBytes(payload, GuardianForceAbilityMods.Serialize(patch));
            using (GameResourceHost selected = new(directory, watch: false, modsDirectory: mods))
            using (GameAssets assets = new(directory, resources: selected.Resources, modelOverrides: selected))
            {
                Assert.Single(selected.GuardianForceMods.Layers);
                GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, true);
                GameplaySaveGuardianForce[] guardians = document.Characters.GuardianForces.ToArray();
                guardians[0] = guardians[0] with { Flags = (byte)(guardians[0].Flags | 1) };
                document = document with { Characters = document.Characters with { GuardianForces = guardians } };
                GameState restored = GameplaySaveSessionLoader.Restore(document, directory, assets, selected.Resources, selected, () => selected.GameplayPolicy, initialized => GameplaySaveGuardianForceDefinitions.Select(initialized, selected));
                NativeCharacterVitals earned = restored.CharacterVitals!.SelectGuardianForceLearning(0, replacement).AwardGuardianForceAbilityPoints(0, 3);
                GameSession session = new(restored with { CharacterVitals = earned });
                using GameWorld world = new(session, directory, resources: selected.Resources, sharedAssets: assets, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy);
                world.EnsureField();
                _ = world.WriteGameplaySave(path);
            }
            NativeCharacterVitals loaded = PlayerStateLoader.Parse(["--state", path, "--game-dir", directory, "--mods-dir", mods]).InitialState.CharacterVitals!;
            Assert.Equal((byte)replacement, loaded.GuardianForces[0].Learning);
            Assert.Equal(3, loaded.GuardianForceAbilities(0).Single(entry => entry.Ability == replacement).Progress);
            Assert.Equal(patch.DocumentId, Assert.Single(loaded.GuardianForceProfile!.AppliedLayers).Document.DocumentId);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Complete_legacy_startup_does_not_open_unneeded_game_or_mod_sources()
    {
        string path = Path.Combine(Path.GetTempPath(), "Memoria.FF8-legacy-startup-" + Guid.NewGuid().ToString("N"));
        GameState original = PlayerStateInitializationTests.CompleteCheckpoint();
        try
        {
            new GameSession(original).Save(path, compact: true);
            LaunchOptions options = PlayerStateLoader.Parse(["--state", path, "--game-dir", "missing-selected-game", "--mods-dir", "missing-selected-mods"]);
            Assert.Equal(JsonSerializer.Serialize(original), JsonSerializer.Serialize(options.InitialState));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Semantic_startup_uses_the_selected_script_mod_before_checking_continuation_identity()
    {
        string directory = TestResources.GameDirectory;
        using GameAssets originals = new(directory);
        byte[] script = originals.LoadField(165).Jsm;
        byte[] replacement = [.. script, .. script.AsSpan(script.Length - 4).ToArray()];
        string folder = Path.Combine(Path.GetTempPath(), "Memoria.FF8-configured-gameplay-" + Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(folder, "mods");
        string package = Path.Combine(mods, "Junction", "Script");
        string payload = Path.Combine(package, "data", "field", "mapdata", "bg", "bghall_1", "bghall_1.jsm");
        Directory.CreateDirectory(Path.GetDirectoryName(payload)!);
        string path = Path.Combine(folder, "slot.sav");
        try
        {
            File.WriteAllText(Path.Combine(package, "mod.xml"), "<ModInfo><Name>Script</Name><ModFolder Folder=\"data\" ActiveWhen=\"1\" /></ModInfo>");
            File.WriteAllBytes(payload, replacement);
            using (GameResourceHost selected = new(directory, watch: false, modsDirectory: mods))
            using (GameAssets assets = new(directory, resources: selected.Resources, modelOverrides: selected))
            {
                Assert.Equal(replacement, assets.LoadField(165).Jsm);
                GameSession session = new(GameplaySaveSessionLoader.Restore(GameplaySaveFieldPartyResumeTests.ThreePartyDocument(assets), directory, assets, selected.Resources, selected, () => selected.GameplayPolicy));
                using GameWorld world = new(session, directory, resources: selected.Resources, sharedAssets: assets, modelOverrides: selected, readGameplayPolicy: () => selected.GameplayPolicy);
                world.EnsureField();
                Assert.True(world.Apply(new(PlayerActionKind.Wait, Frames: 1)).Accepted);
                _ = world.WriteGameplaySave(path);
            }
            LaunchOptions loaded = PlayerStateLoader.Parse(["--state", path, "--mods-dir", mods, "--game-dir", directory]);
            Assert.Equal(SceneKind.Field, loaded.InitialState.Scene);
            Assert.Equal(165, loaded.InitialState.FieldId);
            Assert.Equal(replacement, File.ReadAllBytes(payload));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
