using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleTurnOrderHudTests
{
    [Theory]
    [InlineData(1, 1, BattleTurnOrderPreset.Classic)]
    [InlineData(2, 1, BattleTurnOrderPreset.Compact)]
    [InlineData(1, 2.5f, BattleTurnOrderPreset.Classic)]
    [InlineData(2, 2.5f, BattleTurnOrderPreset.Compact)]
    public void Actual_hud_uses_full_screen_coordinates_and_avoids_expanded_party_and_command(float scale, float textScale, BattleTurnOrderPreset preset)
    {
        BattleHudController hud = CreateHud(CreateBattle(5));
        hud.TextScale = textScale;
        hud.TurnOrderMode = BattleTurnOrderMode.Portraits;
        hud.TurnOrderPreset = preset;
        hud.TurnOrderX = 0;
        hud.TurnOrderY = 0;
        UiView view = hud.BuildView();
        view.Resize(1200 * scale, 672 * scale);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        UiRect panel = Assert.Single(canvas.Clips.Distinct(), clip => clip.X == 0 && clip.Y == 0 && clip.Width < 1200 * scale);
        Assert.True(panel.Bottom <= 516 * scale);
        Assert.Contains(canvas.Images, image => image.Source.Kind == UiImageKind.CharacterPortrait);
        Assert.Equal(0, canvas.ClipDepth);
    }

    [Theory]
    [InlineData(BattleTurnOrderPosition.BottomRight, false, 1)]
    [InlineData(BattleTurnOrderPosition.TopLeft, true, 3)]
    public void Actual_hud_clears_expanded_party_and_large_target_picker(BattleTurnOrderPosition position, bool selectingTarget, float textScale)
    {
        BattleHudController hud = CreateHud(CreateBattle(5));
        hud.TextScale = textScale;
        hud.TurnOrderMode = BattleTurnOrderMode.Portraits;
        hud.TurnOrderPosition = position;
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        if (selectingTarget)
        {
            hud.Choose(0);
            hud.Choose(0);
        }
        hud.TurnOrderMode = BattleTurnOrderMode.Off;
        BattleUiTests.TestCanvas controls = new();
        view.Draw(controls, new UiTheme());
        hud.TurnOrderMode = BattleTurnOrderMode.Portraits;
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        UiRect panel = Assert.Single(canvas.Clips.Distinct(), clip => clip.Width == 216 * textScale);
        Assert.All(controls.Fills, fill => Assert.False(BattleTurnOrderLayoutTests.Intersects(fill.Bounds, panel)));
        Assert.Equal(0, canvas.ClipDepth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Native_hidden_hud_and_default_off_hide_the_turn_order(bool hidden)
    {
        BattleHudController hud = CreateHud(CreateBattle(), hidden);
        Assert.Equal(BattleTurnOrderMode.Off, hud.TurnOrderMode);
        if (hidden)
        {
            hud.TurnOrderMode = BattleTurnOrderMode.Portraits;
        }
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        Assert.DoesNotContain("ORDER", canvas.Texts);
        Assert.DoesNotContain(canvas.Images, image => image.Source.Kind == UiImageKind.CharacterPortrait);
    }

    [Theory]
    [InlineData(BattleTurnOrderMode.Names)]
    [InlineData(BattleTurnOrderMode.Portraits)]
    public void Compact_preview_and_battle_renderer_show_only_current_name_with_portraits_and_enemy_fallback(BattleTurnOrderMode mode)
    {
        BattleTurnOrderRow[] rows = [new("Current", true, false, new(UiImageKind.CharacterPortrait, 0), "C"), new("Next", true, false, new(UiImageKind.CharacterPortrait, 1), "N"), new("Enemy A", false, false, null, "A")];
        UiTheme theme = new();
        UiSize size = BattleTurnOrderRenderer.Measure(theme, BattleTurnOrderPreset.Compact, mode, rows.Length, 1);
        BattleUiTests.TestCanvas canvas = new();
        BattleTurnOrderRenderer.Draw(canvas, theme, new(0, 0, size.Width, size.Height), rows, BattleTurnOrderPreset.Compact, mode, 1);
        Assert.Contains("Current", canvas.Texts);
        Assert.DoesNotContain("Next", canvas.Texts);
        Assert.DoesNotContain("Enemy A", canvas.Texts);
        Assert.Single(canvas.Texts, text => text == "A");
        Assert.Equal(2, canvas.Images.Count);
        Assert.All(canvas.Images, image =>
        {
            Assert.Equal(UiImageFit.CoverCentered, image.Source.Fit);
            Assert.Equal(42, image.Bounds.Width);
        });
        Assert.Single(canvas.Pointers);
        Assert.Equal(0, canvas.ClipDepth);
    }

    [Fact]
    public void Compact_enemy_art_and_fallback_keep_a_separate_readable_letter()
    {
        UiTheme theme = new();
        BattleTurnOrderRow[] rows = [new("Current", true, false, new(UiImageKind.CharacterPortrait, 0), "C"), new("Enemy A", false, false, new(UiImageKind.EnemyPortrait, 1), "A"), new("Enemy B", false, false, null, "B")];
        UiSize size = BattleTurnOrderRenderer.Measure(theme, BattleTurnOrderPreset.Compact, BattleTurnOrderMode.Portraits, rows.Length, 1);
        BattleUiTests.TestCanvas canvas = new();
        BattleTurnOrderRenderer.Draw(canvas, theme, new(0, 0, size.Width, size.Height), rows, BattleTurnOrderPreset.Compact, BattleTurnOrderMode.Portraits, 1);
        var enemy = Assert.Single(canvas.Images, image => image.Source.Kind == UiImageKind.EnemyPortrait);
        var letter = Assert.Single(canvas.TextDraws, text => text.Text == "A");
        Assert.True(letter.Bounds.X >= enemy.Bounds.Right);
        var missingLetter = Assert.Single(canvas.TextDraws, text => text.Text == "B");
        Assert.Contains(canvas.Lines, line => line.Y1 > missingLetter.Bounds.Y && line.Y1 < missingLetter.Bounds.Bottom && line.X1 < missingLetter.Bounds.X);
        Assert.DoesNotContain("Enemy A", canvas.Texts);
        Assert.DoesNotContain("Enemy B", canvas.Texts);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2.5f)]
    [InlineData(4)]
    public void Large_compact_portrait_frames_keep_face_proportions(float textScale)
    {
        UiTheme theme = new();
        BattleTurnOrderRow[] rows = [new("Current", true, false, new(UiImageKind.CharacterPortrait, 0), "C"), new("Next", true, false, new(UiImageKind.GuardianForcePortrait, 2), "N")];
        UiSize size = BattleTurnOrderRenderer.Measure(theme, BattleTurnOrderPreset.Compact, BattleTurnOrderMode.Portraits, rows.Length, textScale);
        BattleUiTests.TestCanvas canvas = new();
        BattleTurnOrderRenderer.Draw(canvas, theme, new(0, 0, size.Width, size.Height), rows, BattleTurnOrderPreset.Compact, BattleTurnOrderMode.Portraits, textScale);
        Assert.All(canvas.Images, image => Assert.InRange(image.Bounds.Width / image.Bounds.Height, 1.2f, 1.4f));
    }

    [Theory]
    [InlineData(UiImageKind.CharacterPortrait)]
    [InlineData(UiImageKind.EnemyPortrait)]
    [InlineData(UiImageKind.HostArtwork)]
    public void Portrait_texture_identity_ignores_placement_but_keeps_artwork_treatment(UiImageKind kind)
    {
        UiImageSource source = new(kind, 2, Palette: 3) { Treatment = UiImageTreatment.FeatheredPortrait, RgbModulation = 96 };
        UiImageSource placed = source with { Fit = UiImageFit.CoverCentered, Opacity = 128, FlipHorizontal = true, HorizontalAlignment = UiAlignment.End };
        Assert.Equal(source, placed.GetTextureIdentity());
        Assert.Equal(source.GetTextureIdentity(), placed.GetTextureIdentity().GetTextureIdentity());
    }

    [Theory]
    [InlineData(32, 48, 42, 63)]
    [InlineData(64, 32, 68, 34)]
    public void Portrait_cover_retains_proportions_and_centers_the_face(float imageWidth, float imageHeight, float expectedWidth, float expectedHeight)
    {
        UiRect frame = new(10, 20, 42, 34);
        UiRect destination = UiImage.CoverCentered(frame, imageWidth, imageHeight);
        Assert.Equal(expectedWidth, destination.Width);
        Assert.Equal(expectedHeight, destination.Height);
        Assert.Equal(frame.Y + frame.Height / 2, destination.Y + destination.Height / 2);
        Assert.Equal(frame.X + frame.Width / 2, destination.X + destination.Width / 2);
    }

    [Fact]
    public void Active_guardian_form_forecast_uses_guardian_identity_after_restore()
    {
        BattleDefinition definition = BattleHudGuardianFormTests.Create().Capture().Definition with { NativeClockRules = new(16), NativeBattleSpeed = 0 };
        BattleSession original = new(definition, BattleAtbMode.TurnBased);
        BattleSession battle = BattleSession.Restore(original.Capture() with
        {
            GuardianForms = new(true, 1, [new("actor", 2, "ifrit-v1", BattleGuardianFormPhase.Active, 1, 100) { EntryCompleted = true }])
        });
        BattleHudController hud = CreateHud(battle);
        hud.TurnOrderMode = BattleTurnOrderMode.Portraits;
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        BattleUiTests.TestCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        Assert.Contains(canvas.Images, image => image.Source == new UiImageSource(UiImageKind.GuardianForcePortrait, 2));
    }

    [Fact]
    public void Queued_group_highlights_preserve_all_recipients_when_keyboard_switches_sides_and_cancel_removes_them()
    {
        BattleHudController hud = CreateHud(CreateBattle());
        hud.BuildView();
        hud.Choose(0);
        hud.Choose(0);
        Assert.Equal(2, hud.MagicCastCount);
        Assert.True(hud.SelectingTargetGroup);
        hud.SelectTarget("enemy-a", true);
        Assert.True(hud.SelectingTarget);
        hud.Navigate(MenuInput.Left);
        Assert.True(hud.SelectedTarget!.IsPlayer);
        Assert.True(hud.TurnOrderTargetIds.SetEquals(new[] { "party-0", "party-1", "enemy-a", "enemy-b" }));
        hud.Navigate(MenuInput.Cancel);
        Assert.True(hud.TurnOrderTargetIds.SetEquals(new[] { "party-0", "party-1" }));
    }

    private static BattleHudController CreateHud(BattleSession battle, bool hidden = false)
    {
        return new(battle, (_, _) => { }, () => { }, () => { }, execute: _ => { }, readPresentationUi: () => new(commandMenuHidden: hidden, vitalsVisible: !hidden, guardianBoostOwnsInput: false, paused: false));
    }

    private static BattleSession CreateBattle(int count = 2)
    {
        BattleCombatantDefinition[] party = Enumerable.Range(0, count).Select(index => new BattleCombatantDefinition { Id = $"party-{index}", Name = $"Party {index}", ModelId = index, IsPlayer = true, MaximumHp = 100, CurrentHp = 100, InitialAtb = index == 0 ? BattleSession.AtbMaximum : 0, NativeStatus1 = index == 0 ? 0x20000u : 0, Abilities = [BattleAbility.Magic], MagicStocks = [new(1, 3)], Speed = 10 }).ToArray();
        BattleActionDefinition action = BattleHudTestPresentation.Magic(1, "Group", allTargets: true);
        action = action with { NativeAction = action.NativeAction! with { TargetFlags = 0x04 } };
        return new(new BattleDefinition
        {
            Combatants = [.. party, new() { Id = "enemy-a", Name = "Enemy", MaximumHp = 100, CurrentHp = 100, Speed = 10 }, new() { Id = "enemy-b", Name = "Enemy", MaximumHp = 100, CurrentHp = 100, Speed = 10 }],
            NativeClockRules = new(16),
            NativeBattleSpeed = 0,
            NativeKnownMagic = BattleHudTestActions.KnownMagic,
            ActionDefinitions = [action]
        }, BattleAtbMode.TurnBased);
    }
}
