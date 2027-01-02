using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Reads FFVII replacements from a 7th Heaven folder or standalone IRO.</summary>
public static class SeventhHeavenModImporter
{
    private static readonly HashSet<string> MetadataFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "mod.xml", "readme.txt", "readme.md", "readme.html", "license", "license.txt", "license.md"
    };

    public static JunctionModPackage Open(string path, IReadOnlyDictionary<string, int>? optionOverrides = null)
    {
        return Open(path, optionOverrides, requireReplacements: false);
    }

    internal static JunctionModPackage Open(string path, IReadOnlyDictionary<string, int>? optionOverrides, bool requireReplacements)
    {
        string sourcePath = Path.GetFullPath(path);
        if (!Directory.Exists(sourcePath) && !sourcePath.EndsWith(".iro", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("7th Heaven requires a mod folder or a standalone .iro archive.");
        }
        (XElement root, IReadOnlyList<JunctionReplacement> files) = JunctionModImporter.ReadSource(sourcePath);
        return Open(sourcePath, root, files, optionOverrides, requireReplacements);
    }

    internal static JunctionModPackage OpenDownload(string sourcePath, IReadOnlyList<JunctionReplacement>? files)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        (XElement root, IReadOnlyList<JunctionReplacement> sourceFiles) = JunctionModImporter.ReadSource(sourcePath, files);
        return Open(sourcePath, root, sourceFiles, null, requireReplacements: true);
    }

    private static JunctionModPackage Open(string sourcePath, XElement root, IReadOnlyList<JunctionReplacement> files, IReadOnlyDictionary<string, int>? optionOverrides, bool requireReplacements)
    {
        Dictionary<string, SeventhHeavenMarker> markers = new(StringComparer.OrdinalIgnoreCase);
        foreach (JunctionReplacement file in files)
        {
            // Inspect every executable payload, including disabled options, before publishing any resources.
            if (!IsPluginOrScript(file.SourcePath))
            {
                if (!JunctionModImporter.IsExecutableContent(file.SourcePath))
                {
                    continue;
                }
                if (SeventhHeavenMarkers.Recognize(file) is { } marker)
                {
                    markers.Add(file.SourcePath, marker);
                    continue;
                }
            }
            throw new NotSupportedException($"7th Heaven executable content is unsupported: {file.SourcePath}.");
        }
        if (markers.Count != 0)
        {
            files = files.Where(file => !markers.ContainsKey(file.SourcePath)).ToArray();
        }
        SeventhHeavenManifest.Normalize(root, files);
        JunctionModPackage selected = Select(sourcePath, root, files, markers, optionOverrides);
        if (!requireReplacements || selected.Files.Count != 0)
        {
            return selected;
        }

        // Some packages start with every optional folder disabled. Validate an actual alternative against the same archive index.
        foreach (JunctionOptionValue choice in selected.Manifest.OptionValues.Where(choice => selected.Manifest.Options.GetValueOrDefault(choice.Setting) != choice.Value))
        {
            Dictionary<string, int> alternative = new(selected.Manifest.Options, StringComparer.OrdinalIgnoreCase) { [choice.Setting] = choice.Value };
            try
            {
                if (Select(sourcePath, root, files, markers, alternative).Files.Count > 0)
                {
                    return selected;
                }
            }
            catch (NotSupportedException)
            {
                // A different option may select a supported replacement folder.
            }
        }
        throw new NotSupportedException("No supported FFVII replacements are selected.");
    }

    private static JunctionModPackage Select(string sourcePath, XElement root, IReadOnlyList<JunctionReplacement> files, IReadOnlyDictionary<string, SeventhHeavenMarker> markers, IReadOnlyDictionary<string, int>? optionOverrides)
    {
        JunctionModImporter.ManifestSelection selection = JunctionModImporter.SelectManifest(root, files, optionOverrides, JunctionModImporter.ManifestMode.SeventhHeaven);
        JunctionManifestMetadata metadata = selection.Metadata;
        if (markers.Count != 0)
        {
            metadata = metadata with { SeventhHeavenMarkers = SeventhHeavenMarkers.Select(markers, root, selection.Folders) };
        }
        // IRO manifests authored under a decimal-comma locale still identify one decimal release.
        if (metadata.Version is { } version && version.Split(',') is [string major, string minor] &&
            major.Length > 0 && minor.Length > 0 && major.All(char.IsAsciiDigit) && minor.All(char.IsAsciiDigit))
        {
            metadata = metadata with { Version = major + "." + minor };
        }
        // The shared importer selects English assets. A language-dependent selection cannot be reused for another language.
        if (metadata.GameLanguages.Count == 0 || root.Elements().Where(IsFolder).Descendants("GameLanguage").Any())
        {
            metadata = metadata with { GameLanguages = ["EN"] };
        }
        string name = root.Element("Name")?.Value.Trim() ?? Path.GetFileNameWithoutExtension(sourcePath);
        static bool IsFolder(XElement element) => element.Name == "ModFolder" || element.Name == "Conditional";

        List<string> diagnostics = [.. selection.Diagnostics];
        List<JunctionReplacement> variants = [];
        Dictionary<string, JunctionReplacement> replacements = new(StringComparer.OrdinalIgnoreCase);

        // 7th Heaven maps active folders in declaration order. It maps the root only when none are active.
        string[] declaredFolders = root.Elements().Where(IsFolder).Select(folder => JunctionModImporter.NormalizePath(folder.Attribute("Folder")!.Value) + "/").ToArray();
        HashSet<string> sourcePaths = selection.ResourceFiles.Select(file => file.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> disabledAnimations = new(metadata.DisabledAnimatedFields, StringComparer.OrdinalIgnoreCase);
        HashSet<string> looseModels = sourcePaths.Where(path => path.EndsWith(".hrc", StringComparison.OrdinalIgnoreCase)).Select(path => path[..(path.LastIndexOf('/') + 1)]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool activeConditional = false;
        foreach (XElement conditional in root.Elements("Conditional"))
        {
            if (JunctionModImporter.ReadSeventhHeavenConditions(conditional, selection.Options) is { } rules)
            {
                activeConditional = true;
                AddFolder(JunctionModImporter.NormalizePath(conditional.Attribute("Folder")!.Value), rules);
            }
        }
        foreach (string folder in selection.Folders.DefaultIfEmpty(""))
        {
            if (folder.Length != 0 || !activeConditional)
            {
                AddFolder(folder, null);
            }
        }

        void AddFolder(string folder, IReadOnlyDictionary<string, SeventhHeavenCondition>? rules)
        {
            string prefix = folder.Length == 0 ? "" : folder + "/";
            string[] nestedFolders = declaredFolders.Where(candidate => candidate.Length > prefix.Length && candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (JunctionReplacement file in selection.ResourceFiles)
            {
                string pathInMod = file.SourcePath;
                if (!pathInMod.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || nestedFolders.Any(nested => pathInMod.StartsWith(nested, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                string relativePath = pathInMod[prefix.Length..];
                bool musicTrack = relativePath.StartsWith("vgmstream/", StringComparison.OrdinalIgnoreCase) && Ff7Installation.SupportsReplacement("music/" + relativePath);
                if (MetadataFiles.Contains(pathInMod) || selection.Previews.Contains(pathInMod) && !musicTrack || Path.GetFileName(pathInMod).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                SeventhHeavenCondition? condition = null;
                if (rules is not null && !rules.TryGetValue(relativePath, out condition) && !rules.TryGetValue("", out condition))
                {
                    continue;
                }
                if (SeventhHeavenMusic.MapPath(relativePath, metadata) is not { } mapped)
                {
                    continue;
                }
                relativePath = mapped;
                bool fieldPage = relativePath.StartsWith("field/", StringComparison.OrdinalIgnoreCase);
                if (fieldPage && Ff7Installation.IsMisplacedFieldTexture(relativePath))
                {
                    diagnostics.Add($"Field texture '{pathInMod}' is outside its named field directory.");
                    continue;
                }
                if (fieldPage && (metadata.AnimatedFieldTextures == false || disabledAnimations.Contains(Path.GetFileName(Path.GetDirectoryName(relativePath))!)) && Ff7Installation.IsAnimatedFieldTexture(relativePath))
                {
                    continue;
                }
                if (relativePath.ToLowerInvariant() is "widescreen/config.toml" or "widescreen/movie_config.toml")
                {
                    diagnostics.Add($"The 4:3 viewport does not use widescreen framing data from '{pathInMod}'.");
                    continue;
                }
                if (relativePath.StartsWith("save/", StringComparison.OrdinalIgnoreCase) && relativePath.EndsWith(".ff7", StringComparison.OrdinalIgnoreCase))
                {
                    diagnostics.Add($"Optional save '{pathInMod}' must be imported separately. No saves were replaced.");
                    continue;
                }
                if (relativePath.EndsWith(".ogg.xmp", StringComparison.OrdinalIgnoreCase) && sourcePaths.Contains(pathInMod[..^4]))
                {
                    continue;
                }
                if (relativePath.StartsWith("sfx/", StringComparison.OrdinalIgnoreCase) || relativePath.StartsWith("ambient/", StringComparison.OrdinalIgnoreCase))
                {
                    if (metadata.ExternalSfx != true || !Ff7Installation.IsExternalSound(relativePath))
                    {
                        throw new NotSupportedException($"Invalid use_external_sfx replacement '{pathInMod}'.");
                    }
                    if (relativePath.EndsWith("/config.toml", StringComparison.OrdinalIgnoreCase))
                    {
                        using Stream stream = file.OpenRead();
                        Ff7SoundMap.Read(stream, relativePath.StartsWith("ambient/", StringComparison.OrdinalIgnoreCase));
                    }
                }
                // 7th Heaven monitors the game's music folder as a separate root.
                if (relativePath.StartsWith("vgmstream/", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = "music/" + relativePath;
                }
                if (relativePath.StartsWith("movies/BL_proxy/", StringComparison.OrdinalIgnoreCase))
                {
                    // Blender proxy clips and timecode indexes are authoring data.
                    continue;
                }
                if (!relativePath.Contains('/') && relativePath.EndsWith(".avi", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = "movies/" + relativePath;
                }
                if (relativePath.Equals("movies/moviecam.lgp", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = "cd/moviecam.lgp";
                }
                if (!Ff7Installation.SupportsReplacement(relativePath))
                {
                    if (prefix.Length == 0 && declaredFolders.Length != 0 && IsUnselectedVariant(pathInMod, declaredFolders))
                    {
                        continue;
                    }
                    if (IsAuthoringFile(relativePath, pathInMod, sourcePaths) || IsExtraTextureCopy(pathInMod, sourcePaths))
                    {
                        continue;
                    }
                    if (!relativePath.Contains('/') && prefix.Length != 0 && looseModels.Contains(prefix) && Ff7Installation.SupportsReplacement("char/" + relativePath))
                    {
                        relativePath = "char/" + relativePath;
                    }
                    else if (prefix.Length != 0 && relativePath.Split('/', 2) is [string wrapper, string unwrapped] && declaredFolders.Any(path => path.EndsWith("/" + wrapper + "/", StringComparison.OrdinalIgnoreCase)) && Ff7Installation.SupportsReplacement(unwrapped))
                    {
                        relativePath = unwrapped;
                    }
                    else if (IsUnmappedFont(relativePath))
                    {
                        diagnostics.Add($"Unused external font '{pathInMod}' has no addressable menu page.");
                        continue;
                    }
                    else
                    {
                        throw new NotSupportedException($"Unsupported 7th Heaven replacement '{pathInMod}' for FFVII resource '{relativePath}'.");
                    }
                }
                if (condition is { NeedsState: true } && !Ff7Installation.SupportsConditionalReplacement(relativePath, condition.IsFieldCondition))
                {
                    throw new NotSupportedException($"Unsupported dynamic 7th Heaven resource '{relativePath}'.");
                }
                JunctionReplacement replacement = new(relativePath, pathInMod, file.Length, file.OpenRead, file.FileSegment) { Ff7Condition = condition };
                if (condition is null)
                {
                    replacements.TryAdd(relativePath, replacement);
                }
                else
                {
                    variants.Add(replacement);
                }
            }
        }
        SeventhHeavenMusic.ValidateAndSelect(metadata, replacements);
        if (metadata.ExternalSfx == true && !replacements.Keys.Any(key => key.StartsWith("sfx/", StringComparison.OrdinalIgnoreCase) && key.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NotSupportedException("use_external_sfx requires an external sample bank.");
        }
        bool needsConfiguration = metadata.PresentationHints.ContainsKey("enable_uncrop");
        return new JunctionModPackage(name, sourcePath, needsConfiguration ? [] : Array.AsReadOnly(variants.Concat(replacements.Values).ToArray()), diagnostics.AsReadOnly())
        {
            Manifest = metadata
        };
    }

    private static bool IsUnselectedVariant(string path, string[] declaredFolders)
    {
        if (!path.Contains('/') && path.StartsWith("mod - ", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        // Some archives contain additional, undeclared language copies of a declared folder.
        if (path.Split('/', 2) is [string folder, string member] && folder.Length > 3 && folder[^3] == ' ' && char.IsAsciiLetter(folder[^2]) && char.IsAsciiLetter(folder[^1]))
        {
            return declaredFolders.Contains(folder[..^3] + "/", StringComparer.OrdinalIgnoreCase) && Ff7Installation.SupportsReplacement(member);
        }
        return false;
    }

    private static bool IsUnmappedFont(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        return Path.GetExtension(path).Equals(".dds", StringComparison.OrdinalIgnoreCase)
            && (name.StartsWith("usfont_a_l_", StringComparison.Ordinal) || name.StartsWith("usfont_b_l_", StringComparison.Ordinal))
            && name.Length == 13 && char.IsAsciiDigit(name[^1]) && char.IsAsciiDigit(name[^2])
            && (!path.Contains('/') || path.StartsWith("menu/", StringComparison.OrdinalIgnoreCase) && !Ff7Installation.SupportsReplacement(path));
    }

    private static bool IsAuthoringFile(string path, string source, HashSet<string> sources)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        string directory = path[..(path.LastIndexOf('/') + 1)].ToLowerInvariant();
        if (path.Equals("kernel/kernel.bonez", StringComparison.OrdinalIgnoreCase) && sources.Contains(source[..^"kernel.bonez".Length] + "kernel2.bin"))
        {
            // The renamed backup does not address KERNEL.BIN. Only its sibling replaces game data.
            return true;
        }
        if (directory == "char/")
        {
            // The field model loader requests the named model parts, never authoring sidecars or bare battle identifiers.
            return extension is ".txt" or ".mtl" or ".kek"
                || extension == "" && Path.GetFileName(path).Length == 4 && Path.GetFileName(path).All(char.IsAsciiLetter)
                || extension == ".7z" && sources.Contains(Path.ChangeExtension(source, "a"));
        }
        if (directory == "_menu/" && extension == ".dds" && path.EndsWith("_00.dds", StringComparison.OrdinalIgnoreCase))
        {
            return sources.Contains(source[..^path.Length] + "menu_us.lgp/" + path["_menu/".Length..^"_00.dds".Length] + ".tex");
        }
        return path.Equals("note.txt", StringComparison.OrdinalIgnoreCase)
            || (directory is "" or "preview/" or "previews/" or "images/") && extension is ".png" or ".gif" or ".jpg" or ".jpeg";
    }

    private static bool IsExtraTextureCopy(string path, HashSet<string> sourcePaths)
    {
        string extension = Path.GetExtension(path);
        if (extension.ToLowerInvariant() is not (".png" or ".dds"))
        {
            return false;
        }
        // Only the exact palette suffix is addressable. Some packages also contain renamed copies of that same image.
        int separator = path.LastIndexOf('_');
        return separator > path.LastIndexOf('/') && separator + 3 < path.Length - extension.Length
            && char.IsAsciiDigit(path[separator + 1]) && char.IsAsciiDigit(path[separator + 2])
            && sourcePaths.Contains(path[..(separator + 3)] + extension);
    }

    private static bool IsPluginOrScript(string path)
    {
        return path.Split('/').Any(part => part.Equals("plugins", StringComparison.OrdinalIgnoreCase) || part.Equals("plugin", StringComparison.OrdinalIgnoreCase))
            || Path.GetExtension(path).ToLowerInvariant() is ".plugin" or ".js" or ".vbs" or ".lua" or ".py" or ".psm1" or ".msi" or ".scr" or ".so" or ".dylib";
    }
}
