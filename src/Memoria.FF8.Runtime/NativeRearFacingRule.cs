using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeRearFacingFreeze([property: JsonRequired] int Remaining, [property: JsonRequired] bool DelayReadyTurn);

public sealed record NativeRearFacingRule([property: JsonRequired] int ResistancePercent, [property: JsonRequired] bool ImmuneAlwaysResists, [property: JsonRequired] int FreezePercent, [property: JsonRequired] bool DelayReadyTurn)
{
    internal const uint Status = 0x800000;

    public void Validate()
    {
        if (ResistancePercent is < 0 or > 10000 || FreezePercent is < 0 or > 10000)
        {
            throw new InvalidDataException("A rear-facing command requires bounded nonnegative resistance and freeze percentages.");
        }
    }

    internal bool Resists(int resistance, Func<int> nextByte)
    {
        int chance = Math.Clamp((resistance - 100) * ResistancePercent / 100, 0, 100);
        return ImmuneAlwaysResists && resistance >= 200 || chance == 100 || chance > 0 && nextByte() * 100 / 256 < chance;
    }
}
