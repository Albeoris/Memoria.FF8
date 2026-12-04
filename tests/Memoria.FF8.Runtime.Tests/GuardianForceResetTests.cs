namespace Memoria.FF8.Runtime.Tests;

public sealed class GuardianForceResetTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResetGuardianForceProgressResetsSelectedExperienceAndCompatibility(bool resetAll)
    {
        NativeCharacterVitals initial = MagicSystemFixture.Create();
        for (int id = 0; id < initial.GuardianForces.Length; id++)
        {
            initial.GuardianForces[id] = initial.GuardianForces[id] with { Experience = 50 };
        }
        for (int row = 0; row < initial.Records.Length; row++)
        {
            initial.Records[row] = initial.Records[row] with { GuardianForceCompatibility = Enumerable.Range(0, 16).Select(id => (ushort)(200 + row * 20 + id)).ToArray() };
        }

        NativeCharacterVitals current = initial.WithGuestBattleRecords().DeepCopy();
        (current.Records[0], current.Records[1]) = (current.Records[1], current.Records[0]);
        for (int row = 0; row < current.Records.Length; row++)
        {
            current.Records[row] = current.Records[row] with { Experience = 200, GuardianForceCompatibility = Enumerable.Range(0, 16).Select(id => (ushort)(700 + row * 20 + id)).ToArray() };
        }
        for (int id = 0; id < current.GuardianForces.Length; id++)
        {
            NativeGuardianForceVital guardian = current.GuardianForces[id] with { Experience = 190, Flags = id == 5 ? (byte)0 : (byte)1, AbilityProgress = current.GuardianForces[id].AbilityProgress.SetItem(0, 17), Learning = 3, ForgottenAbilities = 4, KillCount = 8, DeathCount = 9 };
            ushort maximum = current.Definitions.GuardianForceMaximum(id, guardian);
            current.GuardianForces[id] = guardian with { HitPoints = id == 5 ? (ushort)5 : maximum, MaximumHitPoints = maximum };
        }

        NativeCharacterVitals before = current.DeepCopy();
        NativeCharacterVitals initialBefore = initial.DeepCopy();
        int[] selected = resetAll ? Enumerable.Range(0, current.GuardianForces.Length).ToArray() : [2, 5];

        NativeCharacterVitals result = current.ResetGuardianForceProgress(selected, initial);

        for (int id = 0; id < result.GuardianForces.Length; id++)
        {
            NativeGuardianForceVital original = before.GuardianForces[id];
            NativeGuardianForceVital actual = result.GuardianForces[id];
            if (selected.Contains(id))
            {
                Assert.Equal((byte)1, NativeStatDefinitions.Level(actual.Experience, result.Definitions.GuardianForces[id]));
                Assert.Equal(original with { Experience = 0, HitPoints = id == 5 ? (ushort)5 : (ushort)12, MaximumHitPoints = 12 }, actual);
            }
            else
            {
                Assert.Equal(original, actual);
            }
        }
        for (int row = 0; row < result.Records.Length; row++)
        {
            NativeCharacterVital original = before.Records[row];
            ushort[] expected = original.GuardianForceCompatibility!.ToArray();
            foreach (int id in selected)
            {
                expected[id] = original.CharacterId < initial.Records.Length ? initialBefore.Records[original.CharacterId].GuardianForceCompatibility![id] : (ushort)500;
            }
            Assert.Equal(original with { GuardianForceCompatibility = expected }, result.Records[row]);
        }
        Assert.Equal(before.CombatParty, result.CombatParty);
        Assert.Equal(before.Records, current.Records);
        Assert.Equal(before.GuardianForces, current.GuardianForces);
        Assert.Equal(initialBefore.Records, initial.Records);
        Assert.Equal(initialBefore.GuardianForces, initial.GuardianForces);
    }
}
