using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7Installation
{
    private sealed record ArchiveInfo(string Directory, string Key, Ff7ResourceRole? Role = null, string? En = null, string? Fr = null, string? De = null, string? Es = null, string? Ja = null)
    {
        internal string Name(string language) => (language switch
        {
            "fr" => Fr,
            "de" => De,
            "es" => Es,
            "ja" => Ja,
            _ => En
        }) ?? En ?? Key;

        internal bool Matches(string name) => name == Key || name == En || name == Fr || name == De || name == Es || name == Ja;

        internal string File(string language) => $"{Directory}/{Name(language)}.lgp";
    }

    private static readonly ArchiveInfo[] Archives =
    [
        new("field", "flevel", Ff7ResourceRole.FieldArchive, Fr: "fflevel", De: "gflevel", Es: "sflevel", Ja: "jfleve"),
        new("field", "char", Ff7ResourceRole.CharacterArchive),
        new("battle", "battle", Ff7ResourceRole.BattleArchive),
        new("battle", "magic", Ff7ResourceRole.MagicArchive),
        new("wm", "world", Ff7ResourceRole.WorldArchive, "world_us", "world_fr", "world_gm", "world_sp", "world_ja"),
        new("menu", "menu", Ff7ResourceRole.MenuArchive, "menu_us", "menu_fr", "menu_gm", "menu_sp", "menu_ja"),
        new("cd", "moviecam", Ff7ResourceRole.MovieCameraArchive),
        new("midi", "midi", Ff7ResourceRole.MidiArchive),
        new("cd", "cr", En: "cr_us", Fr: "cr_fr", De: "cr_gm", Es: "cr_sp", Ja: "cr_as"),
        new("cd", "disc", En: "disc_us", Fr: "disc_fr", De: "disc_gm", Es: "disc_sp"),
        new("minigame", "coaster"),
        new("minigame", "sub", Fr: "fsub", De: "gsub", Es: "ssub"),
        new("minigame", "chocobo", Fr: "fchocobo", De: "gchocobo", Es: "schocobo"),
        new("minigame", "condor", Ja: "condorj"),
        new("minigame", "high", En: "high-us", Fr: "high-fr", De: "high-ge", Es: "high-sp"),
        new("minigame", "snowboard", En: "snowboard-us", Fr: "snowboard-fr", De: "snowboard-ge", Es: "snowboard-sp")
    ];

    private static readonly Dictionary<Ff7ResourceRole, ArchiveInfo> ArchivesByRole = Archives.Where(info => info.Role.HasValue).ToDictionary(info => info.Role!.Value);
    private readonly IReadOnlyList<Ff7ResourceLocation> installedResources;
    private readonly Replacements? replacements;

    /// <summary>Returns a fresh resource generation. The caller owns the selected files for its lifetime.</summary>
    public Ff7Installation WithReplacements(IReadOnlyDictionary<string, string> files, Func<string, Ff7MenuPortrait>? decodePortrait = null, Func<string, PcTextureImage>? decodeTexture = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        IEnumerable<KeyValuePair<string, Func<string>>> sources = files.Select(pair => KeyValuePair.Create<string, Func<string>>(pair.Key, () => pair.Value));
        return new(RootDirectory, DataDirectory, Language, Layout, Profile, installedResources, new Replacements(sources, Language, decodePortrait, decodeTexture, deferred: false)) { Localizer = Localizer, ModOptions = ModOptions };
    }

    /// <summary>Resolves individual files on first use so that large movie packs can remain in their archives.</summary>
    public Ff7Installation WithReplacementSources(IReadOnlyDictionary<string, Func<string>> files, Func<string, Ff7MenuPortrait>? decodePortrait = null, Func<string, PcTextureImage>? decodeTexture = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        return new(RootDirectory, DataDirectory, Language, Layout, Profile, installedResources, new Replacements(files, Language, decodePortrait, decodeTexture, deferred: true)) { Localizer = Localizer, ModOptions = ModOptions };
    }

    private static string ValidatePath(string name, string path)
    {
        if (!Path.IsPathFullyQualified(path) || !File.Exists(path))
        {
            throw new InvalidDataException($"FFVII replacement '{name}' requires an existing absolute file path.");
        }
        return path;
    }

    public static bool SupportsReplacement(string path) => ParseTarget(path, null) is not null;

    internal bool HasArchiveReplacements(Ff7ResourceRole role)
    {
        string file = ArchivesByRole[role].File(Language);
        return replacements is not null && (replacements.Files.ContainsKey(file) || replacements.Members.ContainsKey(file));
    }

    public LgpArchive OpenArchive(Ff7ResourceRole role)
    {
        if (!ArchivesByRole.TryGetValue(role, out ArchiveInfo? archive))
        {
            throw new ArgumentException($"FFVII resource {role} is not an LGP archive.", nameof(role));
        }
        return LgpArchive.Open(GetRequired(role).Path, replacements: replacements?.Members.GetValueOrDefault(archive.File(Language)));
    }

    internal LgpArchive OpenArchive(string key)
    {
        string file = Archives.Single(info => info.Key == key).File(Language);
        return LgpArchive.Open(ResolveDataFile(file), replacements: replacements?.Members.GetValueOrDefault(file));
    }

    internal string ResolveDataFile(string file) => Replacement(file) ?? Path.Combine(DataDirectory, file);

    internal bool HasReplacement(string file) => replacements?.Files.ContainsKey(file) == true;

    internal string? Replacement(string file) => replacements?.Files.GetValueOrDefault(file)?.Value;

    private Ff7ResourceLocation SelectResource(Ff7ResourceLocation original)
    {
        return Replacement(ResourceFile(original)) is { } path ? original with { Path = path } : original;
    }

    private static string ResourceFile(Ff7ResourceLocation resource)
    {
        return $"{Path.GetFileName(Path.GetDirectoryName(resource.Path))}/{Path.GetFileName(resource.Path)}";
    }

    /// <summary>Reads the installed resource before any replacements, or returns null for an added file or member.</summary>
    public Stream? OpenOriginal(string path)
    {
        if (ParseTarget(path, Language) is not { } target)
        {
            return null;
        }
        string file = target.File;
        string? original = file switch
        {
            "music/hebios.bin" => null,
            _ when file.StartsWith("music/psf/", StringComparison.Ordinal) => null,
            _ when file.StartsWith("music/", StringComparison.Ordinal) => installedResources.Any(resource => resource.Role == Ff7ResourceRole.Music) ? Ff7MusicResources.ResolveOriginalPath(this, file["music/".Length..]) : null,
            _ when file.StartsWith("movies/", StringComparison.Ordinal) && file.EndsWith(".ogg", StringComparison.Ordinal) => null,
            _ when file.StartsWith("movies/", StringComparison.Ordinal) => installedResources.Any(resource => resource.Role == Ff7ResourceRole.Movies) ? Ff7MovieResources.ResolveOriginalPath(this, file["movies/".Length..]) : null,
            _ => installedResources.FirstOrDefault(resource => ResourceFile(resource).Equals(file, StringComparison.OrdinalIgnoreCase))?.Path ?? Path.Combine(DataDirectory, file)
        };
        if (!File.Exists(original))
        {
            return null;
        }
        if (target.Member is null)
        {
            return File.OpenRead(original);
        }
        using LgpArchive archive = LgpArchive.Open(original);
        IReadOnlyList<LgpEntry> matches = archive.Find(target.Member);
        if (matches.Count == 0)
        {
            return null;
        }
        if (matches.Count != 1)
        {
            throw new InvalidDataException($"The original FFVII archive member '{path}' is ambiguous.");
        }
        byte[] bytes = archive.ReadEntry(matches[0]);
        if (target.Section is { } section)
        {
            bytes = PcFieldFile.ReadCompressed(bytes).GetSection(section).ToArray();
        }
        return new MemoryStream(bytes, writable: false);
    }

    private sealed partial class Replacements
    {
        internal readonly Dictionary<string, Lazy<string>> Files = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, LgpReplacements> Members = new(StringComparer.OrdinalIgnoreCase);
        internal readonly Dictionary<string, Lazy<Ff7MenuPortrait>> Portraits = new(StringComparer.OrdinalIgnoreCase);

        internal Replacements(IEnumerable<KeyValuePair<string, Func<string>>> files, string language, Func<string, Ff7MenuPortrait>? decodePortrait, Func<string, PcTextureImage>? decodeTexture, bool deferred)
            : this(Prepare(files, language, deferred), language, decodePortrait, decodeTexture)
        {
        }

        private static IEnumerable<Source> Prepare(IEnumerable<KeyValuePair<string, Func<string>>> files, string language, bool deferred)
        {
            foreach ((string name, Func<string> resolve) in files)
            {
                if (ReplacementForLanguage(name, language) is { } target)
                {
                    Lazy<string> source = deferred ? new(() => ValidatePath(name, resolve())) : new(ValidatePath(name, resolve()));
                    yield return new(name, target, source, -1);
                }
            }
        }

        internal Replacements(IEnumerable<Source> files, string language, Func<string, Ff7MenuPortrait>? decodePortrait, Func<string, PcTextureImage>? decodeTexture)
        {
            Dictionary<string, Dictionary<string, string>> members = new(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> chunks = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string name, ReplacementTarget target, Lazy<string> source, _) in files)
            {
                if (target.Image is { } image)
                {
                    if (decodeTexture is null)
                    {
                        throw new NotSupportedException($"FFVII texture replacement '{name}' requires an external image decoder.");
                    }
                    AddTexture(image, () => decodeTexture(source.Value));
                    if (image.ArchiveKey is not null)
                    {
                        members.TryAdd(target.File, new(StringComparer.OrdinalIgnoreCase));
                    }
                    continue;
                }
                if (target.Member is null)
                {
                    Files[target.File] = source;
                    continue;
                }
                if (target.ExternalPortrait)
                {
                    if (decodePortrait is null)
                    {
                        throw new NotSupportedException($"FFVII portrait replacement '{name}' requires an external image decoder.");
                    }
                    Portraits[target.Member] = new(() => decodePortrait(source.Value));
                    continue;
                }
                string path = source.Value;
                if (!members.TryGetValue(target.File, out Dictionary<string, string>? archive))
                {
                    archive = new(StringComparer.OrdinalIgnoreCase);
                    members.Add(target.File, archive);
                }
                if (target.Section is { } section)
                {
                    chunks[$"{target.Member}.chunk.{(int)section + 1}"] = path;
                }
                else
                {
                    archive[target.Member] = path;
                }
            }
            foreach ((string file, Dictionary<string, string> archive) in members)
            {
                bool field = chunks.Count != 0 && file == ArchivesByRole[Ff7ResourceRole.FieldArchive].File(language);
                string prefix = Archives.Single(info => info.File(language) == file).Key + "/";
                Members.Add(file, new LgpReplacements(archive, field ? chunks : null)
                {
                    FieldTextures = prefix == "flevel/" ? BuildFieldTextures() : null,
                    TextureBinding = (texture, name) => BindTexture(texture, name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? name : prefix + name)
                });
            }
        }
    }

    private readonly record struct ReplacementTarget(string File, string? Member = null, PcFieldSectionKind? Section = null, bool ExternalPortrait = false, TextureAddress? Image = null);

    private static ReplacementTarget? ParseTarget(string path, string? language)
    {
        if (string.IsNullOrWhiteSpace(path) || path.AsSpan().ContainsAny(":*?\"<>|"))
        {
            return null;
        }
        string file = path.Replace('\\', '/').ToLowerInvariant();
        if (file.Split('/').Any(part => part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') || part.Any(char.IsControl)))
        {
            return null;
        }
        if (file.StartsWith("direct/", StringComparison.Ordinal))
        {
            file = file["direct/".Length..];
        }
        if (file.StartsWith("data/", StringComparison.Ordinal))
        {
            file = file["data/".Length..];
        }
        if (file.StartsWith("lang-", StringComparison.Ordinal))
        {
            int slash = file.IndexOf('/');
            if (slash < 0 || !OfficialLanguages.Contains(file[5..slash]) || language is not null && file[5..slash] != language)
            {
                return null;
            }
            file = file[(slash + 1)..];
        }
        if (IsExternalSound(file))
        {
            return new(file);
        }
        if (file == "menu/window.bin")
        {
            file = "kernel/window.bin";
        }
        if (file is "kernel/kernel.bin" or "kernel/kernel2.bin" or "kernel/window.bin" or "battle/scene.bin" or "battle/kage.dat"
            or "battle/sky_a.lmd" or "battle/sky_b.ply" or "battle/sky_c.lmd" or "battle/sky_d.ply"
            or "battle/camdat0.bin" or "battle/camdat1.bin" or "battle/camdat2.bin" or "battle/seffect1.tex" or "battle/seffect2.tex" or "battle/seffect3.tex" or "battle/rain7.tex"
            or "sound/audio.fmt" or "sound/audio.dat" or "wm/wm0.map" or "wm/wm2.map" or "wm/wm3.map")
        {
            return new(file);
        }

        int lastSlash = file.LastIndexOf('/');
        string directory = lastSlash < 0 ? "" : file[..lastSlash];
        string name = file[(lastSlash + 1)..];
        string extension = Path.GetExtension(name);
        if (file is "music/hebios.bin" or "music/psf/config.toml" || directory == "music/psf" && extension == ".psflib" && name.Length > extension.Length)
        {
            return new(file);
        }
        if (directory == "music/psf" && extension is ".psf" or ".minipsf" or ".ogg")
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            return stem.Length > 0 && stem.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? new($"music/{stem}") : null;
        }
        if (directory.StartsWith("field/", StringComparison.Ordinal) && extension is ".dds" or ".png" && ParseExternalFieldTexture(directory, name, language) is { } fieldTexture)
        {
            return fieldTexture;
        }
        if (extension is ".dds" or ".png" or ".bmp" && directory.Length == 0)
        {
            return ParseLooseBattleTexture(name);
        }
        if (directory is "music" or "music_ogg" or "music/vgmstream" or "movies")
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            if (stem.Length == 0 || stem.Contains('.'))
            {
                return null;
            }
            if (directory == "movies")
            {
                if (extension is ".ogg" or ".wav")
                {
                    return new($"movies/{stem}.ogg");
                }
                return extension is ".avi" or ".mp4" or ".mkv" or ".webm" ? new($"movies/{stem}.avi") : null;
            }
            return extension is ".ogg" or ".wav" ? new($"music/{stem}") : null;
        }
        return ParseArchiveTarget(file, name, extension, language);
    }

    private static ReplacementTarget? ParseArchiveTarget(string file, string name, string extension, string? language)
    {
        int lgp = file.IndexOf(".lgp/", StringComparison.Ordinal);
        int split = lgp >= 0 ? lgp + 4 : file.EndsWith(".lgp", StringComparison.Ordinal) ? file.Length : file.IndexOf('/');
        if (split < 0)
        {
            return null;
        }
        string root = file[..split];
        string stemName = root.EndsWith(".lgp", StringComparison.Ordinal) ? Path.GetFileNameWithoutExtension(root) : root;
        ArchiveInfo? info = Archives.FirstOrDefault(archive => archive.Matches(stemName));
        if (info is null || root.Contains('/') && root[..root.LastIndexOf('/')] != info.Directory)
        {
            return null;
        }
        string selected = info.Name(language ?? "en");
        if (language is not null && stemName != info.Key && stemName != selected)
        {
            return null;
        }
        string archiveFile = info.File(language ?? "en");
        if (split == file.Length)
        {
            return new(archiveFile);
        }
        string member = file[(split + 1)..];
        int chunk = member.LastIndexOf(".chunk.", StringComparison.Ordinal);
        if (info.Key == "flevel" && chunk >= 0)
        {
            string field = member[..chunk];
            ReadOnlySpan<char> number = member.AsSpan(chunk + ".chunk.".Length);
            if (field.Length is 0 or > 20 || field.Contains('/') || field.Contains('.') || number is not [>= '1' and <= '9'])
            {
                return null;
            }
            return new(archiveFile, field, (PcFieldSectionKind)(number[0] - '1'));
        }
        if (extension is ".dds" or ".png" or ".bmp")
        {
            return ParseExternalTexture(info, archiveFile, member, language);
        }
        if (name.Length > 20 || member.Contains('/') && info.Key != "magic")
        {
            return null;
        }
        bool supported = info.Key switch
        {
            "battle" => name.Length == 4 && extension == "" || extension is ".tex" or ".tac" or ".tad" or ".tam",
            "char" => extension is ".hrc" or ".rsd" or ".p" or ".tex" or ".a",
            "flevel" => extension is "" or ".tex" or ".nx" or ".xone" or ".siz" or ".tut",
            "magic" => extension is ".s" or ".rsd" or ".p" or ".tex" or ".lmd" or ".b" or ".d" or ".shp" or ".geo" or ".hrc" or ".anm" or ".script"
                or ['.', 't' or 'p' or 'a', >= '0' and <= '9', >= '0' and <= '9'],
            "midi" => extension == ".mid",
            "moviecam" => extension == ".cam",
            "world" => extension is "" or ".hrc" or ".rsd" or ".p" or ".tex" or ".a" or ".tbl" or ".bin" or ".ta" or ".ev",
            "menu" => extension == ".tex",
            "cr" => extension is ".tex" or ".bin",
            "chocobo" => extension is ".hrc" or ".rsd" or ".p" or ".tex" or ".a" or ".wat",
            "condor" => extension is ".p" or ".rsd" or ".bin" or ".tex" or ".tim" or ".tga",
            "high" => extension is ".adr" or ".p" or ".rsd" or ".a" or ".tex" or ".bin" or ".hrc",
            "snowboard" => extension is ".tex" or ".tmd",
            _ => false
        };
        return supported ? new(archiveFile, member) : null;
    }
}
