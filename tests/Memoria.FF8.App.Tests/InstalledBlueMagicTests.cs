using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledBlueMagicTests
{
    [Theory]
    [InlineData(127, 1, 17, 29)]
    [InlineData(137, 11, 46, 96)]
    public void LearningConsumesTheInstalledStackAndSelectsTheConfiguredSpellRow(byte itemId, byte spell, int enemyModel, byte levelTwoPower)
    {
        string? mods = Environment.GetEnvironmentVariable("MEMORIA_FF8_PRELOAD_MODS_DIRECTORY");
        Assert.SkipUnless(mods is not null && Directory.Exists(mods) && Directory.Exists(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(mods))!, "Official")), "Requires an installed compatibility fixture with an offline release index.");
        string root = Path.GetDirectoryName(Path.GetFullPath(mods!))!;
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, root, watch: false, resourceLanguage: "en", modLocations: new(mods!, [], mods!, mods!), compatibilityCatalogDirectory: Path.Combine(root, "Official"));
        using GameAssets game = new(directory, resources: host.Resources);
        using BattleAssets assets = new(directory, host.Resources, host);
        NativeDevourRules? rules = game.ReadNativeDevourRules();
        Assert.SkipUnless(rules is not null, "Requires the authenticated Devour rules.");
        byte cost = rules.BlueMagicLearningCosts[itemId];
        bool selectable = cost == 10;
        Assert.Equal(selectable ? 10 : 3, cost);
        Assert.Equal(1, rules.BlueMagicLearningCosts[141]);

        LiveMenuCatalog catalog = LiveMenuCatalog.ReadInstalled(game);
        NativeFieldItem item = catalog.FieldItem(itemId)!;
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals().WithMemberFlags(3, true);
        NativeLimitProgress progress = game.ReadNewGameLimitProgress() with { BlueMagicFlags = 0 };
        NativeEconomy economy = game.ReadNewGameEconomy().DeepCopy();
        economy.Items[0] = new(itemId, (byte)(cost - 1));
        Assert.Throws<InvalidOperationException>(() => item.LearnBlueMagic(vitals, economy, progress, itemId, 3, cost, 0));
        Assert.Equal(cost - 1, economy.Items[0].Count);
        economy.Items[0] = new(itemId, (byte)(cost + 2));
        var learned = item.LearnBlueMagic(vitals, economy, progress, itemId, 3, cost, 0);
        Assert.True(learned.Changed);
        Assert.Equal(1 << spell, learned.Progress.BlueMagicFlags);
        Assert.Equal(new NativeItemStock(itemId, 2), learned.Economy.Items[0]);

        NativeBattleAiDefinition enemyAi = new([[0], [0], [0], [0], [0]], Enumerable.Repeat(new NativeBattleAiAbility(0, 0, 0), 48).ToArray(), 0, []);
        BattleSession session = new(new BattleDefinition
        {
            DevourRules = rules,
            NativeItemInventory = learned.Economy.Items.ToArray(),
            NativeItemNames = Enumerable.Range(0, 256).Select(id => catalog.ItemName(id)).ToArray(),
            NativeCommandNames = assets.ReadNativeCommandNames(),
            NativeCommandSequences = game.ReadNativeBattleCommandSequences(),
            NativeRetainedMemory = game.ReadColdProcessNativeBattleMemory(),
            NativeActions = assets.NativeActions.ToArray(),
            LimitProgress = learned.Progress,
            NativeLimitsDisabled = false,
            Combatants =
            [
                new() { Id = "party", Name = "Party", IsPlayer = true, ModelId = 3, InitialAtb = BattleSession.AtbMaximum, NativeLimit = assets.ReadNativeLimitDefinition(3) },
                new() { Id = "enemy", Name = "Enemy", ModelId = enemyModel, NativeAi = enemyAi, NativeSpecial = new(4, 4, [1, 1, 1], 10) }
            ]
        }, BattleAtbMode.TurnBased);
        session = BattleSession.Restore(session.Capture() with { NativeLimits = [new("party", 4)] });
        IReadOnlyList<BattleActionDefinition> branches = session.GetNativeLimitBranches("party");
        Assert.All(branches, branch => Assert.True(branch.Available));
        Assert.Equal(-1, branches[selectable ? 0 : 1].Id);
        BattleNativeAction action = Assert.Single(session.GetNativePlayerActionChoices("party", true, limitLevel: 3)).NativeAction!;
        Assert.Equal(spell, action.ActionId);
        BattleLimitLevelChoice? choice = session.GetLimitLevelChoice("party", action, 3);
        if (selectable)
        {
            Assert.Equal(22, rules.Teaching!.Spells.Count);
            Assert.Equal(spell, rules.Teaching.Spells[enemyModel]);
            Assert.Equal(16, rules.Levels!.Items.Count);
            Assert.Equal(itemId, choice!.Item);
            Assert.Equal(catalog.ItemName(itemId), choice.ItemName);
            Assert.Equal(2, choice.Level);
            Assert.Equal(levelTwoPower, action.Power);
            Assert.Equal((byte)3, action.CrisisLevel);
            Assert.Equal((byte)1, Assert.Single(session.GetNativePlayerActionChoices("party", true)).NativeAction!.CrisisLevel);
        }
        else
        {
            Assert.Null(rules.Teaching);
            Assert.Null(rules.Levels);
            Assert.Null(choice);
            Assert.Equal((byte)4, action.CrisisLevel);
        }

        string target = (action.TargetFlags!.Value & 0x40) == 0 ? "party" : "enemy";
        session.QueueAction(new BattleInput(BattleInputKind.Action, ActorId: "party", TargetId: target, Ability: BattleAbility.LimitBreak, ActionId: 15 << 16 | spell) { LimitLevel = choice?.Level });
        BattleSession restored = BattleSession.Restore(session.Capture());
        BattleNativeAction queued = Assert.Single(restored.QueuedActions, queued => queued.ActorId == "party").NativeAction!;
        Assert.Equal(action.SupplementalKernelIndex, queued.SupplementalKernelIndex);
        Assert.Equal(action.Power, queued.Power);
        Assert.Equal(action.Statuses0, queued.Statuses0);
        Assert.Equal(action.Statuses1, queued.Statuses1);
        Assert.Equal(2, restored.Items.Single(stock => stock.Id == itemId).Count);
    }
}
