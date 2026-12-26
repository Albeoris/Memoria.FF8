namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    private const int FirstPartyAbility = 78;
    private const int LastPartyAbility = 82;

    public static bool IsGuardianForcePassiveAbility(int ability)
    {
        return ability is >= FirstPartyAbility and <= LastPartyAbility or >= 257 and <= 260;
    }

    public bool IsToggleableGuardianAbility(int ability)
    {
        return IsGuardianForcePassiveAbility(ability) || MenuDefinitions.FindExtension(ability)?.Id is EngineGuardianAbilities.ChronoGuard or EngineGuardianAbilities.DeathGuard;
    }

    private bool GuardianForcePassiveAbilityDisabled(NativeGuardianForceVital gf, int ability)
    {
        return ability switch
        {
            _ when MenuDefinitions.FindExtension(ability)?.Id == EngineGuardianAbilities.ChronoGuard => gf.ChronoGuardDisabled,
            _ when MenuDefinitions.FindExtension(ability)?.Id == EngineGuardianAbilities.DeathGuard => gf.DeathGuardDisabled,
            78 => gf.AlertDisabled,
            79 => gf.MoveFindDisabled,
            80 => gf.EncHalfDisabled,
            81 => gf.EncNoneDisabled,
            82 => gf.RareItemDisabled,
            _ => throw new ArgumentOutOfRangeException(nameof(ability))
        };
    }

    public bool GuardianForcePassiveAbilityEnabled(int id, int ability)
    {
        Validate();
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)id, (uint)GuardianForces.Length);
        if (!IsToggleableGuardianAbility(ability))
        {
            throw new ArgumentOutOfRangeException(nameof(ability), "The ability is not a supported GF passive.");
        }
        NativeGuardianForceVital gf = GuardianForces[id];
        if (ability > 256)
        {
            return IsGuardianAvailable(id) && GetGuardianDefinition(id)?.PassiveAbility == ability && !gf.AutoSummonDisabled;
        }
        return (gf.Flags & 1) != 0 && gf.HasLearnedAbility(ability) && !GuardianForcePassiveAbilityDisabled(gf, ability);
    }

    public bool HasActivePassiveAbility(int ability)
    {
        if (!IsToggleableGuardianAbility(ability))
        {
            throw new ArgumentOutOfRangeException(nameof(ability), "The ability is not a supported GF passive.");
        }
        Validate();
        return HasLivingGuardianForceWithPassive(ability);
    }

    private bool HasLivingGuardianForceWithPassive(int ability)
    {
        if (ability > 256)
        {
            return Enumerable.Range(0, GuardianForces.Length).Any(id => GuardianForces[id].HitPoints > 0 && GuardianForcePassiveAbilityEnabled(id, ability));
        }
        return GuardianForces.Any(gf => (gf.Flags & 1) != 0 && gf.HitPoints > 0 && gf.HasLearnedAbility(ability) && !GuardianForcePassiveAbilityDisabled(gf, ability));
    }

    public NativeCharacterVitals SetGuardianForcePassiveAbilityEnabled(int id, int ability, bool enabled)
    {
        GuardianForcePassiveAbilityEnabled(id, ability);
        NativeGuardianForceVital gf = GuardianForces[id];
        if (!IsGuardianAvailable(id) || !(ability > 256 ? GetGuardianDefinition(id)?.PassiveAbility == ability : gf.HasLearnedAbility(ability)))
        {
            throw new InvalidOperationException("Only an acquired GF's learned passive can be toggled.");
        }
        NativeGuardianForceVital[] next = GuardianForces.ToArray();
        next[id] = WithGuardianForcePassiveAbilityEnabled(gf, ability, enabled);
        return this with { GuardianForces = next };
    }

    /// <summary>Initializes learned GF passive preferences from the original save's character ability slots.</summary>
    public NativeCharacterVitals InitializeOriginalPartyPassives()
    {
        HashSet<int> equipped = [];
        foreach (NativeCharacterVital character in Records)
        {
            for (int shift = 0; shift < 32; shift += 8)
            {
                equipped.Add((byte)(character.Junction.Abilities >> shift));
            }
        }

        NativeGuardianForceVital[] guardianForces = GuardianForces.ToArray();
        for (int ability = FirstPartyAbility; ability <= LastPartyAbility; ability++)
        {
            bool enabled = equipped.Contains(ability);
            for (int id = 0; id < guardianForces.Length; id++)
            {
                NativeGuardianForceVital gf = guardianForces[id];
                if (gf.HasLearnedAbility(ability))
                {
                    guardianForces[id] = WithGuardianForcePassiveAbilityEnabled(gf, ability, enabled);
                }
            }
        }
        return this with { GuardianForces = guardianForces };
    }

    private NativeGuardianForceVital WithGuardianForcePassiveAbilityEnabled(NativeGuardianForceVital gf, int ability, bool enabled)
    {
        return ability switch
        {
            >= 257 and <= 260 => gf with { AutoSummonDisabled = !enabled },
            _ when MenuDefinitions.FindExtension(ability)?.Id == EngineGuardianAbilities.ChronoGuard => gf with { ChronoGuardDisabled = !enabled },
            _ when MenuDefinitions.FindExtension(ability)?.Id == EngineGuardianAbilities.DeathGuard => gf with { DeathGuardDisabled = !enabled },
            78 => gf with { AlertDisabled = !enabled },
            79 => gf with { MoveFindDisabled = !enabled },
            80 => gf with { EncHalfDisabled = !enabled },
            81 => gf with { EncNoneDisabled = !enabled },
            82 => gf with { RareItemDisabled = !enabled },
            _ => throw new ArgumentOutOfRangeException(nameof(ability))
        };
    }

    /// <summary>Clears former party ability slots while retaining every other assignment and its slot.</summary>
    internal NativeCharacterVitals WithoutPartyAbilityJunctions()
    {
        NativeCharacterVital[]? records = null;
        for (int row = 0; row < Records.Length; row++)
        {
            NativeCharacterVital record = Records[row];
            uint abilities = record.Junction.Abilities;
            for (int shift = 0; shift < 32; shift += 8)
            {
                if (IsGuardianForcePassiveAbility((byte)(abilities >> shift)))
                {
                    abilities &= ~(255u << shift);
                }
            }
            if (abilities != record.Junction.Abilities)
            {
                records ??= Records.ToArray();
                records[row] = record with { Junction = record.Junction with { Abilities = abilities } };
            }
        }
        return records is null ? this : this with { Records = records };
    }
}
