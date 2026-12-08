using System.Text.Json;
using System.Text.Json.Serialization;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods;

public sealed record StartupArtworkSlide(PixelImage Image, int FadeInMilliseconds, int HoldMilliseconds, int FadeOutMilliseconds)
{
    public NativeStartupCreditsFrame Sample(int resourceIndex, TimeSpan elapsed)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        long time = elapsed.Ticks / TimeSpan.TicksPerMillisecond;
        if (time < FadeInMilliseconds)
        {
            return new(resourceIndex, (byte)(255 - time * 255 / FadeInMilliseconds), false, false, 0);
        }
        time -= FadeInMilliseconds + HoldMilliseconds;
        if (time < 0)
        {
            return new(resourceIndex, 0, false, false, 0);
        }
        if (time < FadeOutMilliseconds)
        {
            return new(resourceIndex, (byte)(time * 255 / FadeOutMilliseconds), false, false, 0);
        }
        return new(resourceIndex, 255, false, true, 0);
    }
}

public static class StartupArtworkSlides
{
    public const string Contract = "native-startup-slides-v1";
    public const string DocumentPath = "shell/startup-slides.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private sealed record Document([property: JsonRequired] int SchemaVersion, [property: JsonRequired] Entry[] Slides);
    private sealed record Entry([property: JsonRequired] string Image, string? ImageSha256, [property: JsonRequired] int FadeInMilliseconds, [property: JsonRequired] int HoldMilliseconds, [property: JsonRequired] int FadeOutMilliseconds);

    public static bool TryPrepare(ModCatalogSnapshot catalog, out IReadOnlyList<StartupArtworkSlide> slides, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        if (catalog.PreparedStartupSlides is { } prepared)
        {
            slides = prepared;
            diagnostics = [];
            return true;
        }
        List<StartupArtworkSlide> result = [];
        HashSet<ModFile> selectedSources = [];
        List<ModDiagnostic> errors = [];
        var active = catalog.Packages.Where(package => package.Status == ModEffectiveStatus.Active).ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.Memoria && (file.CompatibilityContract == Contract || file.CompatibilityContract is null && file.RelativePath.Equals(DocumentPath, StringComparison.OrdinalIgnoreCase))))
        {
            if (!active.TryGetValue(file.PackageId, out ModPackage? package))
            {
                continue;
            }
            try
            {
                if (package.Descriptor is null && file.CompatibilityDescriptor is null)
                {
                    throw new InvalidDataException("A startup slide requires a native mod descriptor.");
                }
                if (file.AbsolutePath is { } physical && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, file.RelativePath) != physical)
                {
                    throw new InvalidDataException("Startup slide documents must be inside their package directory.");
                }
                ModFormat sourceFormat = file.CompatibilityDescriptor is null ? ModFormat.Memoria : ModFormat.Junction;
                foreach (Entry entry in Read(file))
                {
                    if (entry.FadeInMilliseconds + entry.HoldMilliseconds + entry.FadeOutMilliseconds == 0)
                    {
                        continue;
                    }
                    ModFile? artwork = catalog.FindAll(sourceFormat, entry.Image).FirstOrDefault(candidate => candidate.PackageId.Equals(package.Id, StringComparison.OrdinalIgnoreCase));
                    if (artwork is null || entry.ImageSha256 is not null && !entry.ImageSha256.Equals(artwork.ContentSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidDataException($"Startup image '{entry.Image}' is missing or changed in '{package.Name}'.");
                    }
                    if (artwork.AbsolutePath is { } imagePath && ModResourcePath.GetAbsolutePath(package.ResourceRoot, NativeModDescriptor.FileName, artwork.RelativePath) != imagePath)
                    {
                        throw new InvalidDataException("Startup artwork must be inside its package directory.");
                    }
                    result.Add(new(ModImageDecoder.DecodeWholeContent(artwork).Image, entry.FadeInMilliseconds, entry.HoldMilliseconds, entry.FadeOutMilliseconds));
                    selectedSources.Add(artwork);
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException)
            {
                errors.Add(new("Memoria.InvalidStartupSlide", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        slides = result.Count == 0 ? Array.Empty<StartupArtworkSlide>() : result.AsReadOnly();
        diagnostics = errors.AsReadOnly();
        if (errors.Count != 0)
        {
            return false;
        }
        catalog.PreparedStartupSlideSources = selectedSources;
        catalog.PreparedStartupSlides = slides;
        return true;
    }

    internal static void ValidateDocument(ModFile file) => _ = Read(file);

    private static Entry[] Read(ModFile file)
    {
        const int maximumBytes = 16384;
        if (file.ContentStamp is { Length: > maximumBytes })
        {
            throw new InvalidDataException("The startup slides document exceeds its size limit.");
        }
        byte[] bytes = file.ReadBytes();
        Document? document = bytes.Length <= maximumBytes ? JsonSerializer.Deserialize<Document>(bytes, Json) : null;
        if (document is not { SchemaVersion: 1, Slides.Length: > 0 and <= 16 } ||
            document.Slides.Any(entry => entry is null || !CompatibilityPackages.IsLogicalPath(entry.Image) || !entry.Image.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || entry.ImageSha256 is not null && !OfficialModCatalog.IsDigest(entry.ImageSha256)
                || entry.FadeInMilliseconds is < 0 or > 60000 || entry.HoldMilliseconds is < 0 or > 60000 || entry.FadeOutMilliseconds is < 0 or > 60000))
        {
            throw new InvalidDataException($"Invalid startup slide document '{file.RelativePath}'.");
        }
        return document.Slides;
    }
}
