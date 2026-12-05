using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    /// <summary>Whether the current catalog supplies replacements for published native uploads.</summary>
    public bool CanPrepareContentUploads(ResourceSourceDescriptor source)
    {
        return HasLayout(source, ContentUploadLayout) && HasContentUploadTargets();
    }

    /// <summary>Prepares the selected complete content image under the caller's decoded byte budget.</summary>
    public DecodedModImage? PrepareContentUpload(ResourceSourceDescriptor source, TextureSourceUpload upload, long byteBudget)
    {
        if (byteBudget <= 0 || !CanPrepareContentUploads(source) || !IsContentUploadRegion(upload)
            || upload.X != 0 || upload.Y != 0 || upload.RegionWidth != upload.Width || upload.RegionHeight != upload.Height
            || contentUploads.GetValue(upload, _ => RecognizeContentUpload(upload)).Fingerprint is not DemasterTextureFingerprint fingerprint
            || HasContentFingerprintConflict(fingerprint)
            || FindContentUploadFiles(fingerprint).FirstOrDefault() is not { } file)
        {
            return null;
        }
        ValidateExplicitTextureLayout(file);
        DecodedModImage? decoded = ModImageDecoder.TryDecodeForPreload(file, byteBudget, retainBc7: true);
        if (decoded is not null)
        {
            ValidateContentImageDimensions(file, upload, decoded);
        }
        return decoded;
    }

    private IEnumerable<ModFile> FindContentUploadFiles(DemasterTextureFingerprint fingerprint)
    {
        return WithExtensions($"{ContentUploadPrefix}{fingerprint.High64:X16}_HD").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path));
    }

    private bool HasContentFingerprintConflict(DemasterTextureFingerprint fingerprint)
    {
        lock (contentUploadHashes)
        {
            return contentUploadHashes.TryGetValue(fingerprint.High64, out ulong previous) && previous != fingerprint.Low64;
        }
    }
}
