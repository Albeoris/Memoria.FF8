using System.Buffers.Binary;

namespace Memoria.FF7.Resources;

public sealed record Ff7BattleSummonCameraResources(IReadOnlyList<short> ChocoMogFirst, IReadOnlyList<short> ChocoMogSecond, IReadOnlyList<short> FatChocoboFirst, IReadOnlyList<short> FatChocoboSecond)
{
    internal IReadOnlyDictionary<byte, (IReadOnlyList<short> First, IReadOnlyList<short>? Second)> ModelScripts { get; init; } = new Dictionary<byte, (IReadOnlyList<short>, IReadOnlyList<short>?)>();

    public IReadOnlyList<short> Script(byte attack, bool firstVariant)
    {
        if (attack is 0x38 or 0x60)
        {
            return Script(attack == 0x60, firstVariant);
        }
        if (!ModelScripts.TryGetValue(attack, out var variants))
        {
            throw new InvalidDataException($"Missing FFVII summon camera for attack {attack:X2}.");
        }
        return firstVariant || variants.Second is null ? variants.First : variants.Second;
    }

    public IReadOnlyList<short> Script(bool fatChocobo, bool firstVariant) => fatChocobo
        ? firstVariant ? FatChocoboFirst : FatChocoboSecond
        : firstVariant ? ChocoMogFirst : ChocoMogSecond;
}

public sealed partial class Ff7PcExecutableData
{
    private static Ff7BattleSummonCameraResources ReadSummonCameras(Ff7PcExecutableImage image)
    {
        return new(Script(0x898738, 80), Script(0x8987D8, 80), Script(0x8981F0, 64), Script(0x898270, 64))
        {
            ModelScripts = new Dictionary<byte, (IReadOnlyList<short>, IReadOnlyList<short>?)>
            {
                [0x39] = (Script(0x8B8268, 106), Script(0x8B8340, 105)),
                [0x3A] = (Script(0x8C00C0, 116), Script(0x8C01A8, 119)),
                [0x3B] = (Script(0x8C4728, 97), Script(0x8C47F0, 115)),
                [0x3C] = (Script(0x8C9320, 134), Script(0x8C9430, 147)),
                [0x3D] = (Script(0x8042C8, 124), Script(0x8043C0, 124)),
                [0x3E] = (Script(0x8FC0F8, 99), Script(0x8FC1C0, 105)),
                [0x3F] = (Script(0x7FC870, 151), Script(0x7FC9A0, 154)),
                [0x40] = (Script(0x87AE80, 193), Script(0x87B008, 196)),
                [0x41] = (Script(0x897A30, 144), Script(0x897B50, 150)),
                [0x42] = (Script(0x89A690, 86), Script(0x89A740, 86)),
                [0x43] = (Script(0x7F92D8, 169), Script(0x7F9430, 169)),
                [0x44] = (Script(0x82B7E0, 181), null),
                [0x45] = (Script(0x82F770, 162), null),
                [0x46] = (Script(0x7F6520, 209), null),
                [0x47] = (Script(0x7F5378, 421), null),
                [0x61] = (Script(0x803828, 165), Script(0x803978, 165))
            }
        };

        IReadOnlyList<short> Script(uint address, int words) => ReadSummonCamera(image, address, words * sizeof(short));
    }

    public static IReadOnlyList<short> LoadChocoMogCamera(Ff7Installation installation, bool firstVariant, bool fatChocobo = false)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        uint address = fatChocobo
            ? firstVariant ? 0x8981F0u : 0x898270u
            : firstVariant ? 0x898738u : 0x8987D8u;
        return ReadSummonCamera(image, address, fatChocobo ? 128 : 160);
    }

    private static IReadOnlyList<short> ReadSummonCamera(Ff7PcExecutableImage image, uint address, int length)
    {
        byte[] bytes = image.ReadVirtual(address, length);
        short[] script = new short[bytes.Length / sizeof(short)];
        for (int index = 0; index < script.Length; index++)
        {
            script[index] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(index * sizeof(short)));
        }
        return Array.AsReadOnly(script);
    }
}
