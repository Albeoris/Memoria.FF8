using Memoria.FF8.Assets;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

public static class VibrationProfileMods
{
    public const string PayloadPath = "gameplay/vibration-profiles.json";
    private const int MaximumDocumentBytes = 512 * 1024;

    public static bool TryPrepare(ModCatalogSnapshot catalog, out EncodedResource? resource, out ModFile? owner, out ModDiagnostic? failure)
    {
        resource = null;
        failure = null;
        owner = catalog.FindAll(ModFormat.Memoria, PayloadPath).FirstOrDefault();
        if (owner is null)
        {
            return true;
        }
        try
        {
            if (owner.ContentStamp?.Length > MaximumDocumentBytes)
            {
                throw new InvalidDataException("A vibration profile catalog may contain at most 512 KiB.");
            }
            byte[] data = owner.ReadBytes();
            if (data.Length > MaximumDocumentBytes)
            {
                throw new InvalidDataException("A vibration profile catalog may contain at most 512 KiB.");
            }
            _ = VibrationProfileCatalog.Read(data);
            resource = new EncodedResource(GameAssets.VibrationProfilesKey, "vibration-profiles-v1", owner.Revision, $"{owner.PackageId}:{owner.RelativePath}", data);
            return true;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            failure = new("Memoria.InvalidVibrationProfiles", exception.Message, owner.PackageId, owner.RelativePath);
            return false;
        }
    }
}
