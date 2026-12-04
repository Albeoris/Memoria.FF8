using System.Text.Json;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class GameplaySaveFieldRestoreParityTests
{
    [Fact]
    public void StandaloneCombinedAndRebindRestoreTheSamePlayableFieldWithSelectedMods()
    {
        string game = TestResources.GameDirectory;
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(ff7), "Set MEMORIA_FF7_GAME_DIR to an installed original FFVII game directory.");
        string fixture = TestResources.FixturePath("App.Tests.GameplaySaveFieldRestoreParityTests.Field");
        string root = TestResources.ArtifactFile(Guid.NewGuid().ToString("N"));
        string preferences = Path.Combine(root, "preferences");
        Directory.CreateDirectory(Path.Combine(preferences, "Memoria"));
        File.WriteAllText(Path.Combine(preferences, "Memoria", "memoria-settings.json"), """{"components":{"Reorientation":false}}""");
        string vanillaMods = Path.Combine(root, "vanilla");
        ModDirectories vanillaLocations = new(vanillaMods, [vanillaMods], preferences, vanillaMods);
        LaunchOptions options = new() { GameDirectory = game, Ff7GameDirectory = ff7, ModsDirectory = vanillaMods, ModLocations = vanillaLocations, ResourceLanguage = "en" };
        using GameResourceHost vanilla = GameResourceHost.OpenForPlayerLoad(options);
        GameSession sourceSession = new(GameSession.Load(fixture));
        using GameWorld source = OpenWorld(sourceSession, game, vanilla);
        Assert.True(source.EnsureField());
        Assert.Equal(PlayerTriggerKind.Playable, source.NextTrigger.Kind);
        FieldAssets field = source.Field!;
        GameplaySaveComponentDocument document = source.CaptureGameplaySave();
        Assert.NotNull(document.Progression!.FieldContinuation);
        Assert.Equal(GameplaySaveResumeKind.Field, document.Resume.Kind);
        GameplaySaveFieldLocation savedParty = source.Events.CaptureGameplaySaveFieldParty();
        int[] party = source.Events.Scene.Party.ToArray();

        string path = Path.Combine(root, "field.m8s");
        using (FileStream destination = File.Create(path))
        {
            GameplaySaveCodec.Write(destination, document);
        }
        GameState unmoddedState = PlayerStateLoader.LoadConfigured(path, options);
        using GameWorld unmodded = OpenWorld(new(unmoddedState), game, vanilla);
        Assert.True(unmodded.EnsureField());
        Assert.Equal((byte)0, unmodded.Events.PlayerInputDirectionOffset);
        Assert.Equal(PlayerTriggerKind.Playable, unmodded.NextTrigger.Kind);
        Assert.Equal(savedParty.PartyPositions, unmodded.Events.CaptureGameplaySaveFieldParty().PartyPositions);
        FieldFixedPosition? initialPosition = unmodded.Events.Scene.NativePlayerPosition;
        Assert.True(unmodded.Apply(new(PlayerActionKind.Move, Frames: 1, Vertical: 1)).Accepted);
        Assert.NotEqual(initialPosition, unmodded.Events.Scene.NativePlayerPosition);

        const int moddedApMultiplier = 4;
        string mods = Path.Combine(root, "modified");
        InstallPackage(mods, field.Id, field.Name, moddedApMultiplier);
        ModDirectories locations = new(mods, [mods], preferences, mods);
        options = options with { ModsDirectory = mods, ModLocations = locations };
        using GameResourceHost selected = GameResourceHost.OpenForPlayerLoad(options);
        Assert.Contains(selected.SceneMods.Patches, patch => patch.PackageId == "Memoria/field-restore-parity");
        Assert.NotEqual(moddedApMultiplier, unmoddedState.GameplayPreferences.Tuning.ApMultiplier);
        CombinedSessionSave envelope = CrossoverSaveAdapter.WithFf8(new() { ActiveGame = SessionGame.Ff8 }, document);
        (string Name, GameState State)[] restored =
        [
            ("standalone", PlayerStateLoader.LoadConfigured(path, options)),
            ("combined", Program.PrepareCombined(options, envelope).Ff8),
            ("resource rebind", selected.RestoreResourceRebindState(document, sourceSession.State))
        ];
        long? callbackFrame = null;
        JsonElement? callbackScripts = null;
        foreach ((string name, GameState state) in restored)
        {
            Assert.Equal(moddedApMultiplier, state.GameplayPreferences.Tuning.ApMultiplier);
            Assert.Equal(unmoddedState.ConfiguredGameplayTuning ?? unmoddedState.GameplayPreferences.Tuning, state.ConfiguredGameplayTuning);
            GameSession session = new(state);
            using GameWorld world = OpenWorld(session, game, selected);
            Assert.True(world.EnsureField(), name);
            Assert.Equal(PlayerTriggerKind.Playable, world.NextTrigger.Kind);
            Assert.Equal(field.Id, world.Field!.Id);
            Assert.Equal(party, world.Events.Scene.Party);
            Assert.Equal(savedParty.PartyPositions, world.Events.CaptureGameplaySaveFieldParty().PartyPositions);
            Assert.Equal(initialPosition, world.Events.Scene.NativePlayerPosition);
            Assert.Equal((byte)128, world.Events.PlayerInputDirectionOffset);

            long frame = world.Events.Frame;
            Assert.True(world.Apply(new(PlayerActionKind.Move, Frames: 1, Vertical: -1)).Accepted, name);
            Assert.Null(world.Events.LastFault);
            Assert.Equal(frame + 1, world.Events.Frame);
            Assert.Equal(unmodded.Events.Scene.NativePlayerPosition, world.Events.Scene.NativePlayerPosition);
            Assert.Equal(unmodded.Events.CaptureGameplaySaveFieldParty().PartyPositions, world.Events.CaptureGameplaySaveFieldParty().PartyPositions);
            Assert.Equal(PlayerTriggerKind.Playable, world.NextTrigger.Kind);
            JsonElement scripts = JsonSerializer.SerializeToElement(world.Events.CaptureGameplaySaveScripts());
            callbackFrame ??= world.Events.Frame;
            callbackScripts ??= scripts;
            Assert.Equal(callbackFrame, world.Events.Frame);
            Assert.True(JsonElement.DeepEquals(callbackScripts.Value, scripts), name);
            TestContext.Current.TestOutputHelper?.WriteLine($"{name}: field {field.Id}, callback {frame} to {world.Events.Frame}, {initialPosition} to {world.Events.Scene.NativePlayerPosition}, party [{string.Join(", ", party)}], AP x{moddedApMultiplier}.");
        }
    }

    private static GameWorld OpenWorld(GameSession session, string game, GameResourceHost host)
    {
        return new(session, game, resources: host.Resources, resolveGameFile: host.ResolveGameFile, readSceneMods: () => host.SceneMods, modelOverrides: host, readGameplayPolicy: () => host.GameplayPolicy, applyEncounterMods: host.ApplyEncounterMods);
    }

    private static void InstallPackage(string mods, int fieldId, string fieldName, int apMultiplier)
    {
        string package = Path.Combine(mods, "Memoria", "field-restore-parity");
        Directory.CreateDirectory(Path.Combine(package, "fields"));
        Directory.CreateDirectory(Path.Combine(package, "gameplay"));
        File.WriteAllText(Path.Combine(package, NativeModDescriptor.FileName), """{"id":"field-restore-parity","name":"Field Restore Parity","package":"Gameplay","description":{"en":"Field restore test rules."}}""");
        File.WriteAllText(Path.Combine(package, "fields", fieldName + ".json"), $$"""{"schemaVersion":1,"fieldId":{{fieldId}},"fieldName":"{{fieldName}}","movement":{"rotationDegrees":180} }""");
        File.WriteAllText(Path.Combine(package, NativeGameplayRules.PayloadPath), $$"""{"schemaVersion":1,"tuning":[{"setting":"ApMultiplier","value":{{apMultiplier}}}]}""");
        File.WriteAllText(Path.Combine(package, "mod.ini"), "enabled = 1\n");
    }
}
