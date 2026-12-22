using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleActorModelResources(Ff7BattleActorDeathResources Death, IReadOnlyList<byte> PlayerHurtActions, Ff7BattleSummonCameraResources? SummonCameras = null)
{
    public Ff7BattleSummonModelResources? SummonModels { get; init; }
    public Ff7BattleLimitAnimationResources? LimitAnimations { get; init; }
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
        return new(death, Array.AsReadOnly(image.ReadVirtual(0x7B76C0, 5)), new(ReadSummonCamera(image, 0x898738, 160), ReadSummonCamera(image, 0x8987D8, 160), ReadSummonCamera(image, 0x8981F0, 128), ReadSummonCamera(image, 0x898270, 128)))
        {
            SummonModels = LoadSummonModels(installation),
            LimitAnimations = LoadBattleLimitAnimations(installation)
        };
    }
}
