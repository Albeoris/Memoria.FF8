using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleScanCommandPageTests
{
    private const int ScanId = 6;
    private const int KnownModel = 16;
    private const string CasterId = "caster";
    private const string UnknownEnemyId = "unknown";
    private const string KnownEnemyId = "known";

    [Fact]
    public void Left_opens_the_scan_page_and_right_restores_the_ordinary_command_cursor()
    {
        var (_, hud, _) = Create(stock: 1);
        hud.Navigate(MenuInput.Down);
        int selected = hud.ChoiceIndex;
        string[] commands = hud.ChoiceLabels.ToArray();

        hud.Navigate(MenuInput.Left);

        Assert.True(hud.ShowingScanCommandPage);
        Assert.Equal("Scan", Assert.Single(hud.ChoiceLabels));
        Assert.True(hud.ScanCommandAvailable);
        Assert.Equal(0, hud.ChoiceIndex);

        hud.Navigate(MenuInput.Right);

        Assert.False(hud.ShowingScanCommandPage);
        Assert.Equal(commands, hud.ChoiceLabels.ToArray());
        Assert.Equal(selected, hud.ChoiceIndex);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Known_species_appears_first_and_can_be_inspected_without_spending_stock_or_atb(int stock)
    {
        var (battle, hud, submitted) = Create(stock, knowsSecondEnemy: true);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == CasterId);
        Assert.Equal(UnknownEnemyId, battle.Combatants.First(actor => !actor.IsPlayer).Id);

        hud.Navigate(MenuInput.Left);
        Assert.True(hud.ScanCommandAvailable);
        hud.Navigate(MenuInput.Confirm);

        Assert.True(hud.SelectingScanTargets);
        Assert.Equal(new[] { KnownEnemyId, UnknownEnemyId }, hud.Targets.Select(target => target.Id).ToArray());
        Assert.Equal(KnownEnemyId, hud.SelectedTarget?.Id);

        hud.SelectTarget(KnownEnemyId, confirm: true);

        Assert.Equal(KnownEnemyId, hud.KnownScanTarget?.Id);
        Assert.Empty(submitted);
        Assert.Empty(battle.QueuedActions);
        Assert.Equal(BattleSession.AtbMaximum, caster.Atb);
        Assert.Equal(stock, battle.GetAvailableMagicCasts(CasterId, ScanId));

        hud.Navigate(MenuInput.Cancel);
        Assert.Null(hud.KnownScanTarget);
        Assert.True(hud.SelectingScanTargets);
        Assert.Equal(KnownEnemyId, hud.SelectedTarget?.Id);

        hud.Navigate(MenuInput.Cancel);
        Assert.True(hud.ShowingScanCommandPage);
    }

    [Fact]
    public void Unknown_species_uses_the_normal_single_cast_action()
    {
        var (battle, hud, submitted) = Create(stock: 2);
        BattleCombatant caster = battle.Combatants.Single(actor => actor.Id == CasterId);

        hud.Navigate(MenuInput.Left);
        hud.Navigate(MenuInput.Confirm);
        hud.SelectTarget(UnknownEnemyId, confirm: true);

        BattleInput input = Assert.Single(submitted);
        Assert.Equal(BattleInputKind.Action, input.Kind);
        Assert.Equal(BattleAbility.Magic, input.Ability);
        Assert.Equal(ScanId, input.ActionId);
        Assert.Equal(CasterId, input.ActorId);
        Assert.Equal(UnknownEnemyId, input.TargetId);
        Assert.False(input.DrawCast);
        Assert.Empty(input.MagicTargets);
        BattleAttackCommand queued = Assert.Single(battle.QueuedActions);
        Assert.Equal(ScanId, queued.ActionId);
        Assert.Equal(UnknownEnemyId, queued.TargetId);
        Assert.Empty(queued.MagicCasts);
        Assert.Equal(0, caster.Atb);
        Assert.True(caster.IsBusy);
        Assert.Null(hud.KnownScanTarget);
        Assert.False(hud.SelectingScanTargets);
    }

    [Fact]
    public void A_long_scan_list_keeps_known_enemies_above_every_unknown_enemy()
    {
        var (_, hud, _) = Create(stock: 1, knowsSecondEnemy: true, extraEnemies: 4);
        hud.Navigate(MenuInput.Left);
        hud.Navigate(MenuInput.Confirm);
        var rows = Draw(hud, new UiTheme()).TextDraws.Where(draw => draw.Text.Contains("enemy", StringComparison.Ordinal)).ToArray();

        Assert.Equal(6, rows.Length);
        Assert.Single(rows.Select(row => row.Bounds.X).Distinct());
        Assert.All(rows.Skip(2), row => Assert.True(row.Bounds.Y > rows[1].Bounds.Y));
        Assert.Equal("Known enemy", rows[0].Text);
        Assert.Equal("Known enemy 1", rows[1].Text);
        hud.Navigate(MenuInput.Down);
        Assert.Equal("extra1", hud.SelectedTarget?.Id);
        hud.Navigate(MenuInput.Down);
        Assert.Equal(UnknownEnemyId, hud.SelectedTarget?.Id);
    }

    [Fact]
    public void Unknown_species_is_muted_and_cannot_be_confirmed_when_no_casts_remain()
    {
        var (battle, hud, submitted) = Create(stock: 0, knowsSecondEnemy: true);
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.Navigate(MenuInput.Left);
        hud.Navigate(MenuInput.Confirm);

        UiTheme theme = new();
        BattleUiTests.TestCanvas canvas = Draw(hud, theme);
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "Unknown enemy" && draw.Color == theme.Muted);
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "?" && draw.Color == theme.Muted);
        Assert.Contains(canvas.TextDraws, draw => draw.Text == "Known enemy" && draw.Color == theme.Foreground);

        hud.SelectTarget(UnknownEnemyId, confirm: true);

        Assert.Equal(MenuSound.Error, sounds[^1]);
        Assert.True(hud.SelectingScanTargets);
        Assert.Null(hud.KnownScanTarget);
        Assert.Empty(submitted);
        Assert.Empty(battle.QueuedActions);
    }

    [Fact]
    public void Render_scan_command_and_targets_when_output_is_requested()
    {
        string? output = Environment.GetEnvironmentVariable("MEMORIA_FF8_TARGET_LIST_PREVIEW_OUTPUT");
        Assert.SkipUnless(!string.IsNullOrEmpty(output), "Select an output directory for battle HUD previews.");
        Directory.CreateDirectory(output!);
        var (_, hud, _) = Create(stock: 0, knowsSecondEnemy: true);
        hud.Navigate(MenuInput.Left);
        Render("scan-command");
        hud.Navigate(MenuInput.Confirm);
        Render("scan-command-targets");

        void Render(string file)
        {
            using SkiaSharp.SKBitmap bitmap = new(960, 672);
            using BattlePreviewCanvas canvas = new(bitmap, TestResources.GameDirectory);
            UiView view = hud.BuildView();
            view.Resize(bitmap.Width, bitmap.Height);
            view.Draw(canvas, new UiTheme());
            bitmap.SavePng(Path.Combine(output!, file + ".png"));
        }
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public void Scan_row_is_disabled_without_a_known_enemy_or_a_usable_cast(int stock, bool equippedMagic)
    {
        var (battle, hud, submitted) = Create(stock, equippedMagic: equippedMagic);
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        hud.Navigate(MenuInput.Left);

        Assert.True(hud.ShowingScanCommandPage);
        Assert.False(hud.ScanCommandAvailable);
        UiTheme theme = new();
        Assert.Contains(Draw(hud, theme).TextDraws, draw => draw.Text == "Scan" && draw.Color == theme.Muted);

        hud.Navigate(MenuInput.Confirm);

        Assert.Equal(MenuSound.Error, sounds[^1]);
        Assert.True(hud.ShowingScanCommandPage);
        Assert.False(hud.SelectingScanTargets);
        Assert.Empty(submitted);
        Assert.Empty(battle.QueuedActions);
    }

    private static (BattleSession Battle, BattleHudController Hud, List<BattleInput> Submitted) Create(int stock, bool knowsSecondEnemy = false, bool equippedMagic = true, int extraEnemies = 0)
    {
        NativeScannedModels history = new(NativeInputConfiguration.OriginalInitHash, [0, 0, 0, 0, 0]);
        BattleActionDefinition scan = BattleHudTestActions.WithNativeRecord(new(BattleAbility.Magic, ScanId, "Scan", BattleActionEffect.Scan, 0, false));
        BattleSession battle = new(new BattleDefinition
        {
            NativeScannedModels = knowsSecondEnemy ? history.Add(KnownModel) : history,
            NativeScanAlwaysShow = false,
            ActionDefinitions = [scan],
            Combatants =
            [
                new() { Id = CasterId, Name = "Caster", IsPlayer = true, InitialAtb = BattleSession.AtbMaximum, Abilities = equippedMagic ? [BattleAbility.Attack, BattleAbility.Magic] : [BattleAbility.Attack], MagicStocks = stock > 0 ? [new(ScanId, stock)] : [] },
                new() { Id = UnknownEnemyId, Name = "Unknown enemy", ModelId = 17 },
                new() { Id = KnownEnemyId, Name = "Known enemy", ModelId = KnownModel },
                .. Enumerable.Range(0, extraEnemies).Select(index => new BattleCombatantDefinition { Id = $"extra{index}", Name = index == 1 ? "Known enemy 1" : $"Unknown enemy {index}", ModelId = index == 1 ? KnownModel : 17 })
            ]
        }, BattleAtbMode.TurnBased);
        List<BattleInput> submitted = [];
        BattleHudController hud = new(battle, battle.QueueAttack, () => { }, () => { }, execute: Dispatch, readPresentationUi: BattleHudTestPresentation.Visible);
        return (battle, hud, submitted);

        void Dispatch(BattleInput input)
        {
            submitted.Add(input);
            GameWorld.ExecuteBattleCommand(battle, input);
        }
    }

    private static BattleUiTests.TestCanvas Draw(BattleHudController hud, UiTheme theme)
    {
        BattleUiTests.TestCanvas canvas = new();
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        view.Draw(canvas, theme);
        return canvas;
    }
}
