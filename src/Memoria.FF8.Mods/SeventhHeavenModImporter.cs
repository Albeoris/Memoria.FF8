using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Reads static FFVII replacements from a 7th Heaven folder or standalone IRO.</summary>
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
        foreach (JunctionReplacement file in files)
        {
            // Patches and plugins can be picked up independently of the selected asset folders.
            if (JunctionModImporter.IsExecutableContent(file.SourcePath) || IsPluginOrScript(file.SourcePath))
            {
                throw new NotSupportedException($"7th Heaven executable content is unsupported: {file.SourcePath}.");
            }
        }
        JunctionModPackage selected = Select(sourcePath, root, files, optionOverrides);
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
                if (Select(sourcePath, root, files, alternative).Files.Count > 0)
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

    private static JunctionModPackage Select(string sourcePath, XElement root, IReadOnlyList<JunctionReplacement> files, IReadOnlyDictionary<string, int>? optionOverrides)
    {
        JunctionModImporter.ManifestSelection selection = JunctionModImporter.SelectManifest(root, files, optionOverrides, JunctionModImporter.ManifestMode.SeventhHeaven);
        JunctionManifestMetadata metadata = selection.Metadata;
        // IRO manifests authored under a decimal-comma locale still identify one decimal release.
        if (metadata.Version is { } version && version.Split(',') is [string major, string minor] &&
            major.Length > 0 && minor.Length > 0 && major.All(char.IsAsciiDigit) && minor.All(char.IsAsciiDigit))
        {
            metadata = metadata with { Version = major + "." + minor };
        }
        // The shared importer selects English assets. A language-dependent selection cannot be reused for another language.
        if (metadata.GameLanguages.Count == 0 || root.Elements("ModFolder").Descendants("GameLanguage").Any())
        {
            metadata = metadata with { GameLanguages = ["EN"] };
        }
        string name = root.Element("Name")?.Value.Trim() ?? Path.GetFileNameWithoutExtension(sourcePath);
        Dictionary<string, JunctionReplacement> replacements = new(StringComparer.OrdinalIgnoreCase);

        // 7th Heaven maps active folders in declaration order. It maps the root only when none are active.
        string[] declaredFolders = root.Elements("ModFolder").Select(folder => JunctionModImporter.NormalizePath(folder.Attribute("Folder")!.Value) + "/").ToArray();
        HashSet<string> sourcePaths = selection.ResourceFiles.Select(file => file.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in selection.Folders.DefaultIfEmpty(""))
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
                    if (IsExtraTextureCopy(pathInMod, sourcePaths))
                    {
                        continue;
                    }
                    throw new NotSupportedException($"Unsupported 7th Heaven replacement '{pathInMod}' for FFVII resource '{relativePath}'.");
                }
                replacements.TryAdd(relativePath, new JunctionReplacement(relativePath, pathInMod, file.Length, file.OpenRead, file.FileSegment));
            }
        }
        string? previewOnly = replacements.Count > 0 && replacements.Keys.All(Ff7Installation.IsOpeningCreditArtwork)
            ? "The FFVII opening credits can be compared, but the title screen does not play this sequence."
            : null;
        return new JunctionModPackage(name, sourcePath, Array.AsReadOnly(replacements.Values.ToArray()), selection.Diagnostics)
        {
            PreviewOnlyReason = previewOnly,
            Manifest = metadata
        };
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
