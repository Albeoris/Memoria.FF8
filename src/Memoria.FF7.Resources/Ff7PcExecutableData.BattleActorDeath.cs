using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleActorModelResources(Ff7BattleActorDeathResources Death, IReadOnlyList<byte> PlayerHurtActions, Ff7BattleSummonCameraResources? SummonCameras = null)
{
    public Ff7BattleSummonModelResources? SummonModels { get; init; }
    public Ff7BattleSummonSounds? SummonSounds { get; init; }
    public Ff7BattleLimitAnimationResources? LimitAnimations { get; init; }
    public Lazy<Ff7BattleQuakeEmissionTables>? QuakeEmissions { get; init; }
    public Lazy<Ff7BattleIce3Tables>? Ice3Tables { get; init; }
    public Lazy<IReadOnlyList<short>>? StigmaCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? GreatGospelCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? GreatGospelAlternateCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? WhirlsandCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? TentacleCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? CatastropheCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? FinalDissolveCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? SuperNovaCamera { get; init; }
    public Lazy<IReadOnlyList<short>>? FinalDissolveFlashes { get; init; }
    public Lazy<Ff7BattleTentacleGround>? TentacleGround { get; init; }
    public Lazy<IReadOnlyList<Ff7BattleParticlePoint>>? IfritFlight { get; init; }
    public Lazy<Ff7BattleSummonTerrain>? RamuhRock { get; init; }
    public Lazy<Ff7BattleHadesField>? HadesField { get; init; }
    public Lazy<Ff7BattleTypoonLayout>? TypoonLayout { get; init; }
    public Lazy<IReadOnlyList<Ff7BattleParticlePoint>>? NeoBahamutRim { get; init; }
    public Lazy<Ff7BattleBetaField>? BetaField { get; init; }
    public Lazy<Ff7BattleShadowFlareTables>? ShadowFlareTables { get; init; }
}

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleActorModelResources LoadBattleActorModelResources(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        byte[] values = image.ReadVirtual(0x8FE1F6, 15 * sizeof(short));
        short[] lift = new short[15];
        for (int index = 0; index < lift.Length; index++)
        {
            lift[index] = BinaryPrimitives.ReadInt16LittleEndian(values.AsSpan(index * sizeof(short)));
        }
        Ff7BattleActorDeathResources death = new(BitConverter.ToSingle(image.ReadVirtual(0x7B7680, sizeof(float))), Array.AsReadOnly(lift));
        return new(death, Array.AsReadOnly(image.ReadVirtual(0x7B76C0, 5)), ReadSummonCameras(image))
        {
            SummonModels = LoadSummonModels(installation),
            SummonSounds = ReadSummonSounds(image),
            LimitAnimations = LoadBattleLimitAnimations(installation),
            QuakeEmissions = new(() => LoadBattleQuakeEmissions(installation)),
            StigmaCamera = new(() => ReadSummonCamera(image, 0x7E3320, 110)),
            GreatGospelCamera = new(() => ReadSummonCamera(image, 0x7F3558, 174)),
            GreatGospelAlternateCamera = new(() => ReadSummonCamera(image, 0x7F3608, 174)),
            WhirlsandCamera = new(() => ReadSummonCamera(image, 0x7E2BA8, 82)),
            TentacleCamera = new(() => ReadSummonCamera(image, 0x7E2938, 84)),
            CatastropheCamera = new(() => ReadSummonCamera(image, 0x7ED740, 188)),
            FinalDissolveCamera = new(() => ReadSummonCamera(image, 0x7E2D38, 54)),
            SuperNovaCamera = new(() => ReadSummonCamera(image, 0x7D7248, 808)),
            FinalDissolveFlashes = new(() => ReadFinalDissolveFlashes(image)),
            TentacleGround = new(() => LoadBattleTentacleGround(installation)),
            IfritFlight = new(() => LoadBattleIfritFlight(installation)),
            RamuhRock = new(() => LoadBattleRamuhRock(installation)),
            HadesField = new(() => LoadBattleHadesField(installation)),
            TypoonLayout = new(() => LoadBattleTypoonLayout(installation)),
            NeoBahamutRim = new(() => LoadBattleNeoBahamutRim(installation)),
            ShadowFlareTables = new(() => LoadBattleShadowFlareTables(installation)),
            BetaField = new(() => LoadBattleBeta(installation)),
            Ice3Tables = new(() => LoadBattleIce3Tables(installation))
        };
    }
}
