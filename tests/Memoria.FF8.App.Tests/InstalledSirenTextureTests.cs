using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Mods;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledSirenTextureTests
{
    [Fact]
    public void InstalledSirenSelectsTheOriginalBodyAndParticleMaterials()
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture fixture = new(directory);
        using GameAssets game = new(directory, resources: fixture.Host.Resources);
        bool suppliedTextures = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MEMORIA_FF8_SIREN_TEXTURE_SOURCE_DIRECTORY"));
        if (suppliedTextures)
        {
            Assert.Equal(GameDataEdition.Remastered, game.Resources.Source.Edition);
        }
        string? expectedModel = Environment.GetEnvironmentVariable("MEMORIA_FF8_SIREN_MODEL_SOURCE");
        if (!string.IsNullOrWhiteSpace(expectedModel))
        {
            NativeBattleEffectFileAsset model = game.ReadNativeSiren95Resources().Files.Single(file => file.Name.Equals("mag094_b.2e0", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(File.ReadAllBytes(expectedModel), model.Data.ToArray());
        }
        using BattleAssets assets = new(directory, game.Resources, fixture.Host);
        BattleDefinition definition = NativeBattleTestDefinitions.CreateTargetGuardianDefinition(game, assets, 3, 95, out NativeBattleGraphicsDefinition graphics);
        BattleSession battle = NativeBattleTypedFixture.CreateBattle(definition, BattleAtbMode.TurnBased, graphics);
        BattleScenePresentation scene = new(assets, definition);
        for (int callback = 0; callback < 400 && (!battle.NativeEntryReady || !battle.Combatants.Single(actor => actor.Id == "party").IsReady); callback++)
        {
            battle.Tick();
        }
        battle.QueueAction("party", "enemy", BattleAbility.GuardianForce, 3);
        HashSet<string> addresses = [];
        HashSet<int> bodyRows = [];
        HashSet<int> comparedRows = [];
        HashSet<string> originalSources = new(StringComparer.OrdinalIgnoreCase);
        bool sawIndexedStage = false;
        bool bodyHasLoaded = false;
        for (int callback = 0; callback < 1800; callback++)
        {
            battle.Tick();
            if (battle.Presentation!.Graphics.OriginalEffect is { Binding.Effect: 95 })
            {
                scene.Render(battle, 320, 224);
                NativeBattleTextureRegistration[] registrations = battle.Presentation.Memory.Textures!.TextureRegistrations!.Value.ToArray();
                originalSources.UnionWith(registrations.Select(registration => registration.Origin.Owner));
                bool bodyLoaded = registrations.Any(registration => registration.Active && registration.Origin.Owner.Equals("mag094_b.1t4", StringComparison.OrdinalIgnoreCase));
                bodyHasLoaded |= bodyLoaded;
                TextureBuildContext[] contexts = game.Resources.CaptureTextureContextsForPreparation().ToArray();
                if (!bodyHasLoaded)
                {
                    Assert.DoesNotContain(contexts, context => context.NativeAtlas is { Name: "mag094" });
                    sawIndexedStage |= registrations.Any(registration => registration.Origin.Owner.Equals("mag094_b.1t0", StringComparison.OrdinalIgnoreCase));
                }
                foreach (TextureBuildContext context in contexts)
                {
                    if (context.NativeAtlas is { } atlas && addresses.Add(atlas.ToString()))
                    {
                        TestContext.Current.TestOutputHelper!.WriteLine($"callback={callback} {atlas}");
                        bodyRows.Add(atlas.FirstImage);
                        TextureValue texture = game.Resources.GetTexture(context, retain: false).Value;
                        TestContext.Current.TestOutputHelper!.WriteLine($"Siren row {atlas.FirstImage}: mod replacement={texture.IsModReplacement}.");
                        if (comparedRows.Add(atlas.FirstImage))
                        {
                            CompareSelectedRows(fixture.Host, atlas, texture);
                        }
                    }
                }
            }
            if (callback > 200 && battle.ActiveAction is null && battle.GuardianForceCasts.Count == 0)
            {
                break;
            }
        }
        Assert.Contains("mag094_b.1t4", originalSources);
        Assert.Contains("mag094_b.1t5", originalSources);
        if (suppliedTextures)
        {
            Assert.Equal(new[] { 0, 2 }, comparedRows.Order());
        }
        if (game.Resources.Source.Edition == GameDataEdition.Remastered)
        {
            Assert.NotEmpty(addresses);
            Assert.Equal(new[] { 0, 2 }, bodyRows.Order());
            Assert.Equal(new[] { 0, 2 }, comparedRows.Order());
        }
        else
        {
            Assert.Empty(addresses);
        }
        Assert.True(sawIndexedStage);
        Assert.Null(battle.ActiveAction);
        Assert.Empty(battle.GuardianForceCasts);
        Assert.Equal(0u, battle.Presentation!.Graphics.OriginalEffect!.ReturnedDescriptor);
        scene.ReleaseBattleContent();
    }

    private static void CompareSelectedRows(GameResourceHost host, TextureSourceAtlasAddress address, TextureValue texture)
    {
        string prefix = $"textures/battle.fs/hd_new/{address.Name}_";
        string? expectedDirectory = Environment.GetEnvironmentVariable("MEMORIA_FF8_SIREN_TEXTURE_SOURCE_DIRECTORY");
        ModFile? selected = host.Mods.Catalog.FindAll(ModFormat.Demaster, $"{prefix}{address.FirstImage}.png").FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(expectedDirectory))
        {
            Assert.NotNull(selected);
        }
        if (selected is null)
        {
            Assert.False(texture.IsModReplacement);
            return;
        }
        Assert.True(texture.IsModReplacement, $"The rendered Siren material must consume selected replacement {selected.PackageId}/{selected.RelativePath}.");
        Assert.StartsWith($"{selected.PackageId}/{selected.RelativePath}@", texture.Provenance, StringComparison.Ordinal);
        ModFile? paired = host.Mods.Catalog.FindAll(ModFormat.Demaster, prefix + "1.png").FirstOrDefault(file => file.PackageId == selected.PackageId);
        if (paired is null)
        {
            Assert.True(string.IsNullOrWhiteSpace(expectedDirectory), "The supplied split Siren replacement must include its paired lower body image.");
            return;
        }
        PixelImage composed = texture.NativeBattleSampling!.Image.Value;
        for (int row = 0; row < address.ImageCount; row++)
        {
            ModFile file = row == 0 ? selected : paired;
            if (!string.IsNullOrWhiteSpace(expectedDirectory))
            {
                Assert.Equal(File.ReadAllBytes(Path.Combine(expectedDirectory, Path.GetFileName(file.RelativePath))), file.ReadBytes());
            }
            PixelImage source = TextureImageDecoder.Decode(file.ReadBytes(), file.RelativePath).Image;
            Assert.Equal((source.Width * 2, source.Height * 2), (composed.Width, composed.Height));
            for (int y = 0; y < source.Height; y++)
            {
                Assert.True(source.Pixels.AsSpan(y * source.Width, source.Width).SequenceEqual(composed.Pixels.AsSpan((row * source.Height + y) * composed.Width, source.Width)));
            }
            Assert.Equal(default, composed[source.Width, row * source.Height]);
            TestContext.Current.TestOutputHelper!.WriteLine($"Independently decoded {file.RelativePath}: {source.Width}x{source.Height} source pixels match composed row {row}.");
        }
    }
}
