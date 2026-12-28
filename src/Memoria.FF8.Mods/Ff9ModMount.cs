using System.Text;
using Memoria.FF8.Platform;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Converts the active package generation to typed, lazily read FFIX resources.</summary>
public static partial class Ff9ModMount
{
    private static readonly Lock discovery = new();
    internal const string AtlasRoot = "FF9_Data/EmbeddedAsset/UI/Atlas/";
    internal const string SpriteRoot = "FF9_Data/EmbeddedAsset/UI/Sprites/";
    internal const string StreamRoot = "StreamingAssets/";
    internal const string MovieRoot = StreamRoot + "ma/";
    internal const string SoundRoot = StreamRoot + "Assets/Resources/Sounds/";

    internal static bool IsMovie(string path)
    {
        return path.StartsWith(MovieRoot, StringComparison.OrdinalIgnoreCase) && path.EndsWith(".bytes", StringComparison.OrdinalIgnoreCase);
    }

    public static Ff9Resources Open(string root, string language, string? modsDirectory = null, ModDirectories? locations = null)
    {
        if (locations == null && modsDirectory == null)
        {
            ApplicationPaths paths = ApplicationPaths.Current;
            string package = ApplicationInstallation.ResolveModPackageDirectory(ApplicationInstallation.DataDirectory);
            if (paths.RecompLauncherData == null)
            {
                package = ApplicationInstallation.ConfiguredModPackageDirectory(package);
            }
            locations = ApplicationInstallation.ResolveModDirectories(package, root, paths, LauncherSettings.Load(paths.LauncherSettings));
        }
        var directories = locations?.Discovery ?? [modsDirectory!];
        if (!directories.Any(directory => Directory.Exists(Path.Combine(directory, nameof(ModFormat.MemoriaIX)))))
        {
            return new Ff9Resources(root, language);
        }
        ModRuntime runtime = new(ApplicationInstallation.DataDirectory, format => format == ModFormat.MemoriaIX, prepare: snapshot => Validate(snapshot, root), watch: false, edition: ModLibraryProfile.Ff9Edition, language: language, modsDirectory: modsDirectory, modLocations: locations, useReadGenerations: true);
        try
        {
            // A roster preview and a world transfer can both request this installation. Discovery
            // takes an exclusive generation lease, but each published reader owns an independent pin.
            lock (discovery)
            {
                if (!runtime.PreparePending(true) || !runtime.CommitPending())
                {
                    throw new InvalidDataException("Failed to prepare FFIX packages. " + string.Join(" ", runtime.PresentationDiagnostics.Select(issue => issue.Message)));
                }
            }
            return new Ff9Resources(root, language, Prepare(runtime.Catalog, runtime));
        }
        catch
        {
            runtime.Dispose();
            throw;
        }
    }

    /// <summary>Finish pending transactions while the launcher holds the installation lease.</summary>
    public static void CompleteApplications(ModPackageInstaller installer, string gameDirectory, string language, ModDirectories locations)
    {
        using ModRuntime validation = new(ApplicationInstallation.DataDirectory, format => format == ModFormat.MemoriaIX, prepare: snapshot => Validate(snapshot, gameDirectory), watch: false, edition: ModLibraryProfile.Ff9Edition, language: language, modLocations: locations);
        if (!validation.PreparePending(true) || !validation.CommitPending())
        {
            throw new InvalidDataException("Failed to validate FFIX package generation. " + string.Join(" ", validation.PresentationDiagnostics.Select(issue => issue.Message)));
        }
        HashSet<string> accepted = ModLibraryProfile.AcceptedPackages(validation.View, installer.ModsRoot);
        var errors = installer.CompleteStartupApplications(accepted).Where(result => result.Error != null).Select(result => result.Error).ToArray();
        if (errors.Length != 0)
        {
            throw new InvalidDataException(string.Join(" ", errors.Concat(validation.PresentationDiagnostics.Select(issue => issue.Message))));
        }
    }

    public static ModPreparationResult Validate(ModCatalogSnapshot snapshot, string gameDirectory)
    {
        List<string> usable = [];
        List<ModDiagnostic> diagnostics = [];
        foreach (var group in snapshot.Files.Where(file => file.Format == ModFormat.MemoriaIX).GroupBy(file => file.PackageId))
        {
            try
            {
                using Ff9Content probe = new();
                Dictionary<string, ModFile> files = group.ToDictionary(file => file.RelativePath, StringComparer.OrdinalIgnoreCase);
                bool hasTables = Apply(probe, files, validate: true);
                if (hasTables)
                {
                    using Ff9Resources resources = new(gameDirectory, content: probe);
                }
                if (hasTables || probe.HasReplacements)
                {
                    usable.Add(group.Key);
                }
                else
                {
                    diagnostics.Add(new("ix-no-resources", "No supported replacements in the selected options.", group.Key));
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or NotSupportedException or OverflowException or ArgumentException or FormatException)
            {
                diagnostics.Add(new("ix-invalid-resources", error.Message, group.Key));
            }
        }
        return new(true, usable, diagnostics);
    }

    public static Ff9Content Prepare(ModCatalogSnapshot snapshot, IDisposable? owner = null)
    {
        Ff9Content result = new(owner);
        var packages = snapshot.Files.Where(file => file.Format == ModFormat.MemoriaIX).ToLookup(file => file.PackageId);
        foreach (ModPackage package in snapshot.Packages.Where(package => package.Format == ModFormat.MemoriaIX && package.Status == ModEffectiveStatus.Active).OrderBy(package => package.Priority))
        {
            Apply(result, packages[package.Id].ToDictionary(file => file.RelativePath, StringComparer.OrdinalIgnoreCase));
        }
        return result;
    }

    static partial void ApplyVoice(Ff9Content target, Dictionary<string, ModFile> files);

    private static bool Apply(Ff9Content target, Dictionary<string, ModFile> files, bool validate = false)
    {
        bool hasTables = false;
        ApplyVoice(target, files);
        int? tileSize = files.TryGetValue("Memoria.ini", out var settings) ? ReadTileSize(settings) : null;
        foreach ((string path, ModFile file) in files)
        {
            if (Ff9DataAdapter.Apply(target.Party, file))
            {
                hasTables = true;
                continue;
            }
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if ((path.Contains(AtlasRoot, StringComparison.OrdinalIgnoreCase) || path.Contains(SpriteRoot, StringComparison.OrdinalIgnoreCase)) && extension is "" or ".png")
            {
                string name = Path.GetFileNameWithoutExtension(path);
                if (!Ff9Resources.IsUiAtlasName(name))
                {
                    target.SetSprite(name, () => Ff9AtlasAdapter.Texture(file));
                    continue;
                }
                ModFile? descriptor = files.GetValueOrDefault(path + ".tpsheet") ?? files.GetValueOrDefault(Path.ChangeExtension(path, ".tpsheet"));
                if (validate)
                {
                    Ff9AtlasAdapter.Read(file, descriptor);
                }
                target.ApplyAtlas(name, basis => Ff9AtlasAdapter.Apply(basis, file, descriptor));
                continue;
            }
            if (path.StartsWith(SoundRoot, StringComparison.OrdinalIgnoreCase) && extension is ".ogg" or ".bytes")
            {
                string sound = path[SoundRoot.Length..];
                string key = sound.EndsWith(".akb.bytes", StringComparison.OrdinalIgnoreCase) ? sound[..^10] : sound[..^extension.Length];
                if (key.StartsWith(VoiceRoot, StringComparison.OrdinalIgnoreCase))
                {
                    target.SetVoice(Catalog(target).Register(key), () => Audio(file, extension == ".ogg"));
                }
                else
                {
                    target.SetSound(key, () => Audio(file, extension == ".ogg"));
                }
                continue;
            }
            if (path.StartsWith(StreamRoot, StringComparison.OrdinalIgnoreCase))
            {
                string address = path[StreamRoot.Length..];
                if (IsMovie(path) ||
                    address.StartsWith("p0data", StringComparison.OrdinalIgnoreCase) && extension == ".bin" && int.TryParse(address.AsSpan(6, address.Length - 10), out _))
                {
                    target.SetStream(address, Segment(file).Path, tileSize);
                    continue;
                }
            }
            if (path.StartsWith("FF9_Data/EmbeddedAsset/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("StreamingAssets/Assets/Resources/", StringComparison.OrdinalIgnoreCase))
            {
                string address = path[(path.IndexOf('/') + 1)..];
                if (extension == ".png")
                {
                    target.SetTexture(address, () => Ff9AtlasAdapter.Texture(file));
                }
                else if (extension is ".bytes" or ".mes" or ".txt" or ".bin")
                {
                    target.SetData(address, file.ReadBytes);
                }
            }
        }
        return hasTables;
    }

    private static ModFileSegment Segment(ModFile file)
    {
        return file.ResolveFileSegment() ?? throw new InvalidDataException($"Missing physical stream for {file.RelativePath}.");
    }

    internal static Ff9AudioSource Audio(ModFile file, bool vorbis)
    {
        ModFileSegment source = Segment(file);
        if (!vorbis)
        {
            byte[] data = file.ReadBytes();
            AkbAudio audio = file.RelativePath.StartsWith(SoundRoot + VoiceRoot, StringComparison.OrdinalIgnoreCase) ? AkbAudio.ParseVoice(data) : AkbAudio.Parse(data);
            return new(source.Path, source.Offset + AkbAudio.PayloadOffset, audio);
        }
        using FileStream stream = File.OpenRead(source.Path);
        stream.Position = source.Offset;
        Span<byte> header = stackalloc byte[58];
        stream.ReadExactly(header);
        return new(source.Path, source.Offset, AkbAudio.FromVorbis(header, checked((int)source.Length)));
    }

    private static int? ReadTileSize(ModFile file)
    {
        bool graphics = false;
        int? size = null;
        bool enabled = true;
        foreach (string line in Encoding.UTF8.GetString(file.ReadBytes()).TrimStart('\uFEFF').Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith('['))
            {
                graphics = line.Equals("[Graphics]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            string[] pair = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (!graphics || pair.Length != 2)
            {
                continue;
            }
            if (pair[0].Equals("TileSize", StringComparison.OrdinalIgnoreCase))
            {
                size = int.TryParse(pair[1], out int value) && value is > 0 and <= 1024 ? value : throw new InvalidDataException("Invalid field tile size.");
            }
            if (pair[0].Equals("Enabled", StringComparison.OrdinalIgnoreCase))
            {
                enabled = pair[1] != "0";
            }
        }
        return enabled ? size : null;
    }
}
