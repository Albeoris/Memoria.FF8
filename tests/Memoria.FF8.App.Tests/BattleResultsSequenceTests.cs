using System.Collections.Immutable;
using System.Globalization;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.App.Tests;

public sealed class BattleResultsSequenceTests
{
    [Fact]
    public void RefinementUnlockResultsShowEachRecipeInOrderWithLocalizedSelectedNames()
    {
        BattleRewardSummary rewards = Summary() with
        {
            GuardianForceGrowth = [new(0, 17, 18, []), new(1, 99, 100, [])],
            RefinementUnlocks = [new(0, 97, 1, 0, 8), new(0, 97, 2, 0, 8), new(1, 108, 141, 1, 141)],
            RefinementUnlockTemplate = new(ImmutableSortedDictionary<string, string>.Empty
                .Add("en", "{guardian} can now refine {output}!")
                .Add("ru", "Теперь {guardian} может создать {output}!"))
        };
        string language = "ru-RU";
        int completions = 0;
        BattleHudController hud = new(Session(), (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards, guardianForceName: id => id == 0 ? "{output} guardian" : "Guardian 1", itemName: _ => "Item output");
        hud.ConfigureResults([], magicName: _ => "Magic output", language: () => language);
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Null(hud.ResultRefinementUnlockNotice());
        Confirm(hud);
        const string firstNotice = "Теперь {output} guardian может создать Magic output!";
        Assert.Equal(firstNotice, hud.ResultRefinementUnlockNotice());
        RecordingCanvas canvas = new();
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        view.Draw(canvas, new UiTheme());
        Assert.Contains(firstNotice, canvas.Texts);
        Confirm(hud);
        Assert.Equal(firstNotice, hud.ResultRefinementUnlockNotice());
        language = "fr-CA";
        Confirm(hud);
        Assert.Equal("Guardian 1 can now refine Item output!", hud.ResultRefinementUnlockNotice());
        Assert.Equal(0, completions);
        Confirm(hud);
        Assert.Null(hud.ResultRefinementUnlockNotice());
        Assert.Equal(1, completions);
    }

    [Fact]
    public void ReserveLevelGainUsesInstalledCurveAndKeepsTheNativeResultsOpenUntilCounted()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeCharacterVital reserve = vitals.Records[1];
        uint threshold = NativeStatDefinitions.ExperienceForLevel(10, vitals.Definitions.Characters[reserve.CharacterId]);
        vitals.Records[1] = reserve with { MemberFlags = 1, Experience = threshold - 1, Status = 0 };
        NativeCharacterVital fighter = vitals.Records[0];
        int fighterLevel = vitals.CharacterLevel(fighter);
        BattleEncounterOccurrence encounter = new("reserve-exp-presentation", 0, new string('A', 64), SceneKind.Field, 0, 0, new string('B', 64), null);
        BattleResult result = new(encounter, BattleOutcome.Victory,
            [new(0, fighter.CharacterId, fighter.HitPoints.Minimum, fighter.HitPoints.Minimum, fighter.Status, fighter.Status, [])], [], [0], [], false, BattleRewardPolicy.NativeCombat,
            [new(0, fighterLevel, BattleDefeatCredit.Unattributed, null, null, false, -1)])
        {
            EnemySlotCount = 1,
            Tuning = new() { ReserveExperienceDivisor = 3 }
        };
        using BattleAssets battleAssets = new(TestResources.GameDirectory);
        BattleEnemyRewardDefinition definition = battleAssets.ReadEnemyRewards(0);
        BattleResultOwners Project() => BattleResultProjection.Apply(result, vitals, assets.ReadNewGameEconomy(), new Dictionary<int, int> { [0] = 0 }, new Dictionary<int, BattleEnemyRewardDefinition> { [0] = definition }, assets.ReadNativeBattleExperienceDefinition(), null, false);
        BattleResultOwners owners = Project();
        ushort award = checked((ushort)(definition.SharedExperience * 4 / 3));
        Assert.True(award > 0);
        Assert.Equal(award, owners.Rewards.CharacterExperience[1]);
        Assert.Equal(threshold - 1 + award, owners.CharacterVitals.Records[1].Experience);
        Assert.Equal(threshold - 1, vitals.Records[1].Experience);
        int completions = 0;
        BattleHudController hud = new(Session(0, vitals), (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => Project().Rewards,
            battleNames: new Dictionary<int, string> { [GameNames.CharacterSubject(reserve.CharacterId)] = "Reserve name" });
        BattleExperienceResultRow row = Assert.Single(hud.ResultExperienceRows, member => member.Row == 1);
        Assert.Equal("Reserve name", row.Name);
        Assert.Equal(9, hud.DisplayedExperience(row).Level);
        Assert.Equal((uint)award, hud.RemainingExperience(row));
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        RecordingCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        Assert.Contains("Reserve name", canvas.Texts);
        Confirm(hud);
        Assert.True(hud.ExperienceCounting);
        Confirm(hud);
        Assert.True(hud.ExperienceFinished);
        Assert.True(hud.DisplayedExperience(row).Level >= 10);
        Assert.Equal(0u, hud.RemainingExperience(row));
        Assert.Equal(0, completions);
    }

    [Theory]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(11, 3)]
    public void Expanded_experience_displays_every_canonical_reward_on_one_screen(int capacity, int columns)
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals().WithExtendedRoster(true);
        byte[] selectedRows = [0, 1, 2, 7, 3, 9, 4, 8, 5, 10, 6];
        byte[] partyRows = selectedRows[..capacity];
        NativeCharacterVital[] records = vitals.Records.Select((record, row) => record with { CharacterId = (byte)row, MemberFlags = 1 }).ToArray();
        vitals = (vitals with { Records = records, CombatParty = partyRows[..3] }).WithBattleParty(partyRows, partyRows.Length);
        BattleCombatantDefinition[] partyDefinitions = partyRows.Select(row => new BattleCombatantDefinition { Id = $"member-{100 + row}", Name = $"Member {row}", IsPlayer = true, MagicRecordId = row, ModelId = row }).ToArray();
        BattleDefinition definition = new() { Combatants = [.. partyDefinitions, new() { Id = "opponent", Name = "Opponent" }], MagicVitals = vitals };
        BattleCharacterRewardPresentation[] growth = partyRows.Select(row => new BattleCharacterRewardPresentation(row, (uint)(1000 + 100 * row), (uint)(1020 + 101 * row), 5, 6, 50, (uint)(200 + row))).ToArray();
        BattleRewardSummary rewards = Summary() with
        {
            CharacterExperience = partyRows.ToDictionary(row => row, row => (ushort)(20 + row)),
            CharacterGrowth = growth
        };
        BattleSession session = BattleHudTestPresentation.Victory(definition, BattleAtbMode.Normal);
        int previews = 0;
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () =>
        {
            previews++;
            return rewards;
        });
        IReadOnlyList<BattleCombatant> party = hud.Party;
        Assert.Equal(partyRows.Select(row => (int?)row), party.Select(actor => actor.MagicRecordId));
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        Settle(hud);
        Assert.All(party, actor => Assert.Equal((uint)rewards.CharacterExperience[(byte)actor.MagicRecordId!.Value], hud.RemainingExperience(actor)));
        if (capacity == 11 && Environment.GetEnvironmentVariable("MEMORIA_FF8_RESULT_UI_OUTPUT") is { Length: > 0 } output)
        {
            Directory.CreateDirectory(output);
            using SkiaSharp.SKBitmap bitmap = new(960, 672);
            using BattlePreviewCanvas preview = new(bitmap, assets.GameDirectory);
            view.Draw(preview, new UiTheme());
            bitmap.SavePng(Path.Combine(output, "experience-11.png"));
        }
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.ExperienceCounting);
        hud.Navigate(MenuInput.Confirm);
        Assert.True(hud.ExperienceFinished);

        Assert.Equal(BattleResultPage.Experience, hud.ResultPage);
        RecordingCanvas canvas = new();
        view.Draw(canvas, new UiTheme());
        var names = canvas.TextDraws.Where(draw => draw.Text.StartsWith("Member ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(party.Select(actor => actor.Name), names.Select(draw => draw.Text));
        Assert.Equal(columns, names.Select(draw => draw.Bounds.X).Distinct().Count());
        UiRect confirm = Assert.Single(canvas.TextDraws, draw => draw.Text.Contains("Confirm", StringComparison.Ordinal)).Bounds;
        for (int index = 0; index < party.Count; index++)
        {
            BattleCharacterRewardPresentation row = Assert.Single(growth, value => value.Row == party[index].MagicRecordId);
            UiRect name = names[index].Bounds;
            UiRect total = Assert.Single(canvas.TextDraws, draw => draw.Text == row.FinalExperience.ToString(CultureInfo.InvariantCulture)).Bounds;
            UiRect next = Assert.Single(canvas.TextDraws, draw => draw.Text == row.ExperienceToNextLevel.ToString(CultureInfo.InvariantCulture)).Bounds;
            float bottom = names.Where(draw => draw.Bounds.X == name.X && draw.Bounds.Y > name.Y).Select(draw => draw.Bounds.Y).DefaultIfEmpty(confirm.Y).Min();
            Assert.InRange(total.Y + total.Height, name.Y, bottom);
            Assert.InRange(next.Y + next.Height, name.Y, bottom);
            if (capacity > 4)
            {
                Assert.True(next.Y >= total.Y + total.Height - 0.01f);
                UiRect totalLabel = Assert.Single(canvas.TextDraws, draw => draw.Text == "Current EXP" && draw.Bounds.Y == total.Y && draw.Bounds.X == name.X).Bounds;
                UiRect nextLabel = Assert.Single(canvas.TextDraws, draw => draw.Text == "Next level" && draw.Bounds.Y == next.Y && draw.Bounds.X == name.X).Bounds;
                Assert.True(totalLabel.X + totalLabel.Width < total.X);
                Assert.True(nextLabel.X + nextLabel.Width < next.X);
                Assert.Contains(canvas.TextDraws, draw => draw.Text == "↑ Lv. 6" && draw.Bounds.Y == name.Y && draw.Bounds.X > name.X + name.Width);
            }
        }
        Assert.Equal(0, completions);
        view.Pointer(confirm.X + confirm.Width / 2, confirm.Y + confirm.Height / 2, true);
        view.Pointer(confirm.X + confirm.Width / 2, confirm.Y + confirm.Height / 2, false);
        Assert.Equal(BattleResultPage.Items, hud.ResultPage);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(1, previews);
        Assert.Equal(1, completions);
    }

    [Fact]
    public void ItemAndCardResultPopupsPlayTheOriginalCueOncePerOffer()
    {
        BattleRewardSummary rewards = Summary() with { LootOffers = [new(false, 1, 2, true), new(true, 4, 1, false)] };
        BattleHudController hud = new(Session(), (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        List<MenuSound> sounds = [];
        hud.SoundRequested += sounds.Add;
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.Items, hud.ResultPage);
        Assert.DoesNotContain(MenuSound.ItemUsed, sounds);
        sounds.Clear();

        Confirm(hud);
        Assert.True(hud.ItemAcknowledged);
        hud.BuildView().Draw(new RecordingCanvas(), new UiTheme());
        Assert.Equal(MenuSound.ItemUsed, Assert.Single(sounds));
        hud.AdvancePresentation(TimeSpan.FromSeconds(0.6));
        Assert.Equal(1, hud.ResultItemIndex);
        Assert.False(hud.ItemAcknowledged);
        Assert.Equal(MenuSound.ItemUsed, Assert.Single(sounds));

        Confirm(hud);
        hud.ConfirmResult();
        hud.BuildView().Draw(new RecordingCanvas(), new UiTheme());
        Assert.Equal(new[] { MenuSound.ItemUsed, MenuSound.ItemUsed }, sounds);
    }

    [Theory]
    [InlineData("finish")]
    [InlineData("skip")]
    [InlineData("teardown")]
    public void ContinuingExperienceStartsOneCountSoundAndReleasesIt(string ending)
    {
        BattleRewardSummary rewards = Summary() with
        {
            CharacterExperience = new Dictionary<byte, ushort> { [0] = 50 },
            CharacterGrowth = [new(0, 980, 1030, 1, 2, 20, 970)]
        };
        BattleHudController hud = new(Session(magicRecordId: 0), (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        List<bool> countSound = [];
        List<MenuSound> cues = [];
        hud.ExperienceCountSoundRequested += countSound.Add;
        hud.SoundRequested += cues.Add;

        Confirm(hud);
        Assert.Empty(countSound);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(35));
        Assert.Empty(countSound);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(65));
        Assert.True(Assert.Single(countSound));

        switch (ending)
        {
            case "finish":
                hud.AdvancePresentation(TimeSpan.FromSeconds(2));
                break;
            case "skip":
                hud.ConfirmResult();
                break;
            case "teardown":
                hud.StopExperienceCountSound();
                break;
        }
        hud.StopExperienceCountSound();

        Assert.Equal(new[] { true, false }, countSound);
        if (ending == "teardown")
        {
            Assert.DoesNotContain(MenuSound.LevelUp, cues);
        }
        else
        {
            Assert.True(hud.ExperienceFinished);
            hud.AdvancePresentation(TimeSpan.FromSeconds(2));
            Assert.Equal(1, cues.Count(cue => cue == MenuSound.LevelUp));
            Assert.Equal(MenuSound.LevelUp, cues[^1]);
        }
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(50, GameplayLevelRules.DefaultMaximumLevel)]
    public void ZeroOrCappedExperienceCommitsWithoutTheCountSound(int awarded, int level)
    {
        BattleRewardSummary rewards = Summary() with
        {
            CharacterExperience = new Dictionary<byte, ushort> { [0] = (ushort)awarded },
            CharacterGrowth = [new(0, 2000, 2000, level, level, 0, 0)]
        };
        BattleHudController hud = new(Session(magicRecordId: 0), (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        List<bool> countSound = [];
        List<MenuSound> cues = [];
        hud.ExperienceCountSoundRequested += countSound.Add;
        hud.SoundRequested += cues.Add;

        Confirm(hud);
        hud.AdvancePresentation(TimeSpan.FromSeconds(2));

        Assert.True(hud.ExperienceFinished);
        Assert.Empty(countSound);
        Assert.DoesNotContain(MenuSound.LevelUp, cues);
    }

    [Fact]
    public void ExperiencePlaysLevelUpWhenTheDisplayedAmountReachesTheThreshold()
    {
        using GameAssets assets = new(TestResources.GameDirectory);
        NativeCharacterVitals vitals = assets.ReadNewGameCharacterVitals();
        NativeStatCurve curve = vitals.Definitions.Characters[vitals.Records[0].CharacterId];
        const int level = 5;
        uint threshold = NativeStatDefinitions.ExperienceForLevel(level + 1, curve);
        uint step = Math.Max(1u, (threshold - NativeStatDefinitions.ExperienceForLevel(level, curve)) >> 7);
        uint before = threshold - 4 * step;
        uint after = threshold + 8 * step;
        BattleRewardSummary rewards = Summary() with
        {
            CharacterExperience = new Dictionary<byte, ushort> { [0] = checked((ushort)(after - before)) },
            CharacterGrowth = [new(0, before, after, level, level + 1, threshold - before, NativeStatDefinitions.ExperienceForLevel(level + 2, curve) - after)]
        };
        BattleHudController hud = new(Session(magicRecordId: 0, vitals: vitals), (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        List<MenuSound> cues = [];
        hud.SoundRequested += cues.Add;

        Confirm(hud);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(100));
        Assert.DoesNotContain(MenuSound.LevelUp, cues);
        hud.AdvancePresentation(TimeSpan.FromMilliseconds(34));
        Assert.True(hud.ExperienceCounting);
        Assert.Equal(MenuSound.LevelUp, cues[^1]);

        hud.AdvancePresentation(TimeSpan.FromSeconds(2));
        Assert.True(hud.ExperienceFinished);
        Assert.Equal(1, cues.Count(cue => cue == MenuSound.LevelUp));
    }

    [Theory]
    [InlineData(false, false, false, MenuSound.ItemUsed)]
    [InlineData(false, true, true, MenuSound.LevelUp)]
    [InlineData(true, true, false, MenuSound.GuardianForceAbilityLearned)]
    [InlineData(true, false, true, MenuSound.GuardianForceAbilityLearned)]
    public void EnteringGuardianSummaryPlaysExactlyOneNotification(bool learned, bool leveled, bool loot, MenuSound expected)
    {
        BattleRewardSummary rewards = Summary() with
        {
            AbilityPointsNotice = 7,
            GuardianForceGrowth = [new(0, 1, (byte)(leveled ? 2 : 1), learned ? [11] : [])],
            LootOffers = loot ? [new(false, 1, 1, true)] : []
        };
        BattleHudController hud = new(Session(), (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        List<MenuSound> cues = [];
        hud.SoundRequested += cues.Add;
        Confirm(hud);
        Confirm(hud);
        Settle(hud);
        if (loot)
        {
            hud.ConfirmResult();
        }
        cues.Clear();

        if (loot)
        {
            hud.AdvancePresentation(TimeSpan.FromSeconds(2));
        }
        else
        {
            hud.ConfirmResult();
        }
        hud.AdvancePresentation(TimeSpan.FromSeconds(2));

        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Equal(expected, Assert.Single(cues));
    }

    [Fact]
    public void ExplicitZeroNoticeSuppressesGuardianSummaryDespiteNonzeroAwards()
    {
        BattleRewardSummary rewards = Summary() with { AbilityPointsNotice = 0, GuardianForceAbilityPoints = new Dictionary<int, ushort> { [0] = 12 } };
        BattleSession session = Session();
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards);

        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.Items, hud.ResultPage);
        Confirm(hud);

        Assert.Equal(1, completions);
        Assert.Equal(0, hud.ResultAbilityPoints);
    }

    [Fact]
    public void ExplicitNoticeRendersWithoutPerGuardianAwards()
    {
        BattleRewardSummary rewards = Summary() with { AbilityPointsNotice = 7 };
        BattleSession session = Session();
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards);
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Settle(hud);
        RecordingCanvas canvas = new();

        hud.BuildView().Draw(canvas, new UiTheme());

        Assert.Contains("Received 7 AP!", canvas.Texts);
        Assert.Empty(hud.ResultGuardianForceRows);
        Assert.Empty(rewards.GuardianForceAbilityPoints);
        Assert.Equal(0, completions);
        Confirm(hud);
        Assert.Equal(1, completions);
    }

    [Fact]
    public void GroupedOffersPreserveFirstOrderByteQuantitiesAndMixedFailure()
    {
        BattleRewardOffer[] original = [new(false, 1, 250, true), new(true, 4, 1, true), new(false, 2, 3, true), new(true, 4, 1, false), new(false, 1, 10, true)];
        BattleRewardOffer[] before = original.ToArray();

        BattleRewardOffer[] grouped = NativeBattleResultPresentation.GroupLootOffers(original);

        Assert.Equal(new BattleRewardOffer[] { new(false, 1, 4, true), new(true, 4, 2, false), new(false, 2, 3, true) }, grouped);
        Assert.Equal(before, original);
    }

    [Fact]
    public void ConfiguredNativeMessagesUseDialogTagsAndFailFastWhenMissing()
    {
        BattleSession session = Session();
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { });
        string?[] messages = new string?[128];
        messages[109] = "Received {Dialog CardLevel} AP!";
        messages[110] = "{Dialog 35} Card";
        hud.ConfigureResults(messages);

        Assert.Equal("Received 7 AP!", hud.ResultText(109, "fallback", 7));
        Assert.Equal("Bite Bug Card", hud.ResultText(110, "fallback", subject: "Bite Bug"));
        Assert.Throws<NotSupportedException>(() => hud.ResultText(23, "fallback"));
    }

    [Fact]
    public void GuardianLevelChangesShareOneSummaryAndOneConfirmation()
    {
        BattleRewardSummary rewards = Summary() with { GuardianForceGrowth = [new(0, 1, 2, []), new(1, 1, 2, [])] };
        BattleSession session = Session();
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards);
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Equal(new[] { 0, 1 }, hud.ResultGuardianForceRows.Select(row => row.Growth.Id));
        hud.ConfirmResult();
        Assert.Equal(0, completions);
        Confirm(hud);
        Assert.Equal(1, completions);
    }

    [Fact]
    public void LearnedGuardiansOpenTheirMenuBeforeTheSingleFinalCompletion()
    {
        BattleRewardSummary rewards = Summary() with { GuardianForceGrowth = [new(0, 1, 2, [11]), new(1, 1, 2, []), new(7, 1, 1, [71])] };
        BattleSession session = Session();
        int completions = 0;
        int menusOpened = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards);
        hud.ConfigureGuardianForceLearning(summary =>
        {
            menusOpened++;
            MenuData data = new();
            foreach (BattleGuardianForceRewardPresentation growth in summary.GuardianForceGrowth.Where(growth => growth.LearnedAbilityIds.Length > 0))
            {
                MenuGuardianForce force = new() { Id = $"gf-{growth.Id}", Name = $"GF {growth.Id}" };
                force.LearningChoices.Add(new(growth.LearnedAbilityIds[0].ToString(), "Completed", Learned: true));
                data.GuardianForces.Add(force);
            }
            MenuController menu = new(() => data);
            menu.OpenBattleLearning(summary.GuardianForceGrowth.Where(growth => growth.LearnedAbilityIds.Length > 0).ToDictionary(growth => $"gf-{growth.Id}", growth => growth.LearnedAbilityIds[0].ToString()));
            return menu;
        });
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Equal(new[] { (0, (int?)11), (1, (int?)null), (7, (int?)71) }, hud.ResultGuardianForceRows.Select(row => (row.Growth.Id, row.AbilityId)));
        Assert.Equal(0, menusOpened);
        Confirm(hud);
        Assert.Equal(1, menusOpened);
        Assert.Equal(0, completions);
        MenuController learning = hud.GuardianForceLearningMenu!;
        Assert.Equal("gf-0", learning.GuardianForce!.Id);
        Assert.Same(learning.BuildView(), hud.BuildView());
        hud.Navigate(MenuInput.PageLeft);
        Assert.Equal("gf-7", learning.GuardianForce!.Id);
        hud.Navigate(MenuInput.Cancel);
        Assert.Equal(1, completions);
        hud.Navigate(MenuInput.Cancel);
        hud.ConfirmResult();
        Assert.Equal(1, completions);
    }

    [Fact]
    public void SixteenLearnedGuardiansShareTwoColumnsAndEightRowsAndOneConfirmation()
    {
        BattleRewardSummary rewards = Summary() with { GuardianForceGrowth = Enumerable.Range(0, 16).Select(id => new BattleGuardianForceRewardPresentation(id, 1, 1, [20 + id])).ToArray() };
        BattleSession session = Session();
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards, guardianForceName: id => $"Guardian {id}");
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Settle(hud);
        RecordingCanvas canvas = new();
        UiView view = hud.BuildView();
        view.Resize(960, 672);

        view.Draw(canvas, new UiTheme());

        var portraits = canvas.Images.Where(image => image.Source.Kind == UiImageKind.GuardianForcePortrait).ToArray();
        Assert.Equal(Enumerable.Range(0, 16), portraits.Select(image => image.Source.Id));
        Assert.Equal(2, portraits.Select(image => image.Bounds.X).Distinct().Count());
        Assert.Equal(8, portraits.Select(image => image.Bounds.Y).Distinct().Count());
        Assert.All(portraits.GroupBy(image => image.Bounds.X), column => Assert.Equal(8, column.Count()));
        Assert.All(portraits.GroupBy(image => image.Bounds.Y), row => Assert.Equal(2, row.Count()));
        var levels = canvas.TextDraws.Where(draw => draw.Text == "Lv. 1").ToArray();
        var abilities = canvas.TextDraws.Where(draw => draw.Text.StartsWith("Ability ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(16, levels.Length);
        Assert.Equal(16, abilities.Length);
        Assert.Equal(2, levels.Select(draw => draw.Bounds.X).Distinct().Count());
        Assert.Equal(2, abilities.Select(draw => draw.Bounds.X).Distinct().Count());
        for (int index = 0; index < portraits.Length; index++)
        {
            Assert.Equal(levels[index].Bounds.Y, abilities[index].Bounds.Y);
            Assert.True(levels[index].Bounds.X > portraits[index].Bounds.X);
            Assert.True(abilities[index].Bounds.X > levels[index].Bounds.X + levels[index].Bounds.Width);
        }
        Assert.All(portraits, portrait =>
        {
            Assert.True(portrait.Bounds.Width > 0);
            Assert.True(portrait.Bounds.Height > 0);
            Assert.InRange(portrait.Bounds.X, 0, 960 - portrait.Bounds.Width);
            Assert.InRange(portrait.Bounds.Y, 0, 672 - portrait.Bounds.Height);
        });
        Assert.DoesNotContain(canvas.Texts, text => text.StartsWith("Guardian ", StringComparison.Ordinal));
        Assert.All(Enumerable.Range(20, 16), ability => Assert.Contains(canvas.Texts, text => text.Contains($"Ability {ability}", StringComparison.Ordinal)));
        Assert.Equal(0, completions);
        Confirm(hud);
        Assert.Equal(1, completions);
        Confirm(hud);
        Assert.Equal(1, completions);
    }

    [Fact]
    public void LearnedSummaryPreservesEveryAbilityAcrossPages()
    {
        int[] abilities = Enumerable.Range(20, 18).ToArray();
        BattleRewardSummary rewards = Summary() with { GuardianForceGrowth = [new(7, 1, 1, abilities)] };
        BattleSession session = Session();
        int completions = 0;
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, () => completions++, previewRewards: () => rewards);
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Equal(abilities.Take(16).Select(ability => (7, (int?)ability)), hud.ResultGuardianForceRows.Select(row => (row.Growth.Id, row.AbilityId)));

        Confirm(hud);

        Assert.Equal(BattleResultPage.GuardianForce, hud.ResultPage);
        Assert.Equal(abilities.Skip(16).Select(ability => (7, (int?)ability)), hud.ResultGuardianForceRows.Select(row => (row.Growth.Id, row.AbilityId)));
        Assert.Equal(0f, hud.ResultOpacity);
        hud.ConfirmResult();
        Assert.Equal(0, completions);
        Confirm(hud);
        Assert.Equal(1, completions);
    }

    [Fact]
    public void MixedGuardianSummaryAlignsRowsAndAnimatesOnlyLearnedAbilitiesAndIncreasedLevels()
    {
        BattleRewardSummary rewards = Summary() with
        {
            AbilityPointsNotice = 7,
            GuardianForceGrowth = [new(0, 1, 2, [20, 21]), new(1, 3, 3, [22]), new(2, 4, 5, []), new(3, 6, 6, [])]
        };
        BattleSession session = Session();
        BattleHudController hud = new(session, (_, _) => { }, () => { }, () => { }, previewRewards: () => rewards);
        Confirm(hud);
        Confirm(hud);
        Confirm(hud);
        Settle(hud);
        Assert.Equal(new[] { (0, (int?)20), (0, (int?)21), (1, (int?)22), (2, (int?)null) }, hud.ResultGuardianForceRows.Select(row => (row.Growth.Id, row.AbilityId)));
        UiView view = hud.BuildView();
        view.Resize(960, 672);
        RecordingCanvas first = new();
        view.Draw(first, new UiTheme());
        hud.AdvancePresentation(TimeSpan.FromSeconds(0.25));
        RecordingCanvas later = new();
        view.Draw(later, new UiTheme());

        Assert.Contains("Received 7 AP!", first.Texts);
        Assert.DoesNotContain("Lv. 6", first.Texts);
        Assert.Equal(4, first.Images.Count(image => image.Source.Kind == UiImageKind.GuardianForcePortrait));
        Assert.Equal(3, first.TextDraws.Count(draw => draw.Text == "↑"));
        Assert.Equal(2, first.TextDraws.Count(draw => draw.Text == "Lv. 2"));
        Assert.Single(first.TextDraws, draw => draw.Text == "Lv. 3");
        Assert.Single(first.TextDraws, draw => draw.Text == "Lv. 5");
        foreach (var portrait in first.Images.Where(image => image.Source.Kind == UiImageKind.GuardianForcePortrait))
        {
            var level = Assert.Single(first.TextDraws, draw => draw.Text.StartsWith("Lv. ", StringComparison.Ordinal) && draw.Bounds.Y >= portrait.Bounds.Y && draw.Bounds.Y < portrait.Bounds.Y + portrait.Bounds.Height);
            Assert.True(level.Bounds.X > portrait.Bounds.X);
        }
        foreach (string text in new[] { "Ability 20", "Ability 21", "Ability 22", "Lv. 2", "Lv. 5", "↑" })
        {
            UiColor[] before = first.TextDraws.Where(draw => draw.Text == text).Select(draw => draw.Color).ToArray();
            UiColor[] after = later.TextDraws.Where(draw => draw.Text == text).Select(draw => draw.Color).ToArray();
            Assert.NotEmpty(before);
            Assert.Equal(before.Length, after.Length);
            Assert.All(before.Zip(after), pair => Assert.NotEqual(pair.First, pair.Second));
        }
        foreach (string text in new[] { "Lv. 3", "Received 7 AP!" })
        {
            Assert.Equal(first.TextDraws.Where(draw => draw.Text == text).Select(draw => draw.Color), later.TextDraws.Where(draw => draw.Text == text).Select(draw => draw.Color));
        }
    }

    private static BattleRewardSummary Summary()
    {
        return new BattleRewardSummary(new Dictionary<byte, ushort>(), new Dictionary<byte, ushort>(), new Dictionary<int, ushort>(), [], []);
    }

    private static BattleSession Session(int? magicRecordId = null, NativeCharacterVitals? vitals = null)
    {
        return BattleHudTestPresentation.Victory(new BattleDefinition { Combatants = [new() { Id = "party-0", Name = "Squall", IsPlayer = true, MagicRecordId = magicRecordId }, new() { Id = "enemy-0", Name = "Bite Bug" }], MagicVitals = vitals }, BattleAtbMode.Normal);
    }

    private static void Settle(BattleHudController hud)
    {
        double frames = (1 - hud.ResultOpacity) * 16;
        if (frames > 0)
        {
            hud.AdvancePresentation(TimeSpan.FromTicks((long)Math.Ceiling(frames * TimeSpan.TicksPerSecond / BattlePresentationTiming.CallbacksPerSecond)));
        }
    }

    private static void Confirm(BattleHudController hud)
    {
        Settle(hud);
        hud.ConfirmResult();
    }

    private sealed class RecordingCanvas : IUiCanvas
    {
        public List<string> Texts { get; } = [];
        public List<(string Text, UiRect Bounds, UiColor Color)> TextDraws { get; } = [];
        public List<(UiImageSource Source, UiRect Bounds)> Images { get; } = [];

        public UiSize MeasureText(string text, float fontSize, float maximumWidth)
        {
            return new UiSize(Math.Min(maximumWidth, text.Length * fontSize / 2), fontSize);
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color)
        {
            Texts.Add(text);
            TextDraws.Add((text, bounds, color));
        }

        public void Text(string text, float fontSize, UiRect bounds, UiColor color, UiAlignment verticalAlignment)
        {
            Text(text, fontSize, bounds, color);
        }

        public void Fill(UiRect bounds, UiColor color)
        {
        }

        public void Image(UiImageSource source, UiRect bounds)
        {
            Images.Add((source, bounds));
        }

        public void MenuPointer(UiRect bounds)
        {
        }

        public void Line(float x1, float y1, float x2, float y2, UiColor color, float thickness)
        {
        }

        public void PushClip(UiRect bounds)
        {
        }

        public void PopClip()
        {
        }
    }
}
