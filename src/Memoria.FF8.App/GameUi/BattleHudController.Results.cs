using System.Globalization;
using System.Text.RegularExpressions;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public enum BattleResultPage
{
    Experience,
    Items,
    GuardianForce
}

internal sealed record BattleExperienceResultRow(byte? Row, string Name, bool IsAlive, int Level);

public sealed partial class BattleHudController
{
    private Func<BattleRewardSummary, MenuController>? createGuardianForceLearning;
    private MenuController? guardianForceLearningMenu;
    internal MenuController? GuardianForceLearningMenu => guardianForceLearningMenu;

    public void ConfigureGuardianForceLearning(Func<BattleRewardSummary, MenuController> createMenu)
    {
        createGuardianForceLearning = createMenu;
    }

    private BattleRewardSummary? resultRewards;
    private NativeCharacterVitals? resultVitals;
    private BattleExperienceResultRow[] resultExperienceRows = [];
    private BattleRewardOffer[] resultLoot = [];
    private bool resultInitialized;
    private bool experienceStarted;
    private bool experienceFinished;
    private bool experienceCountSoundPlaying;
    private long experienceSubticks;
    private long experienceTicks;
    private const int ResultAnimationTicksPerSecond = 30;
    private const int ExperienceCountSoundDelay = 2;
    private long resultAgeSubticks = 16 * TimeSpan.TicksPerSecond;
    private long itemTransitionSubticks;
    private int resultItem;
    internal Func<int, int> GuardianPortrait { get; set; } = id => id;
    private readonly BattleResultPager resultGuardianForcePager = new(16);
    private (BattleGuardianForceRewardPresentation Growth, int? AbilityId)[] resultGuardianForceRows = [];
    private bool itemAcknowledged;
    private IReadOnlyList<string?> resultTexts = [];
    private Func<int, string> resultItemDescription = _ => "";
    private Func<int, string> resultAbilityName = id => $"Ability {id}";
    private Func<int, string> resultMagicName = id => $"Magic {id}";
    private Func<string> resultLanguage = () => "en";
    private int refinementUnlockIndex = -1;

    public BattleResultPage ResultPage { get; private set; }
    internal event Action<bool>? ExperienceCountSoundRequested;
    public bool ExperienceCounting => experienceStarted && !experienceFinished;
    public bool ExperienceFinished => experienceFinished;
    internal BattleRewardSummary? ResultRewards
    {
        get
        {
            InitializeResults();
            return resultRewards;
        }
    }
    internal IReadOnlyList<BattleExperienceResultRow> ResultExperienceRows
    {
        get
        {
            InitializeResults();
            return resultExperienceRows;
        }
    }
    internal int ResultItemIndex => resultItem;
    internal IReadOnlyList<BattleRewardOffer> ResultLoot => resultLoot;
    internal bool ItemAcknowledged => itemAcknowledged;
    internal IReadOnlyList<(BattleGuardianForceRewardPresentation Growth, int? AbilityId)> ResultGuardianForceRows => resultGuardianForcePager.Rows(resultGuardianForceRows).ToArray();
    internal double ResultAnimationSeconds => resultAgeSubticks / (double)(ResultAnimationTicksPerSecond * TimeSpan.TicksPerSecond);
    internal int ResultAbilityPoints => ResultRewards is { } rewards ? rewards.AbilityPointsNotice ?? rewards.GuardianForceAbilityPoints.Values.Select(value => (int)value).DefaultIfEmpty().Max() : 0;
    internal float ResultOpacity
    {
        get
        {
            InitializeResults();
            return (float)Math.Clamp(resultAgeSubticks / (16.0 * TimeSpan.TicksPerSecond), 0, 1);
        }
    }

    public void ConfigureResults(IReadOnlyList<string?> texts, Func<int, string>? itemDescription = null, Func<int, string>? abilityName = null, Func<int, string>? magicName = null, Func<string>? language = null)
    {
        resultTexts = texts.ToArray();
        resultItemDescription = itemDescription ?? (_ => "");
        resultAbilityName = abilityName ?? (id => $"Ability {id}");
        resultMagicName = magicName ?? (id => $"Magic {id}");
        resultLanguage = language ?? (() => "en");
    }

    private void InitializeResults()
    {
        if (resultInitialized || session.Outcome is not (BattleOutcome.Victory or BattleOutcome.Escaped))
        {
            return;
        }
        resultRewards = previewRewards?.Invoke();
        resultGuardianForceRows = resultRewards?.GuardianForceGrowth
            .Where(growth => growth.FinalLevel > growth.PreviousLevel || growth.LearnedAbilityIds.Length > 0)
            .SelectMany(growth => growth.LearnedAbilityIds.Length == 0
                ? new[] { (growth, (int?)null) }
                : growth.LearnedAbilityIds.Select(ability => (growth, (int?)ability)))
            .ToArray() ?? [];
        resultVitals = session.MagicVitals;
        IReadOnlyList<byte> reserveRows = resultRewards?.ReserveExperienceRows ?? [];
        resultExperienceRows = Party.Where(actor => reserveRows.Count == 0 || actor.Slot is not null).Select(ExperienceResultRow).ToArray();
        if (resultVitals is { } vitals && reserveRows.Count != 0)
        {
            IReadOnlyDictionary<int, string> names = TextNames();
            resultExperienceRows = [.. resultExperienceRows, .. reserveRows.Select(row =>
            {
                NativeCharacterVital character = vitals.Records[row];
                int subject = GameNames.CharacterSubject(character.CharacterId);
                return new BattleExperienceResultRow(row, names.GetValueOrDefault(subject) ?? GameNames.DefaultName(subject), (character.Status & 1) == 0, vitals.CharacterLevel(character));
            })];
        }
        resultLoot = resultRewards is null ? [] : resultRewards.LootOffers.Length > 0 ? resultRewards.LootOffers.ToArray() : [.. resultRewards.Items.Select(item => new BattleRewardOffer(false, item.Id, item.Count, true)), .. resultRewards.Cards.Select(id => new BattleRewardOffer(true, id, 1, true))];
        resultLoot = NativeBattleResultPresentation.GroupLootOffers(resultLoot);
        resultInitialized = true;
        resultAgeSubticks = 0;
    }

    private void AdvanceResults(TimeSpan elapsed)
    {
        if (session.Outcome is not (BattleOutcome.Victory or BattleOutcome.Escaped))
        {
            return;
        }
        InitializeResults();
        if (guardianForceLearningMenu is { IsOpen: false })
        {
            Complete();
            return;
        }
        long subticks = checked(elapsed.Ticks * ResultAnimationTicksPerSecond);
        resultAgeSubticks = checked(resultAgeSubticks + subticks);
        if (ResultPage == BattleResultPage.Items && itemAcknowledged)
        {
            itemTransitionSubticks = checked(itemTransitionSubticks + subticks);
            int duration = resultItem + 1 < resultLoot.Length ? 16 : 32;
            if (itemTransitionSubticks >= duration * TimeSpan.TicksPerSecond)
            {
                AdvanceResultItem();
            }
        }
        if (ExperienceCounting)
        {
            experienceSubticks = checked(experienceSubticks + subticks);
            long ticks = experienceSubticks / TimeSpan.TicksPerSecond;
            experienceSubticks %= TimeSpan.TicksPerSecond;
            if (ticks > 0)
            {
                AdvanceExperience(ticks);
            }
        }
    }

    private void AdvanceExperience(long ticks, bool skip = false)
    {
        IReadOnlyList<BattleExperienceResultRow> party = ResultExperienceRows;
        var previousLevels = party.Where(actor => CharacterResult(actor) is { } growth && growth.FinalLevel > growth.PreviousLevel)
            .Select(actor => (Actor: actor, Level: DisplayedExperience(actor).Level))
            .ToArray();

        experienceTicks += ticks;
        experienceFinished = skip || party.All(actor => RemainingExperience(actor) == 0);
        if (experienceFinished)
        {
            StopExperienceCountSound();
        }
        else if (experienceTicks >= ExperienceCountSoundDelay && !experienceCountSoundPlaying)
        {
            experienceCountSoundPlaying = true;
            ExperienceCountSoundRequested?.Invoke(true);
        }
        if (previousLevels.Any(previous => DisplayedExperience(previous.Actor).Level > previous.Level))
        {
            SoundRequested?.Invoke(MenuSound.LevelUp);
        }
    }

    internal void StopExperienceCountSound()
    {
        if (experienceCountSoundPlaying)
        {
            experienceCountSoundPlaying = false;
            ExperienceCountSoundRequested?.Invoke(false);
        }
    }

    private static BattleExperienceResultRow ExperienceResultRow(BattleCombatant actor)
    {
        byte? row = actor.MagicRecordId is int id ? checked((byte)id) : null;
        return new(row, actor.Name, actor.IsAlive, actor.Level);
    }

    internal ushort AwardedExperience(BattleCombatant actor) => AwardedExperience(ExperienceResultRow(actor));
    internal BattleCharacterRewardPresentation? CharacterResult(BattleCombatant actor) => CharacterResult(ExperienceResultRow(actor));
    internal uint RemainingExperience(BattleCombatant actor) => RemainingExperience(ExperienceResultRow(actor));
    internal (uint? Total, int Level, uint? Next) DisplayedExperience(BattleCombatant actor) => DisplayedExperience(ExperienceResultRow(actor));

    internal ushort AwardedExperience(BattleExperienceResultRow actor)
    {
        return actor.Row is byte row ? ResultRewards?.CharacterExperience.GetValueOrDefault(row) ?? 0 : (ushort)0;
    }

    internal BattleCharacterRewardPresentation? CharacterResult(BattleExperienceResultRow actor)
    {
        return actor.Row is byte row ? ResultRewards?.CharacterGrowth.FirstOrDefault(growth => growth.Row == row) : null;
    }

    internal uint RemainingExperience(BattleExperienceResultRow actor)
    {
        uint awarded = AwardedExperience(actor);
        NativeCharacterVitals? vitals = resultVitals;
        BattleCharacterRewardPresentation? growth = CharacterResult(actor);
        int maximumLevel = vitals?.MaximumCharacterLevel ?? GameplayLevelRules.DefaultMaximumLevel;
        if (experienceFinished || growth?.PreviousLevel >= maximumLevel)
        {
            return 0;
        }
        long step = 1;
        if (vitals is not null && growth is not null)
        {
            NativeStatCurve curve = vitals.Definitions.Characters[vitals.Records[growth.Row].CharacterId];
            int level = growth.PreviousLevel;
            long lower = NativeStatDefinitions.ExperienceForLevel(level, curve);
            long upper = NativeStatDefinitions.ExperienceForLevel(level + 1, curve);
            step = Math.Max(1, (upper - lower) >> 7);
        }
        long consumed = Math.Min(awarded, experienceTicks * step);
        if (growth?.FinalLevel >= maximumLevel && consumed >= (long)growth.FinalExperience - growth.PreviousExperience)
        {
            return 0;
        }
        return (uint)Math.Max(0, awarded - consumed);
    }

    internal (uint? Total, int Level, uint? Next) DisplayedExperience(BattleExperienceResultRow actor)
    {
        BattleCharacterRewardPresentation? growth = CharacterResult(actor);
        if (growth is null)
        {
            return (null, actor.Level, null);
        }
        int maximumLevel = resultVitals?.MaximumCharacterLevel ?? GameplayLevelRules.DefaultMaximumLevel;
        if (experienceFinished || growth.PreviousLevel >= maximumLevel)
        {
            return (growth.FinalExperience, growth.FinalLevel, growth.ExperienceToNextLevel);
        }
        uint total = growth.PreviousExperience + AwardedExperience(actor) - RemainingExperience(actor);
        if (growth.FinalLevel >= maximumLevel && total >= growth.FinalExperience)
        {
            return (growth.FinalExperience, growth.FinalLevel, 0);
        }
        if (resultVitals is not { } vitals)
        {
            return (total, growth.PreviousLevel, growth.PreviousExperienceToNextLevel);
        }
        NativeStatCurve curve = vitals.Definitions.Characters[vitals.Records[growth.Row].CharacterId];
        int level = NativeStatDefinitions.Level(total, curve, maximumLevel);
        return (total, level, NativeStatDefinitions.ExperienceToNextLevel(total, curve, maximumLevel));
    }

    internal string ResultText(int id, string fallback, int number = 0, string? subject = null)
    {
        string encoded = id < resultTexts.Count && resultTexts[id] is { } text ? text : resultTexts.Count == 0 ? fallback : throw new NotSupportedException($"Battle results require native message {id}.");
        encoded = localizeGlobalMessage?.Invoke(id, encoded) ?? encoded;
        encoded = Regex.Replace(encoded, @"\{(?:Var|Dialog)\s*(35|37|38)\}", _ => subject ?? "");
        encoded = encoded.Replace("{Dialog CardLevel}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal).Replace("{Dialog 32}", number.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        NativeMessageVariables variables = NativeMessageVariables.FromColdProcess().WithWrite(0, number);
        return DialogueTextFormatter.FormatWithPrompts(encoded, battleNames, variables, NativeButtonBindingHint);
    }

    internal string ResultItemName(int index)
    {
        BattleRewardSummary? rewards = ResultRewards;
        if (rewards is null)
        {
            return "";
        }
        BattleRewardOffer offer = resultLoot[index];
        return !offer.IsCard ? itemName(offer.Id) : ResultText(110, "{Var 35} Card", subject: cardName(offer.Id));
    }

    internal string ResultDescription(int index) => index < resultLoot.Length && !resultLoot[index].IsCard ? resultItemDescription(resultLoot[index].Id) : "";
    internal string ResultLearnedAbility(int id) => resultAbilityName(id);

    internal string? ResultRefinementUnlockNotice()
    {
        if (resultRewards is not { RefinementUnlockTemplate: { } template } rewards || (uint)refinementUnlockIndex >= (uint)rewards.RefinementUnlocks.Length)
        {
            return null;
        }
        BattleRefinementUnlock learned = rewards.RefinementUnlocks[refinementUnlockIndex];
        return template.Format(resultLanguage(), new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["guardian"] = guardianForceName(learned.GuardianForceId),
            ["output"] = learned.IsMagic ? resultMagicName(learned.Output) : itemName(learned.Output)
        });
    }

    public void ConfirmResult()
    {
        if (session.Outcome is not (BattleOutcome.Victory or BattleOutcome.Escaped) || completionRequested)
        {
            return;
        }
        if (guardianForceLearningMenu is not null)
        {
            NavigateGuardianForceLearning(MenuInput.Confirm);
            return;
        }
        InitializeResults();
        if (resultAgeSubticks < 16 * TimeSpan.TicksPerSecond)
        {
            return;
        }
        if (ResultPage == BattleResultPage.Experience)
        {
            if (!experienceStarted)
            {
                experienceStarted = true;
                experienceSubticks = 0;
                experienceFinished = ResultExperienceRows.All(actor => RemainingExperience(actor) == 0);
            }
            else if (!experienceFinished)
            {
                SoundRequested?.Invoke(MenuSound.Confirm);
                AdvanceExperience(0, skip: true);
                return;
            }
            else
            {
                ResultPage = BattleResultPage.Items;
                resultAgeSubticks = 0;
            }
        }
        else if (ResultPage == BattleResultPage.Items)
        {
            int count = resultLoot.Length;
            if (count > 0 && !itemAcknowledged)
            {
                itemAcknowledged = true;
                itemTransitionSubticks = 0;
                SoundRequested?.Invoke(MenuSound.ItemUsed);
                return;
            }
            else if (count == 0 || resultItem + 1 < count)
            {
                AdvanceResultItem();
                if (ResultPage == BattleResultPage.GuardianForce)
                {
                    return;
                }
            }
            else
            {
                return;
            }
        }
        else if (ResultPage == BattleResultPage.GuardianForce)
        {
            if (refinementUnlockIndex >= 0)
            {
                if (++refinementUnlockIndex >= (resultRewards?.RefinementUnlocks.Length ?? 0))
                {
                    BeginGuardianForceLearning();
                }
                else
                {
                    resultAgeSubticks = 0;
                }
            }
            else if (resultGuardianForcePager.MoveNext(resultGuardianForceRows.Length))
            {
                resultAgeSubticks = 0;
            }
            else if (resultRewards is { RefinementUnlocks.Length: > 0 })
            {
                refinementUnlockIndex = 0;
                resultAgeSubticks = 0;
            }
            else
            {
                BeginGuardianForceLearning();
            }
        }
        if (!completionRequested)
        {
            SoundRequested?.Invoke(MenuSound.Confirm);
        }
    }

    private void AdvanceResultItem()
    {
        if (++resultItem < resultLoot.Length)
        {
            itemAcknowledged = false;
        }
        else
        {
            BeginGuardianForceResults();
        }
    }

    private void BeginGuardianForceResults()
    {
        if (ResultAbilityPoints > 0 || resultGuardianForceRows.Length > 0)
        {
            ResultPage = BattleResultPage.GuardianForce;
            resultAgeSubticks = 0;
            if (resultGuardianForceRows.Any(row => row.AbilityId.HasValue))
            {
                SoundRequested?.Invoke(MenuSound.GuardianForceAbilityLearned);
            }
            else if (resultGuardianForceRows.Length > 0)
            {
                SoundRequested?.Invoke(MenuSound.LevelUp);
            }
            else
            {
                SoundRequested?.Invoke(MenuSound.ItemUsed);
            }
        }
        else
        {
            BeginGuardianForceLearning();
        }
    }

    private void BeginGuardianForceLearning()
    {
        if (resultRewards is { } rewards && rewards.GuardianForceGrowth.Any(growth => growth.LearnedAbilityIds.Length > 0) && createGuardianForceLearning is not null)
        {
            guardianForceLearningMenu = createGuardianForceLearning(rewards);
        }
        else
        {
            Complete();
        }
    }

    private void NavigateGuardianForceLearning(MenuInput input)
    {
        guardianForceLearningMenu!.Navigate(input);
        if (!guardianForceLearningMenu.IsOpen)
        {
            Complete();
        }
    }
}
