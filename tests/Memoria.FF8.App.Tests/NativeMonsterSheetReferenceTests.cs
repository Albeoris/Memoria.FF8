using Memoria.FF8.Assets;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed Junction resources")]
public sealed class NativeMonsterSheetReferenceTests
{
    [Theory]
    [Trait("Category", "GameplayRegression")]
    [InlineData("d1c003", true)]
    [InlineData("c0m074", false)]
    [InlineData("mag200", false)]
    public void Monster_materials_keep_their_own_allocation_when_the_source_selects_a_shared_image(string imageName, bool eyePlanes)
    {
        ResourceKey owner = new("battle/c0m777.dat");
        ResourceSourceDescriptor source = new("fixture", GameDataEdition.Remastered, ["native-battle-model-sheet"]);
        ModFile wrong = FileFor("c0m777", 1, 128, 11);
        ModFile top = FileFor(imageName, 0, 128, 22);
        ModFile bottom = FileFor(imageName, 1, 256, 33);
        TextureBuildContext context = new(new(owner, "texture/0"), source, 1, "classic-battle", 128, 128, () => throw new InvalidOperationException("The original material stays lazy."))
        {
            NativeSheet = new(owner, "row/1", 0, 0, 0, 128, 128, 128, 128)
            {
                ModelSheetReference = new(768, 384, 384, 384, 384) { ImageName = imageName, HasEyePlanes = eyePlanes }
            }
        };
        Assert.Contains(bottom.RelativePath, DemasterTextureResolver.CandidatePaths(context));
        Assert.DoesNotContain(wrong.RelativePath, DemasterTextureResolver.CandidatePaths(context));
        Assert.Null(new DemasterTextureResolver(new(1, [], [wrong, top])).Resolve(context));
        foreach (ModFile[] files in new[] { new[] { wrong, top, bottom }, new[] { wrong, bottom } })
        {
            DemasterTextureResolver resolver = new(new(1, [], files));
            TextureReplacement actual = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.Equal(33, actual.Image[0, 0].R);
            var sampler = Assert.IsType<TextureNativeBattleSampling>(actual.NativeBattleSampling);
            Assert.Equal(TextureNativeBattleAllocation.MonsterAtlas, sampler.Allocation);
            Assert.Equal(10, sampler.DescriptorPage);
            Assert.Equal(128, sampler.Y);
            Assert.Equal(files.Contains(top) ? 22 : 0, sampler.Image.Value[0, 0].R);
            Assert.Equal(33, sampler.Image.Value[0, 128].R);
            if (eyePlanes)
            {
                Assert.Equal(128, sampler.AlternateXOffset);
                Assert.Equal(44, actual.Variants!["eyes-closed"][0, 0].R);
                Assert.Equal(44, sampler.Image.Value[128, 128].R);
            }
            else
            {
                Assert.Null(actual.Variants);
                Assert.Null(sampler.AlternateXOffset);
            }
        }

        static ModFile FileFor(string name, int row, int width, byte red)
        {
            Albeoris.Games.FF8.Imaging.PixelImage image = new(width, 128);
            image[0, 0] = new(red, 0, 0, 255);
            if (width == 256)
            {
                image[128, 0] = new(44, 0, 0, 255);
            }
            byte[] png = Memoria.FF8.Assets.Localization.LocalizationArtworkExporter.EncodePng(image);
            return new("Fixture", ModFormat.Demaster, $"textures/battle.fs/hd_new/{name}_{row}.png", 1, () => png);
        }
    }

    [Fact]
    [Trait("Category", "GameplayRegression")]
    public void A_wide_original_sheet_keeps_both_material_rows_opaque_at_their_native_plane_pitch()
    {
        Albeoris.Games.FF8.Imaging.PixelImage image = new(256, 128);
        Array.Fill(image.Pixels, new Albeoris.Games.FF8.Imaging.Rgba32(32, 48, 96, 255));
        byte[] png = Memoria.FF8.Assets.Localization.LocalizationArtworkExporter.EncodePng(image);
        ModFile[] files = Enumerable.Range(0, 2).Select(row => new ModFile("Fixture", ModFormat.Demaster, $"textures/battle.fs/hd_new/c0m777_{row}.png", 1, () => png)).ToArray();
        DemasterTextureResolver resolver = new(new(1, [], files));
        ResourceKey owner = new("battle/c0m777.dat");
        foreach (int row in new[] { 0, 1 })
        {
            TextureBuildContext context = new(new(owner, $"texture/{row}"), new("fixture", GameDataEdition.Remastered, ["native-battle-model-sheet"]), 1, "classic-battle", 128, 128, () => throw new InvalidOperationException("The original material stays lazy."))
            {
                NativeSheet = new(owner, $"row/{row}", 0, 0, 0, 128, 128, 128, 128) { ModelSheetReference = new(768, 384, 384) }
            };
            TextureReplacement actual = Assert.IsType<TextureReplacement>(resolver.Resolve(context));
            Assert.Equal((128, 128), (actual.Image.Width, actual.Image.Height));
            Assert.Equal(255, actual.Image[127, 127].A);
            Assert.Null(actual.Variants);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void A_single_hd_material_keeps_its_unmodified_stock_companion_in_the_native_source_canvas(int row)
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        Assert.SkipUnless(File.Exists(Path.Combine(directory, "main.zzz")), "The stock companion contract requires installed Remastered resources.");
        string path = $"textures/battle.fs/hd_new/c0m075_{row}.png";
        ModFile? file = installed.Host.Mods.Catalog.Files.FirstOrDefault(file => file.RelativePath == path);
        Assert.SkipUnless(file is not null, "Select an optional installed horizontal president sheet.");
        var image = ModImageDecoder.Decode(file!).Image;
        Assert.SkipUnless(image.Width == 2 * image.Height && image.Height % 128 == 0, "Select an optional uniformly scaled horizontal president sheet.");
        using RemasteredGameDataSource source = new(directory);
        ResourceService resources = new(source);
        resources.Prepare(new DemasterTextureResolver(new(1, [], [file]))).Commit();
        using BattleAssets battle = new(directory, resources);
        ResourceTextureList materials = Assert.IsType<ResourceTextureList>(battle.LoadEnemy(75).Textures);
        TextureValue replacement = materials.GetTexture(row);
        TextureValue stock = materials.GetTexture(1 - row);
        Assert.Equal((image.Height, image.Height), (replacement.Image.Width, replacement.Image.Height));
        Assert.Equal((384, 384), (stock.Image.Width, stock.Image.Height));
        Assert.Equal((768, 768), (NativeBattleSamplerTexture.FromTexture(stock).Image.Width, NativeBattleSamplerTexture.FromTexture(stock).Image.Height));
    }

    [Fact]
    public void Original_sheet_headers_reach_runtime_and_authoring_materials_without_reading_mod_dimensions_as_native_pitch()
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        using BattleAssets battle = new(directory, installed.Host.Resources);
        foreach (int id in new[] { 75, 85, 86, 87, 88, 94, 100, 119, 120, 121, 128, 136, 137 })
        {
            BattleModel model = battle.LoadEnemy(id);
            IReadOnlyList<TextureBuildContext> catalog = assets.LoadCatalogModelMaterialUnit(new($"battle/c0m{id:D3}.dat", "Monster", "Battle enemy", $"battle/c0m{id:D3}.dat", ""));
            Assert.Equal(model.Textures.Count, catalog.Count);
            for (int texture = 0; texture < catalog.Count; texture++)
            {
                TextureModelSheetReference? reference = model.TextureSourceAddresses[texture].ModelSheetReference;
                Assert.Equal(reference, catalog[texture].NativeSheet!.ModelSheetReference);
                if (assets.Resources.Source.Edition == GameDataEdition.Classic)
                {
                    Assert.Null(reference);
                }
                else
                {
                    Assert.NotNull(reference);
                    Assert.Equal(384, reference.PlaneWidth);
                    Assert.InRange(reference.ImageWidth, 384, 768);
                    Assert.InRange(reference.ImageHeight, 1, 384);
                }
            }
            if (id == 94)
            {
                Assert.True(model.Textures.Count >= 4);
            }
        }
    }

    [Fact]
    public void President_native_scene_keeps_its_complete_materials_and_the_next_forked_callback()
    {
        string directory = TestResources.GameDirectory;
        using InstalledBattleResourceFixture installed = new(directory);
        using GameAssets assets = new(directory, resources: installed.Host.Resources);
        Assert.SkipUnless(assets.Resources.Source.Edition == GameDataEdition.Remastered, "The installed Remastered sheet regression requires its source images.");
        ModFile? first = installed.Host.Mods.Catalog.Files.FirstOrDefault(file => file.RelativePath == "textures/battle.fs/hd_new/c0m075_0.png");
        ModFile? second = installed.Host.Mods.Catalog.Files.FirstOrDefault(file => file.RelativePath == "textures/battle.fs/hd_new/c0m075_1.png");
        Assert.SkipUnless(first is not null && second is not null, "Select an optional installed horizontal president sheet pair.");
        var image = ModImageDecoder.Decode(first!).Image;
        var companion = ModImageDecoder.Decode(second!).Image;
        Assert.SkipUnless(image.Width == 2 * image.Height && companion.Width == image.Width && companion.Height == image.Height, "Select the optional wide native president sheet pair.");
        GameSession session = GameWorld.CreateColdProcess(assets);
        session.StartNewGame();
        session.SetCharacterVitals(assets.ReadNewGameCharacterVitals().RebuildParty().Rest());
        using GameWorld world = new(session, directory, resources: installed.Host.Resources, sharedAssets: assets);
        BattleSession fight = world.StartDiagnosticBattle(new(104, 0x80, 0, 0, 0) { BattleMusic = 5, PrimaryMusicChannel = -1 });
        for (int callback = 0; callback < 400 && !fight.NativeEntryReady; callback++)
        {
            fight.Tick();
        }
        Assert.True(fight.NativeEntryReady);
        Assert.Equal(19, fight.ReadDefinition().StageId);
        BattleModel model = world.BattleResources.LoadEnemy(75);
        ResourceTextureList materials = Assert.IsType<ResourceTextureList>(model.Textures);
        DemasterTextureResolver resolver = new(installed.Host.Mods.Catalog);
        installed.Host.Resources.Prepare(new LegacyPitchResolver(resolver)).Commit();
        BattleScenePresentation scene = new(world.BattleResources, fight.ReadDefinition());
        byte[] before = scene.Render(fight, 960, 720, null).ToArray();
        int legacyWidth = materials.GetTexture(0).Image.Width;
        installed.Host.Resources.Prepare(resolver).Commit();
        Assert.Equal(legacyWidth / 2, materials.GetTexture(0).Image.Width);
        Assert.Equal(materials.GetTexture(0).Image.Width, materials.GetTexture(0).Image.Height);
        Assert.Null(materials.GetTexture(0).Variants);
        byte[] after = scene.Render(fight, 960, 720, null).ToArray();
        Assert.False(before.AsSpan().SequenceEqual(after));
        BattleSession fork = fight.ForkForContinuation();
        fight.Tick();
        fork.Tick();
        Assert.Equal(scene.Render(fight, 320, 240, null), new BattleScenePresentation(world.BattleResources, fight.ReadDefinition()).Render(fork, 320, 240, null));
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_MODEL_VISUAL_EVIDENCE");
        if (output is not null)
        {
            Directory.CreateDirectory(output);
            Save("president-before", before);
            Save("president-after", after);
        }

        void Save(string name, byte[] rgba)
        {
            using var bitmap = GameUi.BattlePreviewCanvas.BitmapFromRgba(rgba, 960, 720);
            bitmap.Save(Path.Combine(output!, name + ".png"));
        }
    }

    private sealed class LegacyPitchResolver(DemasterTextureResolver resolver) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            if (context.NativeSheet is not { ModelSheetReference: not null } sheet)
            {
                return resolver.Resolve(context);
            }
            TextureBuildContext legacy = new(context.Key, context.Source, context.Revision, context.Layout, context.LogicalWidth, context.LogicalHeight, () => context.Original, context.Region)
            {
                NativeSheet = sheet with { ModelSheetReference = null }
            };
            return resolver.Resolve(legacy);
        }
    }
}
