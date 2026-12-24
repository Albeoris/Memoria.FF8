using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Collection("Installed compatibility profile")]
public sealed class InstalledCombatFormulaTests
{
    [Theory]
    [InlineData("MEMORIA_FF8_REFLECT_PROFILE_ROOT", false)]
    [InlineData("MEMORIA_FF8_BARRIER_PROFILE_ROOT", true)]
    public void BattleAndFieldUseTheSameSelectedRules(string variable, bool enhanced)
    {
        string? root = Environment.GetEnvironmentVariable(variable);
        Assert.SkipUnless(root is not null && Directory.Exists(root), "Requires installed compatibility profiles with an offline release index.");
        string mods = Path.Combine(root, "Mods");
        string directory = TestResources.GameDirectory;
        using GameResourceHost host = new(directory, root, watch: false, resourceLanguage: "en", modLocations: new(mods, [], mods, mods), compatibilityCatalogDirectory: Path.Combine(root, "Official"));
        using GameAssets game = new(directory, resources: host.Resources);
        using BattleAssets battle = new(directory, host.Resources, host);
        NativeStatDefinitions stats = game.ReadNewGameCharacterVitals().Definitions;
        Assert.Equal(battle.FormulaRules?.Evasion, stats.EvasionRule);
        Assert.Equal(battle.FormulaRules?.Revival, stats.Revival);
        BattleNativeAction[] extended = battle.NativeActions.Where(action => action.Extension is not null).ToArray();
        if (!enhanced)
        {
            Assert.Null(battle.FormulaRules);
            Assert.Null(stats.RevivalItems);
            Assert.Empty(extended);
            return;
        }

        BattleFormulaRules rules = Assert.IsType<BattleFormulaRules>(battle.FormulaRules);
        Assert.True(rules.Evasion!.IgnoreTargetLuck);
        Assert.True(rules.Revival is { Items: true, Magic: true, GuardianItems: true });
        Assert.NotEmpty(stats.RevivalItems!);
        Assert.All(stats.RevivalItems!, item => Assert.Equal(25, item.Value));
        Assert.Contains(battle.NativeActions, action => action.KernelSection == 1 && action.AttackType == 5 && action.RawRecord[15] == 33);
        Assert.Equal([18, 19, 200], extended.Where(action => action.Command == 4).Select(action => (int)action.ActionId).ToArray());
        Assert.Equal([392, 393], extended.Where(action => action.Command == 8).Select(action => action.KernelIndex).ToArray());
        Assert.All(extended, action =>
        {
            Assert.True(action.UsesPhysicalDamageFormula);
            Assert.True(ExpandedBattleActionRules.SupportsContacts(action));
            if (action.Command == 4)
            {
                Assert.True(ExpandedBattleActionRules.SupportsPlayerAction(BattleAbility.Item, action));
            }
        });

        FormulaStats actor = new(100, 1120, 3, 32, 50, 20, 0, 10, 5, RawSpirit: 72);
        FormulaStats target = actor with { Hp = 200, MaxHp = 1000, Vitality = 85 };
        Assert.Equal(121, BattleExpression.Evaluate(extended[0].Extension!.Expression, new(actor, target, 10, 34)));
        Assert.Equal(1476, BattleExpression.Evaluate(rules.MissingHpHealing!, new(actor, target, Power: 96)));
        Assert.Equal(1250, rules.Cover!.Chance(actor, target));
        Assert.Equal(6700, BattleExpression.BasisPoints(rules.EnemyPoison!.ChancePercent, new(Target: target)));
        Assert.Equal(60, BattleExpression.Evaluate(rules.EnemyPoison.Damage, new(Target: target, Roll: 3)));
        Assert.Null(rules.PartyPoison);
    }
}
