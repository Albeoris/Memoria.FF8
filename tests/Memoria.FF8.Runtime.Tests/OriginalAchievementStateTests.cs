using Memoria.FF8.Runtime;
using System.Collections.Immutable;
using System.Text.Json;

namespace Memoria.FF8.Runtime.Tests;

public sealed class OriginalAchievementStateTests
{
    [Fact]
    public void MissingOwnersRemainUnknown()
    {
        Assert.Equal(default, OriginalAchievementState.Observe(new GameState()));
    }

    [Fact]
    public void GuardianForcesUseNonzeroSavedFlagAndLevelsUseOriginalExperienceThreshold()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        vitals = vitals with { GuardianForces = vitals.GuardianForces.Select((gf, id) => gf with { Flags = id == 5 ? (byte)2 : (byte)0 }).ToArray() };
        OriginalAchievementProgress before = OriginalAchievementState.Observe(new GameState { CharacterVitals = vitals });
        Assert.Equal((ushort)(1 << 5), before.GuardianForceMask);
        Assert.False(before.MaximumCharacterLevel);
        NativeCharacterVital[] records = vitals.Records.ToArray();
        records[7] = records[7] with { Experience = 98999 };
        Assert.False(OriginalAchievementState.Observe(new GameState { CharacterVitals = vitals with { Records = records } }).MaximumCharacterLevel);
        records[7] = records[7] with { Experience = 99000 };
        Assert.True(OriginalAchievementState.Observe(new GameState { CharacterVitals = vitals with { Records = records } }).MaximumCharacterLevel);
    }

    [Fact]
    public void AllCardsRequiresCurrentCopiesAndCompleteRareHistory()
    {
        NativeCardInventory cards = NativeCardInventory.CreateNewGame() with
        {
            Cards = Enumerable.Range(0, 110).Select(id => id < 77 ? (byte)0x81 : (byte)0xF0).ToArray(),
            ObtainedRareCards = [255, 255, 255, 255, 1]
        };
        Assert.True(OriginalAchievementState.Observe(new GameState { CardInventory = cards }).AllCards);
        cards.Cards[0] = 0x80;
        Assert.False(OriginalAchievementState.Observe(new GameState { CardInventory = cards }).AllCards);
        cards.Cards[0] = 0x81;
        cards.Cards[109] = 200;
        Assert.False(OriginalAchievementState.Observe(new GameState { CardInventory = cards }).AllCards);
        cards.Cards[109] = 0xF0;
        cards.ObtainedRareCards[4] = 0;
        Assert.False(OriginalAchievementState.Observe(new GameState { CardInventory = cards }).AllCards);
    }

    [Fact]
    public void MagazineCollectionRequiresAllUniqueOwnedItems()
    {
        NativeItemStock[] items = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray();
        NativeEconomy economy = new() { Version = 1, Rule = NativeEconomy.InitializationRule, InitOutSha256 = new string('0', 64), Items = items, Gil = 99999998, PastGil = 0, EventBankGil72 = 0, EventBankPastGil76 = 0 };
        for (int index = 0; index < 22; index++)
        {
            items[index] = new NativeItemStock((byte)(0xB1 + index), 1);
        }
        Assert.True(OriginalAchievementState.Observe(new GameState { Economy = economy }).MagazineCollection);
        items[21] = items[20];
        Assert.False(OriginalAchievementState.Observe(new GameState { Economy = economy }).MagazineCollection);
        Assert.False(OriginalAchievementState.Observe(new GameState { Economy = economy }).MaximumGil);
        Assert.True(OriginalAchievementState.Observe(new GameState { Economy = economy with { Gil = 99999999 } }).MaximumGil);
    }

    [Fact]
    public void LiveBattleProjectsAcquiredForcesAndCurrentItemsWithoutChangingSavedOwners()
    {
        NativeCharacterVitals savedVitals = MagicSystemFixture.Create();
        NativeCharacterVitals liveVitals = savedVitals.DeepCopy();
        liveVitals.Records[7] = liveVitals.Records[7] with { Experience = 99000 };
        liveVitals.GuardianForces[5] = liveVitals.GuardianForces[5] with { Flags = 2 };
        liveVitals.GuardianForces[6] = liveVitals.GuardianForces[6] with { Flags = 0 };
        NativeItemStock[] savedItems = Enumerable.Repeat(new NativeItemStock(0, 0), NativeEconomy.ItemSlotCount).ToArray();
        ImmutableArray<NativeItemStock> liveItems = [.. savedItems.Select((item, index) => index < 22 ? new NativeItemStock((byte)(0xB1 + index), 1) : item)];
        NativeEconomy economy = new() { Version = 1, Rule = NativeEconomy.InitializationRule, InitOutSha256 = new string('0', 64), Items = savedItems, Gil = NativeEconomy.GilCeiling, PastGil = 0, EventBankGil72 = 0, EventBankPastGil76 = 0 };
        NativeCardInventory cards = NativeCardInventory.CreateNewGame() with { TripleTriadStatistics = new TripleTriadStatistics(78, 0, 0) };
        GameState state = new() { CharacterVitals = savedVitals, Economy = economy, CardInventory = NativeCardInventory.CreateNewGame() };
        BattleLiveObservation battle = new() { Vitals = liveVitals, GuardianForces = [new(5, 0, 100, false), new(6, 100, 100)], Items = liveItems, Cards = cards, OmegaProof = true };

        NativeCharacterVitals expectedVitals = liveVitals.DeepCopy();
        expectedVitals.GuardianForces[6] = expectedVitals.GuardianForces[6] with { Flags = 1 };
        OriginalAchievementProgress expected = OriginalAchievementState.Observe(state with { CharacterVitals = expectedVitals, Economy = economy with { Items = liveItems.ToArray() }, CardInventory = cards }) with { OmegaProof = true };
        Assert.Equal(expected, OriginalAchievementState.ObserveBattle(state, battle));
        Assert.True(expected.MaximumCharacterLevel);
        Assert.True(expected.MaximumGil);
        Assert.True(expected.MagazineCollection);
        Assert.Equal(78, expected.CardWins);
        Assert.Equal(0, liveVitals.GuardianForces[6].Flags);
        Assert.Equal(0, economy.Items[0].ItemId);
        Assert.Equal(OriginalAchievementState.Observe(state), OriginalAchievementState.ObserveBattle(state, new() { Items = default }));

        Assert.Throws<InvalidDataException>(() => OriginalAchievementState.ObserveBattle(state, battle with { GuardianForces = [new(16, 0, 0, false)] }));
        Assert.Throws<InvalidDataException>(() => OriginalAchievementState.ObserveBattle(state, battle with { Items = [] }));
        Assert.Throws<InvalidDataException>(() => OriginalAchievementState.ObserveBattle(state, battle with { Items = liveItems.SetItem(0, null!) }));
        using JsonDocument invalidTutorials = JsonDocument.Parse("""{"Scene":{"UnlockedTutorials":42}}""");
        Assert.Throws<InvalidDataException>(() => OriginalAchievementState.ObserveBattle(state with { EventState = invalidTutorials.RootElement }, battle));
    }

    [Fact]
    public void GuardianForceProgressionValidatesBothWordsAndRejectsDuplicateOrInvalidAbilities()
    {
        NativeCharacterVitals vitals = MagicSystemFixture.Create();
        NativeGuardianForceVital row = vitals.GuardianForces[0];
        ImmutableArray<GuardianForceAbilityProgress> valid = [new(1, true), new(63, true), new(64, false, 255), new(115, false, 0, true)];
        vitals.GuardianForces[0] = row with { Progression = new(true, valid) };
        vitals.Validate();

        foreach (GuardianForceAbilityProgress invalid in new GuardianForceAbilityProgress[] { new(1, false), new(64, false), new(0, false), new(116, true), new(113, false, 256), new(114, true, 0, true), null! })
        {
            vitals.GuardianForces[0] = row with { Progression = new(true, valid.Add(invalid)) };
            Assert.Throws<InvalidDataException>(vitals.Validate);
        }
        vitals.GuardianForces[0] = row with { Progression = new(true, default) };
        Assert.Throws<InvalidDataException>(vitals.Validate);
    }

    [Fact]
    public void PartialWorldKnowledgeAndLanguageDependentMagazineMasksRemainUnknown()
    {
        NativeSavedWorldState world = NativeSavedWorldState.CreateNewGame() with { WorldEventFlags116 = new NativeWorldEventFlags(1UL << 3, 1UL << 3) };
        OriginalAchievementProgress progress = OriginalAchievementState.Observe(new GameState { SavedWorld = world });
        Assert.True(progress.Chocobo);
        Assert.Null(progress.ObelLake);
        NativeEventMemory memory = NativeEventMemory.Empty.Write(304, 2, NativeScalarValue.Exact(0x37FE));
        Assert.Null(OriginalAchievementState.Observe(new GameState { EventMemory = memory }).TimberManiacs);
        Assert.False(OriginalAchievementState.Observe(new GameState { EventMemory = memory }, nativeLanguage12: false).TimberManiacs);
        Assert.True(OriginalAchievementState.Observe(new GameState { EventMemory = memory }, nativeLanguage12: true).TimberManiacs);
        memory = memory.Write(304, 2, NativeScalarValue.Exact(0x3BFD));
        Assert.True(OriginalAchievementState.Observe(new GameState { EventMemory = memory }).TimberManiacs);
        memory = memory.Write(304, 2, NativeScalarValue.Exact(0));
        Assert.False(OriginalAchievementState.Observe(new GameState { EventMemory = memory }).TimberManiacs);
    }

    [Theory]
    [InlineData(0UL, 3UL, false)]
    [InlineData(1UL, 3UL, false)]
    [InlineData(2UL, 3UL, false)]
    [InlineData(3UL, 3UL, true)]
    [InlineData(1UL, 1UL, null)]
    [InlineData(2UL, 2UL, null)]
    public void ObelLakeRequiresBothKnownRewardFlags(ulong rewards, ulong known, bool? completed)
    {
        NativeSavedWorldState world = NativeSavedWorldState.CreateNewGame() with { WorldEventFlags116 = new NativeWorldEventFlags(rewards << 32, known << 32) };
        Assert.Equal(completed, OriginalAchievementState.Observe(new GameState { SavedWorld = world }).ObelLake);
    }

    [Fact]
    public void WinHistoryAndSeedThresholdDoNotUseUiVisibility()
    {
        NativeCardInventory cards = NativeCardInventory.CreateNewGame() with { TripleTriadStatistics = null };
        Assert.Null(OriginalAchievementState.Observe(new GameState { CardInventory = cards }).CardWins);
        cards = cards with { TripleTriadStatistics = new TripleTriadStatistics(99, 0, 0) };
        Assert.Equal(99, OriginalAchievementState.Observe(new GameState { CardInventory = cards }).CardWins);
        cards = cards with { TripleTriadStatistics = new TripleTriadStatistics(100, 0, 0) };
        OriginalAchievementProgress progress = OriginalAchievementState.Observe(new GameState { CardInventory = cards, SeeD = NativeSeeDState.CreateNewGame() with { RankPoints = 3100, SalaryUiEnabled = false } });
        Assert.Equal(100, progress.CardWins);
        Assert.True(progress.MaximumSeeDRank);
    }
}
