using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class CrossoverGameplayProfileTests
{
    [Fact]
    public void MixedBattleUsesTheRestoredOriginProfileWhileModDiscoveryIsLocked()
    {
        string? ff7Root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8Root = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(ff7Root) && !string.IsNullOrWhiteSpace(ff8Root), "Select both original game installations.");
        Ff7Installation installation = Ff7Installation.Discover(ff7Root!);
        using GameAssets assets = new(ff8Root!);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        using GpuTestDevice device = new();
        using SpriteBatch batch = new(device.Device);
        using Ff7Scene scene = new(device.Device, installation, "", new(50, 32000), null, audioEnabled: false);
        string root = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        string statusPayload = StatusModPublicationTests.WritePackage(mods);
        string gameplayDirectory = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(statusPayload))!, "gameplay");
        Directory.CreateDirectory(gameplayDirectory);
        byte weapon = assets.ReadNewGameCharacterVitals().Records[0].Weapon;
        File.WriteAllText(Path.Combine(gameplayDirectory, "rules.json"), JsonSerializer.Serialize(new { schemaVersion = 1, equipmentStatBonuses = new[] { new { characterId = 0, weaponId = weapon, stat = "HitPoints", amount = 321 } } }));
        ModDirectories locations = new(mods, [mods], mods, mods);
        using GameResourceHost shared = new(ff8Root!, root, watch: false, modLocations: locations, startupDifficulty: BattleDifficulty.Normal);
        scene.ConfigureEnemyIntegrationMods(mods, locations);
        scene.UseSharedOriginGameplayResources(shared);
        scene.ConfigureCharacterIdentity(ff8Root!);
        scene.ConfigureSharedDialogueDefaults(batch, ff8Root!, root);

        CombinedSessionSave standalone = new() { ActiveGame = SessionGame.Ff7, Ff7 = initial.Capture() };
        scene.Continue(standalone);
        Assert.Null(scene.OriginGameplayResources);

        GameplaySaveComponentDocument document = GameplaySaveSessionLoaderTests.Document(assets, world: false);
        using MemoryStream payload = new();
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave normal = standalone with { Ff8Payload = payload.ToArray(), Ff8PayloadFormat = CrossoverSaveAdapter.Ff8Codec, Mappings = CharacterMappingAssociations.Assign([], 0, 0) };
        scene.Continue(normal);
        Assert.Same(shared, scene.OriginGameplayResources);
        scene.PrepareMappedCombatForSwitch();
        NativeCharacterVitals unmodified = document.RestoreCharacterVitals(assets.ReadNewGameCharacterVitals());
        using (GameAssets selectedAssets = new(ff8Root!, resources: shared.Resources, modelOverrides: shared))
        {
            NativeCharacterVitals selected = document.RestoreCharacterVitals(selectedAssets.ReadNewGameCharacterVitals());
            ushort expectedHp = CrossoverGuestRecord.MaximumHitPoints(selected, 0, 0);
            Assert.True(expectedHp > CrossoverGuestRecord.MaximumHitPoints(unmodified, 0, 0));
            Assert.Equal(expectedHp, scene.Session!.GuestFieldVitals!.Read().MaximumHp);
            Assert.Equal(selected.CharacterLevel(selected.Records[0]), scene.Session.ReadGuestRosterLevel!(0));
            CrossoverSuspendedGuestState owner = new(normal);
            CrossoverGuestFieldVitals guests = new(owner, scene.Capture().GetMixedCombatBindings(), selectedAssets.ReadNewGameCharacterVitals, () => selectedAssets);
            NativeCharacterVitals passives = selected.AcquireGuardianForce(5).TeachGuardianForceAbility(5, 80).TeachGuardianForceAbility(5, 81);
            foreach (Ff7GuestEncounterRate rate in new[] { Ff7GuestEncounterRate.None, Ff7GuestEncounterRate.Half, Ff7GuestEncounterRate.Normal })
            {
                owner.Commit(owner.Revision, document with { Characters = GameplaySaveCharacters.Capture(passives) });
                Assert.Equal(rate, guests.EncounterRate);
                passives = passives.SetGuardianForcePassiveAbilityEnabled(5, rate == Ff7GuestEncounterRate.None ? 81 : 80, false);
            }
        }
        shared.RequestGameplayDifficulty(BattleDifficulty.Hardcore);
        scene.Continue(normal);
        GameResourceHost previousProfile = Assert.IsType<GameResourceHost>(scene.OriginGameplayResources);
        Assert.NotSame(shared, previousProfile);
        Assert.True(previousProfile.HasStableGameplayDifficulty(BattleDifficulty.Normal));
        Ff7Session previous = scene.Session!;

        var progression = document.Progression!;
        var rules = progression.Rules;
        GameplayPreferences preferences = (rules.Preferences with { Difficulty = BattleDifficulty.Hardcore }).NormalizeForDifficulty();
        document = document with { Progression = progression with { Rules = rules with { Preferences = preferences } } };
        payload.SetLength(0);
        GameplaySaveCodec.Write(payload, document);
        CombinedSessionSave mixed = normal with { Ff8Payload = payload.ToArray() };
        using (IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(mods)))
        {
            Assert.Throws<IOException>(() => scene.Continue(mixed));
            Assert.Same(previous, scene.Session);
            Assert.Equal(normal.Ff8Payload, scene.Capture().Ff8Payload);
            Assert.Same(previousProfile, scene.OriginGameplayResources);
        }

        scene.Continue(mixed);
        GameResourceHost hardcore = Assert.IsType<GameResourceHost>(scene.OriginGameplayResources);
        Assert.True(hardcore.HasGameplayDifficulty(BattleDifficulty.Hardcore));
        Assert.True(shared.HasGameplayDifficulty(BattleDifficulty.Normal));
        Assert.True(shared.Mods.HardcoreModeRequested);
        scene.PrepareMappedCombatForSwitch();
        Ff7Session session = scene.Session!;
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using (IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(mods)))
        {
            hardcore.Mods.RequestRefresh();
            session.Host.StartEncounter(new(session.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(364)), 0);
            Draw();
            TimeSpan step = TimeSpan.FromMilliseconds(250);
            for (int frame = 1; frame <= 16 && scene.IsBattleEntryTransitionActive; frame++)
            {
                scene.Update(new GameTime(step * frame, step), default);
            }
            Assert.False(scene.IsBattleEntryTransitionActive);
            Draw();
            Assert.NotNull(session.BeginGuestFieldEntry);
            CombinedSessionSave entered = scene.Capture();
            CrossoverMixedBattleSnapshot snapshot = Assert.IsType<CrossoverMixedBattleSnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(entered.MixedBattlePayload!));
            Assert.Equal(50, Assert.Single(snapshot.StatusStatModifiers!.Value, rule => rule.Stat == BattleStatId.Vitality).Value);

            scene.Continue(entered);
            Assert.Same(hardcore, scene.OriginGameplayResources);
            Draw();
            CrossoverMixedBattleSnapshot restored = Assert.IsType<CrossoverMixedBattleSnapshot>(JsonSerializer.Deserialize<CrossoverMixedBattleSnapshot>(scene.Capture().MixedBattlePayload!));
            Assert.Equal(snapshot.StatusStatModifiers.Value.ToArray(), restored.StatusStatModifiers!.Value.ToArray());
        }

        scene.StartNewGame();
        Assert.Null(scene.OriginGameplayResources);
        Assert.Null(scene.Capture().Ff8Payload);

        void Draw()
        {
            device.Device.SetRenderTarget(target);
            scene.Draw(batch, new Rectangle(0, 0, 640, 480));
            device.Device.SetRenderTarget(null);
            Assert.Null(scene.Error);
        }
    }
}

internal static class Ff7ProfileTestResources
{
    internal static MenuController OpenFieldMenu(Ff7Scene scene, SpriteBatch batch, string gameDirectory, CombinedSessionSave source)
    {
        Configure(scene, gameDirectory);
        scene.ConfigureCharacterIdentity(gameDirectory);
        scene.ConfigureSharedDialogueDefaults(batch, gameDirectory, Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N")));
        scene.Continue(source);
        Ff7Session session = scene.Session!;
        FieldHostRequest request = new(1L << 40, session.Host.Process.Actors.First().Entity, 6, 0, new FieldMenuCommand(9, 0));
        Assert.True(session.Host.Execute(request).Completed);
        scene.Update(new GameTime(), default);
        return Assert.IsType<MenuController>(scene.ActivePlayerMenu);
    }

    internal static void Configure(Ff7Scene scene, string gameDirectory)
    {
        string root = Path.Combine(TestResources.ArtifactDirectory, Guid.NewGuid().ToString("N"));
        string mods = Path.Combine(root, "Mods");
        ModDirectories locations = new(mods, [mods], mods, mods);
        scene.ConfigureEnemyIntegrationMods(mods, locations);
        scene.OpenOriginGameplayResources = difficulty => new(gameDirectory, root, watch: false, modLocations: locations, startupDifficulty: difficulty, waitForStartupCapture: false);
    }
}
