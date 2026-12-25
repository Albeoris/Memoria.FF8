using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed partial class GameplaySaveGuardianForceTests
{
    private static readonly GuardianDefinition ExtraGuardian = new()
    {
        Id = "tests/guardian",
        Name = "Guardian",
        Effects = [new(GuardianEffectKind.Native)],
        Abilities = [100],
        AutoSummon = GuardianAutoSummon.Phoenix
    };

    [Fact]
    public void OldCharactersLoadWithAnExpandedRosterAndProgressFollowsTheGuardianAcrossReordering()
    {
        NativeCharacterVitals original = AdditionalGuardianSource();
        GameplaySaveCharacters old = RoundTrip(Document(original)).Characters;
        Assert.Null(old.AdditionalGuardianForces);
        NativeCharacterVitals installed = original.WithGuardianRoster([ExtraGuardian]);
        NativeCharacterVitals expanded = old.Restore(installed).AcquireGuardianForce(16);
        expanded = expanded.SelectGuardianForceLearning(16, 100).AwardGuardianForceAbilityPoints(16, 3);
        expanded.GuardianForces[16] = expanded.GuardianForces[16] with { Experience = 4, HitPoints = 8, KillCount = 7, DeathCount = 2, AutoSummonDisabled = true };
        expanded.Records[0] = expanded.Records[0] with { Junction = expanded.Records[0].Junction with { GuardianForces = 0x10001 } };
        expanded.Records[0].GuardianForceCompatibility![16] = 2700;

        GameplaySaveCharacters saved = RoundTrip(Document(expanded)).Characters;
        Assert.Equal(16, saved.GuardianForces.Length);
        Assert.Equal(1u, saved.Records[0].Junction.GuardianForces);
        Assert.Equal(16, saved.Records[0].GuardianForceCompatibility!.Length);
        Assert.True(Assert.Single(saved.AdditionalGuardianForces!).AutoDisabled);
        NativeCharacterVitals direct = saved.Restore(original);
        Assert.Equal(0x10001u, direct.Records[0].Junction.GuardianForces);
        Assert.True(direct.GuardianForces[16].AutoSummonDisabled);

        NativeCharacterVitals disabled = direct.WithGuardianRoster([]);
        Assert.Equal(16, disabled.GuardianForces.Length);
        Assert.Equal(1u, disabled.Records[0].Junction.GuardianForces);
        GameplaySaveCharacters dormant = RoundTrip(Document(disabled)).Characters;
        GuardianDefinition other = ExtraGuardian with { Id = "tests/other", Name = "Other", AutoSummon = GuardianAutoSummon.None };
        NativeCharacterVitals resumed = dormant.Restore(original.WithGuardianRoster([other, ExtraGuardian]));
        Assert.False(resumed.IsGuardianAvailable(16));
        Assert.True(resumed.IsGuardianAvailable(17));
        Assert.Equal(0x20001u, resumed.Records[0].Junction.GuardianForces);
        Assert.Equal(2700, resumed.Records[0].GuardianForceCompatibility![17]);
        NativeGuardianForceVital extra = resumed.GuardianForces[17];
        Assert.Equal(4u, extra.Experience);
        Assert.Equal(8, extra.HitPoints);
        Assert.Equal((ushort?)7, extra.KillCount);
        Assert.Equal((ushort?)2, extra.DeathCount);
        Assert.False(extra.AutoSummonDisabled);
        Assert.Equal(3, resumed.GuardianForceAbilities(17).Single(ability => ability.Ability == 100).Progress);
        NativeCharacterVitals learned = resumed.AwardGuardianForceAbilityPoints(17, 7);
        Assert.True(learned.GuardianForces[17].HasLearnedAbility(100));
    }

    [Fact]
    public void PackageLearningPricesPreserveLearnedAndPartialProgressWithoutHidingBehaviorChanges()
    {
        NativeCharacterVitals stock = AdditionalGuardianSource();
        ImmutableArray<uint> definitions = stock.MenuDefinitions.AbilityPoints.Select(points => (uint)points).ToImmutableArray();
        stock = stock with { MenuDefinitions = stock.MenuDefinitions with { CanonicalAbilityDefinitionWords = definitions } };
        NativeCharacterVitals priced = stock with { MenuDefinitions = stock.MenuDefinitions with { AbilityPointCosts = ImmutableDictionary<int, byte>.Empty.Add(100, 200) } };
        NativeCharacterVitals partial = priced.SelectGuardianForceLearning(0, 100).AwardGuardianForceAbilityPoints(0, 199);
        NativeCharacterVitals learned = partial.AwardGuardianForceAbilityPoints(0, 1);
        GameplaySaveCharacters learnedSave = GameplaySaveCharacters.Capture(learned);
        Assert.Equal(199, Entry(GameplaySaveCharacters.Capture(partial).Restore(stock), 100).EarnedPoints);
        Assert.True(Entry(learnedSave.Restore(stock), 100).Learned);

        NativeCharacterVitals prior = stock with { MenuDefinitions = stock.MenuDefinitions with { CanonicalAbilityDefinitionWords = definitions.SetItem(100, 200u) } };
        GameplaySaveCharacters oldSave = learnedSave with { GuardianForceIdentity = GameplaySaveCharacters.Capture(prior).GuardianForceIdentity };
        Assert.True(Entry(oldSave.Restore(stock), 100).Learned);
        NativeCharacterVitals changed = stock with { MenuDefinitions = stock.MenuDefinitions with { CanonicalAbilityDefinitionWords = definitions.SetItem(100, 0x10Au) } };
        Assert.False(Entry(oldSave.Restore(changed), 100).Learned);
    }

    [Theory]
    [InlineData(BattleOutcome.Victory, false)]
    [InlineData(BattleOutcome.Escaped, false)]
    [InlineData(BattleOutcome.Victory, true)]
    public void SettlementSharesExperienceAndPersistsChangesToBothKindsOfGuardian(BattleOutcome outcome, bool knockedOut)
    {
        NativeCharacterVitals original = AdditionalGuardianSource();
        NativeCharacterVitals vitals = original.WithGuardianRoster([ExtraGuardian]).AcquireGuardianForce(16).SelectGuardianForceLearning(16, 100);
        vitals.GuardianForces[16] = vitals.GuardianForces[16] with { HitPoints = 10 };
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 0x10001 } };
        ushort[] before = vitals.Records[0].GuardianForceCompatibility!;
        ushort[] after = before.ToArray();
        after[16] = 2500;
        ushort hp = knockedOut ? (ushort)0 : (ushort)7;
        BattleEncounterOccurrence encounter = new("guardian-rewards", 1, vitals.KernelSha256, SceneKind.Field, 1, 0, vitals.KernelSha256, null);
        BattlePartyResult[] party = vitals.CombatParty.Select(row => new BattlePartyResult(row, vitals.Records[row].CharacterId, 10, 10, 0, 0, [])).ToArray();
        int[] eligible = knockedOut ? [0, 1, 2] : [0, 1, 2, 16];
        BattleResult result = new(encounter, outcome, party, [], [0], eligible, false, BattleRewardPolicy.NativeCombat, [new(0, 1, BattleDefeatCredit.GuardianForce, 0, 16, false, -1)])
        {
            EnemySlotCount = 1,
            GuardianForceChanges = [new(16, 10, hp)],
            GuardianForceCompatibilityChanges = [new(0, before, after)],
            GuardianForceCounterChanges = [new(16, 0, 1, 0, knockedOut ? (ushort)1 : (ushort)0)]
        };
        BattleEnemyRewardDefinition enemy = new(1, 2, 20, 30, 255, false, 0, Enumerable.Repeat(new BattleStock(0, 0), 12).ToImmutableArray());
        NativeEconomy economy = new()
        {
            Version = 1, Rule = NativeEconomy.InitializationRule, InitOutSha256 = vitals.InitOutSha256,
            Items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray(), Gil = 0, PastGil = 0, EventBankGil72 = 0, EventBankPastGil76 = 0
        };
        BattleResultOwners Project(BattleResult receipt)
        {
            return BattleResultProjection.Apply(receipt, vitals, economy, new Dictionary<int, int> { [0] = 3 }, new Dictionary<int, BattleEnemyRewardDefinition> { [0] = enemy }, new(vitals.KernelSha256, ImmutableArray.CreateRange(new uint[20])), null, false);
        }

        BattleResultOwners projected = Project(result);
        NativeCharacterVitals restored = RoundTrip(Document(projected.CharacterVitals)).Characters.Restore(original);
        Assert.Equal(4u, restored.GuardianForces[0].Experience);
        Assert.Equal(knockedOut ? 0u : 8u, restored.GuardianForces[16].Experience);
        Assert.Equal(hp, restored.GuardianForces[16].HitPoints);
        Assert.Equal(2500, restored.Records[0].GuardianForceCompatibility![16]);
        Assert.Equal((ushort?)1, restored.GuardianForces[16].KillCount);
        Assert.Equal(knockedOut ? (ushort?)1 : (ushort?)0, restored.GuardianForces[16].DeathCount);
        Assert.Equal(knockedOut ? 0 : 3, restored.GuardianForceAbilities(16).Single(ability => ability.Ability == 100).Progress);
        Assert.Equal(eligible, BattleResultProjection.EligibleGuardianForces(restored));
        Assert.Throws<InvalidDataException>(() => Project(result with { GuardianForceChanges = [new(17, 10, hp)] }));
    }

    private static NativeCharacterVitals AdditionalGuardianSource()
    {
        NativeCharacterVitals original = Base();
        return original with { MenuDefinitions = original.MenuDefinitions with { AbilityPoints = original.MenuDefinitions.AbilityPoints.SetItem(100, 10) } };
    }
}
