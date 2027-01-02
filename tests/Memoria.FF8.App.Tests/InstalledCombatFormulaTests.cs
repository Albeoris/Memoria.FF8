using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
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
        Assert.Equal(stats, game.SelectStatPolicies(stats));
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
        Assert.Equal([18, 19, 200], extended.Where(action => action.Command == 13).Select(action => (int)action.ActionId).ToArray());
        Assert.All(extended, action =>
        {
            Assert.True(action.UsesPhysicalDamageFormula);
            Assert.True(ExpandedBattleActionRules.SupportsContacts(action));
            Assert.Equal(action.Command is 4 or 8 or 236, NativeBattleExpandedAi.SupportsAction(action));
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

        LiveMenuCatalog menu = LiveMenuCatalog.ReadInstalled(game);
        int guardianItem = Enumerable.Range(1, 197).First(id => menu.FieldItem(id)?.Type == 4);
        NativeEconomy economy = game.ReadNewGameEconomy().AddItem(7, 1, out _).AddItem(guardianItem, 1, out _);
        NativeCharacterVitals vitals = game.ReadNewGameCharacterVitals().AcquireGuardianForce(0).WithSavedHitPoints(0, 0);
        vitals.Records[0] = vitals.Records[0] with { Status = 1 };
        int maximum = stats.CharacterMaximum(vitals.Records[0]);
        var phoenix = menu.FieldItem(7)!.Use(vitals, economy, 7, 0);
        Assert.True(phoenix.Changed);
        Assert.Equal(maximum * 25 / 100, phoenix.Vitals.Records[0].HitPoints.Minimum);

        vitals.GuardianForces[0] = vitals.GuardianForces[0] with { HitPoints = 0 };
        var guardian = menu.FieldItem(guardianItem)!.Use(vitals, economy, guardianItem, 16);
        Assert.True(guardian.Changed);
        Assert.Equal(stats.GuardianForceMaximum(0, vitals.GuardianForces[0]) * 75 / 100, guardian.Vitals.GuardianForces[0].HitPoints);

        vitals = phoenix.Vitals.ChangeMagicStock(0, 24, 10, MagicOperationReason.ScriptReward, out _).WithSavedHitPoints(1, 0);
        vitals.Records[1] = vitals.Records[1] with { Status = 1 };
        BattleNativePlayerStatRules caster = battle.ReadPlayerNativeStatRules(vitals, 0);
        NativeCharacterVitals revived = vitals.CastFieldMagic(0, 24, 1, caster, out bool used);
        Assert.True(used);
        Assert.Equal(stats.CharacterMaximum(vitals.Records[1]) * 33 / 100, revived.Records[1].HitPoints.Minimum);
    }
}
