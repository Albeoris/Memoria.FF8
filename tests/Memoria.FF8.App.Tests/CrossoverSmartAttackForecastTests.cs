using System.Diagnostics;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed class CrossoverSmartAttackForecastTests
{
    [Theory]
    [InlineData(Ff7BattleDamageAffinity.Absorb)]
    [InlineData(Ff7BattleDamageAffinity.Nullify)]
    public void SelectorRejectsHigherPowerSpellWhenHostAffinityMakesItUseless(Ff7BattleDamageAffinity affinity)
    {
        Ff7BattleGuestPhysicalHit strong = Spell(90);
        Ff7BattleGuestPhysicalHit useful = Spell(36);
        BattleDamageForecast rejected = Forecast(strong, Context(strong) with { Attack = strong.Attack with { Affinity = affinity } });
        BattleDamageForecast usefulForecast = Forecast(useful, Context(useful));
        BattleSmartAttackPreview physical = PhysicalPreview(1);

        Assert.True(Forecast(strong, Context(strong)).ExpectedDamage > usefulForecast.ExpectedDamage);
        Assert.True(rejected.ExpectedDamage <= 0);
        if (affinity == Ff7BattleDamageAffinity.Absorb)
        {
            Assert.True(rejected.ExpectedDamage < 0);
        }
        Assert.Equal(0, rejected.KillProbability);
        BattleSmartAttackPreview selected = BattleSmartAttackSelector.Select(physical, [Candidate(1, 90, rejected), Candidate(2, 36, usefulForecast)]);
        Assert.Equal(BattleAbility.Magic, selected.Ability);
        Assert.Equal(2, selected.ActionId);
        Assert.Equal(usefulForecast.ExpectedDamage, selected.ExpectedDamage);
        Assert.Equal(physical, BattleSmartAttackSelector.Select(physical, [Candidate(1, 90, rejected)]));
    }

    [Fact]
    public void DefenseAndMagicBarrierCanChangeTheSharedSelectorsChoice()
    {
        Ff7BattleGuestPhysicalHit hit = Spell(36);
        Ff7BattleGuestContactContext context = Context(hit);
        BattleDamageForecast normal = Forecast(hit, context);
        BattleDamageForecast defended = Forecast(hit, context with { Target = context.Target with { MagicDefense = 400 } });
        BattleDamageForecast barrier = Forecast(hit, context with { TargetVitals = context.TargetVitals with { Statuses = 0x20000 } });

        Assert.InRange(defended.ExpectedDamage, 0, normal.ExpectedDamage - 1);
        Assert.InRange(barrier.ExpectedDamage, 0, normal.ExpectedDamage - 1);
        BattleSmartAttackPreview physical = PhysicalPreview((normal.ExpectedDamage + barrier.ExpectedDamage) / 2);
        Assert.Equal(BattleAbility.Magic, BattleSmartAttackSelector.Select(physical, [Candidate(1, 36, normal)]).Ability);
        Assert.Equal(physical, BattleSmartAttackSelector.Select(physical, [Candidate(1, 36, barrier)]));
    }

    [Theory]
    [InlineData(0x4000u)]
    [InlineData(0x01000000u)]
    public void HostInvulnerabilityStatusesPreventFalseDamageAndKills(uint statuses)
    {
        Ff7BattleGuestPhysicalHit hit = Spell(90);
        Ff7BattleGuestContactContext context = Context(hit) with { TargetVitals = new(1, 10000, 0, 0, statuses) };

        Assert.True(Forecast(hit, context with { TargetVitals = context.TargetVitals with { Statuses = 0 } }).KillProbability > 0.9);
        BattleDamageForecast forecast = Forecast(hit, context);
        Assert.Equal(0, forecast.ExpectedDamage);
        Assert.Equal(0, forecast.KillProbability);
        Assert.Equal(PhysicalPreview(1), BattleSmartAttackSelector.Select(PhysicalPreview(1), [Candidate(1, 90, forecast)]));
    }

    [Theory]
    [InlineData(0.9, false, false, BattleAbility.Magic)]
    [InlineData(0.901, false, false, BattleAbility.Attack)]
    [InlineData(0.9, true, false, BattleAbility.Attack)]
    [InlineData(0.9, false, true, BattleAbility.Attack)]
    public void PhysicalPrecedenceUsesTheSameStrictBoundaryAsTheSharedSelector(double chance, bool force, bool mug, BattleAbility expected)
    {
        Ff7BattleGuestPhysicalHit hit = Spell(90);
        BattleDamageForecast forecast = Forecast(hit, Context(hit));
        BattleSmartAttackPreview physical = PhysicalPreview(1) with { ForcePhysical = force, KillProbability = chance };
        bool consider = BattleSmartAttackSelector.ShouldConsiderMagic(force, mug, chance);
        BattleSmartAttackPreview result = consider ? BattleSmartAttackSelector.Select(physical, [Candidate(1, 90, forecast)]) : physical;
        Assert.Equal(expected, result.Ability);
    }

    [Fact]
    public void MixedMeltdownUsesActualDefenseBenefitAndAppliesVit0BetweenCasts()
    {
        Ff7BattleGuestPhysicalHit hit = Spell(36);
        Ff7BattleParameterOperation operation = new(NativeBattleParameterRules.DefenseReductionStatus, NativeBattleParameterRules.DefenseReductionResistanceIndex, 50, 25);
        Ff7BattleGuestContactContext original = Context(hit);
        hit = hit with { Attack = hit.Attack with { HasStatusOperation = true, AddsStatuses = true, ParameterOperation = operation, GuestOriginStatusAttack = 255 } };
        Ff7BattleGuestContactContext scenario = original with { Attack = hit.Attack, TargetWithParameterStatus = operation.Project(original.Target) };
        (BattleDamageForecast forecast, bool statusPriority) = CrossoverGuestHostActions.ForecastSmartMagicContact(hit, scenario, casts: 2);
        (BattleDamageForecast unchanged, bool noBenefit) = CrossoverGuestHostActions.ForecastSmartMagicContact(hit, scenario with { TargetWithParameterStatus = scenario.Target }, casts: 2);
        Assert.True(statusPriority);
        Assert.False(noBenefit);
        Assert.True(forecast.ExpectedDamage > unchanged.ExpectedDamage);

        BattleDamageForecast stronger = forecast with { ExpectedDamage = forecast.ExpectedDamage + 10 };
        BattleSmartAttackCandidate competitor = Candidate(1, 90, stronger);
        BattleSmartAttackCandidate meltdown = Candidate(2, 36, forecast) with { CanApplyParameterStatus = statusPriority };
        Assert.Equal(2, BattleSmartAttackSelector.Select(PhysicalPreview(1), [competitor, meltdown]).ActionId);
        Assert.Equal(1, BattleSmartAttackSelector.Select(PhysicalPreview(1), [competitor, meltdown with { CanApplyParameterStatus = noBenefit }]).ActionId);
    }

    [Fact]
    public void AngelWingSharedTacticsRankProjectedHostContacts()
    {
        AngelWingPolicy policy = new([new([], [AngelWingSpellSlot.Attack])], [AngelWingElement.Fire], 100, 20, false, []);
        var equivalentPortfolio = new (BattleNativeAction Native, Ff7BattleGuestPhysicalHit Hit, Ff7BattleAiActor Target, Ff7BattleGuestContactContext Context)[12 * 6];
        for (int spell = 0; spell < 12; spell++)
        {
            byte power = (byte)(36 + spell);
            Ff7BattleGuestPhysicalHit hit = Spell(power);
            Ff7BattleGuestContactContext initial = Context(hit);
            for (int target = 0; target < 6; target++)
            {
                Ff7BattleDamageAffinity affinity = target == 0 ? Ff7BattleDamageAffinity.Normal : Ff7BattleDamageAffinity.Absorb;
                var context = initial with { Attack = initial.Attack with { Affinity = affinity, OriginDamageMultiplier = 5 } };
                equivalentPortfolio[spell * 6 + target] = (NativeAction((ushort)(spell + 1), power), hit, new(4 + target, 0, 8, 0, 0, 10000, 10000), context);
            }
        }

        _ = Choose();
        const int repeats = 20;
        long start = Stopwatch.GetTimestamp();
        for (int repetition = 0; repetition < repeats; repetition++)
        {
            Assert.Equal(4, Choose());
        }
        double mean = Stopwatch.GetElapsedTime(start).TotalMilliseconds / repeats;
        TestContext.Current.TestOutputHelper!.WriteLine($"12 spells × 6 targets, 72 forecasts × 256 RNG phases, {mean:F3} ms/selection after warmup.");

        int Choose()
        {
            var options = equivalentPortfolio.Select(entry =>
            {
                AngelWingRecipientScore recipient = CrossoverGuestHostActions.ForecastAngelWingRecipient(entry.Native, entry.Hit, entry.Target, entry.Context, null, 0, false, policy);
                AngelWingTacticScores score = AngelWingTacticPlanner.ScoreTargets(new[] { recipient }, candidate => candidate, randomTarget: false);
                return new AngelWingTacticOption<int>(checked((byte)entry.Native.ActionId), entry.Target.Slot, false, AngelWingElement.Fire, score);
            }).ToArray();
            return Assert.Single(AngelWingTacticPlanner.Plan(policy.Sequences[0], options, policy, (target, _) => target));
        }
    }

    [Fact]
    public void RepeatedForecastsLeaveContextAndSharedKernelUnchanged()
    {
        Ff7BattleGuestPhysicalHit hit = Spell(36);
        Ff7BattleGuestContactContext context = Context(hit);
        byte[] originalKernel = context.RandomKernel.ToArray();
        Ff7BattleGuestContactContext original = context;
        BattleDamageForecast first = Forecast(hit, context);

        for (int repetition = 0; repetition < 3; repetition++)
        {
            BattleDamageForecast repeated = Forecast(hit, context);
            Assert.Equal(first.ExpectedDamage, repeated.ExpectedDamage);
            Assert.Equal(first.KillProbability, repeated.KillProbability);
            Assert.Equal(first.Distribution.OrderBy(pair => pair.Key), repeated.Distribution.OrderBy(pair => pair.Key));
        }

        Assert.Equal(original, context);
        Assert.Equal(originalKernel, context.RandomKernel.ToArray());
        Assert.True(first.ExpectedDamage > 0);
        Assert.Equal(0, first.KillProbability);
        Assert.Equal(1, first.Distribution.Values.Sum(), 10);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void RestoredPhaseForecastMatchesIndependentRandomStreams(int casts)
    {
        Ff7BattleGuestPhysicalHit hit = Spell(36);
        Ff7BattleGuestContactContext context = Context(hit);
        BattleDamageForecast expected = BattleActionForecaster.FromSamples(Enumerable.Range(0, 256).Select(phase =>
        {
            Ff7BattleRng independent = new(context.RandomKernel.Span, new(Enumerable.Repeat((byte)phase, 8).ToArray()));
            Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, context.Target, context.TargetVitals, context.Attack, hit.StatusRecord, independent);
            return (receipt.Damage.Damage, 1d);
        }), checked((int)context.TargetVitals.Hp), casts);
        BattleDamageForecast actual = CrossoverGuestHostActions.ForecastSmartContact(hit, context, casts);

        Assert.True(expected.Distribution.Count > 1);
        Assert.Equal(expected.ExpectedDamage, actual.ExpectedDamage);
        Assert.Equal(expected.KillProbability, actual.KillProbability);
        Assert.Equal(expected.Distribution, actual.Distribution);
    }

    [Fact]
    public void RestoringRandomPhaseResetsEveryCounterAndDetachesTheStartingIndices()
    {
        Ff7BattleGuestContactContext context = Context(Spell(36));
        Ff7BattleRngState seed = new([22, 38, 250, 1, 200, 80, 14, 255], Stream: 6, WordCounter: 13, CrtSeed: 98);
        Ff7BattleRng independent = new(context.RandomKernel.Span, seed);
        Ff7BattleRng reused = new(context.RandomKernel.Span, Ff7BattleRng.BeginBattle());
        _ = reused.NextWord();
        _ = reused.NextCrt();
        reused.Restore(seed);
        seed.Indices.AsSpan().Clear();

        for (int sample = 0; sample < 16; sample++)
        {
            Assert.Equal(independent.NextByte(), reused.NextByte());
            Assert.Equal(independent.NextWord(), reused.NextWord());
            Assert.Equal(independent.NextCrt(), reused.NextCrt());
        }
        Ff7BattleRngState expected = independent.Capture();
        Ff7BattleRngState actual = reused.Capture();
        Assert.Equal(expected.Indices, actual.Indices);
        Assert.Equal(expected.Stream, actual.Stream);
        Assert.Equal(expected.WordCounter, actual.WordCounter);
        Assert.Equal(expected.CrtSeed, actual.CrtSeed);
    }

    private static BattleDamageForecast Forecast(Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context)
    {
        return CrossoverGuestHostActions.ForecastSmartContact(hit, context);
    }

    private static Ff7BattleGuestPhysicalHit Spell(byte power)
    {
        BattlePlayerStats stats = new(17, 8, 6, 8, 20, 16, 100, 0, new int[8], 0, 0);
        BattleNativeAction action = NativeAction(1, power);
        CrossoverFf8BattleKit kit = new(0, 100, 100, 7, 0, stats, new(0, 0, []), action, new(0, 5, 0, 10, []), 0, [2], []);
        return CrossoverBattleAbilityRules.Describe(kit, action);
    }

    private static Ff7BattleGuestContactContext Context(Ff7BattleGuestPhysicalHit hit)
    {
        byte[] kernel = new byte[3988];
        for (int index = 0; index < 256; index++)
        {
            kernel[0xE1C + index] = (byte)index;
        }
        return new(hit.Source, new(100, 100, 100, 100, 0), new(10, 10, 10, 10, 10, 0, 0, 20, 20, IsEnemy: true), new(10000, 10000, 0, 0, 0), hit.Attack, kernel);
    }

    private static BattleSmartAttackCandidate Candidate(int id, byte power, BattleDamageForecast forecast)
    {
        BattleNativeAction native = NativeAction((ushort)id, power);
        BattleActionDefinition action = new(BattleAbility.Magic, id, $"Spell {id}", BattleActionEffect.Native, 0, false) { NativeAction = native };
        return new(action, 10, 10, 1, forecast);
    }

    private static BattleSmartAttackPreview PhysicalPreview(double damage)
    {
        return new("guest", "target", BattleAbility.Attack, 0, "Attack", 1, false, "test", 4, damage, 0);
    }

    private static BattleNativeAction NativeAction(ushort id, byte power)
    {
        return new(2, id, 1, 1)
        {
            MagicId = 1, AttackType = 2, Power = power, HitCount = 1, TargetFlags = 0x10, AttackFlags = 1, DamagePresentation = 0, Element = 1, ElementPercent = null, StatusAttack = 0, Statuses0 = 0, Statuses1 = 0, Hit = 255, Critical = 0, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
    }
}
