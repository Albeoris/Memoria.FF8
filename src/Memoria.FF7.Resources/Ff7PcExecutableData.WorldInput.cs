
namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static IReadOnlyList<byte> LoadWorldCollisionMasks(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        return Array.AsReadOnly(image.ReadVirtual(0x96DDB0, 26 * 8));
    }
}
