namespace Memoria.FF8.Runtime;

public sealed record NativeBattleIceWind(int CloudTick, int CrystalTick, int TrailTick, int ContactTick, int EndTick, int FlashRiseUntil, int FlashFadeFrom, int FlashStep, uint Sound, NativeBattleIceCloud Cloud, NativeBattleIceTrail Trail, NativeBattleIceCrystals Crystals, byte TargetBone, short ForwardOffset)
{
    public void Validate()
    {
        if (CloudTick < 2 || CloudTick > CrystalTick || CrystalTick >= TrailTick || TrailTick >= ContactTick || ContactTick >= EndTick ||
            EndTick > 95 || FlashRiseUntil < 1 || FlashRiseUntil >= FlashFadeFrom || FlashFadeFrom >= EndTick || FlashStep is < 1 or > 4096 ||
            FlashRiseUntil * FlashStep > short.MaxValue || (EndTick - FlashFadeFrom) * FlashStep > short.MaxValue || Sound is < 400000 or > 400999 ||
            Cloud is not { Count: >= 1 and <= 100, Size: >= 1 and <= 8192, SizeRange: >= 1 and <= 8192, Spread: >= 1 and <= 8192, Depth: >= 1 and <= 4096,
                Speed: >= 0 and <= 4096, SpeedRange: >= 1 and <= 4096, RiseRange: >= 1 and <= 4096 } ||
            Trail is not { Scale: >= 1 and <= 8192, Back: >= 0 and <= 8192, Reach: >= 0 and <= 8192, GrowTicks: >= 1 and <= 30 } ||
            Crystals is not { Count: >= 1 and <= 20, Spread: >= 1 and <= 8192, SpinRange: >= 1 and <= 4096, Scale: >= 1 and <= 8192, ScaleRange: >= 1 and <= 8192 } ||
            TargetBone < 0xF0)
        {
            throw new InvalidDataException("An ice wind must specify bounded effect phases, ground flash and native sound.");
        }
    }
}

public sealed record NativeBattleIceCloud(int Count, int Size, int SizeRange, int Spread, int Depth, int Speed, int SpeedRange, int RiseRange, short Floor, short Sweep);
public sealed record NativeBattleIceTrail(short Scale, int Back, int Reach, int GrowTicks);
public sealed record NativeBattleIceCrystals(int Count, int Spread, int SpinRange, int Scale, int ScaleRange);
