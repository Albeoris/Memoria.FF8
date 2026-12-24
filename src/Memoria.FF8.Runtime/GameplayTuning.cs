using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Save-owned optional numeric rules, independent of the resource package that requested them.</summary>
public sealed record GameplayTuning : IJsonOnDeserialized
{
    public int DrawBonus { get; init; }
    public int ApMultiplier { get; init; } = 1;
    public int ExperienceMultiplier { get; init; } = 1;
    public int GuardianExperienceMultiplier { get; init; } = 1;
    public bool UnlimitedMagic { get; init; }
    /// <summary>Equipped HP/Str/Vit/Mag/Spr Bonus abilities scale with current level instead of granting permanent growth.</summary>
    public bool LevelBasedStatBonuses { get; init; }
    /// <summary>The default retains native per-action primary caps; other values override the primary damage cap.</summary>
    public int MaximumDamage { get; init; } = 9999;
    public RareItemProbabilities RareItem { get; init; } = new();
    public bool UnrestrictedScanRotation { get; init; }
    public bool UseStandardScan { get; init; }
    public bool RevealScanAffinities { get; init; }
    public bool UseExpandedEnemyTypes { get; init; }
    public bool UseRegularRenzokukenAgainstStoppedTargets { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CountFieldItemTransfers { get; init; }
    public int? SharedExperienceScaleLimit { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IndividualBattleExperience { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ReserveExperienceDivisor { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool GuardianExperienceBelowOwnerLevel { get; init; }
    public NativeSharedExperienceRule? SharedExperienceOnDefeat { get; init; }
    public uint ExperienceBoostPassiveMask { get; init; }
    public uint ExperienceBlockPassiveMask { get; init; }
    public bool UseSavedExperienceSetting { get; init; }
    public int? MugRateGuardianForce { get; init; }
    public int MugRateGuardianForceMultiplier { get; init; } = 2;
    public int? GuaranteedMugCharacter { get; init; }
    public int? DuelTimerWeapon { get; init; }
    public int DuelTimerRawBonus { get; init; }
    public ushort DuelManualLearnedMask { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int DuelChordWindowPolls { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HonorDuelFinisherFlag { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DisablePauseDuringDuel { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ForceLimitOncePerTurn { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AiAddRandomOnOperand203 { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool UseCrtBattleRandom { get; init; }
    public bool ShowStatusImmunityFeedback { get; init; }
    public int? MultiItemCommand { get; init; }
    public NativeSlotsPolicy? Slots { get; init; }
    public int? ShotTimerWeapon { get; init; }
    public int ShotTimerRawBonus { get; init; }
    public int? CrisisLevelOneGuardianForce { get; init; }
    public byte? ScanHiddenHpModel { get; init; }
    public NativeCardRateRule? CardRate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ProtectedCommonCardMaximumId { get; init; }
    public bool UseTripleTriadTurnClock { get; init; }
    public bool UseTripleTriadRandomLevel { get; init; }
    public bool PresentTargetlessActionFailure { get; init; }
    public bool ConsumeReflectOnBounce { get; init; }
    public bool UseSummonItemPowerForGuardianRecovery { get; init; }
    public bool UsePreMitigationReturnDamage { get; init; }
    public bool UsePoisonElementalAffinity { get; init; }
    public NativeEscapeHealthRule? EscapeHealth { get; init; }
    public NativeDevourHpRule? DevourHp { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeHealingStatRule? HealingStat { get; init; }
    public int PermanentStatIncrement { get; init; } = 1;
    public int BattleMinorRevivalDivisor { get; init; } = 8;
    public int FieldMagicRevivalDivisor { get; init; } = 8;
    public int FieldItemRevivalDivisor { get; init; } = 8;
    public byte AngeloSearchSuccessText { get; init; } = 64;
    public int? DeathResistanceGuardianForce { get; init; }
    public int DeathResistanceBonus { get; init; }

    [JsonInclude, JsonExtensionData]
    internal Dictionary<string, JsonElement>? UnrecognizedProperties { get; private set; }
    private bool HasLegacyStatusStatTuning { get; set; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        HasLegacyStatusStatTuning = LegacyStatusStatSnapshot.HasSourceSpecificPercentages(UnrecognizedProperties);
        UnrecognizedProperties = null;
    }

    public void RequireCurrentBattleStatusRules()
    {
        if (HasLegacyStatusStatTuning)
        {
            throw new InvalidDataException("This battle snapshot uses source-specific stat rules. Migrate it explicitly to battle-owned status stat modifiers.");
        }
    }

    internal GameplayTuning DiscardLegacyStatusStatTuning()
    {
        return HasLegacyStatusStatTuning ? this with { HasLegacyStatusStatTuning = false } : this;
    }

    public bool Equals(GameplayTuning? other)
    {
        return other is not null && DrawBonus == other.DrawBonus && ApMultiplier == other.ApMultiplier && ExperienceMultiplier == other.ExperienceMultiplier && GuardianExperienceMultiplier == other.GuardianExperienceMultiplier && UnlimitedMagic == other.UnlimitedMagic && LevelBasedStatBonuses == other.LevelBasedStatBonuses && MaximumDamage == other.MaximumDamage && RareItem == other.RareItem && UnrestrictedScanRotation == other.UnrestrictedScanRotation && UseStandardScan == other.UseStandardScan && RevealScanAffinities == other.RevealScanAffinities && UseExpandedEnemyTypes == other.UseExpandedEnemyTypes && UseRegularRenzokukenAgainstStoppedTargets == other.UseRegularRenzokukenAgainstStoppedTargets && CountFieldItemTransfers == other.CountFieldItemTransfers && SharedExperienceScaleLimit == other.SharedExperienceScaleLimit && SharedExperienceOnDefeat == other.SharedExperienceOnDefeat && IndividualBattleExperience == other.IndividualBattleExperience && ReserveExperienceDivisor == other.ReserveExperienceDivisor && GuardianExperienceBelowOwnerLevel == other.GuardianExperienceBelowOwnerLevel && ExperienceBoostPassiveMask == other.ExperienceBoostPassiveMask && ExperienceBlockPassiveMask == other.ExperienceBlockPassiveMask && UseSavedExperienceSetting == other.UseSavedExperienceSetting && MugRateGuardianForce == other.MugRateGuardianForce && MugRateGuardianForceMultiplier == other.MugRateGuardianForceMultiplier && GuaranteedMugCharacter == other.GuaranteedMugCharacter && DuelTimerWeapon == other.DuelTimerWeapon && DuelTimerRawBonus == other.DuelTimerRawBonus && DuelManualLearnedMask == other.DuelManualLearnedMask && DuelChordWindowPolls == other.DuelChordWindowPolls && HonorDuelFinisherFlag == other.HonorDuelFinisherFlag && DisablePauseDuringDuel == other.DisablePauseDuringDuel && ForceLimitOncePerTurn == other.ForceLimitOncePerTurn && AiAddRandomOnOperand203 == other.AiAddRandomOnOperand203 && UseCrtBattleRandom == other.UseCrtBattleRandom && ShowStatusImmunityFeedback == other.ShowStatusImmunityFeedback && MultiItemCommand == other.MultiItemCommand && Slots == other.Slots && ShotTimerWeapon == other.ShotTimerWeapon && ShotTimerRawBonus == other.ShotTimerRawBonus && CrisisLevelOneGuardianForce == other.CrisisLevelOneGuardianForce && ScanHiddenHpModel == other.ScanHiddenHpModel && CardRate == other.CardRate && ProtectedCommonCardMaximumId == other.ProtectedCommonCardMaximumId && UseTripleTriadTurnClock == other.UseTripleTriadTurnClock && UseTripleTriadRandomLevel == other.UseTripleTriadRandomLevel && PresentTargetlessActionFailure == other.PresentTargetlessActionFailure && ConsumeReflectOnBounce == other.ConsumeReflectOnBounce && UseSummonItemPowerForGuardianRecovery == other.UseSummonItemPowerForGuardianRecovery && UsePreMitigationReturnDamage == other.UsePreMitigationReturnDamage && UsePoisonElementalAffinity == other.UsePoisonElementalAffinity && EscapeHealth == other.EscapeHealth && DevourHp == other.DevourHp && HealingStat == other.HealingStat && PermanentStatIncrement == other.PermanentStatIncrement && BattleMinorRevivalDivisor == other.BattleMinorRevivalDivisor && FieldMagicRevivalDivisor == other.FieldMagicRevivalDivisor && FieldItemRevivalDivisor == other.FieldItemRevivalDivisor && AngeloSearchSuccessText == other.AngeloSearchSuccessText && DeathResistanceGuardianForce == other.DeathResistanceGuardianForce && DeathResistanceBonus == other.DeathResistanceBonus;
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(DrawBonus);
        hash.Add(ApMultiplier);
        hash.Add(ExperienceMultiplier);
        hash.Add(GuardianExperienceMultiplier);
        hash.Add(UnlimitedMagic);
        hash.Add(LevelBasedStatBonuses);
        hash.Add(MaximumDamage);
        hash.Add(RareItem);
        hash.Add(UnrestrictedScanRotation);
        hash.Add(UseStandardScan);
        hash.Add(RevealScanAffinities);
        hash.Add(UseExpandedEnemyTypes);
        hash.Add(UseRegularRenzokukenAgainstStoppedTargets);
        hash.Add(CountFieldItemTransfers);
        hash.Add(SharedExperienceScaleLimit);
        hash.Add(SharedExperienceOnDefeat);
        hash.Add(IndividualBattleExperience);
        hash.Add(ReserveExperienceDivisor);
        hash.Add(GuardianExperienceBelowOwnerLevel);
        hash.Add(ExperienceBoostPassiveMask);
        hash.Add(ExperienceBlockPassiveMask);
        hash.Add(UseSavedExperienceSetting);
        hash.Add(MugRateGuardianForce);
        hash.Add(MugRateGuardianForceMultiplier);
        hash.Add(GuaranteedMugCharacter);
        hash.Add(DuelTimerWeapon);
        hash.Add(DuelTimerRawBonus);
        hash.Add(DuelManualLearnedMask);
        hash.Add(DuelChordWindowPolls);
        hash.Add(HonorDuelFinisherFlag);
        hash.Add(DisablePauseDuringDuel);
        hash.Add(ForceLimitOncePerTurn);
        hash.Add(AiAddRandomOnOperand203);
        hash.Add(UseCrtBattleRandom);
        hash.Add(ShowStatusImmunityFeedback);
        hash.Add(MultiItemCommand);
        hash.Add(Slots);
        hash.Add(ShotTimerWeapon);
        hash.Add(ShotTimerRawBonus);
        hash.Add(CrisisLevelOneGuardianForce);
        hash.Add(ScanHiddenHpModel);
        hash.Add(CardRate);
        hash.Add(ProtectedCommonCardMaximumId);
        hash.Add(UseTripleTriadTurnClock);
        hash.Add(UseTripleTriadRandomLevel);
        hash.Add(PresentTargetlessActionFailure);
        hash.Add(ConsumeReflectOnBounce);
        hash.Add(UseSummonItemPowerForGuardianRecovery);
        hash.Add(UsePreMitigationReturnDamage);
        hash.Add(UsePoisonElementalAffinity);
        hash.Add(EscapeHealth);
        hash.Add(DevourHp);
        hash.Add(HealingStat);
        hash.Add(PermanentStatIncrement);
        hash.Add(BattleMinorRevivalDivisor);
        hash.Add(FieldMagicRevivalDivisor);
        hash.Add(FieldItemRevivalDivisor);
        hash.Add(AngeloSearchSuccessText);
        hash.Add(DeathResistanceGuardianForce);
        hash.Add(DeathResistanceBonus);
        return hash.ToHashCode();
    }

    public void Validate()
    {
        if (DrawBonus is < 0 or > 100 || ApMultiplier is < 0 or > 100 || ExperienceMultiplier is < 0 or > 100 || GuardianExperienceMultiplier is < 0 or > 100 || MaximumDamage is < 0 or > 100000 || RareItem is null)
        {
            throw new InvalidDataException("Gameplay rule values exceed their supported ranges.");
        }
        if (ReserveExperienceDivisor is < 1 or > 60000)
        {
            throw new InvalidDataException("The reserve experience divisor must be between 1 and 60000.");
        }
        if (SharedExperienceScaleLimit is < 1 or > 60000)
        {
            throw new InvalidDataException("A shared experience scale limit ranges from 1 to 60000.");
        }
        if (!ValidPassiveMask(ExperienceBoostPassiveMask) || !ValidPassiveMask(ExperienceBlockPassiveMask) || (ExperienceBoostPassiveMask & ExperienceBlockPassiveMask) != 0)
        {
            throw new InvalidDataException("Character experience requires distinct native passive flags.");
        }
        if (MugRateGuardianForce is < 0 or >= 16 || MugRateGuardianForceMultiplier is < 1 or > 8 || GuaranteedMugCharacter is < 0 or > 10)
        {
            throw new InvalidDataException("Mug modifiers require a Guardian Force ID, a bounded multiplier and a supported character ID when specified.");
        }
        if (DuelTimerWeapon is < 0 or > byte.MaxValue || DuelTimerRawBonus is < 0 or > 63 || (DuelManualLearnedMask & ~0x3FF) != 0 || DuelChordWindowPolls is < 0 or > 8)
        {
            throw new InvalidDataException("Duel rules require a weapon ID, a bounded timer bonus, supported technique flags and a chord window of 0 to 8 polls.");
        }
        if (ShotTimerWeapon is < 0 or > byte.MaxValue || ShotTimerRawBonus is < 0 or > 63 || CrisisLevelOneGuardianForce is < 0 or >= 16)
        {
            throw new InvalidDataException("Shot and crisis rules require an original weapon or Guardian Force ID and a bounded timer bonus.");
        }
        if (PermanentStatIncrement is < 1 or > 255)
        {
            throw new InvalidDataException("Permanent level-up and Devour stat increments range from 1 to 255.");
        }
        if (BattleMinorRevivalDivisor is < 1 or > 16 || FieldMagicRevivalDivisor is < 1 or > 16 || FieldItemRevivalDivisor is < 1 or > 16)
        {
            throw new InvalidDataException("Minor revival HP divisors range from 1 to 16.");
        }
        if (DeathResistanceGuardianForce is < 0 or > 15 || DeathResistanceBonus is < 0 or > byte.MaxValue)
        {
            throw new InvalidDataException("Death resistance requires an original Guardian Force ID and a bonus from 0 to 255.");
        }
        CardRate?.Validate();
        if (ProtectedCommonCardMaximumId is < 0 or >= NativeCardInventory.CommonCardCount)
        {
            throw new InvalidDataException("Last-copy protection requires a common native card ID.");
        }
        EscapeHealth?.Validate();
        if (MultiItemCommand is <= 0 or 4 or >= 39)
        {
            throw new InvalidDataException("A multi-item command requires a distinct native menu command.");
        }
        DevourHp?.Validate();
        HealingStat?.Validate();
        RareItem.Validate();
        SharedExperienceOnDefeat?.Validate();
        Slots?.Validate();
    }

    private static bool ValidPassiveMask(uint mask)
    {
        return mask == 0 || System.Numerics.BitOperations.IsPow2(mask) && mask <= 0x800000;
    }

    public bool SuppressesCharacterExperience(uint? savedOptions)
    {
        return UseSavedExperienceSetting && unchecked((byte)((savedOptions ?? throw new InvalidDataException("Character experience requires the captured saved experience setting.")) >> 8)) == 1;
    }
}

/// <summary>Percentages for the four Rare Item selection slots. The original 256-value random clock is retained.</summary>
public sealed record RareItemProbabilities
{
    public decimal First { get; init; } = 50m;
    public decimal Second { get; init; } = 44.53125m;
    public decimal Third { get; init; } = 5.46875m;
    public decimal Fourth { get; init; }

    public void Validate()
    {
        if (First is < 0 or > 100 || Second is < 0 or > 100 || Third is < 0 or > 100 || Fourth is < 0 or > 100 || First + Second + Third + Fourth != 100m)
        {
            throw new InvalidDataException("Rare Item probabilities must be nonnegative percentages totaling 100%.");
        }
    }

    public sbyte Select(byte sample)
    {
        Validate();
        decimal value = sample * 100m;
        return value < First * 256m ? (sbyte)0 : value < (First + Second) * 256m ? (sbyte)1 : value < (First + Second + Third) * 256m ? (sbyte)2 : (sbyte)3;
    }
}
