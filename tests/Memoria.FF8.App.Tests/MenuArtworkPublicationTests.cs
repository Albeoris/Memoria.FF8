using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;
using System.Text.Json;

namespace Memoria.FF8.App.Tests;

public sealed class MenuArtworkPublicationTests
{
    [Fact]
    public void Battle_status_semantic_keys_match_the_original_localization_lookup()
    {
        foreach (NativeStatusId status in Enum.GetValues<NativeStatusId>())
        {
            string expected = "battle.status." + (status == NativeStatusId.Vit0 ? "vit-0" : JsonNamingPolicy.KebabCaseLower.ConvertName(status.ToString()));
            Assert.Equal(expected, BattleStatusLocalization.SemanticId(status));
        }
        Assert.Throws<KeyNotFoundException>(() => BattleStatusLocalization.SemanticId((NativeStatusId)7));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Battle_artwork_adoption_keeps_live_entries_and_uses_prepared_icons(bool usedForegroundPalette)
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        MenuArtworkProvider artwork = new(directory, resources);
        UiImageSource currentPortrait = new(UiImageKind.CharacterPortrait, 0);
        UiImageSource nextPortrait = new(UiImageKind.CharacterPortrait, 1);
        UiImageSource currentIcon = new(UiImageKind.Icon, 0);
        UiImageSource arrow = new(UiImageKind.Icon, 6);
        UiImageSource alternateArrow = new(UiImageKind.Icon, 6, 5);
        PixelImage? portraitBefore = usedForegroundPalette ? artwork.Read(currentPortrait) : null;
        var (_, _, width, height) = artwork.GetIconBounds(arrow.Id);
        PixelImage? iconBefore = usedForegroundPalette ? artwork.Read(currentIcon) : null;
        if (!usedForegroundPalette)
        {
            Assert.Empty(IconPaletteContexts(resources));
        }

        long generation = resources.CatalogGeneration;
        NativeMenuArtwork prepared = NativeMenuArtwork.LoadForCurrentPublication(resources);
        BattleHudElement.PrepareBattleStatusArtwork(prepared);
        PixelImage preparedArrow = prepared.GetIcon(arrow.Id);
        PixelImage preparedAlternate = prepared.GetIcon(alternateArrow.Id, alternateArrow.Palette);
        PixelImage preparedPortrait = prepared.GetCharacterPortrait(nextPortrait.Id);
        artwork.AdoptBattleArtwork(generation, prepared);

        Assert.Same(preparedPortrait, artwork.Read(nextPortrait));
        Assert.Same(preparedArrow, artwork.Read(arrow));
        Assert.Same(preparedAlternate, artwork.Read(alternateArrow));
        if (iconBefore is not null)
        {
            Assert.Same(portraitBefore, artwork.Read(currentPortrait));
            Assert.Same(iconBefore, artwork.Read(currentIcon));
        }
        NativeMenuArtwork control = NativeMenuArtwork.LoadForCurrentPublication(resources);
        for (int id = 0; id < control.IconCount; id++)
        {
            if (id is < 128 or >= 140)
            {
                Assert.Equal(control.GetIcon(id).Pixels, artwork.Read(new(UiImageKind.Icon, id)).Pixels);
            }
        }
        Assert.Equal(control.GetIcon(alternateArrow.Id, alternateArrow.Palette).Pixels, preparedAlternate.Pixels);
        Assert.Contains(resources.CaptureTextureSourcesForImages([preparedArrow, preparedAlternate]), texture => texture.Context.Key.Owner.Path == "menu/icon.tex");
        Assert.Equal(RenderParty(new MenuArtworkProvider(directory, resources)), RenderParty(artwork));

        resources.Prepare(new WidePalette(3)).Commit();
        artwork.AdoptBattleArtwork(generation, prepared);
        artwork.AdoptBattleArtwork(resources.CatalogGeneration, prepared);
        PixelImage updated = artwork.Read(arrow);
        Assert.NotSame(preparedArrow, updated);
        Assert.Equal((width * 3, height * 3), (updated.Width, updated.Height));
        Assert.All(updated.Pixels, pixel => Assert.Equal(WidePalette.Color(3), pixel));
        Assert.Equal(NativeMenuArtwork.LoadForCurrentPublication(resources).GetIcon(arrow.Id).Pixels, updated.Pixels);

        byte[] RenderParty(MenuArtworkProvider provider)
        {
            BattleSession battle = new(new BattleDefinition
            {
                Combatants = [new() { Id = "party", Name = "Squall", IsPlayer = true, CurrentHp = 375, MaximumHp = 600, NativeStatus0 = 2, NativeStatus1 = 2 }, new() { Id = "enemy", Name = "Enemy" }]
            }, BattleAtbMode.Normal);
            BattleHudController hud = new(battle, (_, _) => { }, () => { }, () => { }, readPresentationUi: BattleHudTestPresentation.Visible);
            UiView view = hud.BuildView();
            view.Resize(960, 672);
            UiTheme theme = new();
            BattleUiTests.TestCanvas commands = new();
            view.Draw(commands, theme);
            Assert.Contains(commands.TextDraws, draw => draw.Text == "Squall");
            Assert.Contains(commands.TextDraws, draw => draw.Text == "Poison");
            Assert.Contains(commands.Images, draw => draw.Source.Kind == UiImageKind.Icon);
            using SKBitmap bitmap = new(960, 672, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            using (BattlePreviewCanvas canvas = new(bitmap, directory, resources, provider))
            {
                view.Draw(canvas, theme);
            }
            return PortableRaster.Rgba(bitmap);
        }
    }

    [Fact]
    public async Task Original_battle_source_revisions_keep_prepared_artwork_until_a_catalog_commit()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        MenuArtworkProvider artwork = new(directory, resources);
        UiImageSource arrow = new(UiImageKind.Icon, 6, 5);
        UiImageSource portrait = new(UiImageKind.CharacterPortrait, 0);
        TextureKey battleTexture = new(new ResourceKey("battle/fixture.tex"), "current-frame");
        List<ResourceChangeSet> changes = [];
        using IDisposable notification = resources.Subscribe(changes.Add);
        long generation = resources.CatalogGeneration;
        NativeMenuArtwork prepared = await Task.Run(() => Prepare(resources), TestContext.Current.CancellationToken);
        ResourceService otherLanguage = new(source, resources.ResourceLanguage == "fr" ? "en" : "fr");
        Assert.NotEqual(resources.ResourceLanguage, otherLanguage.ResourceLanguage);
        artwork.AdoptBattleArtwork(generation, Prepare(otherLanguage));

        for (int revision = 0; revision <= 18; revision++)
        {
            _ = resources.GetTexture(new(battleTexture, resources.Source, revision, "battle-frame", 1, 1, static () => new PixelImage(1, 1)));
        }
        Assert.Equal(18, resources.Generation);
        Assert.Equal(18, changes.Count);
        Assert.All(changes, change => Assert.Equal(battleTexture, Assert.Single(change.Textures)));
        Assert.Equal(generation, resources.CatalogGeneration);
        artwork.AdoptBattleArtwork(generation, prepared);
        PixelImage firstArrow = artwork.Read(arrow);
        PixelImage firstPortrait = artwork.Read(portrait);
        Assert.Same(prepared.GetIcon(arrow.Id, arrow.Palette), firstArrow);
        Assert.Same(prepared.GetCharacterPortrait(portrait.Id), firstPortrait);

        TaskCompletionSource<NativeMenuArtwork> workerPrepared = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource allowResult = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<NativeMenuArtwork> staleWorker = Task.Run(async () =>
        {
            NativeMenuArtwork candidate = Prepare(resources);
            workerPrepared.TrySetResult(candidate);
            await allowResult.Task;
            return candidate;
        }, TestContext.Current.CancellationToken);
        try
        {
            await workerPrepared.Task.WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);
            resources.Prepare(new WidePalette(2, replacePortrait: true)).Commit();
        }
        finally
        {
            allowResult.TrySetResult();
        }
        NativeMenuArtwork stale = await staleWorker;
        artwork.AdoptBattleArtwork(generation, stale);
        artwork.AdoptBattleArtwork(resources.CatalogGeneration, stale);
        PixelImage translatedArrow = artwork.Read(arrow);
        PixelImage translatedPortrait = artwork.Read(portrait);
        Assert.NotSame(firstArrow, translatedArrow);
        Assert.NotSame(firstPortrait, translatedPortrait);
        Assert.All(translatedArrow.Pixels, pixel => Assert.Equal(WidePalette.Color(2), pixel));
        Assert.All(translatedPortrait.Pixels, pixel => Assert.Equal(WidePalette.Color(2), pixel));
        Assert.Same(translatedArrow, artwork.Read(arrow));
        Assert.Same(translatedPortrait, artwork.Read(portrait));

        NativeMenuArtwork Prepare(ResourceService owner)
        {
            NativeMenuArtwork selected = NativeMenuArtwork.LoadForCurrentPublication(owner);
            _ = selected.GetIcon(arrow.Id, arrow.Palette);
            _ = selected.GetCharacterPortrait(portrait.Id);
            return selected;
        }
    }

    [Fact]
    public void Portrait_and_icon_bounds_leave_the_palette_bank_unloaded_until_a_composed_icon_is_drawn()
    {
        string directory = TestResources.GameDirectory;
        using IResourceSource source = GameDataSourceFactory.Open(directory);
        ResourceService resources = new(source);
        resources.Prepare(new WidePalette(2)).Commit();
        MenuArtworkProvider artwork = new(directory, resources);
        UiImageSource portrait = new(UiImageKind.CharacterPortrait, 0);
        UiImageSource icon = new(UiImageKind.Icon, 6);

        Assert.NotEmpty(artwork.Read(portrait).Pixels);
        var (_, _, width, height) = artwork.GetIconBounds(icon.Id);
        Assert.Empty(IconPaletteContexts(resources));

        PixelImage first = artwork.Read(icon);
        Assert.Single(IconPaletteContexts(resources));
        Assert.Equal((width * 2, height * 2), (first.Width, first.Height));
        Assert.All(first.Pixels, pixel => Assert.Equal(WidePalette.Color(2), pixel));
        Assert.Same(first, artwork.Read(icon));

        resources.Prepare(new WidePalette(3)).Commit();
        PixelImage updated = artwork.Read(icon);
        Assert.Equal((width * 3, height * 3), (updated.Width, updated.Height));
        Assert.Equal((width * 2, height * 2), (first.Width, first.Height));
        Assert.All(first.Pixels, pixel => Assert.Equal(WidePalette.Color(2), pixel));
        Assert.All(updated.Pixels, pixel => Assert.Equal(WidePalette.Color(3), pixel));
        Assert.Same(updated, artwork.Read(icon));
    }

    private static IEnumerable<TextureBuildContext> IconPaletteContexts(ResourceService resources)
    {
        return resources.CaptureTextureContextsForPreparation().Where(context => context.Key.Owner.Path == "menu/icon.tex" && context.Key.Subresource == "atlas");
    }

    private sealed class WidePalette(int scale, bool replacePortrait = false) : ITextureReplacementResolver
    {
        public TextureReplacement? Resolve(TextureBuildContext context)
        {
            bool selected = context.Key.Owner.Path == "menu/icon.tex" || replacePortrait && context.Key.Owner.Path == "menu/face_b00.tex";
            if (!selected || context.Key.Subresource != "atlas")
            {
                return null;
            }
            PixelImage image = new(256 * scale, 256 * scale);
            Array.Fill(image.Pixels, Color(scale));
            return new TextureReplacement(image, "wide-palette", 256, 256);
        }

        internal static Rgba32 Color(int scale) => new((byte)(scale * 23), 89, 143, 255);
    }
}
