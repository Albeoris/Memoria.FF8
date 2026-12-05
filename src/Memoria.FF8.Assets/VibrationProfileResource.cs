using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal sealed class VibrationProfileResource(ResourceService resources)
{
    internal static ResourceKey Key { get; } = new("gameplay/vibration-profiles");
    private long revision = -1;
    private VibrationProfileCatalog? catalog;

    public VibrationProfileCatalog Read()
    {
        long selectedRevision = resources.CatalogGeneration;
        if (catalog is null || revision != selectedRevision)
        {
            catalog = resources.ReadOptionalEncoded(Key) is { } bytes ? VibrationProfileCatalog.Read(bytes) : VibrationProfileCatalog.BuiltIn;
            revision = selectedRevision;
        }
        return catalog;
    }
}
