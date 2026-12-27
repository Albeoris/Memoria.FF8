using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using SkiaSharp;

namespace Memoria.FF8.App.Tests;

public sealed class GuardianPortraitTests
{
    [Theory]
    [InlineData(16, 109)]
    [InlineData(22, 16)]
    [InlineData(31, 98)]
    [Trait("Category", "GameplayRegression")]
    public void GuardianNamePromptUsesTheRosterPortraitAndHonorsAnExplicitOverride(int id, int portrait)
    {
        MenuData data = new();
        data.GuardianForces.Add(new() { Id = $"gf-{id}", NativeId = id, Name = "Dawn", Portrait = portrait });
        MenuController menu = new(() => data);
        int subject = GameNames.GuardianForceSubject(id);
        menu.OpenNamePrompt(subject, "Dawn", _ => { }, new(DefaultName: "Dawn"));
        BattleUiTests.TestCanvas prompt = Draw(menu.BuildView(), menu.CreateTheme());
        Assert.Contains("Name the Guardian Force", prompt.Texts);
        Assert.Contains(prompt.Images, image => image.Source == new UiImageSource(UiImageKind.GuardianForcePortrait, portrait));

        UiImageSource supplied = new(UiImageKind.GuardianForcePortrait, 128);
        menu.OpenNamePrompt(subject, "Dawn", _ => { }, new(Portrait: supplied));
        Assert.Contains(Draw(menu.BuildView(), menu.CreateTheme()).Images, image => image.Source == supplied);
    }

    [Fact]
    public void InstalledAdditionalGuardianPortraitsRenderInMenusNamePromptsAndBattleResults()
    {
        int[] portraits = [109, 97, 113, 17, 98, 128, 16];
        string? package = Environment.GetEnvironmentVariable("MEMORIA_FF8_GUARDIAN_PACKAGE");
        ImmutableArray<GuardianDefinition> roster = string.IsNullOrEmpty(package)
            ? portraits.Select((portrait, index) => new GuardianDefinition { Id = $"test/guardian-{index}", Name = $"Guardian {index}", Portrait = portrait, Effects = [new(GuardianEffectKind.Native)] }).ToImmutableArray()
            : GuardianRosterDocument.Parse(File.ReadAllText(Path.Combine(package, GuardianRosterDocument.PayloadPath))).Guardians;
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().WithGuardianRoster(roster);
        int[] ids = Enumerable.Range(16, portraits.Length).ToArray();
        foreach (int id in ids)
        {
            vitals = vitals.AcquireGuardianForce(id);
        }
        MenuData data = LiveMenuData.Build(new GameState { Scene = SceneKind.Field, CharacterVitals = vitals });
        MenuController menu = new(() => data);
        menu.Open("gf");
        menu.PrepareViewport(960, 672);
        using SKBitmap bitmap = new(960, 672);
        MenuArtworkProvider artwork = new(TestResources.GameDirectory, assets.Resources);
        var moomba = artwork.Read(new(UiImageKind.GuardianForcePortrait, 128));
        Assert.Equal(moomba.Width, moomba.Height);
        Assert.True(moomba.Pixels.Count(pixel => pixel != moomba[0, 0]) > moomba.Pixels.Length / 4);
        using BattlePreviewCanvas renderer = new(bitmap, TestResources.GameDirectory, assets.Resources, artwork);
        BattleUiTests.TestCanvas grid = Draw(menu.BuildView(), menu.CreateTheme(), renderer);
        foreach (int id in ids)
        {
            UiImageSource source = new(UiImageKind.GuardianForcePortrait, portraits[id - 16]);
            Assert.Contains(grid.Images, image => image.Source == source);
            MenuGuardianForce guardian = data.GuardianForces.Single(force => force.NativeId == id);
            menu.OpenNamePrompt(GameNames.GuardianForceSubject(id), guardian.Name, _ => { }, new(DefaultName: guardian.Name));
            BattleUiTests.TestCanvas prompt = Draw(menu.BuildView(), menu.CreateTheme(), renderer);
            Assert.Contains(prompt.Images, image => image.Source == source && image.Bounds.Width > 0 && image.Bounds.Height > 0);
            var image = artwork.Read(source);
            Assert.Contains(image.Pixels, pixel => pixel.A > 0 && (pixel.R > 0 || pixel.G > 0 || pixel.B > 0));
            if (source.Id is >= 18 and < 128)
            {
                var card = artwork.Read(new(UiImageKind.Card, source.Id - 18));
                int inset = (card.Width - image.Width) / 2;
                Assert.NotEqual(card[inset - 1, card.Height / 2], image[0, image.Height / 2]);
                Assert.Equal(card[inset, card.Height / 2], image[0, image.Height / 2]);
            }
        }

        BattleRewardSummary rewards = new(new Dictionary<byte, ushort>(), new Dictionary<byte, ushort>(), new Dictionary<int, ushort>(), [], [])
        {
            GuardianForceGrowth = ids.Select(id => new BattleGuardianForceRewardPresentation(id, 1, 2, [])).ToArray()
        };
        BattleSession session = BattleHudTestPresentation.Victory(new BattleDefinition { Combatants = [new() { Id = "party", Name = "Squall", IsPlayer = true }, new() { Id = "enemy", Name = "Bite Bug" }] }, BattleAtbMode.Normal);
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => { }, previewRewards: () => rewards)
        {
            GuardianPortrait = vitals.GuardianPortraitId
        };
        for (int step = 0; step < 3; step++)
        {
            hud.AdvancePresentation(TimeSpan.FromSeconds(1));
            hud.ConfirmResult();
        }
        hud.AdvancePresentation(TimeSpan.FromSeconds(1));
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        BattleUiTests.TestCanvas results = Draw(hud.BuildView(), new UiTheme(), renderer);
        Assert.Equal(portraits, results.Images.Where(image => image.Source.Kind == UiImageKind.GuardianForcePortrait).Select(image => image.Source.Id));
    }

    private static BattleUiTests.TestCanvas Draw(UiView view, UiTheme theme, BattlePreviewCanvas? renderer = null)
    {
        view.Resize(960, 672);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, theme);
        if (renderer is not null)
        {
            renderer.BeginFrame(TimeSpan.Zero);
            view.Draw(renderer, theme);
        }
        return canvas;
    }
}
