using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleHudDevourLimitTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DevourAndBlueMagicRetainOneOwnedLimitSelection(bool learned)
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleNativeAction devour = assets.NativeActions.Single(action => action.Command == 7);
        NativeDevourRules rules = new(new(65, 5, 35, 5, 2, 90), ImmutableSortedDictionary<int, NativeDevourEnemyRule>.Empty, ImmutableSortedDictionary<int, byte>.Empty, null);
        BattleSession session = Create(assets, rules, learned ? (ushort)1 : (ushort)0);
        BattleHudController hud = CreateHud(session);
        NativeBattleRandomState random = session.Capture().Random!;

        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal([assets.ReadNativeCommand(7).Name, assets.ReadNativeCommand(15).Name], hud.ActionChoices.Select(choice => choice.Name).ToArray());
        Assert.Equal(learned, hud.ActionChoices[1].Available);
        if (learned)
        {
            hud.Navigate(MenuInput.Down);
            hud.Navigate(MenuInput.Confirm);
            Assert.Equal(15, Assert.Single(hud.ActionChoices).NativeAction!.Command);
            hud.Navigate(MenuInput.Cancel);
            hud.Navigate(MenuInput.Up);
        }
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.SelectingTarget);
        hud.Navigate(MenuInput.Cancel);
        Assert.False(hud.SelectingTarget);
        hud.Navigate(MenuInput.Confirm);
        hud.Navigate(MenuInput.Confirm);

        BattleAttackCommand queued = Assert.Single(session.QueuedActions, action => action.ActorId == "quistis");
        Assert.Equal(BattleAbility.LimitBreak, queued.Ability);
        Assert.Equal(7 << 16 | devour.ActionId, queued.ActionId);
        Assert.Equal((byte)4, queued.DevourCrisisLevel);
        Assert.Equal(random, session.Capture().Random);
        BattleSession restored = BattleSession.Restore(session.Capture());
        Assert.Equal((byte)4, Assert.Single(restored.QueuedActions, action => action.ActorId == "quistis").DevourCrisisLevel);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(3, 0)]
    public void LearnedStateSelectsTheFirstAvailableBranch(int learned, int selected)
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleSession session = Create(assets, Rules(), (ushort)learned);
        BattleHudController hud = CreateHud(session);
        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(selected, hud.ChoiceIndex);
        Assert.Equal(learned != 0, hud.ActionChoices[0].Available);
        Assert.Equal(7, hud.ActionChoices[1].NativeAction!.Command);
    }

    [Fact]
    public void SpellCursorPreservesRequestedLevelAndClampsOnlyTheSelectedAmmoCount()
    {
        using BattleAssets assets = new(TestResources.GameDirectory);
        BattleSession session = Create(assets, Rules(), 3);
        BattleHudController hud = CreateHud(session);
        hud.SetNativeCommandButtons(0x2000);
        hud.Navigate(MenuInput.Confirm);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(0, hud.SelectedLimitLevel!.Level);
        hud.Navigate(MenuInput.PageRight);
        hud.Navigate(MenuInput.PageRight);
        hud.Navigate(MenuInput.PageRight);
        Assert.Equal(3, hud.SelectedLimitLevel!.Level);
        Assert.Equal("Item109 ×0", hud.ChoiceValue(hud.ActionChoices[0]));
        Assert.Equal("Item127 ×1", hud.ChoiceValue(hud.ActionChoices[1]));
        hud.Navigate(MenuInput.Down);
        Assert.Equal(1, hud.SelectedLimitLevel!.Level);
        Assert.Equal((byte)2, hud.SelectedAction!.NativeAction!.CrisisLevel);
        Assert.Equal("Item109 ×3", hud.ChoiceValue(hud.ActionChoices[0]));
        Assert.Equal("Item127 ×0", hud.ChoiceValue(hud.ActionChoices[1]));
        hud.Navigate(MenuInput.Up);
        Assert.Equal(3, hud.SelectedLimitLevel!.Level);
        hud.Navigate(MenuInput.Cancel);
        hud.Navigate(MenuInput.Confirm);
        Assert.Equal(0, hud.SelectedLimitLevel!.Level);
        hud.Navigate(MenuInput.PageRight);
        hud.Navigate(MenuInput.PageRight);
        hud.Navigate(MenuInput.PageLeft);
        Assert.Equal(1, hud.SelectedLimitLevel!.Level);
        hud.Navigate(MenuInput.Confirm);
        hud.Navigate(MenuInput.Confirm);
        BattleAttackCommand queued = Assert.Single(session.QueuedActions, action => action.ActorId == "quistis");
        Assert.Equal((byte)2, queued.NativeAction!.CrisisLevel);
        Assert.Equal(3, session.Items.Single(item => item.Id == 109).Count);
        Assert.Equal((byte)2, Assert.Single(BattleSession.Restore(session.Capture()).QueuedActions, action => action.ActorId == "quistis").NativeAction!.CrisisLevel);
    }

    [Fact]
    public void LevelPulseUsesBothColorsAndReturnsToTheStart()
    {
        NativeLimitLevelColor colors = new(0xFF0000, 0x00FFFF);
        Assert.Equal(new UiColor(255, 0, 0), BattleHudElement.LevelColor(colors, 0));
        Assert.Equal(new UiColor(0, 255, 255), BattleHudElement.LevelColor(colors, 0.3));
        Assert.Equal(new UiColor(255, 0, 0), BattleHudElement.LevelColor(colors, 0.6));
    }

    private static NativeDevourRules Rules()
    {
        return new(null, ImmutableSortedDictionary<int, NativeDevourEnemyRule>.Empty, ImmutableSortedDictionary<int, byte>.Empty, null)
        {
            LimitMenu = new(3, [new(15, "learned"), new(7)]),
            Levels = new(3, 3, ImmutableSortedDictionary<int, byte>.Empty.Add(0, 109).Add(1, 127), ImmutableSortedDictionary<int, NativeLimitLevelColor>.Empty, "Level {n}")
        };
    }

    private static BattleHudController CreateHud(BattleSession session)
    {
        return new(session, session.QueueAttack, () => { }, () => { }, execute: session.QueueAction, readPresentationUi: BattleHudTestPresentation.Visible);
    }

    private static BattleSession Create(BattleAssets assets, NativeDevourRules rules, ushort spells)
    {
        NativeBattleAiDefinition enemyAi = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleSession session = new(new BattleDefinition
        {
            DevourRules = rules,
            NativeItemNames = Enumerable.Range(0, 256).Select(id => (string?)$"Item{id}").ToArray(),
            Items = [new(109, 3), new(127, 1)],
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeActions = assets.NativeActions.ToArray(),
            LimitProgress = new(new string('A', 64), spells, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]),
            NativeLimitsDisabled = false,
            Combatants =
            [
                new() { Id = "quistis", Name = "Quistis", IsPlayer = true, ModelId = 3, InitialAtb = BattleSession.AtbMaximum, NativeLimit = assets.ReadNativeLimitDefinition(3) },
                new() { Id = "enemy", Name = "Enemy", NativeAi = enemyAi, NativeSpecial = new(4, 4, [1, 1, 1], 10) }
            ]
        }, BattleAtbMode.TurnBased);
        session = BattleSession.Restore(session.Capture() with { NativeLimits = [new("quistis", 4)] });
        return session;
    }
}
