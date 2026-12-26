using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class AngeloGuardianTests
{
    [Theory]
    [InlineData(0x10, 0)]
    [InlineData(0x20, 1)]
    [InlineData(0x40, 2)]
    public void OnlyLearnedCombineAttacksParticipate(byte flags, int index)
    {
        BattleGuardianSummon summon = CreateSummon();
        Assert.False(summon.CanSelectAttack(0x8F, attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl));
        Assert.True(summon.CanSelectAttack(flags, attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl));
        GuardianAttackSelection? selection = summon.SelectAvailableAttack(0, (byte)(flags | 0x8F), attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl, UnexpectedRoll);
        Assert.Equal(index, selection?.Index);
        Assert.Equal(3, NativeBattleLimitRules.AngeloActionId(4, 0xF));
        Assert.Null(summon.SelectAvailableAttack(0, 0x8F, attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl, UnexpectedRoll));
        Assert.Equal(3, (summon with { RequireLearnedLimit = false, Attacks = summon.Attacks.RemoveAt(4) }).SelectAvailableAttack(0, 0, _ => true, () => 255)?.Index);
    }

    [Fact]
    public void AUsefulHowlCountsAsOneAttackAndChoosesItsEffectOnce()
    {
        BattleGuardianSummon summon = CreateSummon();
        Queue<int> rolls = new([128, 255]);
        GuardianAttackSelection selection = Assert.IsType<GuardianAttackSelection>(summon.SelectAvailableAttack(0, 0x10, attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl || attack.Statuses1 is 0x40 or 0x10, rolls.Dequeue));
        Assert.Equal(GuardianHowl.Regen, selection.Howl);
        Assert.Equal(0x10u, selection.Resolve(summon).Statuses1);
        Assert.Equal(0x10u, selection.Resolve(summon).Statuses1);
        Assert.Empty(rolls);
        Assert.Equal(0, summon.SelectAvailableAttack(0, 0x10, attack => attack.SummonEffect!.Kind != GuardianEffectKind.Howl, UnexpectedRoll)?.Index);
    }

    [Fact]
    public void ASequenceSkipsUnlearnedFinishersAndNeverUsesWishingStar()
    {
        BattleGuardianSummon summon = CreateSummon() with { Mode = GuardianEffectMode.Sequential };
        Assert.Equal(1, summon.SelectAvailableAttack(0, 0xA0, _ => true, UnexpectedRoll)?.Index);
        GuardianAttackSelection selection = Assert.IsType<GuardianAttackSelection>(summon.SelectAvailableAttack(2, 0xA0, attack => attack.AttackType == 3, UnexpectedRoll));
        Assert.Equal(4, selection.Index);
        Assert.Equal(GuardianHowl.Esuna, selection.Howl);
        BattleNativeAction cure = selection.Resolve(summon);
        Assert.Equal(default, BattleMagicRecoveryRules.ReadNativeStatusRemoval(cure, 0, 0x72));
        Assert.Equal(new BattleStatusPresentation(8, 0x1000000), BattleMagicRecoveryRules.ReadNativeStatusRemoval(cure, 8, 0x1000072));
    }

    private static int UnexpectedRoll()
    {
        throw new InvalidOperationException("A single eligible outcome needs no random draw.");
    }

    private static BattleGuardianSummon CreateSummon()
    {
        BattleNativeAction source = new(19, 0, 19, 0)
        {
            MagicId = 0, AttackType = 2, Power = 0, HitCount = 1, TargetFlags = 0, AttackFlags = 0, DamagePresentation = 0, Element = 0, ElementPercent = null,
            StatusAttack = 255, Statuses0 = 0, Statuses1 = 0x800, Hit = null, Critical = null, PowerModifier = null, LevelModifier = null, RawRecord = [], SupplementalRecord = []
        };
        GuardianDefinition definition = new()
        {
            Id = "tests/angelo", Name = "Angelo", Mode = GuardianEffectMode.Random, RequireLearnedLimit = true,
            Effects = [new(GuardianEffectKind.Angelo), new(GuardianEffectKind.Angelo, 1), new(GuardianEffectKind.Angelo, 2), new(GuardianEffectKind.Angelo, 3), new(GuardianEffectKind.Howl)]
        };
        BattleNativeAction[] installed = Enumerable.Range(0, 4).Select(index => source with { ActionId = (ushort)index, MagicId = (ushort)(86 + index) }).ToArray();
        return new(definition.Mode, [.. definition.Effects.Select(effect => GuardianEffectRules.Resolve(16, definition, effect, installed))]) { RequireLearnedLimit = definition.RequireLearnedLimit };
    }
}
