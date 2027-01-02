using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Platform;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

/// <summary>Keeps immutable FFVII file versions alive while scenes or suspended worlds can still read them.</summary>
public sealed class SeventhHeavenMount : IDisposable
{
    private readonly Dictionary<ModFile, string> paths = new(ReferenceEqualityComparer.Instance);
    private readonly ModPackageReadGenerations backings = new(reclaimOnDispose: false);
    private DirectoryInfo? directory;
    private bool disposed;

    public Ff7Installation Open(LaunchOptions options, ModCatalogSnapshot? catalog = null)
    {
        Ff7Installation installation = Ff7Installation.Discover(options.Ff7GameDirectory ?? throw new InvalidOperationException("Select a FINAL FANTASY VII installation before loading this world."), options.Ff7ResourceLanguage);
        if (catalog is null)
        {
            string modRoot = Directory.Exists(options.GameDirectory) ? options.GameDirectory : installation.RootDirectory;
            using ModRuntime runtime = new(ApplicationInstallation.DataDirectory, watch: false, modsDirectory: options.ModsDirectory, modLocations: options.ModLocations, additionalBaseDirectories: options.ModLocations is null ? [modRoot] : null);
            catalog = runtime.ReadSeventhHeaven();
        }
        return Ff7Localization.Apply(Apply(installation, catalog), catalog);
    }

    public Ff7Installation Apply(Ff7Installation installation, ModCatalogSnapshot catalog)
    {
        lock (paths)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            HashSet<string> enabled = new(StringComparer.OrdinalIgnoreCase);
            Ff7ModOptions settings = installation.ModOptions;
            SeventhHeavenMarkers markers = new(installation);
            foreach (ModPackage package in catalog.Packages.Where(package => package.Format == ModFormat.SeventhHeaven && package.Status == ModEffectiveStatus.Active).Reverse())
            {
                if (package.JunctionMetadata?.GameLanguages is { Count: > 0 } languages && !languages.Contains("ANY", StringComparer.OrdinalIgnoreCase) && !languages.Contains(installation.Language, StringComparer.OrdinalIgnoreCase))
                {
                    throw new NotSupportedException($"{package.Name} does not support FFVII language '{installation.Language}'.");
                }
                if (package.BackingPath is { } backing)
                {
                    backings.RetainBacking(backing);
                }
                if (package.JunctionMetadata is { } metadata)
                {
                    foreach (SeventhHeavenMarker marker in metadata.SeventhHeavenMarkers)
                    {
                        markers.Enable(marker);
                    }
                    settings = settings with
                    {
                        AdvancedBlinking = metadata.AdvancedBlinking ?? settings.AdvancedBlinking,
                        ExternalOpeningMusic = metadata.ExternalOpeningMusic || settings.ExternalOpeningMusic,
                        ExternalSfx = metadata.ExternalSfx ?? settings.ExternalSfx,
                        CenterExternalSfx = metadata.CenterExternalSfx ?? settings.CenterExternalSfx,
                        Footsteps = metadata.Footsteps ?? settings.Footsteps
                    };
                }
                enabled.Add(package.Id);
            }

            // The first package in load order wins. Apply lower priority aliases first.
            List<Ff7ReplacementSource> files = [];
            Dictionary<string, Func<Ff7ResourceContext, bool>> conditions = new(StringComparer.Ordinal);
            foreach (ModFile file in catalog.Files.Where(file => file.Format == ModFormat.SeventhHeaven && enabled.Contains(file.PackageId)).Reverse())
            {
                Func<Ff7ResourceContext, bool>? test = null;
                if (file.Ff7Condition is { } condition && !conditions.TryGetValue(condition.Key, out test))
                {
                    test = condition.Bind(markers);
                    conditions.Add(condition.Key, test);
                }
                if (test is not null && file.Ff7Condition is { NeedsState: false })
                {
                    if (!test(default))
                    {
                        continue;
                    }
                    test = null;
                }
                files.Add(new(file.RelativePath, () => Materialize(file), test));
            }
            if (settings != installation.ModOptions)
            {
                installation = installation.WithModOptions(settings);
            }
            return files.Count == 0 ? installation : installation.WithConditionalReplacements(files, DecodePortrait, DecodeTexture);
        }
    }

    private string Materialize(ModFile file)
    {
        lock (paths)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (paths.TryGetValue(file, out string? path))
            {
                return path;
            }
            directory ??= Directory.CreateTempSubdirectory("Memoria-FFVII-");
            path = Path.Combine(directory.FullName, Guid.NewGuid().ToString("N") + Path.GetExtension(file.RelativePath));
            using (FileStream output = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.CopyTo(output);
            }
            paths.Add(file, path);
            return path;
        }
    }

    private static PcTextureImage DecodeTexture(string path)
    {
        PixelImage image = ModImageDecoder.Decode(File.ReadAllBytes(path), path).Image;
        uint[] pixels = new uint[image.Pixels.Length];
        for (int i = 0; i < pixels.Length; i++)
        {
            Rgba32 value = image.Pixels[i];
            pixels[i] = (uint)value.A << 24 | (uint)value.R << 16 | (uint)value.G << 8 | value.B;
        }
        return new(image.Width, image.Height, pixels);
    }

    private static Ff7MenuPortrait DecodePortrait(string path)
    {
        return DecodePortrait(ModImageDecoder.Decode(File.ReadAllBytes(path), path).Image);
    }

    internal static Ff7MenuPortrait DecodePortrait(PixelImage image)
    {
        // The menu samples the upper-left 84 by 96 pixels of a 128 by 128 texture.
        int width = image.Width * 21 / 32;
        int height = image.Height * 3 / 4;
        if (width == 0 || height == 0)
        {
            throw new InvalidDataException("FFVII portrait replacement is too small.");
        }
        uint[] pixels = new uint[checked(width * height)];
        Rgba32[] source = image.Pixels;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Rgba32 pixel = source[y * image.Width + x];
                pixels[y * width + x] = ((uint)pixel.A << 24) | ((uint)pixel.R << 16) | ((uint)pixel.G << 8) | pixel.B;
            }
        }
        return new(width, height, pixels);
    }

    public void Dispose()
    {
        lock (paths)
        {
            if (!disposed)
            {
                backings.Dispose();
                directory?.Delete(true);
                paths.Clear();
                disposed = true;
            }
        }
    }
}
