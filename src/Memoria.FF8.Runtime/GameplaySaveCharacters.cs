using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record GameplaySaveGuardianForceIdentityBinding(int Ability, string Id);
public sealed record GameplaySaveGuardianForceIdentity(string KernelSha256, string InitializationSha256, ImmutableArray<GameplaySaveGuardianForceIdentityBinding> Extensions)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableSortedDictionary<int, string>? DefinitionFingerprints { get; init; }
    public bool Translated { get; init; } = true;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CompleteBehavior { get; init; }
}

public sealed record AdditionalGuardianForceProgress([property: JsonRequired] string Id, [property: JsonRequired] GameplaySaveGuardianForce Guardian, [property: JsonRequired] int? AssignedRow, [property: JsonRequired] ushort[] Compatibility)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AutoDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CustomName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AwaitingName { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<GameplaySaveGuardianForceIdentityBinding> AbilityKeys { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? NativeId { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GuardianDefinition? Definition { get; init; }

    internal void Validate(int recordCount)
    {
        if (!SavedStockIdentity.IsNamespaced(Id) || Guardian is null || AssignedRow is int row && (uint)row >= recordCount || Compatibility is null || Compatibility.Length != recordCount || NativeId is < 0 or >= 16 || Definition is not null && (Definition.Id != Id || Definition.NativeId != NativeId))
        {
            throw new InvalidDataException("A saved Guardian Force requires its identity, character ownership and compatibility records.");
        }
        if (CustomName is not null && (NativeId.HasValue || !GameNames.IsValidDraft(CustomName) || string.IsNullOrWhiteSpace(CustomName) || CustomName != CustomName.Trim()))
        {
            throw new InvalidDataException("A saved additional Guardian Force requires a valid custom name.");
        }
        if (!AbilityKeys.IsDefaultOrEmpty && (AbilityKeys.Any(binding => binding is null || binding.Ability is < NativeGuardianForceAbilityExtension.FirstAbility or >= NativeGuardianForceAbilityExtension.EndAbility || !EngineGuardianAbilities.IsKnown(binding.Id)) || AbilityKeys.Select(binding => binding.Id).Distinct().Count() != AbilityKeys.Length || AbilityKeys.Select(binding => binding.Ability).Distinct().Count() != AbilityKeys.Length))
        {
            throw new InvalidDataException("A saved Guardian Force requires unique registered ability keys and slots.");
        }
        Definition?.Validate();
        Guardian.Validate();
    }
}

/// <summary>Character progression without installed stat tables, model data or native allocation identities.</summary>
public sealed record GameplaySaveCharacters
{
    [JsonRequired]
    public required NativeCharacterVital[] Records { get; init; }
    [JsonRequired]
    public required byte[] CombatParty { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? AdditionalCombatParty { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableSortedDictionary<byte, byte>? AdditionalCombatPartyMinimumCapacities { get; init; }
    [JsonRequired]
    public required bool DreamEnabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ExtendedRosterEnabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ushort? NewGamePlusPermanentGuests { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableSortedDictionary<byte, uint>? NewGamePlusDreamExperienceBackup { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableSortedDictionary<byte, NewGamePlusDreamMagicBank>? NewGamePlusDreamMagicBackup { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<NativeMagicStock>? NewGamePlusDreamMagicExtensionBackup { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? ExtendedRosterPartyBeforeDream { get; init; }
    [JsonRequired]
    public required GameplaySaveGuardianForce[] GuardianForces { get; init; }
    [JsonRequired]
    public required byte[] DreamWeapons { get; init; }
    [JsonRequired]
    public required byte[] JunctionPartyBackup { get; init; }
    [JsonRequired]
    public required GameplaySaveMagic Magic { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplaySaveGuardianForceIntent? GuardianForceIntent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplaySaveGuardianForceRecovery? PendingGuardianForceRecovery { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GameplaySaveGuardianForceIdentity? GuardianForceIdentity { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdditionalGuardianForceProgress[]? AdditionalGuardianForces { get; init; }

    public static GameplaySaveCharacters Capture(NativeCharacterVitals source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.LegacyGuardianForceRows.HasValue)
        {
            throw new InvalidOperationException("Gameplay character saves require the selected original GF definitions.");
        }
        source.Validate();
        AdditionalGuardianForceProgress[] additions = source.CaptureAdditionalGuardianForces();
        source = source.WithoutAdditionalGuardianForces();
        source = GameplaySaveGuardianForceAdapter.PrepareCapture(source.WithoutPartyAbilityJunctions(), out GameplaySaveGuardianForceRecovery? recovery);
        GameplaySaveCharacters result = new()
        {
            Records = source.Records.Select(record => record.WithBonusSources(record.Growth.Sources)).ToArray(),
            CombatParty = source.CombatParty,
            AdditionalCombatParty = source.AdditionalCombatParty,
            AdditionalCombatPartyMinimumCapacities = source.AdditionalCombatPartyMinimumCapacities,
            DreamEnabled = source.DreamEnabled,
            ExtendedRosterEnabled = source.ExtendedRosterEnabled,
            NewGamePlusPermanentGuests = source.NewGamePlusPermanentGuests,
            NewGamePlusDreamExperienceBackup = source.NewGamePlusDreamExperienceBackup,
            NewGamePlusDreamMagicBackup = source.NewGamePlusDreamMagicBackup,
            NewGamePlusDreamMagicExtensionBackup = source.NewGamePlusDreamMagicExtensionBackup,
            ExtendedRosterPartyBeforeDream = source.ExtendedRosterPartyBeforeDream,
            GuardianForces = source.GuardianForces.Select((gf, id) => GameplaySaveGuardianForce.Capture(gf) with { AbilityBindings = source.MenuDefinitions.ResolveLearning(id).Select(rule => rule.Ability).ToImmutableArray() }).ToArray(),
            DreamWeapons = source.DreamWeapons,
            JunctionPartyBackup = source.JunctionPartyBackup,
            Magic = GameplaySaveMagic.Capture(source.MagicSystem) with { SpellIdentities = source.SpellIdentities },
            GuardianForceIntent = GameplaySaveGuardianForceIntent.Capture(source),
            PendingGuardianForceRecovery = recovery,
            AdditionalGuardianForces = additions.Length == 0 ? null : additions,
            GuardianForceIdentity = GameplaySaveGuardianForceProfiles.Capture(source)
        };
        result.Validate();
        return GameplaySaveCodec.Detach(result);
    }

    /// <summary>Combines saved progression with current installed definitions; it does not initialize a scene or execute scripts.</summary>
    public NativeCharacterVitals Restore(NativeCharacterVitals installed, RareItemProbabilities? savedRareItem = null)
    {
        ArgumentNullException.ThrowIfNull(installed);
        installed.Validate();
        NativeCharacterVitals installedGuardians = installed;
        installed = installed.WithoutAdditionalGuardianForces();
        Validate();
        GameplaySaveCharacters detached = GameplaySaveCodec.Detach(this);
        detached = detached.Magic.TransferStock(detached, installed.SpellIdentities);
        installed = detached.GuardianForceIntent?.RestoreDefinitions(installed) ?? installed;
        if (installedGuardians.GuardianDefinitions.IsEmpty && detached.AdditionalGuardianForces is { Length: > 0 } savedRoster)
        {
            // Recover the packed command identities before the base save transfers its equipped slots.
            IEnumerable<string> keys = savedRoster.Where(row => row.Definition is not null).SelectMany(row => row.Definition!.AbilityKeys);
            ImmutableArray<NativeGuardianForceAbilityExtension> bound = EngineGuardianAbilities.Bind(installed.MenuDefinitions.Extensions, keys);
            installed = installed with { MenuDefinitions = installed.MenuDefinitions with { Extensions = bound }, Definitions = installed.Definitions with { AbilityExtensions = bound } };
        }
        detached = GameplaySaveGuardianForceProfiles.Transfer(detached, installed, savedRareItem);
        NativeGuardianForceVital[] guardianForces = detached.GuardianForces.Select(gf => gf.Restore()).ToArray();
        NativeCharacterVitals result = installed with
        {
            Records = detached.Records.Select(record => record.WithBonusSources(record.Growth.Sources)).ToArray(),
            CombatParty = detached.CombatParty,
            AdditionalCombatParty = detached.AdditionalCombatParty,
            AdditionalCombatPartyMinimumCapacities = detached.AdditionalCombatPartyMinimumCapacities,
            DreamEnabled = detached.DreamEnabled,
            ExtendedRosterEnabled = detached.ExtendedRosterEnabled,
            NewGamePlusPermanentGuests = detached.NewGamePlusPermanentGuests,
            NewGamePlusDreamExperienceBackup = detached.NewGamePlusDreamExperienceBackup,
            NewGamePlusDreamMagicBackup = detached.NewGamePlusDreamMagicBackup,
            NewGamePlusDreamMagicExtensionBackup = detached.NewGamePlusDreamMagicExtensionBackup,
            ExtendedRosterPartyBeforeDream = detached.ExtendedRosterPartyBeforeDream,
            GuardianForces = guardianForces,
            DreamWeapons = detached.DreamWeapons,
            JunctionPartyBackup = detached.JunctionPartyBackup,
            MagicSystem = detached.Magic.Restore(),
            GuardianForceRecoveryProgression = [],
            GuardianForceRecoveryTemplates = [],
            GuardianForceCompatibilityDiagnostics = []
        };
        ImmutableArray<GuardianForceProgression?> recovery = detached.PendingGuardianForceRecovery?.Restore(installed.MenuDefinitions.AbilityCount) ?? [];
        NativeCharacterVitals restored = GameplaySaveGuardianForceAdapter.Restore(result.WithoutPartyAbilityJunctions(), installed, detached.GuardianForces) with { GuardianForceRecoveryProgression = recovery };
        for (int id = 0; id < restored.GuardianForces.Length; id++)
        {
            if (detached.GuardianForceIdentity?.DefinitionFingerprints is not null && detached.GuardianForces[id].Learning == 0)
            {
                NativeGuardianForceVital guardian = restored.GuardianForces[id];
                restored.GuardianForces[id] = guardian with { Learning = 0, LastProjection = guardian.LastProjection is null ? null : guardian.LastProjection with { Learning = 0 } };
            }
        }
        return restored.RestoreAdditionalGuardianForces(installedGuardians, detached.AdditionalGuardianForces ?? []);
    }

    public void Validate()
    {
        NativeCharacterVitals.ValidateNewGamePlusDreamMagicBackup(NewGamePlusDreamMagicBackup, NewGamePlusDreamMagicExtensionBackup);
        if (NewGamePlusDreamMagicBackup is not null && (!DreamEnabled || Magic?.SharedMagicStock != false))
        {
            throw new InvalidDataException("New Game+ personal dream magic aliases require a live personal-stock dream owner.");
        }
        if (NewGamePlusPermanentGuests is ushort guests && (guests & ~0x7C0) != 0)
        {
            throw new InvalidDataException("New Game+ permanent guests require stable additional character identities.");
        }
        if (NewGamePlusDreamExperienceBackup is { } backup && (!DreamEnabled || backup.Keys.Any(row => row >= NativeCharacterVitals.NativeRecordCount)))
        {
            throw new InvalidDataException("New Game+ dream experience backup requires its live physical dream rows.");
        }
        if (Records is null || !NativeCharacterVitals.IsValidRosterShape(Records, CombatParty, ExtendedRosterEnabled, DreamEnabled, ExtendedRosterPartyBeforeDream) || GuardianForces is not { Length: 16 } || DreamWeapons is not { Length: 3 } || JunctionPartyBackup is not { Length: 6 } || Magic is null || Magic.AttackModes?.Length != Records.Length)
        {
            throw new InvalidDataException("Gameplay characters require valid character records, party slots, sixteen GFs and complete dream/junction state.");
        }
        if (!NativeCharacterVitals.IsValidAdditionalCombatParty(AdditionalCombatParty, AdditionalCombatPartyMinimumCapacities, Records.Length))
        {
            throw new InvalidDataException("Saved additional battle party rows are invalid.");
        }
        foreach (NativeCharacterVital record in Records)
        {
            if (record is null || record.HitPoints is null || record.HitPoints.Minimum != record.HitPoints.Maximum || record.CharacterId > 10 || record.Junction is null || record.Junction.GuardianForces > ushort.MaxValue || record.StatBonuses is not { Length: 6 } || record.MagicInventory is not { Length: 32 } || record.MagicInventory.Any(stock => stock is null) || record.GuardianForceCompatibility is { Length: not 16 })
            {
                throw new InvalidDataException("Gameplay character records require exact HP, junctions, inventory and bounded saved arrays.");
            }
            record.HitPoints.Validate();
            record.Growth.Validate();
            record.Junction.Validate();
        }
        foreach (GameplaySaveGuardianForce gf in GuardianForces)
        {
            if (gf is null)
            {
                throw new InvalidDataException("Gameplay GF progression is missing.");
            }
            gf.Validate();
        }
        if (AdditionalGuardianForces is { } additions)
        {
            HashSet<string> identities = new(StringComparer.Ordinal);
            HashSet<int> nativeIds = [];
            foreach (AdditionalGuardianForceProgress addition in additions)
            {
                if (addition is null || !identities.Add(addition.Id) || addition.Definition is not null && addition.NativeId is int native && !nativeIds.Add(native))
                {
                    throw new InvalidDataException("A saved Guardian Force extension is absent or duplicated.");
                }
                addition.Validate(Records.Length);
            }
        }
        Magic.Validate();
        GuardianForceIntent?.Validate();
        PendingGuardianForceRecovery?.Validate();
        if (GuardianForceIdentity is { } identity && (identity.KernelSha256 is not { Length: 64 } || !identity.KernelSha256.All(Uri.IsHexDigit) || identity.InitializationSha256 is not { Length: 64 } || !identity.InitializationSha256.All(Uri.IsHexDigit) || identity.Extensions.IsDefault || identity.Extensions.Any(binding => binding is null || binding.Ability is < NativeGuardianForceAbilityExtension.FirstAbility or >= NativeGuardianForceAbilityExtension.EndAbility || !NativeGuardianForceAbilityExtension.IsStableIdentity(binding.Id)) || identity.Extensions.Select(binding => binding.Ability).Distinct().Count() != identity.Extensions.Length || identity.Extensions.Select(binding => binding.Id).Distinct(StringComparer.Ordinal).Count() != identity.Extensions.Length || identity.DefinitionFingerprints?.Any(entry => entry.Key is <= 0 or >= NativeGuardianForceAbilityExtension.EndAbility || entry.Key >= 116 && !identity.Extensions.Any(binding => binding.Ability == entry.Key) || !NativeInitialData.IsFingerprint(entry.Value)) == true))
        {
            throw new InvalidDataException("The saved GF identity profile has invalid source fingerprints or extension bindings.");
        }
    }

}

public sealed record GameplaySaveGuardianForce([property: JsonRequired] uint Experience, [property: JsonRequired] byte Flags, [property: JsonRequired] ushort HitPoints, [property: JsonRequired] NativeGuardianForceLearnedBank LearnedBank, [property: JsonRequired] ImmutableArray<byte> AbilityProgress, [property: JsonRequired] byte Learning, [property: JsonRequired] uint ForgottenAbilities)
{
    public bool MoveFindDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EncHalfDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EncNoneDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool AlertDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RareItemDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ChronoGuardDisabled { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool DeathGuardDisabled { get; init; }
    public NativeGuardianForceOpaqueBytes? OpaqueSavedValues { get; init; }
    public GuardianForceProgression? Progression { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ImmutableArray<byte> AbilityBindings { get; init; }
    public ushort? KillCount { get; init; }
    public ushort? DeathCount { get; init; }

    internal static GameplaySaveGuardianForce Capture(NativeGuardianForceVital source)
    {
        return new(source.Experience, source.Flags, source.HitPoints, source.LearnedBank, source.AbilityProgress, source.Learning, source.ForgottenAbilities) { MoveFindDisabled = source.MoveFindDisabled, EncHalfDisabled = source.EncHalfDisabled, EncNoneDisabled = source.EncNoneDisabled, AlertDisabled = source.AlertDisabled, RareItemDisabled = source.RareItemDisabled, ChronoGuardDisabled = source.ChronoGuardDisabled, DeathGuardDisabled = source.DeathGuardDisabled, OpaqueSavedValues = source.NativeOpaqueBytes, Progression = source.Progression, KillCount = source.KillCount, DeathCount = source.DeathCount };
    }

    internal NativeGuardianForceVital Restore()
    {
        return new(Experience, Flags, HitPoints, LearnedBank, null, AbilityProgress, Learning, ForgottenAbilities) { MoveFindDisabled = MoveFindDisabled, EncHalfDisabled = EncHalfDisabled, EncNoneDisabled = EncNoneDisabled, AlertDisabled = AlertDisabled, RareItemDisabled = RareItemDisabled, ChronoGuardDisabled = ChronoGuardDisabled, DeathGuardDisabled = DeathGuardDisabled, NativeOpaqueBytes = OpaqueSavedValues, Progression = Progression, KillCount = KillCount, DeathCount = DeathCount };
    }

    public void Validate()
    {
        if (LearnedBank is null || AbilityProgress.IsDefault || AbilityProgress.Length != 21 || ForgottenAbilities > 0xFFFFFF || !AbilityBindings.IsDefault && (AbilityBindings.Length != 21 || AbilityBindings.Any(ability => ability >= NativeGuardianForceAbilityExtension.EndAbility)) || Progression is { } progression && (progression.Abilities.IsDefault || progression.Abilities.Any(entry => entry is null || entry.Ability is <= 0 or >= NativeGuardianForceAbilityExtension.EndAbility || entry.EarnedPoints is < 0 or > 255 || entry.Learned && entry.Forgotten) || progression.Abilities.Select(entry => entry.Ability).Distinct().Count() != progression.Abilities.Length))
        {
            throw new InvalidDataException("Gameplay GF progression has malformed learned abilities or AP.");
        }
    }
}
