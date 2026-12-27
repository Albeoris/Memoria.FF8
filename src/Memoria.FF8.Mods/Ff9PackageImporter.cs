using System.Xml.Linq;

namespace Memoria.FF8.Mods;

/// <summary>Translates a legacy directory and its selected submods into ordinary resource replacements.</summary>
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
        if (entry.InstallationName is not { Length: > 0 } folder || Ff9ModCatalog.Identity(folder) != entry.Id)
        {
            throw new InvalidDataException("Missing FFIX catalog identity.");
        }
        using FileStream output = new(Path.Combine(root, Receipt), FileMode.CreateNew);
        new XElement("Package", new XAttribute("Folder", folder), new XAttribute("Name", entry.Name), new XAttribute("Version", entry.Version), new XAttribute("Priority", entry.Priority)).Save(output);
    }

    private static XElement Read(string file)
    {
        using FileStream input = File.OpenRead(file);
        try
        {
            return Ff9ModCatalog.ReadXml(input).Root ?? throw new InvalidDataException("Missing package metadata.");
        }
        catch (System.Xml.XmlException) when (Names.Equals(Path.GetFileName(file), "ModDescription.xml") && input.Length < 4 * 1024 * 1024)
        {
            // Some descriptions contain unescaped query separators in URL values.
            input.Position = 0;
            using StreamReader reader = new(input);
            string escaped = System.Text.RegularExpressions.Regex.Replace(reader.ReadToEnd(), "&(?=[a-zA-Z0-9_-]+=)", "&amp;");
            using MemoryStream corrected = new(System.Text.Encoding.UTF8.GetBytes(escaped));
            return Ff9ModCatalog.ReadXml(corrected).Root ?? throw new InvalidDataException("Missing package metadata.");
        }
    }

    public static JunctionModPackage Open(string root, IReadOnlyDictionary<string, int>? selections = null)
    {
        string[] paths = ModPackageInstaller.SafeFiles(root).Order(StringComparer.Ordinal).ToArray();
        string? executable = paths.FirstOrDefault(path => Path.GetExtension(path).ToLowerInvariant() is ".dll" or ".exe" or ".asi" or ".so" or ".dylib");
        if (executable != null)
        {
            throw new NotSupportedException($"Executable extension {Path.GetFileName(executable)} is unsupported.");
        }
        XElement? receipt = File.Exists(Path.Combine(root, Receipt)) ? Read(Path.Combine(root, Receipt)) : null;
        string? description = paths.Where(path => Names.Equals(Path.GetFileName(path), "ModDescription.xml")).MinBy(path => path.Length);
        XElement? manifest = description == null ? null : Read(description);
        string folder = (string?)receipt?.Attribute("Folder") ?? manifest?.Element("InstallationPath")?.Value.Trim() ?? Path.GetFileName(root);
        string name = (string?)receipt?.Attribute("Name") ?? manifest?.Element("Name")?.Value.Trim() ?? folder;
        string version = (string?)receipt?.Attribute("Version") ?? manifest?.Element("Version")?.Value.Trim() ?? "0";
        string parent = description == null ? root : Path.GetDirectoryName(description)!;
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
        foreach (string file in paths)
        {
            string source = Path.GetRelativePath(root, file).Replace('\\', '/');
            string relative = Path.GetRelativePath(parent, file).Replace('\\', '/');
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
            long length = new FileInfo(file).Length;
            resources[resource] = (new(resource, source, length, () => File.OpenRead(file), new(file, 0, length)), priority);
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
