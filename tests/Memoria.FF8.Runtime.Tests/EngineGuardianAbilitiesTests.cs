using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed partial class GameplaySaveGuardianForceTests
{
    [Theory]
    [InlineData(EngineGuardianAbilities.TauntCommand)]
    [InlineData(EngineGuardianAbilities.SightUnseeingCommand)]
    public void AForeignCommandCannotImpersonateAnEngineCommand(byte command)
    {
        NativeGuardianForceAbilityExtension other = new("independent/talent", 254, NativeGuardianForceAbilityKind.Command, 42, command, 0, 0, "Other", null);
        Assert.Throws<InvalidDataException>(() => NativeGuardianForceAbilityExtension.Validate([other]));
        NativeGuardianForceAbilityExtension.Validate([other with { Parameter = 2 }]);
    }

    [Fact]
    public void NamedAbilitiesCanBeSharedAndFollowTheirKeysAcrossCatalogChanges()
    {
        NativeCharacterVitals stock = AdditionalGuardianSource();
        stock = stock with { MenuDefinitions = stock.MenuDefinitions with { CanonicalAbilityDefinitionWords = stock.MenuDefinitions.AbilityPoints.Select(points => (uint)points).ToImmutableArray() } };
        GuardianDefinition support = ExtraGuardian with { Learned = [20, 21], AbilityKeys = [EngineGuardianAbilities.BloodMagic, EngineGuardianAbilities.ChronoGuard, EngineGuardianAbilities.AutoRevive] };
        GuardianDefinition other = ExtraGuardian with { Id = "independent/test", AutoSummon = GuardianAutoSummon.None, AbilityKeys = [EngineGuardianAbilities.AutoRevive] };
        NativeCharacterVitals initial = stock.WithGuardianRoster([support, other]).AcquireGuardianForce(16).AcquireGuardianForce(17);
        static int Slot(NativeCharacterVitals vitals, string key) => vitals.MenuDefinitions.Extensions.Single(extension => extension.Id == key).Ability;
        int guard = Slot(initial, EngineGuardianAbilities.ChronoGuard);
        int blood = Slot(initial, EngineGuardianAbilities.BloodMagic);
        int revive = Slot(initial, EngineGuardianAbilities.AutoRevive);
        Assert.Equal(3, initial.MenuDefinitions.Extensions.Length);
        Assert.Equal(250, initial.GuardianForceAbilities(17).Single(ability => ability.Ability == revive).RequiredPoints);
        Assert.False(initial.HasActiveGuardianGuard(EngineGuardianAbilities.ChronoGuard));
        initial.GuardianForces[16] = initial.GuardianForces[16] with { HitPoints = 10 };
        initial.Records[0] = initial.Records[0] with { Junction = initial.Records[0].Junction with { GuardianForces = 0x10001 } };
        NativeCharacterVitals active = initial.SelectGuardianForceLearning(16, guard).AwardGuardianForceAbilityPoints(16, 150);
        Assert.True(active.HasActiveGuardianGuard(EngineGuardianAbilities.ChronoGuard));
        active = active.SetGuardianForcePassiveAbilityEnabled(16, guard, false).SelectGuardianForceLearning(16, blood).AwardGuardianForceAbilityPoints(16, 250);
        active = active.SetJunctionAbility(0, 0, 20, true).SetJunctionAbility(0, 2, blood, true);
        Assert.Equal((uint)blood << 16, active.Records[0].Junction.Commands);
        Assert.Equal(20u, active.SetJunctionAbility(0, 0, 20, true).Records[0].Junction.Commands);
        active = active.SelectGuardianForceLearning(16, revive).AwardGuardianForceAbilityPoints(16, 181);
        GameplaySaveCharacters save = RoundTrip(Document(active)).Characters;
        Assert.True(save.Restore(stock).HasEquippedCommand(0, EngineGuardianAbilities.BloodMagic));
        NativeGuardianForceAbilityExtension foreign = new("independent/talent", 254, NativeGuardianForceAbilityKind.Character, 42, 0, 0, 0, "Other", null);
        NativeCharacterVitals changed = stock with { Definitions = stock.Definitions with { AbilityExtensions = [foreign] }, MenuDefinitions = stock.MenuDefinitions with { Extensions = [foreign] } };
        NativeCharacterVitals reloaded = save.Restore(changed.WithGuardianRoster([support, other]));
        int newRevive = Slot(reloaded, EngineGuardianAbilities.AutoRevive);
        Assert.NotEqual(revive, newRevive);
        Assert.True(reloaded.HasEquippedCommand(0, EngineGuardianAbilities.BloodMagic));
        Assert.False(reloaded.HasActiveGuardianGuard(EngineGuardianAbilities.ChronoGuard));
        Assert.Equal(181, reloaded.GuardianForceAbilities(16).Single(entry => entry.Ability == newRevive).Progress);
        Assert.False(reloaded.GuardianForces[16].HasLearnedAbility(foreign.Ability));
        NativeCharacterVitals disabled = reloaded.WithGuardianRoster([]);
        Assert.Equal(foreign, Assert.Single(disabled.MenuDefinitions.Extensions));
        Assert.False(disabled.HasEquippedCommand(0, EngineGuardianAbilities.BloodMagic));
        NativeCharacterVitals restored = RoundTrip(Document(disabled)).Characters.Restore(stock.WithGuardianRoster([support, other]));
        restored = restored.AwardGuardianForceAbilityPoints(16, 69).SetJunctionAbility(0, 0, revive, false);
        Assert.True(restored.HasEquippedPassive(0, EngineGuardianAbilities.AutoRevive));
        Assert.False(restored.GuardianForces[17].HasLearnedAbility(revive));
    }

    [Fact]
    public void UpdatingAGuardianRemovesRetiredStartingAbilitiesAndKeepsSharedPoints()
    {
        NativeCharacterVitals stock = AdditionalGuardianSource();
        NativeCharacterVitals old = stock.WithGuardianRoster([ExtraGuardian]).AcquireGuardianForce(16);
        old = old.SelectGuardianForceLearning(16, 100).AwardGuardianForceAbilityPoints(16, 7);
        Assert.True(old.GuardianForces[16].HasLearnedAbility(91));
        GuardianDefinition updated = ExtraGuardian with { Learned = [21], AbilityKeys = [EngineGuardianAbilities.AutoRevive] };
        NativeCharacterVitals loaded = RoundTrip(Document(old)).Characters.Restore(stock.WithGuardianRoster([updated]));
        Assert.Equal(21, Assert.Single(loaded.GuardianForceAbilities(16), entry => entry.Ability < 256 && entry.Learned).Ability);
        Assert.Equal(7, loaded.GuardianForceAbilities(16).Single(entry => entry.Ability == 100).Progress);
        Assert.DoesNotContain(loaded.GuardianForceAbilities(16), entry => entry.Ability is 20 or 22 or 23 or 91);
        Assert.Equal(250, loaded.GuardianForceAbilities(16).Single(entry => entry.Ability == Assert.Single(loaded.MenuDefinitions.Extensions).Ability).RequiredPoints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovedSummonBonusesStayDormantAndDoNotTakeNewAp(bool keepSumMag)
    {
        NativeCharacterVitals stock = AdditionalGuardianSource();
        var costs = stock.MenuDefinitions.AbilityPoints.SetItem(83, 40).SetItem(87, 40).SetItem(91, 10);
        stock = stock with { MenuDefinitions = stock.MenuDefinitions with { AbilityPoints = costs } };
        GuardianDefinition original = ExtraGuardian with { Learned = [21], Abilities = [83, 87, 91] };
        GuardianDefinition updated = original with { Abilities = keepSumMag ? [83, 87] : [87] };
        NativeCharacterVitals old = stock.WithGuardianRoster([original]).AcquireGuardianForce(16);
        old = old.SelectGuardianForceLearning(16, 91).AwardGuardianForceAbilityPoints(16, 10);
        old = old.SelectGuardianForceLearning(16, 83).AwardGuardianForceAbilityPoints(16, 12);
        NativeCharacterVitals loaded = RoundTrip(Document(old)).Characters.Restore(stock.WithGuardianRoster([updated]));
        Assert.False(loaded.GuardianForces[16].HasLearnedAbility(91));
        Assert.DoesNotContain(loaded.GuardianForceAbilities(16), entry => entry.Ability == 91 || !keepSumMag && entry.Ability == 83);
        Assert.Equal(keepSumMag ? 83 : 87, loaded.GuardianForces[16].Learning);
        loaded = loaded.AwardGuardianForceAbilityPoints(16, 3);
        NativeCharacterVitals restored = RoundTrip(Document(loaded)).Characters.Restore(stock.WithGuardianRoster([original]));
        Assert.True(restored.GuardianForces[16].HasLearnedAbility(91));
        Assert.Equal(keepSumMag ? 15 : 12, restored.GuardianForceAbilities(16).Single(entry => entry.Ability == 83).Progress);
        Assert.Equal(keepSumMag ? 0 : 3, restored.GuardianForceAbilities(16).Single(entry => entry.Ability == 87).Progress);
    }

    [Fact]
    public void KeyOnlyOverlayPreservesAnOriginalTreeAndItsProgressAfterRemoval()
    {
        NativeCharacterVitals stock = AdditionalGuardianSource();
        GuardianDefinition addition = new() { Id = "independent/passive", NativeId = 0, AbilityKeys = [EngineGuardianAbilities.AutoRegen] };
        NativeCharacterVitals active = stock.WithGuardianRoster([addition]);
        int ability = Assert.Single(active.MenuDefinitions.Extensions).Ability;
        Assert.Contains(active.GuardianForceAbilities(0), entry => entry.Ability == 100);
        active = active.SelectGuardianForceLearning(0, ability).AwardGuardianForceAbilityPoints(0, 123);
        NativeCharacterVitals disabled = active.WithGuardianRoster([]);
        disabled.Validate();
        Assert.DoesNotContain(disabled.GuardianForceAbilities(0), entry => entry.Ability == ability);
        NativeCharacterVitals resumed = RoundTrip(Document(disabled)).Characters.Restore(stock.WithGuardianRoster([addition]));
        Assert.Equal(123, resumed.GuardianForceAbilities(0).Single(entry => entry.Ability == ability).Progress);
        Assert.True(resumed.AwardGuardianForceAbilityPoints(0, 77).GuardianForces[0].HasLearnedAbility(ability));
    }

    [Fact]
    public void SuccessorKeepsSharedLearningAndEquippedAbilitiesButDoesNotLearnItsOwnSkills()
    {
        GuardianDefinition original = ExtraGuardian with { Unlock = GuardianUnlock.Odin, AutoSummon = GuardianAutoSummon.Odin, Learned = [21], AbilityKeys = [EngineGuardianAbilities.ChronoGuard] };
        GuardianDefinition successor = original with { Id = "tests/successor", Unlock = GuardianUnlock.Gilgamesh, AutoSummon = GuardianAutoSummon.Gilgamesh, InheritSharedAbilities = true, AbilityKeys = [EngineGuardianAbilities.ChronoGuard, EngineGuardianAbilities.SightUnseeing] };
        NativeCharacterVitals vitals = AdditionalGuardianSource().WithGuardianRoster([original, successor]).AcquireGuardianForce(16);
        vitals.Records[0] = vitals.Records[0] with { Junction = vitals.Records[0].Junction with { GuardianForces = 0x10001 } };
        int guard = vitals.MenuDefinitions.Extensions.Single(extension => extension.Id == EngineGuardianAbilities.ChronoGuard).Ability;
        int sight = vitals.MenuDefinitions.Extensions.Single(extension => extension.Id == EngineGuardianAbilities.SightUnseeing).Ability;
        vitals = vitals.SelectGuardianForceLearning(16, guard).AwardGuardianForceAbilityPoints(16, 150).SetGuardianForcePassiveAbilityEnabled(16, guard, false);
        vitals = vitals.SelectGuardianForceLearning(16, 100).AwardGuardianForceAbilityPoints(16, 7);
        NativeCharacterVitals replaced = vitals.ReconcileGuardianUnlocks(new GameState { SavedBattleFlags = new(NativeInputConfiguration.OriginalInitHash, 8) });
        Assert.False(replaced.IsGuardianAvailable(16));
        Assert.True(replaced.IsGuardianAvailable(17));
        Assert.Equal(0x20001u, replaced.Records[0].Junction.GuardianForces);
        Assert.True(replaced.GuardianForces[17].HasLearnedAbility(guard));
        Assert.False(replaced.GuardianForcePassiveAbilityEnabled(17, guard));
        Assert.False(replaced.GuardianForces[17].HasLearnedAbility(sight));
        Assert.Equal(7, replaced.GuardianForceAbilities(17).Single(entry => entry.Ability == 100).Progress);
        Assert.True(replaced.AwardGuardianForceAbilityPoints(17, 3).GuardianForces[17].HasLearnedAbility(100));
    }
}
