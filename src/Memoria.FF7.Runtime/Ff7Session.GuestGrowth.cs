using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7Session
{
    private Ff7NativeGrowth? guestGrowth;

    // A mapped resident retains their actual EXP. Follow the same level thresholds for
    // the victories earned in their place, without rolling stats or advancing the RNG.
    public int GuestReferenceLevel(Ff7CharacterState resident, long guestExperience)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(guestExperience);
        if (guestExperience == 0)
        {
            return resident.Level;
        }
        battleKernel ??= KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        guestGrowth ??= new(KernelGrowthTables.Read(battleKernel[2].Data.Span));
        return GuestReferenceLevel(resident, guestExperience, guestGrowth, AutolevelCharacterCap ?? Ff7NativeGrowth.NativeMaximumLevel);
    }

    public static int GuestReferenceLevel(Ff7CharacterState resident, long guestExperience, Ff7NativeGrowth growth, int maximum)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(guestExperience);
        int level = resident.Level;
        while (guestExperience > 0 && level < maximum && growth.ReadThreshold(resident.Id, level) <= resident.Experience + guestExperience)
        {
            level++;
        }
        return level;
    }
}
