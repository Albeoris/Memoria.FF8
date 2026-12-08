using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleCannonSmoke([property: JsonRequired] int PaletteRow, [property: JsonRequired] int Hold, [property: JsonRequired] int ThinRandom, [property: JsonRequired] int ThinTicks, [property: JsonRequired] NativeBattleSmokeCloud Cloud, [property: JsonRequired] NativeBattleSmokeCanister Canister, [property: JsonRequired] NativeBattleSmokeTrail Trail)
{
    public void Validate()
    {
        if (PaletteRow is < 0 or > 511 || Hold is < 0 or > 60 || ThinRandom is < 0 or > 30 || ThinTicks is < 1 or > 60 ||
            Cloud is not { Count: >= 1 and <= 256, Delay: >= 0 and <= 20, Jitter: >= 0 and <= 500, SpeedMinimum: >= 0 and <= 500, SpeedRandom: >= 1 and <= 500, RiseMinimum: >= 0 and <= 500, RiseRandom: >= 1 and <= 500, Brake: >= 1 and <= 30, StartSize: >= 1 and <= 8192, MinimumSize: >= 1 and <= 8192, RandomSize: >= 1 and <= 8192, Grow: >= 1 and <= 30, FirstFrame: >= 0 and <= 15, FrameCount: >= 1 and <= 16, Spin: >= 0 and <= 512, DriftUp: >= 0 and <= 64, Turbulence: >= 0 and <= 64, Swell: >= 0 and <= 256, ShadeRandom: >= 0 and <= 255, TopLight: >= 0 and <= 255 } ||
            Cloud.FirstFrame + Cloud.FrameCount > 16 ||
            Canister is not { Size: >= 1 and <= 8192, Spin: >= 0 and <= 4096, Frame: >= 0 and <= 15 } ||
            Trail is not { PerPoint: >= 1 and <= 8, Jitter: >= 0 and <= 500, Size: >= 1 and <= 8192, RandomSize: >= 1 and <= 8192, Grow: >= 0 and <= 512, Life: >= 1 and <= 60, Rise: >= 0 and <= 128 })
        {
            throw new InvalidDataException("The selected smoke presentation exceeds the native sprite, color, or motion bounds.");
        }
    }
}

public sealed record NativeBattleSmokeCloud(int Count, int Delay, int Jitter, int SpeedMinimum, int SpeedRandom, int RiseMinimum, int RiseRandom, int Brake, int StartSize, int MinimumSize, int RandomSize, int Grow, int FirstFrame, int FrameCount, int Spin, int DriftUp, int Turbulence, int Swell, byte Red, byte Green, byte Blue, byte Subtract, int ShadeRandom, int TopLight);
public sealed record NativeBattleSmokeCanister(int Size, int Spin, byte Shade, byte Subtract, int Frame);
public sealed record NativeBattleSmokeTrail(int PerPoint, int Jitter, int Size, int RandomSize, int Grow, int Life, int Rise, byte Shade, byte Subtract);

public sealed record NativeBattleCannonSmokeSprites(NativeBattleCannonSmoke Options, NativeBattleModuleResource Additive, NativeBattleModuleResource Subtractive);

public sealed record NativeBattleCannonSmokeState(int Tick, int PathPoint, int PathStep, int CanisterAge, ImmutableArray<NativeBattleSmokePuff?> Puffs);
public sealed record NativeBattleSmokePuff(int X, int Y, int Z, int Vx, int Vy, int Vz, int Size, int TargetSize, int Frame, int Angle, int Spin, int Wait, int ThinAt, int Shade, int Life, int Remaining);
