using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>A native HP WORD domain; an interval never supplies an invented exact HP value.</summary>
public sealed record NativeHpWord([property: JsonRequired] ushort Minimum, [property: JsonRequired] ushort Maximum)
{
    public bool IsZero => Maximum == 0;
    public bool IsPositive => Minimum > 0;
    public void Validate()
    {
        if (Minimum > Maximum)
        {
            throw new InvalidDataException("Native HP WORD domain is inverted.");
        }
    }
}

public sealed record NativeCharacterVital([property: JsonRequired] byte CharacterId, [property: JsonRequired] NativeHpWord HitPoints, [property: JsonRequired] ushort Status, [property: JsonRequired] NativeCharacterJunction Junction, [property: JsonRequired] uint Experience, [property: JsonRequired] ushort HitPointBonus, [property: JsonRequired] byte Weapon, [property: JsonRequired] byte[] StatBonuses, [property: JsonRequired] NativeMagicStock[] MagicInventory, [property: JsonRequired] ushort MemberFlags, [property: JsonRequired] ushort KillCount)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NativeStatBonusSources? BonusSources { get; init; }
    [JsonIgnore]
    public BattleNativeCharacterGrowth Growth => new(HitPointBonus, StatBonuses.ToImmutableArray()) { BonusSources = BonusSources };

    public NativeCharacterVital WithBonusSources(NativeStatBonusSources sources)
    {
        BattleNativeCharacterGrowth total = sources.Total();
        return this with { HitPointBonus = total.HitPointBonus, StatBonuses = total.StatBonuses.ToArray(), BonusSources = sources };
    }

    public byte? NativeByte90 { get; init; }
    public ushort? DeathCount { get; init; }
    public ushort[]? GuardianForceCompatibility { get; init; }
    public bool Equals(NativeCharacterVital? other)
    {
        return other is not null && Growth.SameSources(other.Growth) && CharacterId == other.CharacterId && HitPoints == other.HitPoints && Status == other.Status && Junction == other.Junction && Experience == other.Experience && HitPointBonus == other.HitPointBonus && Weapon == other.Weapon && MemberFlags == other.MemberFlags && KillCount == other.KillCount && DeathCount == other.DeathCount && NativeByte90 == other.NativeByte90 && StatBonuses.AsSpan().SequenceEqual(other.StatBonuses) && MagicInventory.SequenceEqual(other.MagicInventory) && (GuardianForceCompatibility is null ? other.GuardianForceCompatibility is null : other.GuardianForceCompatibility is not null && GuardianForceCompatibility.AsSpan().SequenceEqual(other.GuardianForceCompatibility));
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(CharacterId);
        hash.Add(HitPoints);
        hash.Add(Status);
        hash.Add(Junction);
        hash.Add(Experience);
        hash.Add(HitPointBonus);
        hash.Add(Weapon);
        hash.Add(MemberFlags);
        hash.Add(KillCount);
        hash.Add(DeathCount);
        hash.Add(NativeByte90);
        foreach (byte bonus in StatBonuses)
        {
            hash.Add(bonus);
        }
        foreach (NativeMagicStock stock in MagicInventory)
        {
            hash.Add(stock);
        }
        return hash.ToHashCode();
    }
}

/// <summary>Saved character records and three combat slots. The first eight rows retain their original physical meaning.</summary>
public sealed partial record NativeCharacterVitals
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SavedStockIdentity? SpellIdentities { get; init; }

    public const string InitializationRule = "ff8-en-init-out-56da10-saved-stat-inputs-495ef0-v1";
    [JsonRequired]
    public required int Version { get; init; }
    [JsonRequired]
    public required string Rule { get; init; }
    [JsonRequired]
    public required string InitOutSha256 { get; init; }
    [JsonRequired]
    public required string KernelSha256 { get; init; }
    [JsonRequired]
    public required NativeCharacterVital[] Records { get; init; }
    [JsonRequired]
    public required byte[] CombatParty { get; init; }
    [JsonRequired]
    public required bool DreamEnabled { get; init; }
    [JsonRequired]
    public required NativeGuardianForceVital[] GuardianForces { get; init; }
    [JsonRequired]
    public required NativeStatDefinitions Definitions { get; init; }
    [JsonRequired]
    public required NativeGuardianForceMenuDefinitions MenuDefinitions { get; init; }
    /// <summary>Rows awaiting missing ability state from the selected original initialization.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort? LegacyGuardianForceRows { get; init; }
    /// <summary>Pending rows that already retain both halves of the native learned bank.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public ushort LegacyGuardianForceFullLearnedBanks { get; init; }
    [JsonRequired]
    public required byte[] DreamWeapons { get; init; }
    /// <summary>Physical event-bank bytes188..193, cleared by executed native52CA90 and overwritten by JUNCTION.</summary>
    [JsonRequired]
    public required byte[] JunctionPartyBackup { get; init; }

    public GuardianForceAbilityProfile? GuardianForceProfile { get; init; }

    public int MaximumCharacterLevel { get; init; } = GameplayLevelRules.DefaultMaximumLevel;

    public int CharacterLevel(NativeCharacterVital character)
    {
        return NativeStatDefinitions.Level(character.Experience, Definitions.Characters[character.CharacterId], MaximumCharacterLevel);
    }

    public void Validate()
    {
        if (MaximumCharacterLevel is < 1 or > GameplayLevelRules.HighestLevel)
        {
            throw new InvalidDataException("Character vitals require a supported maximum character level.");
        }
        static bool Hash(string value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);
        if (Version != 1 || Rule != InitializationRule || !Hash(InitOutSha256) || !Hash(KernelSha256) || Records is null || !IsValidRosterShape(Records, CombatParty, ExtendedRosterEnabled, DreamEnabled, ExtendedRosterPartyBeforeDream) || Records.Any(record => record is null || record.HitPoints is null || record.CharacterId > 10 || record.StatBonuses is not { Length: 6 } || record.MagicInventory is not { Length: 32 } || record.MagicInventory.Any(stock => stock is null) || record.GuardianForceCompatibility is { } compatibility && compatibility.Length != GuardianForces?.Length))
        {
            throw new InvalidDataException("Native character vitals lack their original initialization, valid character records or combat slots.");
        }
        ValidateNewGamePlusDreamMagicBackup(NewGamePlusDreamMagicBackup, NewGamePlusDreamMagicExtensionBackup);
        if (NewGamePlusPermanentGuests is ushort guests && (guests & ~0x7C0) != 0 || NewGamePlusDreamExperienceBackup is { } dreamBackup && dreamBackup.Keys.Any(row => row >= NativeRecordCount))
        {
            throw new InvalidDataException("New Game+ character rules require bounded guest identities and physical dream rows.");
        }
        if (!IsValidAdditionalCombatParty(AdditionalCombatParty, AdditionalCombatPartyMinimumCapacities, Records.Length))
        {
            throw new InvalidDataException("Saved additional battle party rows are invalid.");
        }
        bool awaitingGuardianForceDefinitions = LegacyGuardianForceRows.HasValue;
        if ((LegacyGuardianForceFullLearnedBanks & ~LegacyGuardianForceRows.GetValueOrDefault()) != 0)
        {
            throw new InvalidDataException("A retained legacy GF bank must belong to a row awaiting recovery.");
        }
        if (Definitions is null || MenuDefinitions is null && !awaitingGuardianForceDefinitions || GuardianForces is not { Length: >= 16 and <= MaximumGuardianForceCount } || GuardianForces.Length != Definitions.GuardianForces.Length || GuardianForces.Length != 16 + GuardianDefinitions.Count(entry => !entry.NativeId.HasValue) || GuardianForces.Any(row => row is null || row.LearnedBank is null || row.AbilityProgress.IsDefault || row.AbilityProgress.Length != 21 || row.ForgottenAbilities > 0xFFFFFF) || DreamWeapons is not { Length: 3 } || JunctionPartyBackup is not { Length: 6 })
        {
            throw new InvalidDataException("Native saved-stat owner lacks current GF records, dream weapons or immutable kernel inputs.");
        }
        if (awaitingGuardianForceDefinitions)
        {
            if (LegacyGuardianForceRows == 0 && MenuDefinitions is not null || GuardianForceProfile is not null || GuardianForceRecoveryProfile is not null || MagicSystem.RequiresMemoriaFormat ||
                GuardianForces.Any(gf => gf.Progression is not null || gf.LastProjection is not null))
            {
                throw new InvalidDataException("Pending legacy GF definitions require original fixed-bank character data.");
            }
            for (int id = 0; id < GuardianForces.Length; id++)
            {
                NativeGuardianForceVital gf = GuardianForces[id];
                int rowBit = 1 << id;
                if ((LegacyGuardianForceRows!.Value & rowBit) != 0 &&
                    ((LegacyGuardianForceFullLearnedBanks & rowBit) == 0 && gf.LearnedBank.Low != 0 ||
                    gf.AbilityProgress.Any(points => points != 0) || gf.Learning != byte.MaxValue || gf.ForgottenAbilities != 0))
                {
                    throw new InvalidDataException("A pending legacy GF row already contains current learned or AP data.");
                }
            }
        }
        int abilityCount = MenuDefinitions is { AbilityPoints.IsDefault: false } menu ? menu.AbilityCount : 0;
        foreach (NativeGuardianForceVital gf in GuardianForces)
        {
            if (gf.Progression is { } progression && !IsValidGuardianForceProgression(progression, abilityCount))
            {
                throw new InvalidDataException("GF progression requires distinct supported abilities and bounded earned AP.");
            }
        }
        foreach (NativeGuardianForceVital gf in GuardianForces)
        {
            if (gf.LastProjection is { } projection && (projection.LearnedBank is null || projection.AbilityProgress.IsDefault || projection.AbilityProgress.Length != 21 || projection.LearningRules.IsDefault || projection.LearningRules.Length != 21 || projection.LearningRules.Any(rule => rule is null)))
            {
                throw new InvalidDataException("GF compatibility history requires a complete original projection mapping.");
            }
        }
        if (GuardianForceCompatibilityDiagnostics.IsDefault || GuardianForceCompatibilityDiagnostics.Length > 32 || GuardianForceCompatibilityDiagnostics.Any(message => message is null))
        {
            throw new InvalidDataException("GF compatibility recovery diagnostics are malformed.");
        }
        GuardianForceRecoveryProfile?.Validate();
        GuardianForceProfile?.Validate();
        if (GuardianForceProfile is { } profile)
        {
            MenuDefinitions!.ValidateTemplates(profile.Source);
        }
        MagicSystem.Validate(Records.Length);
        Definitions.Validate();
        if (MagicSystem.RecordZeroExtension.Any(stock => !SupportsStockedSpell(stock.SpellId)) || MagicSystem.Reservations.Any(reservation => !SupportsStockedSpell(reservation.SpellId)))
        {
            throw new InvalidDataException("Saved stock or a cast reservation references a spell outside its selected kernel.");
        }
        MenuDefinitions?.Validate();
        foreach (NativeCharacterVital record in Records)
        {
            if (record.MagicInventory.Any(stock => stock is { SpellId: > 0, Count: > 0 } && !SupportsStockedSpell(stock.SpellId)))
            {
                throw new InvalidDataException("A saved stock entry references a spell outside its selected kernel.");
            }
            record.HitPoints.Validate();
            record.Growth.Validate();
            if (record.Junction is null)
            {
                throw new InvalidDataException("Native character junction state requires its authentic New Game template.");
            }
            record.Junction.Validate();
        }
    }

    private static bool IsValidGuardianForceProgression(GuardianForceProgression progression, int abilityCount)
    {
        if (progression.Abilities.IsDefault)
        {
            return false;
        }
        // The native learned bank addresses abilities in two 64-bit words.
        Span<ulong> visited = stackalloc ulong[4];
        visited.Clear();
        foreach (GuardianForceAbilityProgress entry in progression.Abilities)
        {
            if (entry is null || entry.Ability <= 0 || entry.Ability >= abilityCount || entry.Ability >= NativeGuardianForceAbilityExtension.EndAbility || entry.EarnedPoints is < 0 or > 255 || entry.Learned && entry.Forgotten)
            {
                return false;
            }
            ref ulong word = ref visited[entry.Ability >> 6];
            ulong bit = 1UL << (entry.Ability & 63);
            if ((word & bit) != 0)
            {
                return false;
            }
            word |= bit;
        }
        return true;
    }

    public NativeCharacterVitals DeepCopy()
    {
        return this with { MagicSystem = MagicSystem.DeepCopy(), Records = Records.Select(record => record with { Junction = record.Junction with { MagicJunctions = record.Junction.MagicJunctions.ToArray() }, StatBonuses = record.StatBonuses.ToArray(), MagicInventory = record.MagicInventory.ToArray(), GuardianForceCompatibility = record.GuardianForceCompatibility?.ToArray() }).ToArray(), CombatParty = CombatParty.ToArray(), AdditionalCombatParty = AdditionalCombatParty?.ToArray(), GuardianForces = GuardianForces.ToArray(), DreamWeapons = DreamWeapons.ToArray(), JunctionPartyBackup = JunctionPartyBackup.ToArray(), ExtendedRosterPartyBeforeDream = ExtendedRosterPartyBeforeDream?.ToArray() };
    }

    /// <summary>Native522110 writes the HP WORD at its wrapped full-DWORD physical row address.</summary>
    public NativeCharacterVitals WithSavedHitPoints(int rawRow, int rawHitPoints)
    {
        Validate();
        uint offset = unchecked((uint)rawRow * 152u);
        if (offset > 7u * 152u || offset % 152u != 0)
        {
            throw new NotSupportedException("SETHP destination is outside the eight owned saved HP WORDs; no identity lookup or low-byte row truncation is applied.");
        }
        int row = (int)(offset / 152u);
        ushort hitPoints = unchecked((ushort)rawHitPoints);
        NativeCharacterVital[] records = Records.ToArray();
        records[row] = records[row] with { HitPoints = new NativeHpWord(hitPoints, hitPoints) };
        return (this with { Records = records }).DeepCopy();
    }

    public NativeCharacterVitals ResetGuardianForces(int rawCharacter)
    {
        Validate();
        // Native52CC20 compares the low BYTE with all eight saved identities;
        // its missing FF result is zero-extended and clamped to record7 by4ACE50.
        return ResetGuardianForcesAtRow(FindPhysicalRow(unchecked((byte)rawCharacter)));
    }

    public NativeCharacterVitals ResetGuardianForcesAtRow(int rawRow)
    {
        Validate();
        // Native4ACE50 clamps its physical signed-DWORD row to0..7.
        int index = Math.Clamp(rawRow, 0, 7);
        NativeCharacterVital selected = Records[index];
        NativeCharacterVital[] records = Records.ToArray();
        records[index] = selected with { Junction = selected.Junction.Reset() };
        byte[] temporaryParty = CombatParty.ToArray();
        temporaryParty[0] = (byte)index;
        NativeCharacterVitals temporary = (this with { Records = records, CombatParty = temporaryParty }).RebuildParty();
        ushort maximum = temporary.GetMagicMaximumHitPoints(index);
        records = temporary.Records.ToArray();
        records[index] = records[index] with { HitPoints = new NativeHpWord(maximum, maximum), Status = (ushort)(selected.Status & 0x0080) };
        NativeCharacterVitals restored = (temporary with { Records = records, CombatParty = CombatParty.ToArray() }).RebuildParty();
        return restored.DeepCopy();
    }

    private static NativeHpWord ClampHitPoints(NativeHpWord current, ushort maximum)
    {
        // Native495960 compares the signed maximum WORD against unsigned saved HP.
        int signedMaximum = unchecked((short)maximum);
        return new NativeHpWord(signedMaximum < current.Minimum ? maximum : current.Minimum, signedMaximum < current.Maximum ? maximum : current.Maximum);
    }

    public NativeCharacterVitals RebuildParty()
    {
        Validate();
        return RebuildSelectedRows(CombatParty.Where(slot => slot != 255));
    }

    private NativeCharacterVitals RebuildSelectedRows(IEnumerable<byte> selectedRows)
    {
        NativeCharacterVital[] records = Records.ToArray();
        foreach (byte slot in selectedRows)
        {
            NativeCharacterVital current = records[slot];
            ushort maximum = MagicMaximumHitPoints(current);
            records[slot] = current with { HitPoints = ClampHitPoints(current.HitPoints, maximum) };
        }
        return (this with { Records = records, GuardianForces = RefreshGuardianForces().GuardianForces }).DeepCopy();
    }

    public NativeCharacterVitals RefreshGuardianForces()
    {
        Validate();
        NativeGuardianForceVital[] guardianForces = GuardianForces.ToArray();
        for (int id = 0; id < guardianForces.Length; id++)
        {
            NativeGuardianForceVital current = guardianForces[id];
            if ((current.Flags & 1) != 0)
            {
                ushort maximum = Definitions.GuardianForceMaximum(id, current);
                guardianForces[id] = current with { MaximumHitPoints = maximum, HitPoints = unchecked((short)maximum) < current.HitPoints ? maximum : current.HitPoints };
            }
        }
        return (this with { GuardianForces = guardianForces }).DeepCopy();
    }

    public NativeCharacterVitals AcquireGuardianForce(int id)
    {
        Validate();
        if ((uint)id >= GuardianForces.Length)
        {
            throw new NotSupportedException("Native GF acquisition requires an owned saved GF row.");
        }
        if (IsGuardianRemoved(id))
        {
            return this;
        }
        NativeGuardianForceVital[] rows = GuardianForces.ToArray();
        rows[id] = rows[id] with { Flags = (byte)(rows[id].Flags | 1) };
        NativeCharacterVitals result = (this with { GuardianForces = rows }).DeepCopy();
        if (!MenuDefinitions.Templates.IsDefault && (MenuDefinitions.SourceTemplates.IsDefault || id >= MenuDefinitions.SourceTemplates.Length || !MenuDefinitions.Templates[id].SequenceEqual(MenuDefinitions.SourceTemplates[id])))
        {
            ImmutableArray<GuardianForceAbilityTemplate> templates = MenuDefinitions.Templates[id];
            result.ApplyGuardianForceTemplate(id, templates, templates);
        }
        return result;
    }

    public NativeCharacterVitals Rest()
    {
        Validate();
        NativeCharacterVitals next = DeepCopy();
        for (int row = 0; row < Records.Length; row++)
        {
            if (!IsRosterMember(row) || DreamEnabled && !CombatParty.Contains((byte)row))
            {
                continue;
            }
            next = (next with { CombatParty = [(byte)row, 255, 255] }).RebuildParty();
            ushort maximum = next.GetMagicMaximumHitPoints(row);
            NativeCharacterVital[] records = next.Records.ToArray();
            records[row] = records[row] with { HitPoints = new NativeHpWord(maximum, maximum), Status = (ushort)(records[row].Status & 0x80) };
            next = (next with { Records = records, CombatParty = CombatParty.ToArray() }).RebuildParty();
        }
        if (Definitions.SuppressGuardianRestRecovery)
        {
            return next;
        }
        NativeGuardianForceVital[] guardianForces = next.GuardianForces.ToArray();
        for (int id = 0; id < guardianForces.Length; id++)
        {
            NativeGuardianForceVital row = guardianForces[id];
            if ((row.Flags & 1) != 0)
            {
                ushort maximum = row.MaximumHitPoints ?? throw new NotSupportedException("REST requires the actual earlier495D80 producer of the acquired GF maximum.");
                guardianForces[id] = row with { HitPoints = maximum };
            }
        }
        return (next with { GuardianForces = guardianForces }).DeepCopy();
    }

    public NativeCharacterVitals RepairDyingParty()
    {
        Validate();
        if (CombatParty.Where(slot => slot != 255).Any(slot => !Records[slot].HitPoints.IsZero && !Records[slot].HitPoints.IsPositive))
        {
            throw new NotSupportedException("DYING cannot choose between zero and positive native HP alternatives.");
        }
        NativeCharacterVital[] records = Records.ToArray();
        foreach (byte slot in CombatParty.Where(slot => slot != 255))
        {
            if (records[slot].HitPoints.IsZero)
            {
                records[slot] = records[slot] with { HitPoints = new NativeHpWord(1, 1), Status = (ushort)(records[slot].Status & 0xFFFE) };
            }
        }
        return this with { Records = records, CombatParty = CombatParty.ToArray() };
    }
}
