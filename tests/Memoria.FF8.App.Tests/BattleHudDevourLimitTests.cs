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
        NativeBattleAiDefinition enemyAi = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleSession session = new(new BattleDefinition
        {
            DevourRules = rules,
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeCommandSequences = NativeBattleCommandSequenceFixture.Values,
            NativeRetainedMemory = NativeBattleRetainedMemory.FromColdProcess(),
            NativeActions = assets.NativeActions.ToArray(),
            LimitProgress = new(new string('A', 64), learned ? (ushort)1 : (ushort)0, 0, 0, 0, [0, 0, 0, 0, 0, 0, 0, 0]),
            NativeLimitsDisabled = false,
            Combatants =
            [
                new() { Id = "quistis", Name = "Quistis", IsPlayer = true, ModelId = 3, InitialAtb = BattleSession.AtbMaximum, NativeLimit = assets.ReadNativeLimitDefinition(3) },
                new() { Id = "enemy", Name = "Enemy", NativeAi = enemyAi, NativeSpecial = new(4, 4, [1, 1, 1], 10) }
            ]
        }, BattleAtbMode.TurnBased);
        session = BattleSession.Restore(session.Capture() with { NativeLimits = [new("quistis", 4)] });
        BattleHudController hud = new(session, session.QueueAttack, () => { }, () => { },
            execute: input => session.QueueAction(input.ActorId!, input.TargetId!, input.Ability, input.ActionId), readPresentationUi: BattleHudTestPresentation.Visible);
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
}
