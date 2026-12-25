namespace Memoria.FF8.Runtime;

public sealed partial record NativeCharacterVitals
{
    public NativeCharacterVitals ResetGuardianForceProgress(IReadOnlyCollection<int> guardianIds, NativeCharacterVitals initial)
    {
        foreach (int id in guardianIds)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(id);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(id, GuardianForces.Length);
        }
        if (guardianIds.Count == 0)
        {
            return this;
        }

        NativeGuardianForceVital[] guardians = GuardianForces.ToArray();
        foreach (int id in guardianIds)
        {
            NativeGuardianForceVital guardian = guardians[id] with { Experience = 0 };
            ushort maximum = Definitions.GuardianForceMaximum(id, guardian);
            guardians[id] = guardian with { HitPoints = Math.Min(guardian.HitPoints, maximum), MaximumHitPoints = maximum };
        }

        NativeCharacterVital[] defaults = initial.WithGuestBattleRecords().Records;
        NativeCharacterVital[] characters = new NativeCharacterVital[Records.Length];
        for (int row = 0; row < characters.Length; row++)
        {
            NativeCharacterVital character = Records[row];
            ushort[] baseline = defaults.First(record => record.CharacterId == character.CharacterId).GuardianForceCompatibility
                ?? throw new InvalidDataException("Guardian Force reset requires starting compatibility for every character.");
            ushort[] compatibility = (character.GuardianForceCompatibility ?? baseline).ToArray();
            foreach (int id in guardianIds)
            {
                compatibility[id] = id < baseline.Length ? baseline[id] : checked((ushort)GetGuardianDefinition(id)!.Compatibility);
            }
            characters[row] = character with { GuardianForceCompatibility = compatibility };
        }
        return this with { GuardianForces = guardians, Records = characters };
    }
}
