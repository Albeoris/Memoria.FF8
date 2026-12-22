using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Vector3 = System.Numerics.Vector3;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7BattleHudTests
{
    [Theory]
    [InlineData(-3, "Full Cure")]
    [InlineData(-2, "Death")]
    public void NativeSpecialResultsDisplayTheirMeaning(int marker, string expected)
    {
        BattleUiTests.TestCanvas canvas = new();
        SceneCameraPlacement camera = new(Vector3.Zero, new(0, 0, 1000)) { FocalLength = 480 };
        Ff7Scene.DrawBattleDamagePopup(canvas, new(255, 255, 255), 1, new(0, 0, 960, 540), camera, new(0, 0, 1000), new(false, false, 0), 0, marker);
        Assert.NotEmpty(canvas.TextDraws);
        Assert.All(canvas.TextDraws, draw => Assert.Equal(expected, draw.Text));
    }

    [Fact]
    public void VictoryShowsFf7RewardsBeforeOpeningGuardianResults()
    {
        BattleHudLayout layout = new(new(0, 0, 960, 672));
        BattleUiTests.TestCanvas canvas = new();
        Ff7BattleReward reward = new(30, 100, 5, []);
        Ff7GuardianResultRow guardian = new(0, "Renamed", 17, true, 6, [12]);
        Ff7GuardianResultRow[] guardians = [guardian, .. Enumerable.Range(1, 8).Select(id => new Ff7GuardianResultRow(id, $"Guardian {id}", 10, false, null, []))];
        CrossoverGuestBattleRewardPreview guest = new(["Squall   +100 EXP"], 3, guardians);
        string[] party = [.. guest.CharacterRows, "Cloud   +100 EXP", "Barret   +100 EXP", "Cloud   Restore   +5 AP", "Barret   Fire   +5 AP", "Barret   Ice   +5 AP", "Potion   ×1"];
        Ff7BattleResultPages pages = new(reward, party, guest);

        Ff7Scene.DrawBattleRewards(canvas, new UiTheme(), layout, 1, pages.Reward);
        Assert.Equal(new[] { "100 EXP   30 Gil", "5 AP" }, canvas.Texts);
        Assert.False(pages.ShowingGuardians);
        Assert.Equal(party.Take(6), pages.PartyRows);
        Assert.True(pages.MoveNext());
        Assert.False(pages.ShowingGuardians);
        Assert.Equal("Potion   ×1", Assert.Single(pages.PartyRows));
        Assert.True(pages.MoveNext());
        Assert.True(pages.ShowingGuardians);

        BattleUiTests.TestCanvas guardianCanvas = new();
        Ff7Scene.DrawGuardianResults(guardianCanvas, new UiTheme(), layout, 1, pages.GuardianAbilityPoints, pages.GuardianRows, _ => "Boost");
        Assert.Equal(new[] { "Guardian Forces", "Received 3 AP!", "Renamed", "↑ Lv. 17", "Learned Boost", "6 AP" }, guardianCanvas.Texts.Take(6));
        Assert.DoesNotContain(guardianCanvas.Texts, value => value.Contains("EXP", StringComparison.Ordinal));
        Assert.Equal(Enumerable.Range(0, 8), guardianCanvas.Images.Select(image => image.Source.Id));
        Assert.True(guardianCanvas.Images[^1].Bounds.Bottom < layout.ResultRect(16, 184, 352, 26).Y);
        Assert.True(pages.MoveNext());
        Assert.Equal(8, Assert.Single(pages.GuardianRows).Id);
        Assert.False(pages.MoveNext());
        pages.MoveBack();
        Assert.Equal(8, pages.GuardianRows.Count());
        pages.MoveBack();
        Assert.False(pages.ShowingGuardians);
        Assert.Equal("Potion   ×1", Assert.Single(pages.PartyRows));
    }

    [Fact]
    public void GuardianResultsOpenForApOrGrowthButSkipEmptyRewards()
    {
        Ff7BattleReward reward = new(0, 1, 0, []);
        Assert.False(new Ff7BattleResultPages(reward, [], null).MoveNext());
        Assert.False(new Ff7BattleResultPages(reward, [], new([], 0, [])).MoveNext());

        Ff7BattleResultPages apOnly = new(reward, [], new([], 1, []));
        Assert.True(apOnly.MoveNext());
        Assert.Empty(apOnly.GuardianRows);
        Assert.False(apOnly.MoveNext());

        Ff7BattleResultPages levelOnly = new(reward, [], new([], 0, [new(0, "Quezacotl", 12, true, null, [])]));
        Assert.True(levelOnly.MoveNext());
        Assert.Equal(12, Assert.Single(levelOnly.GuardianRows).Level);
    }

    [Theory]
    [InlineData(320, 240)]
    [InlineData(960, 540)]
    public void DamageDisplaysOnlyTheValueAndRisesFromTheProjectedTarget(int width, int height)
    {
        BattleUiTests.TestCanvas canvas = new();
        UiColor white = new(255, 255, 255);
        Rectangle viewport = new(31, 23, width, height);
        SceneCameraPlacement camera = new(Vector3.Zero, new(0, 0, 1000)) { FocalLength = 480 };
        Vector3 anchor = new(125, 0, 1000);
        Ff7BattleDamageResult damage = new(false, false, 4);

        Ff7Scene.DrawBattleDamagePopup(canvas, white, 1, viewport, camera, anchor, damage, 0);
        var first = Assert.Single(canvas.TextDraws, draw => draw.Color == white);
        Assert.All(canvas.TextDraws, draw => Assert.Equal("4", draw.Text));
        Assert.Equal(viewport.Center.X + height / 4f, first.Bounds.X + first.Bounds.Width / 2, 3);
        Assert.Equal(viewport.Center.Y, first.Bounds.Bottom);

        canvas.TextDraws.Clear();
        Ff7Scene.DrawBattleDamagePopup(canvas, white, 1, viewport, camera, anchor, damage, 30);
        var later = Assert.Single(canvas.TextDraws, draw => draw.Color == white);
        Assert.Equal(first.Bounds.X, later.Bounds.X);
        Assert.True(later.Bounds.Y < first.Bounds.Y);
    }

    [Fact]
    public void RepeatedDamagePopupsStaggerAndKeepBothNumbersLegibleOnOneTarget()
    {
        BattleUiTests.TestCanvas canvas = new();
        UiColor white = new(255, 255, 255);
        SceneCameraPlacement camera = new(Vector3.Zero, new(0, 0, 1000)) { FocalLength = 480 };
        Rectangle viewport = new(0, 0, 960, 540);
        Vector3 anchor = new(0, 0, 1000);
        Ff7BattleDamagePopup first = new(new(0, 4, 0x2E, new(false, false, 150), 10), Staggered: true);
        Ff7BattleDamagePopup second = new(new(0, 4, 0x2E, new(false, false, 165), 10), Sequence: 1, Staggered: true);
        Assert.False(second.IsVisible(10));
        long simultaneous = 10 + Ff7BattleDamagePopup.StaggerUpdates;
        Assert.True(first.IsVisible(simultaneous));
        Assert.True(second.IsVisible(simultaneous));

        Ff7Scene.DrawBattleDamagePopup(canvas, white, 1, viewport, camera, anchor, first.Hit.Damage, first.AgeAt(simultaneous), verticalLane: first.VerticalLane());
        Ff7Scene.DrawBattleDamagePopup(canvas, white, 1, viewport, camera, anchor, second.Hit.Damage, second.AgeAt(simultaneous), verticalLane: second.VerticalLane());

        var firstDraw = Assert.Single(canvas.TextDraws, draw => draw.Color == white && draw.Text == "150");
        var secondDraw = Assert.Single(canvas.TextDraws, draw => draw.Color == white && draw.Text == "165");
        Assert.True(secondDraw.Bounds.Bottom <= firstDraw.Bounds.Y);
    }

    [Theory]
    [InlineData(Ff7BattleCommand.Magic, false, 8, "8 MP")]
    [InlineData(Ff7BattleCommand.EnemySkill, false, 8, "8 MP")]
    [InlineData(Ff7BattleCommand.Magic, false, 0, "")]
    [InlineData(Ff7BattleCommand.Magic, true, 8, "8")]
    [InlineData(Ff7BattleCommand.Item, false, 8, "8")]
    [InlineData(Ff7BattleCommand.Item, true, 8, "8")]
    [InlineData(Ff7BattleCommand.Attack, false, 0, "")]
    public void MagicCostAndStockUseSeparateValueText(Ff7BattleCommand command, bool guest, int cost, string expected)
    {
        Ff7BattleCommandOption option = new(command, 1, 0x10, true, true, cost);
        Assert.Equal(expected, Ff7Scene.BattleCommandValue(option, guest));
    }

    [Fact]
    public void LearnedSkillAndDoubleCommandsKeepTheirChoicePageWithOneEntry()
    {
        foreach (Ff7BattleCommand command in new[] { Ff7BattleCommand.EnemySkill, Ff7BattleCommand.Magic, Ff7BattleCommand.Summon, Ff7BattleCommand.Item })
        {
            Ff7BattleCommandOption option = new(command, 1, 0x10, true, true) { Category = "Command", DisplayName = "Action" };
            Ff7Scene.BattleMenuGroup page = Ff7Scene.HostBattleMenuGroup((command, option.Category), [option]);
            Assert.True(page.OpensSubmenu);
            Assert.Equal(option.Category, page.Name);
            Assert.Same(option, Assert.Single(page.Options));
        }
    }

    [Fact]
    public void GuestCommandsFollowEquippedOrderAndKeepEmptyListsAndDistinctDirectCommands()
    {
        Ff7BattleCommandOption[] options =
        [
            new(Ff7BattleCommand.Attack, 0, 0x10, true, true),
            new(Ff7BattleCommand.Magic, 1, 0x10, true, true, 6) { Category = "Magic" },
            new(Ff7BattleCommand.Magic, 0x1902, 0x01, true, false) { Category = "Treatment" },
            new(Ff7BattleCommand.Magic, 0x2207, 0x10, true, true) { Category = "LV Up" },
            new(Ff7BattleCommand.Item, 1, 0x01, true, false, 5)
        ];
        BattleNativeCommandBinding[] equipped = [new(1, "Attack", 0, 0), new(6, "Draw", 0, 0), new(34, "LV Up", 0, 0), new(2, "Magic", 0, 0), new(3, "GF", 0, 0), new(25, "Treatment", 0, 0)];

        Ff7Scene.BattleMenuGroup[] groups = Ff7Scene.ReadGuestBattleMenuGroups(options, equipped, hasOriginItems: true);

        Assert.Equal(new[] { "Attack", "Draw", "LV Up", "Magic", "GF", "Treatment" }, groups.Select(group => group.Name));
        Assert.Equal(new[] { false, true, false, true, true, false }, groups.Select(group => group.OpensSubmenu));
        Assert.Empty(groups[1].Options);
        Assert.Empty(groups[4].Options);
        Assert.Equal((ushort)0x2207, Assert.Single(groups[2].Options).Argument);
        Assert.Equal((ushort)0x1902, Assert.Single(groups[5].Options).Argument);
        Assert.DoesNotContain(groups, group => group.Category.Command == Ff7BattleCommand.Item);
    }

    [Fact]
    public void UnsupportedNativeCommandUsesItsNameInTheRootMenu()
    {
        const string category = "Command";
        Ff7BattleCommandOption option = new((Ff7BattleCommand)0x1E, 0, 0, true, false) { DisplayName = "Command name", Category = category, UnsupportedReason = "Unavailable" };

        Ff7Scene.BattleMenuGroup group = Ff7Scene.HostBattleMenuGroup((option.Command, category), [option]);

        Assert.Equal(option.DisplayName, group.Name);
        Assert.False(group.OpensSubmenu);
        Assert.Same(option, Assert.Single(group.Options));
    }

    [Fact]
    public void ControlledEnemyWithOneListedAttackStillOpensItsAttackList()
    {
        Ff7BattleCommandOption command = new(Ff7BattleCommand.ControlledEnemy, 7, 1, true, false) { Category = "Enemy name", DisplayName = "Enemy attack" };
        Ff7Scene.BattleMenuGroup page = Ff7Scene.HostBattleMenuGroup((command.Command, command.Category), [command]);
        Assert.True(page.OpensSubmenu);
        Assert.Equal(command.Category, page.Name);
        Assert.Equal(command.DisplayName, Assert.Single(page.Options).DisplayName);
    }

    [Fact]
    public void CoinArtworkKeepsTheChoiceHitTargetsAndTheGameOverTilesCoverBothRows()
    {
        BattleUiTests.TestCanvas plain = new();
        BattleUiTests.TestCanvas modded = new();
        BattleHudLayout layout = new(new(0, 0, 960, 672));
        Ff7Scene.BattleChoiceRow[] choices = [new("Decrease"), new("Spend", "100"), new("Increase")];
        List<UiRect> original = [];
        List<UiRect> selected = [];
        UiImageSource image = new(UiImageKind.HostArtwork, 3);
        Ff7Scene.DrawBattleChoices(plain, new VectorUiTheme(), layout, 1, "Coin", choices, 1, onRow: (_, bounds) => original.Add(bounds));
        Ff7Scene.DrawBattleChoices(modded, new VectorUiTheme(), layout, 1, "Coin", choices, 1, onRow: (_, bounds) => selected.Add(bounds), background: image);
        Assert.Equal(original, selected);
        Assert.Single(modded.Images, draw => draw.Source == image);
        Assert.Equal(plain.Texts, modded.Texts);
        UiRect area = new(10, 20, 1152, 1024);
        Assert.Equal(new UiRect(10, 20, 512, 512), Ff7Scene.GameOverTile(area, 0));
        Assert.Equal(new UiRect(1034, 532, 128, 512), Ff7Scene.GameOverTile(area, 5));
    }

    [Fact]
    public void EmptyGuestActionPageExplainsWhyItHasNoSelectableRows()
    {
        BattleUiTests.TestCanvas canvas = new();
        BattleHudLayout layout = new(new(0, 0, 960, 672));

        Ff7Scene.DrawBattleChoices(canvas, new VectorUiTheme(), layout, 1, "GF", [], 0, onRow: (_, _) => Assert.Fail("An empty page cannot select a row."), guestPages: true);

        Assert.Contains("No choices available", canvas.Texts);
        Assert.Empty(canvas.Pointers);
    }

    [Fact]
    public void GuestActionPagesKeepFourRowsAndPointToTheActualChoice()
    {
        Ff7Scene.BattleChoiceRow[] choices = Enumerable.Range(0, 10).Select(index => new Ff7Scene.BattleChoiceRow($"Choice {index}")).ToArray();
        int selected = Ff7Scene.MoveGuestBattlePageChoice(3, choices.Length, 0, 1);
        Assert.Equal(0, selected);
        selected = Ff7Scene.MoveGuestBattlePageChoice(selected, choices.Length, 1, 0);
        Assert.Equal(4, selected);
        selected = Ff7Scene.MoveGuestBattlePageChoice(selected, choices.Length, 0, 1);
        Assert.Equal(5, selected);
        selected = Ff7Scene.MoveGuestBattlePageChoice(selected, choices.Length, 1, 0);
        Assert.Equal(9, selected);
        Assert.Equal(1, Ff7Scene.MoveGuestBattlePageChoice(selected, choices.Length, 1, 0));
        BattleUiTests.TestCanvas canvas = new();
        List<(int Index, UiRect Bounds)> visible = [];
        List<(int Direction, UiRect Bounds)> pages = [];

        Ff7Scene.DrawBattleChoices(canvas, new VectorUiTheme(), new BattleHudLayout(new(0, 0, 960, 672)), 1, "MAGIC", choices, selected, onRow: (index, bounds) => visible.Add((index, bounds)), guestPages: true, onPage: (direction, bounds) => pages.Add((direction, bounds)));

        Assert.Equal(new[] { 8, 9 }, visible.Select(row => row.Index));
        Assert.Contains("Choice 9", canvas.Texts);
        Assert.DoesNotContain("Choice 7", canvas.Texts);
        Assert.Contains("3/3", canvas.Texts);
        Assert.Equal(new[] { -1, 1 }, pages.Select(page => page.Direction));
        Assert.All(pages, page => Assert.True(page.Bounds.Y >= visible.Max(row => row.Bounds.Bottom)));
    }

    [Theory]
    [InlineData("GF", 20, "20 HP")]
    [InlineData("GF", 0, "0 HP")]
    [InlineData("Magic", int.MaxValue, "∞")]
    [InlineData("Treatment", 1, "")]
    public void GuestActionValuesUseTheSourceResource(string category, int stock, string expected)
    {
        Ff7BattleCommandOption option = new(Ff7BattleCommand.Magic, 1, 0x10, true, true, stock) { Category = category };
        Assert.Equal(expected, Ff7Scene.BattleCommandValue(option, guest: true));
    }

    [Fact]
    public void GuestMagicDisplaysFiniteAndUnlimitedUses()
    {
        Ff7BattleCommandOption option = new(Ff7BattleCommand.Magic, 1, 0x10, true, true, 2) { Category = "Magic", MagicStockCapacity = 3 };
        Assert.Equal("2/3", Ff7Scene.BattleCommandValue(option, guest: true));
        Assert.Equal("∞", Ff7Scene.BattleCommandValue(option with { Cost = int.MaxValue, MagicStockCapacity = null }, guest: true));
    }

    [Fact]
    public void NativeFf7StatusMasksProjectSemanticLabelsAndGaugeState()
    {
        const uint native = 0x100 | 0x200 | 0x400 | Ff7NativeBattleActionResolver.Poison;
        Assert.Equal(["Poison", "Haste", "Slow", "Stop"], Ff7Scene.Ff7StatusBadges(native).Select(badge => badge.Name));
        Assert.Equal(BattleHudElement.AtbVisualStatus.Haste | BattleHudElement.AtbVisualStatus.Slow | BattleHudElement.AtbVisualStatus.Stop, Ff7Scene.Ff7AtbStatus(native));
        Assert.Equal(BattleHudElement.AtbVisualStatus.None, Ff7Scene.Ff7AtbStatus(Ff7NativeBattleActionResolver.Death | Ff7NativeBattleActionResolver.Sleep));
    }

    [Fact]
    public void ResultPagerExposesLastPartialPageAndCanReviewPriorPages()
    {
        BattleResultPager pager = new(2);
        string[] rows = ["Cloud", "Fire", "Potion"];
        Assert.Equal(["Cloud", "Fire"], pager.Rows(rows));
        Assert.True(pager.MoveNext(rows.Length));
        Assert.Equal(["Potion"], pager.Rows(rows));
        Assert.False(pager.MoveNext(rows.Length));
        pager.MoveBack();
        Assert.Equal(["Cloud", "Fire"], pager.Rows(rows));
    }

    [Fact]
    public void MpAppearsBelowHpOnlyWhenSupplied()
    {
        BattleHudLayout layout = new(new(0, 0, 960, 672));
        BattleUiTests.TestCanvas canvas = new();
        UiColor white = new(255, 255, 255);
        layout.DrawVitals(canvas, "Cloud", 123, 300, 528, 1, white, white, 0, 48);
        layout.DrawVitals(canvas, "Squall", 234, 400, 566, 1, white, white);

        var hp = Assert.Single(canvas.TextDraws, draw => draw.Text == "123");
        var mp = Assert.Single(canvas.TextDraws, draw => draw.Text.StartsWith("MP ", StringComparison.Ordinal));
        Assert.Equal("MP 0/48", mp.Text);
        Assert.Equal(new UiColor(120, 227, 255), mp.Color);
        Assert.True(mp.Bounds.Y > hp.Bounds.Y);
        Assert.True(mp.Bounds.Height < hp.Bounds.Height);
        Assert.Equal(566f, mp.Bounds.Bottom);
    }
}
