namespace Memoria.FF8.Runtime.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class BattleFormulaTests
{
    [Theory]
    [InlineData("actor.hp / 0")]
    [InlineData("actor.hp / target.hp")]
    [InlineData("target.hp; other()")]
    [InlineData("roll + unknown")]
    [InlineData("floor(5")]
    [InlineData("0 / (1 - 1)")]
    [InlineData("max(1, amount)")]
    [InlineData("sqrt((1 + 1)) + 9999999")]
    public void InvalidOrOutOfContextExpressionsFailAdmission(string expression)
    {
        Assert.Throws<InvalidDataException>(() => new BattleDamageExtension("author.sample", BattleExtensionKind.Physical, expression).Validate());
    }

    [Fact]
    public void RandomInputIsExplicitAndReadsOneSample()
    {
        Assert.False(BattleExpression.UsesRoll("target.maxHp / 2"));
        Assert.True(BattleExpression.UsesRoll("roll + roll"));
        Assert.Equal(484, BattleExpression.Evaluate("roll + roll", new(Roll: 242)));
        Assert.Throws<InvalidDataException>(() => new BattleFormulaRules { MissingHpHealing = "roll" }.Validate());
        Assert.Throws<InvalidDataException>(() => new BattleCoverRule("amount", "roll").Validate());
        Assert.Throws<InvalidDataException>(() => BattleExpression.Validate(new string('-', 65) + "1", FormulaInput.Power));
    }

    [Fact]
    public void GrowthUsesCharacterCoefficientsAndFinalSpeedAndLuck()
    {
        BattleEvasionRule rule = new("base + floor(sqrt(level / scaling)) + floor((speed * 6 + luck * 4 + 50) / 100)");
        rule.Validate();
        Assert.Equal(13, rule.Project(50, 20, 45, 0x25));
        Assert.Equal(15, rule.Project(50, 20, 45, 0x05));
    }

    [Theory]
    [InlineData(1000, 1125)]
    [InlineData(700, 1275)]
    [InlineData(250, 1500)]
    [InlineData(100, 1500)]
    public void CoverScalesBetweenFullAndLowHp(int current, int basisPoints)
    {
        BattleCoverRule rule = new("10 + actor.vit / 20 * (0.25 + 0.75 * min(1, (1 - target.hp / target.maxHp) * 4 / 3))", "amount * 90 / 100");
        rule.Validate();
        FormulaStats protector = new(100, 100, 10, 4, 100, 4, 4, 4, 4);
        Assert.Equal(basisPoints, rule.Chance(protector, protector with { MaxHp = 1000, Hp = current }));
    }

    [Fact]
    public void ExactChanceBoundaryRetainsTheLastSuccessfulByte()
    {
        BattleCoverRule rule = new("10 + actor.vit / 20 * (0.25 + 0.75 * min(1, (1 - target.hp / target.maxHp) * 4 / 3))", "amount");
        FormulaStats protector = new(100, 100, 10, 4, 87, 4, 4, 4, 4);
        int chance = rule.Chance(protector, protector with { MaxHp = 1500, Hp = 875 });
        Assert.Equal(1290, chance);
        Assert.True(33 * 10_000 < chance * 256);
        Assert.Equal(1289, BattleExpression.BasisPoints("12.899", default));
    }

    [Theory]
    [InlineData(1000, 33, false, 330)]
    [InlineData(999, 25, true, 498)]
    [InlineData(1000, 75, true, 1000)]
    [InlineData(1000, 0, false, 125)]
    [InlineData(999, 0, true, 249)]
    [InlineData(3, 5, false, 1)]
    public void RevivalUsesIntegerPercentBeforeItemBonuses(int maxHp, byte percent, bool doubled, int expected)
    {
        Assert.Equal(expected, RevivalParameters.Restore(maxHp, percent, 8, doubled));
    }
}
