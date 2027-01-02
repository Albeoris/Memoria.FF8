using System.Xml.Linq;

namespace Memoria.FF8.Mods;

/// <summary>Translates legacy FFIX packages and their selected submods into ordinary resource replacements.</summary>
public static class Ff9PackageImporter
{
    internal const string Receipt = ".memoria-ix.xml";
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    internal static string MetadataPath(string root)
    {
        if (File.Exists(Path.Combine(root, Receipt)))
        {
            return Path.Combine(root, Receipt);
        }
        return Directory.EnumerateFiles(root).FirstOrDefault(file => Names.Equals(Path.GetFileName(file), "ModDescription.xml"))
            ?? ModPackageInstaller.SafeFiles(root).FirstOrDefault() ?? throw new InvalidDataException("Empty FFIX package.");
    }

    internal static void RecordIdentity(string root, RemoteModEntry entry)
    {
        XElement identity = CatalogIdentity(entry);
        using FileStream output = new(Path.Combine(root, Receipt), FileMode.CreateNew);
        identity.Save(output);
    }

    private static XElement CatalogIdentity(RemoteModEntry entry)
    {
        if (entry.InstallationName is not { Length: > 0 } folder || Ff9ModCatalog.Identity(folder) != entry.Id)
        {
            throw new InvalidDataException("Missing FFIX catalog identity.");
        }
        return new XElement("Package", new XAttribute("Folder", folder), new XAttribute("Name", entry.Name), new XAttribute("Version", entry.Version), new XAttribute("Priority", entry.Priority));
    }

    private static XElement ReadXml(Stream input)
    {
        return Ff9ModCatalog.ReadXml(input).Root ?? throw new InvalidDataException("Missing package metadata.");
    }

    private static XElement ReadDescription(JunctionReplacement file)
    {
        using Stream input = file.OpenRead();
        if (file.Length is not long length || length >= 4 * 1024 * 1024)
        {
            return ReadXml(input);
        }
        if (input.CanSeek)
        {
            return ReadLegacyXml(input);
        }
        // Avoid reopening a solid archive if a legacy description needs a second parse.
        byte[] bytes = new byte[(int)length];
        input.ReadExactly(bytes);
        using MemoryStream buffer = new(bytes, false);
        return ReadLegacyXml(buffer);
    }

    private static XElement ReadLegacyXml(Stream xml)
    {
        try
        {
            return ReadXml(xml);
        }
        catch (System.Xml.XmlException)
        {
            // Some descriptions contain unescaped query separators in URL values.
            xml.Position = 0;
            using StreamReader reader = new(xml);
            string escaped = System.Text.RegularExpressions.Regex.Replace(reader.ReadToEnd(), "&(?=[a-zA-Z0-9_-]+=)", "&amp;");
            using MemoryStream corrected = new(System.Text.Encoding.UTF8.GetBytes(escaped));
            return ReadXml(corrected);
        }
    }

    public static JunctionModPackage Open(string root, IReadOnlyDictionary<string, int>? selections = null)
    {
        string[] paths = ModPackageInstaller.SafeFiles(root).Select(file => Path.GetRelativePath(root, file).Replace('\\', '/')).ToArray();
        XElement? receipt = null;
        if (File.Exists(Path.Combine(root, Receipt)))
        {
            using FileStream input = File.OpenRead(Path.Combine(root, Receipt));
            receipt = ReadXml(input);
        }
        return OpenPackage(root, paths, InstalledFile, receipt, selections);

        JunctionReplacement InstalledFile(string source)
        {
            string path = Path.Combine(root, source.Replace('/', Path.DirectorySeparatorChar));
            long length = new FileInfo(path).Length;
            return new(source, source, length, () => File.OpenRead(path), new(path, 0, length));
        }
    }

    internal static JunctionModPackage OpenDownload(string sourcePath, RemoteModEntry entry, IReadOnlyList<JunctionReplacement> files)
    {
        Dictionary<string, JunctionReplacement> contents = new(Names);
        foreach (JunctionReplacement file in files)
        {
            if (Names.Equals(file.SourcePath, Receipt) || file.SourcePath.StartsWith(Receipt + "/", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("An FFIX download cannot supply its own installation receipt.");
            }
            if (!contents.TryAdd(file.SourcePath, file))
            {
                throw new InvalidDataException($"Duplicate FFIX package path {file.SourcePath}.");
            }
        }
        return OpenPackage(sourcePath, contents.Keys.ToArray(), path => contents[path], CatalogIdentity(entry), null);
    }

    internal static void ValidatePaths(IEnumerable<string> paths)
    {
        string? executable = paths.FirstOrDefault(path => Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".exe" or ".asi" or ".so" or ".dylib");
        if (executable != null)
        {
            throw new NotSupportedException($"Executable extension {Path.GetFileName(executable)} is unsupported.");
        }
    }

    private static JunctionModPackage OpenPackage(string root, string[] paths, Func<string, JunctionReplacement> resolve, XElement? receipt, IReadOnlyDictionary<string, int>? selections)
    {
        Array.Sort(paths, StringComparer.Ordinal);
        ValidatePaths(paths);
        string? description = paths.Where(path => Names.Equals(Path.GetFileName(path), "ModDescription.xml")).MinBy(path => path.Length);
        XElement? manifest = description == null ? null : ReadDescription(resolve(description));
        string folder = (string?)receipt?.Attribute("Folder") ?? manifest?.Element("InstallationPath")?.Value.Trim() ?? Path.GetFileName(root);
        string name = (string?)receipt?.Attribute("Name") ?? manifest?.Element("Name")?.Value.Trim() ?? folder;
        string version = (string?)receipt?.Attribute("Version") ?? manifest?.Element("Version")?.Value.Trim() ?? "0";
        string parent = description == null ? "" : description[..(description.LastIndexOf('/') + 1)];
        Dictionary<string, int> options = new(Names);
        List<JunctionOptionValue> values = [];
        Dictionary<string, (string Key, int Value, int Priority)> branches = new(Names);
        foreach (XElement sub in manifest?.Elements("SubMod") ?? [])
        {
            string path = sub.Element("InstallationPath")?.Value.Trim().Replace('\\', '/').Trim('/') ?? "";
            if (path.Length == 0 || path.Split('/').Any(part => part is "." or ".." or ""))
            {
                throw new InvalidDataException("Invalid FFIX submod directory.");
            }
            string group = sub.Element("Group")?.Value.Trim() ?? "";
            string setting = group.Length == 0 ? path : group;
            if (setting.IndexOfAny(['\r', '\n', '=']) >= 0)
            {
                throw new InvalidDataException("Invalid package setting name.");
            }
            string label = sub.Element("Name")?.Value.Trim() ?? path;
            if (options.TryAdd(setting, 0))
            {
                values.Add(new(setting, "Off", 0));
            }
            int value = values.Count(item => Names.Equals(item.Setting, setting));
            values.Add(new(setting, label, value));
            if (sub.Element("Default") != null)
            {
                options[setting] = value;
            }
            if (!branches.TryAdd(path, (setting, value, int.TryParse(sub.Element("Priority")?.Value, out int priority) ? priority : 0)))
            {
                throw new InvalidDataException($"Ambiguous FFIX submod directory {path}.");
            }
        }
        foreach ((string key, int selected) in selections ?? new Dictionary<string, int>())
        {
            if (values.Any(value => Names.Equals(value.Setting, key) && value.Value == selected))
            {
                options[key] = selected;
            }
        }
        Dictionary<string, (JunctionReplacement File, int Priority)> resources = new(Names);
        foreach (string source in paths)
        {
            if (!source.StartsWith(parent, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string relative = source[parent.Length..];
            string[] parts = relative.Split('/');
            int start = Array.FindIndex(parts, part => Names.Equals(part, "StreamingAssets") || Names.Equals(part, "FF9_Data"));
            bool settings = Names.Equals(parts[^1], "Memoria.ini") || Names.Equals(parts[^1], "BattleVoiceEffects.txt");
            if (start < 0 && !settings)
            {
                continue;
            }
            if (settings)
            {
                start = parts.Length - 1;
            }
            string branch = string.Join('/', parts.Take(start));
            int priority = int.MinValue;
            if (branches.TryGetValue(branch, out var item))
            {
                if (options[item.Key] != item.Value)
                {
                    continue;
                }
                priority = item.Priority;
            }
            else if (start > 0 && (manifest != null || start > 1 && !settings))
            {
                continue;
            }
            string resource = string.Join('/', parts.Skip(start));
            if (priority != int.MinValue && (resource.StartsWith(Ff9ModMount.AtlasRoot, StringComparison.OrdinalIgnoreCase) || resource.StartsWith(Ff9DataAdapter.Root, StringComparison.OrdinalIgnoreCase) && resource.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)))
            {
                // Submods may edit different rows or sprites in one virtual resource.
                resource = branch + "/" + resource;
            }
            if (resources.TryGetValue(resource, out var existing))
            {
                if (existing.Priority == priority)
                {
                    throw new InvalidDataException($"Duplicate FFIX replacement for {resource}.");
                }
                if (existing.Priority > priority)
                {
                    continue;
                }
            }
            JunctionReplacement file = resolve(source);
            resources[resource] = (new(resource, source, file.Length, file.OpenRead, file.FileSegment), priority);
        }
        if (resources.Count == 0 && options.Count == 0)
        {
            throw new NotSupportedException("No FFIX data or streaming resources were found.");
        }
        return new(name, root, resources.Values.OrderBy(item => item.Priority).Select(item => item.File).ToArray(), [])
        {
            Manifest = new()
            {
                Id = Ff9ModCatalog.Identity(folder),
                Version = version,
                Author = manifest?.Element("Author")?.Value.Trim(),
                Options = options,
                OptionValues = values,
                ResourcePriority = int.TryParse((string?)receipt?.Attribute("Priority") ?? manifest?.Element("Priority")?.Value, out int order) ? order : 0
            }
        };
    }
}
