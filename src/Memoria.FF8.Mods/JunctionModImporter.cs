using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed record JunctionModPackage(string Name, string SourcePath, IReadOnlyList<JunctionReplacement> Files, IReadOnlyList<string> Diagnostics)
{
    public JunctionManifestMetadata Manifest { get; init; } = new();
    public IReadOnlyList<JunctionHextDocument> HextDocuments { get; init; } = [];
    public IReadOnlyList<JunctionHextDiagnostic> HextDiagnostics { get; init; } = [];
    public JunctionHextAnalysis HextAnalysis { get; init; } = new([], System.Collections.Frozen.FrozenSet<string>.Empty);
    internal IReadOnlyList<JunctionReplacement> SelectedLibraryFiles { get; init; } = [];
    internal Func<JunctionHextAnalysis, string, JunctionManifestMetadata>? ResolveReviewed { get; init; }
}

public sealed class JunctionReplacement
{
    internal SeventhHeavenCondition? Ff7Condition { get; init; }
    private readonly Func<Stream> openRead;

    internal JunctionReplacement(string relativePath, string sourcePath, long? length, Func<Stream> openRead, ModFileSegment? fileSegment = null)
    {
        RelativePath = relativePath;
        SourcePath = sourcePath;
        Length = length;
        this.openRead = openRead;
        FileSegment = fileSegment;
    }

    public string RelativePath { get; }
    public string SourcePath { get; }
    public long? Length { get; }
    public ModFileSegment? FileSegment { get; }

    public Stream OpenRead()
    {
        return openRead();
    }

    public void CopyTo(Stream destination)
    {
        using Stream input = OpenRead();
        input.CopyTo(destination);
    }
}

/// <summary>Imports static replacements and individually reviewed engine behaviors using validated manifest selections.</summary>
public static partial class JunctionModImporter
{
    private const int ManifestLimit = 4 * 1024 * 1024;
    private static readonly HashSet<string> MetadataElements = new(StringComparer.Ordinal)
    {
        "ID", "Name", "Author", "Version", "ReleaseDate", "Category", "Description", "ReleaseNotes", "Link", "DonationLink", "PreviewFile"
    };
    private static readonly HashSet<string> CodeExtensions = new(StringComparer.OrdinalIgnoreCase) { ".hext", ".dll", ".exe", ".com", ".bat", ".cmd", ".ps1", ".asi" };
    private static readonly HashSet<string> Languages = new(StringComparer.OrdinalIgnoreCase) { "EN", "FR", "DE", "ES", "IT", "JA", "ANY" };

    public static JunctionModPackage Open(string path, IReadOnlyDictionary<string, int>? optionOverrides = null, string resourceLanguage = "en")
    {
        return Open(path, optionOverrides, ManifestMode.Junction, resourceLanguage);
    }

    internal static JunctionModPackage OpenForDiscovery(string path, IReadOnlyDictionary<string, int>? optionOverrides = null, string resourceLanguage = "en")
    {
        ManifestMode mode = File.Exists(path) && path.EndsWith(".iroj", StringComparison.OrdinalIgnoreCase) ? ManifestMode.JunctionDiscovery : ManifestMode.Junction;
        return Open(path, optionOverrides, mode, resourceLanguage);
    }

    internal static (XElement Root, IReadOnlyList<JunctionReplacement> Files) ReadSource(string sourcePath)
    {
        return ReadSource(sourcePath, Directory.Exists(sourcePath) ? ReadFolder(sourcePath) : null);
    }

    internal static (XElement Root, IReadOnlyList<JunctionReplacement> Files) ReadSource(string sourcePath, IReadOnlyList<JunctionReplacement>? files)
    {
        IReadOnlyList<JunctionReplacement> sourceFiles = files ?? ReadArchive(sourcePath);
        JunctionReplacement manifest = sourceFiles.SingleOrDefault(file => file.SourcePath.Equals("mod.xml", StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException("Expected mod.xml at the package root.");
        using Stream manifestStream = manifest.OpenRead();
        byte[] bytes = ReadBounded(manifestStream, ManifestLimit);
        using MemoryStream xml = new(bytes, false);
        using XmlReader reader = XmlReader.Create(xml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = ManifestLimit });
        XElement root = XDocument.Load(reader).Root ?? throw new InvalidDataException("Junction mod.xml is empty.");
        if (root.Name != "ModInfo" || root.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration))
        {
            throw new InvalidDataException("Junction mod.xml requires an unqualified ModInfo root.");
        }
        return (root, sourceFiles);
    }

    internal sealed record ManifestSelection(JunctionManifestMetadata Metadata, Dictionary<string, int> Options, HashSet<string> Previews, IReadOnlyList<string> Folders, IReadOnlyList<string> Diagnostics, IReadOnlyList<JunctionReplacement> ResourceFiles);

    internal enum ManifestMode
    {
        Junction,
        JunctionDiscovery,
        SeventhHeaven
    }

    internal static ManifestSelection SelectManifest(XElement root, IReadOnlyList<JunctionReplacement> sourceFiles, IReadOnlyDictionary<string, int>? optionOverrides, ManifestMode mode, string resourceLanguage = "en")
    {
        bool allowInertNativeDirectives = mode == ManifestMode.JunctionDiscovery;
        bool seventhHeaven = mode == ManifestMode.SeventhHeaven;
        Dictionary<string, int> options = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> previews = new(StringComparer.OrdinalIgnoreCase);
        List<string> diagnostics = [];
        JunctionManifestMetadata metadata = ReadManifestMetadata(root, mode);
        List<string>? inertNativeDirectives = allowInertNativeDirectives ? [] : null;
        HashSet<string> nativeLibraries = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement element in root.Elements())
        {
            string tag = element.Name.LocalName;
            if (element.Name.Namespace != XNamespace.None)
            {
                throw Unsupported(element);
            }
            if (MetadataElements.Contains(tag) || seventhHeaven && tag == "Readme")
            {
                RequireAttributes(element);
                RequireLeaf(element);
                if ((tag == "PreviewFile" || tag == "Readme") && !string.IsNullOrWhiteSpace(element.Value))
                {
                    string path = NormalizePath(element.Value.Trim());
                    if (tag == "Readme" && Path.GetExtension(path).ToLowerInvariant() is not (".txt" or ".md" or ".html"))
                    {
                        throw new InvalidDataException("A 7th Heaven readme must use .txt, .md or .html.");
                    }
                    previews.Add(path);
                }
            }
            else if (tag == "ConfigOption")
            {
                ReadOption(element, options, previews);
            }
            else if (tag == "GameLanguage")
            {
                RequireAttributes(element);
                RequireLeaf(element);
                ParseLanguages(element.Value);
            }
            else if (seventhHeaven && tag == "Conditional")
            {
                RequireAttributes(element, "Folder", "ActiveWhen");
                NormalizePath(RequiredAttribute(element, "Folder"));
            }
            else if (tag == "ModFolder")
            {
                RequireAttributes(element, "Folder", "ActiveWhen");
                if (element.Elements().Any(child => child.Name != "ActiveWhen") || element.Elements("ActiveWhen").Count() > 1)
                {
                    throw Unsupported(element);
                }
                NormalizePath(RequiredAttribute(element, "Folder"));
            }
            else if (tag == "FFNxConfig")
            {
                RequireAttributes(element);
                if (seventhHeaven && element.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                {
                    throw new NotSupportedException("Unexpected text in 7th Heaven FFNxConfig.");
                }
            }
            else if (tag == "LoadLibrary" && inertNativeDirectives is not null)
            {
                RequireAttributes(element);
                RequireLeaf(element);
                string library = NormalizePath(element.Value.Trim());
                if (!library.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    || !sourceFiles.Any(file => file.SourcePath.Equals(library, StringComparison.OrdinalIgnoreCase))
                    || !nativeLibraries.Add(library))
                {
                    throw new InvalidDataException("A Junction LoadLibrary declaration must reference a distinct DLL inside the archive.");
                }
            }
            else if (tag is "ContainsMovies" or "ContainsMusic" or "Compatibility" or "OrderConstraints")
            {
                // Parsed and validated by ReadManifestMetadata.
            }
            else if (tag == "Variables" && !element.HasElements && !element.HasAttributes && string.IsNullOrWhiteSpace(element.Value))
            {
                // Older packs include this empty informational placeholder; actual Variable nodes are unsupported.
            }
            else
            {
                throw Unsupported(element);
            }
        }
        ApplyOptionOverrides(root, options, optionOverrides);
        if (!seventhHeaven)
        {
            ApplyRequiredDefaults(root, metadata, options, optionOverrides);
            if (resourceLanguage.Equals("jp", StringComparison.OrdinalIgnoreCase))
            {
                resourceLanguage = "ja";
            }
        }
        string[] supportedLanguages = root.Elements("GameLanguage").SelectMany(element => ParseLanguages(element.Value)).ToArray();
        metadata = metadata with
        {
            Options = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int>(new Dictionary<string, int>(options, StringComparer.OrdinalIgnoreCase)),
            OptionValues = Array.AsReadOnly(root.Elements("ConfigOption").SelectMany(option => option.Elements("Option").Select(value => new JunctionOptionValue(option.Element("ID")!.Value.Trim(), value.Attribute("Name")?.Value.Trim() ?? value.Value.Trim(), int.Parse(RequiredAttribute(value, "Value"), CultureInfo.InvariantCulture)))).ToArray()),
            GameLanguages = Array.AsReadOnly(supportedLanguages)
        };
        metadata = ReadResourceSettings(root, options, metadata, diagnostics, inertNativeDirectives, seventhHeaven);
        if (seventhHeaven && supportedLanguages.Length > 0 && !supportedLanguages.Any(language => language.Equals("EN", StringComparison.OrdinalIgnoreCase) || language.Equals("ANY", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NotSupportedException("Junction package does not support the current English game language.");
        }
        // GameLanguage describes available variants. It does not restrict the destination installation.
        if (!seventhHeaven && supportedLanguages.Length > 0 && !supportedLanguages.Contains("ANY", StringComparer.OrdinalIgnoreCase) && !supportedLanguages.Contains(resourceLanguage, StringComparer.OrdinalIgnoreCase))
        {
            resourceLanguage = supportedLanguages.Contains("EN", StringComparer.OrdinalIgnoreCase) ? "EN" : supportedLanguages[0];
        }
        bool Evaluate(string condition)
        {
            return EvaluateOption(condition, options, seventhHeaven);
        }
        List<string> folders = [];
        List<string> inactiveFolders = [];
        foreach (XElement folder in root.Elements("ModFolder"))
        {
            string prefix = NormalizePath(RequiredAttribute(folder, "Folder"));
            bool active = EvaluateFolder(folder, Evaluate, allowInertNativeDirectives ? metadata.ForbiddenMods : [], seventhHeaven, resourceLanguage);
            if (active)
            {
                folders.Add(prefix);
            }
            else
            {
                inactiveFolders.Add(prefix);
            }
        }
        if (!root.Elements("ModFolder").Any())
        {
            folders.Add("");
        }
        if (inertNativeDirectives is not null)
        {
            metadata = metadata with
            {
                InertNativeDirectives = inertNativeDirectives.AsReadOnly(),
                DeclaredLibraries = Array.AsReadOnly(nativeLibraries.ToArray()),
                SelectedLibraries = Array.AsReadOnly(nativeLibraries.Where(library => IsInFolder(library, folders)).ToArray()),
                RequiresProfileAdmission = nativeLibraries.Count > 0 || inertNativeDirectives.Count > 0
            };
        }
        IReadOnlyList<JunctionReplacement> resourceFiles = sourceFiles;
        if (metadata.RequiresProfileAdmission)
        {
            // An inactive folder can contain spare DLLs without a LoadLibrary declaration.
            // Keep them out of both resources and profile attribution. Any active mapping wins.
            bool IsInactiveLibrary(string path)
            {
                return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) && !IsHextPayload(path)
                    && IsInFolder(path, inactiveFolders) && !IsInFolder(path, folders);
            }
            resourceFiles = sourceFiles.Where(file => !nativeLibraries.Contains(file.SourcePath) && !IsInactiveLibrary(file.SourcePath)).ToArray();
        }
        return new(metadata, options, previews, folders.AsReadOnly(), diagnostics.AsReadOnly(), resourceFiles);
    }

    private static bool IsInFolder(string path, IReadOnlyList<string> folders)
    {
        return folders.Any(folder => folder.Length == 0 || path.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool IsExecutableContent(string path)
    {
        return IsHextPayload(path) || CodeExtensions.Contains(Path.GetExtension(path));
    }

    private static JunctionModPackage Open(string path, IReadOnlyDictionary<string, int>? optionOverrides, ManifestMode mode, string resourceLanguage = "en")
    {
        string sourcePath = Path.GetFullPath(path);
        (XElement root, IReadOnlyList<JunctionReplacement> sourceFiles) = ReadSource(sourcePath);
        return Open(sourcePath, root, sourceFiles, optionOverrides, mode, resourceLanguage);
    }

    internal static JunctionModPackage OpenDownload(string sourcePath, IReadOnlyList<JunctionReplacement>? files, string resourceLanguage = "en")
    {
        sourcePath = Path.GetFullPath(sourcePath);
        (XElement root, IReadOnlyList<JunctionReplacement> sourceFiles) = ReadSource(sourcePath, files);
        // Match OpenForDiscovery after installation: only a standalone IROJ permits inert native directives.
        ManifestMode mode = files is null ? ManifestMode.JunctionDiscovery : ManifestMode.Junction;
        return Open(sourcePath, root, sourceFiles, null, mode, resourceLanguage);
    }

    private static JunctionModPackage Open(string sourcePath, XElement root, IReadOnlyList<JunctionReplacement> sourceFiles, IReadOnlyDictionary<string, int>? optionOverrides, ManifestMode mode, string resourceLanguage = "en")
    {
        string name = root.Element("Name")?.Value.Trim() ?? Path.GetFileNameWithoutExtension(sourcePath);
        ManifestSelection selection = SelectManifest(root, sourceFiles, optionOverrides, mode, resourceLanguage);
        JunctionManifestMetadata metadata = selection.Metadata;
        bool IsSelected(JunctionReplacement file)
        {
            return IsInFolder(file.SourcePath, selection.Folders);
        }
        Dictionary<string, JunctionHextDocument> hext = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, ReviewedJunctionPayload> reviewed = ReadReviewedBehaviors(selection.ResourceFiles, IsSelected, hext);
        List<JunctionHextDiagnostic> hextDiagnostics = [];
        foreach (JunctionHextDocument document in hext.Values)
        {
            hextDiagnostics.AddRange(document.Diagnostics);
            if (reviewed.TryGetValue(document.SourcePath, out ReviewedJunctionPayload? payload))
            {
                if (payload.Denial is string reason)
                {
                    hextDiagnostics.Add(new("junction-hext-denied", $"Reviewed Junction behavior is unavailable. {reason}", new(document.SourcePath, 1, 1)));
                }
            }
        }
        Dictionary<string, JunctionReplacement> replacements = new(StringComparer.OrdinalIgnoreCase);
        foreach (string folder in selection.Folders)
        {
            foreach (JunctionReplacement file in selection.ResourceFiles)
            {
                string prefix = folder.Length == 0 ? "" : folder + "/";
                if (!file.SourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (IsHextPayload(file.SourcePath))
                {
                    continue;
                }
                string relativePath = ResourceFolderPrefix(folder) + file.SourcePath[prefix.Length..];
                if (relativePath.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                {
                    relativePath = relativePath[5..];
                }
                if (relativePath.Length == 0 || IsMetadata(file.SourcePath, relativePath, selection.Previews))
                {
                    continue;
                }
                // Junction keeps the first selected folder candidate for a logical path.
                replacements.TryAdd(relativePath, new JunctionReplacement(relativePath, file.SourcePath, file.Length, file.OpenRead, file.FileSegment));
            }
        }
        metadata = metadata with
        {
            Options = ExcludeIntrinsicOptions(root, sourceFiles, reviewed, selection.Options, metadata)
        };
        JunctionHextAnalysis analysis = JunctionHextOverlap.Analyze(hext.Values.Select(document => (sourcePath, document)));
        JunctionManifestMetadata ResolveReviewed(JunctionHextAnalysis activeAnalysis, string packageId)
        {
            return ApplyReviewedBehaviors(metadata, hext, reviewed, activeAnalysis, packageId);
        }
        return new JunctionModPackage(name, sourcePath, Array.AsReadOnly(replacements.Values.ToArray()), selection.Diagnostics)
        {
            SelectedLibraryFiles = metadata.SelectedLibraries.Count == 0 ? [] : SelectLibraries(sourceFiles, metadata.SelectedLibraries),
            Manifest = ResolveReviewed(analysis, sourcePath),
            HextDocuments = Array.AsReadOnly(hext.Values.ToArray()),
            HextDiagnostics = hextDiagnostics.AsReadOnly(),
            HextAnalysis = analysis,
            ResolveReviewed = reviewed.Count == 0 ? null : ResolveReviewed
        };
    }

    private static JunctionReplacement[] SelectLibraries(IReadOnlyList<JunctionReplacement> files, IReadOnlyList<string> libraries)
    {
        HashSet<string> paths = libraries.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Where(file => paths.Contains(file.SourcePath)).ToArray();
    }

    internal static string NormalizePath(string value)
    {
        string path = value.Replace('\\', '/');
        string[] parts = path.Split('/');
        if (path.Length == 0 || parts.Any(part => part.Length == 0 || part is "." or ".." || part.EndsWith('.') || part.EndsWith(' ') || part.Any(character => character < 32 || "<>:\"|?*".Contains(character))))
        {
            throw new InvalidDataException($"Unsafe Junction package path: {value}.");
        }
        return path;
    }

    private static IReadOnlyList<JunctionReplacement> ReadArchive(string path)
    {
        JunctionArchive archive = new(path);
        return archive.Entries.Select(entry => new JunctionReplacement(entry.RelativePath, entry.RelativePath, entry.Length, entry.OpenRead, entry.FileSegment)).ToArray();
    }

    private static IReadOnlyList<JunctionReplacement> ReadFolder(string path)
    {
        List<JunctionReplacement> files = [];
        HashSet<string> paths = new(StringComparer.OrdinalIgnoreCase);
        Stack<string> pending = new();
        pending.Push(path);
        while (pending.TryPop(out string? directory))
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            {
                throw new NotSupportedException("Junction folder packages cannot contain symbolic links or junctions.");
            }
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory).Order(StringComparer.OrdinalIgnoreCase))
            {
                FileAttributes attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new NotSupportedException($"Junction folder packages cannot contain symbolic links: {entry}.");
                }
                if ((attributes & FileAttributes.Directory) != 0)
                {
                    pending.Push(entry);
                    continue;
                }
                string relativePath = NormalizePath(Path.GetRelativePath(path, entry));
                if (!paths.Add(relativePath))
                {
                    throw new InvalidDataException($"Duplicate Junction folder path: {relativePath}.");
                }
                files.Add(new JunctionReplacement(relativePath, relativePath, new FileInfo(entry).Length, () => File.OpenRead(entry)));
            }
        }
        return files;
    }

    private static void ReadOption(XElement element, Dictionary<string, int> options, HashSet<string> previews)
    {
        RequireAttributes(element);
        HashSet<string> allowed = new(StringComparer.Ordinal) { "Type", "Default", "ID", "Name", "Description", "Option" };
        foreach (XElement child in element.Elements())
        {
            if (child.Name.Namespace != XNamespace.None || !allowed.Contains(child.Name.LocalName))
            {
                throw Unsupported(child);
            }
            RequireLeaf(child);
            if (child.Name == "Option")
            {
                RequireAttributes(child, "Value", "Name", "PreviewFile", "PreviewAudio");
                if (!int.TryParse(RequiredAttribute(child, "Value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
                {
                    throw new InvalidDataException("Junction option value must be an integer.");
                }
                if (child.Attribute("PreviewFile") is XAttribute preview && !string.IsNullOrWhiteSpace(preview.Value))
                {
                    previews.Add(NormalizePath(preview.Value));
                }
                if (child.Attribute("PreviewAudio") is XAttribute audio && !string.IsNullOrWhiteSpace(audio.Value))
                {
                    previews.Add(NormalizePath(audio.Value));
                }
            }
            else
            {
                RequireAttributes(child);
                if (element.Elements(child.Name).Count() > 1)
                {
                    throw new InvalidDataException($"Duplicate Junction option field {child.Name}.");
                }
            }
        }
        string id = element.Element("ID")?.Value.Trim() ?? "";
        string type = element.Element("Type")?.Value.Trim() ?? "";
        if (id.Length == 0 || type is not ("Bool" or "List") || !int.TryParse(element.Element("Default")?.Value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || (type == "Bool" && value is not (0 or 1)) || !options.TryAdd(id, value))
        {
            throw new InvalidDataException("Junction configuration requires a unique ID, supported type and valid default.");
        }
        if (type == "List" && !element.Elements("Option").Any(option => int.Parse(RequiredAttribute(option, "Value"), CultureInfo.InvariantCulture) == value))
        {
            throw new InvalidDataException($"Junction list default is not a declared option: {id}.");
        }
    }

    private static void ApplyRequiredDefaults(XElement root, JunctionManifestMetadata metadata, Dictionary<string, int> options, IReadOnlyDictionary<string, int>? overrides)
    {
        if (metadata.Id is not Guid id || metadata.SettingConstraints.Count == 0)
        {
            return;
        }
        HashSet<string> explicitOptions = new(overrides?.Keys ?? [], StringComparer.OrdinalIgnoreCase);
        var pending = metadata.SettingConstraints.Where(rule => rule.ModId == id && options.ContainsKey(rule.TheirId) && !explicitOptions.Contains(rule.TheirId))
            .GroupBy(rule => rule.TheirId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.OrdinalIgnoreCase);

        // Only resolve dependencies whose inputs have settled. Leave cycles and conflicting requirements
        // to the normal compatibility checks, which also enforce explicit choices and cross-package rules.
        while (pending.Count != 0)
        {
            string[] ready = pending.Where(item => item.Value.All(rule => rule.MyId is null || !pending.ContainsKey(rule.MyId))).Select(item => item.Key).ToArray();
            if (ready.Length == 0)
            {
                break;
            }
            foreach (string target in ready)
            {
                JunctionSettingConstraint[] active = pending[target].Where(rule => rule.MyId is null || options.TryGetValue(rule.MyId, out int value) && rule.MyValue == value).ToArray();
                pending.Remove(target);
                if (active.Length == 0)
                {
                    continue;
                }
                XElement option = root.Elements("ConfigOption").Single(option => string.Equals(option.Element("ID")?.Value.Trim(), target, StringComparison.OrdinalIgnoreCase));
                IEnumerable<int> values = option.Element("Type")!.Value.Trim() == "Bool" ? [0, 1] : option.Elements("Option").Select(value => int.Parse(RequiredAttribute(value, "Value"), CultureInfo.InvariantCulture));
                int[] allowed = values.Where(value => active.All(rule => (rule.Require is null || rule.Require == value) && !rule.Forbid.Contains(value))).Distinct().Take(2).ToArray();
                if (allowed.Length == 1)
                {
                    options[target] = allowed[0];
                }
            }
        }
    }

    private static void ApplyOptionOverrides(XElement root, Dictionary<string, int> options, IReadOnlyDictionary<string, int>? overrides)
    {
        foreach ((string id, int value) in overrides ?? new Dictionary<string, int>())
        {
            if (!options.ContainsKey(id))
            {
                throw new InvalidDataException($"Unknown Junction configuration option: {id}.");
            }
            XElement declaration = root.Elements("ConfigOption").Single(option => string.Equals(option.Element("ID")?.Value.Trim(), id, StringComparison.OrdinalIgnoreCase));
            string type = declaration.Element("Type")!.Value.Trim();
            bool valid = type == "Bool" ? value is 0 or 1 : declaration.Elements("Option").Any(option => int.Parse(RequiredAttribute(option, "Value"), CultureInfo.InvariantCulture) == value);
            if (!valid)
            {
                throw new InvalidDataException($"Invalid value {value} for Junction configuration option {id}.");
            }
            options[id] = value;
        }
    }

    private static bool EvaluateFolder(XElement folder, Func<string, bool> evaluateOption, IReadOnlyList<Guid> forbiddenMods, bool seventhHeaven, string resourceLanguage = "en")
    {
        XAttribute? attribute = folder.Attribute("ActiveWhen");
        XElement? nested = folder.Element("ActiveWhen");
        if (attribute is not null && nested is not null)
        {
            throw new InvalidDataException("Junction ModFolder has ambiguous ActiveWhen conditions.");
        }
        if (attribute is not null)
        {
            return evaluateOption(attribute.Value);
        }
        if (nested is null)
        {
            return true;
        }
        RequireAttributes(nested);
        if (!nested.HasElements || !seventhHeaven && nested.Elements().Count() != 1)
        {
            throw new InvalidDataException("Junction ActiveWhen requires one expression.");
        }
        // 7th Heaven reads the first expression. Validate other siblings without changing the selection.
        bool[] expressions = nested.Elements().Select(child => EvaluateExpression(child, evaluateOption, forbiddenMods, resourceLanguage)).ToArray();
        return expressions[0];
    }

    private static bool EvaluateExpression(XElement expression, Func<string, bool> evaluateOption, IReadOnlyList<Guid> forbiddenMods, string resourceLanguage)
    {
        RequireAttributes(expression);
        if (expression.Name == "Option")
        {
            RequireLeaf(expression);
            return evaluateOption(expression.Value);
        }
        if (expression.Name == "GameLanguage")
        {
            RequireLeaf(expression);
            return ParseLanguages(expression.Value).Any(language => language.Equals(resourceLanguage, StringComparison.OrdinalIgnoreCase) || language.Equals("ANY", StringComparison.OrdinalIgnoreCase));
        }
        XElement[] children = expression.Elements().ToArray();
        if (expression.Name == "Mod" && forbiddenMods.Count > 0)
        {
            RequireLeaf(expression);
            if (forbiddenMods.Contains(ParseModId(expression.Value)))
            {
                // This target cannot coexist with the parent in any admissible profile.
                return false;
            }
        }
        // Evaluate every branch so unsupported behavior is rejected even if another branch decides the result.
        bool[] values = children.Select(child => EvaluateExpression(child, evaluateOption, forbiddenMods, resourceLanguage)).ToArray();
        if (expression.Name == "And" && values.Length > 0)
        {
            return values.All(value => value);
        }
        if (expression.Name == "Or" && values.Length > 0)
        {
            return values.Any(value => value);
        }
        if (expression.Name == "Not" && values.Length == 1)
        {
            return !values[0];
        }
        throw Unsupported(expression);
    }

    private static bool EvaluateOption(string condition, IReadOnlyDictionary<string, int> options, bool seventhHeaven)
    {
        if (condition.Trim() is "0" or "1")
        {
            // Only Junction treats a bare number as a Boolean. 7th Heaven expects a comparison.
            return !seventhHeaven && condition.Trim() == "1";
        }
        if (string.IsNullOrWhiteSpace(condition))
        {
            return true;
        }
        Match match = (seventhHeaven ? SeventhHeavenOptionCondition() : OptionCondition()).Match(condition);
        if (!match.Success || !int.TryParse(match.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int expected))
        {
            throw new NotSupportedException($"Unsupported Junction option condition: {condition}.");
        }
        string id = match.Groups[1].Value.Trim();
        int actual;
        if (seventhHeaven && id.Equals("ffnx_aspect_ratio", StringComparison.OrdinalIgnoreCase))
        {
            // The FFVII scene fits its native 320 x 240 canvas into the output viewport.
            actual = 0;
        }
        else if (id.StartsWith("ffnx_", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException($"Junction driver configuration selectors require an unsupported live FFNx configuration source: {condition}.");
        }
        else if (!options.TryGetValue(id, out actual))
        {
            // An undeclared static option has no value; every comparison is inactive.
            return false;
        }
        if (seventhHeaven)
        {
            // 7th Heaven's IsConfigActive puts the literal on the left of the comparison.
            (actual, expected) = (expected, actual);
        }
        return match.Groups[2].Value switch
        {
            "=" or "==" => actual == expected,
            "!=" or "<>" => actual != expected,
            ">" => actual > expected,
            "<" => actual < expected,
            ">=" => actual >= expected,
            "<=" => actual <= expected,
            _ => throw new NotSupportedException($"Unsupported Junction comparison: {condition}.")
        };
    }

    private static bool IsMetadata(string path, string resourcePath, HashSet<string> previews)
    {
        bool resource = resourcePath.StartsWith("mods/textures/", StringComparison.OrdinalIgnoreCase) || resourcePath.StartsWith("textures/", StringComparison.OrdinalIgnoreCase) || resourcePath.StartsWith("movies/", StringComparison.OrdinalIgnoreCase) || resourcePath.StartsWith("music/", StringComparison.OrdinalIgnoreCase) || resourcePath.StartsWith("field/", StringComparison.OrdinalIgnoreCase) || resourcePath.StartsWith("battle/", StringComparison.OrdinalIgnoreCase) || FfnxTextureResolver.IsNativeMenuArtworkFamilyPath(resourcePath) || JunctionEncodedResources.Address(resourcePath) is not null || StaticTextResource.Address(resourcePath) is not null || !resourcePath.Contains('/') && Path.GetExtension(resourcePath).ToLowerInvariant() is ".avi" or ".cam";
        return path.Equals("mod.xml", StringComparison.OrdinalIgnoreCase) || path.Equals("mod.ini", StringComparison.OrdinalIgnoreCase) || path.Equals("Readme.txt", StringComparison.OrdinalIgnoreCase) || !resource && (path.StartsWith("Preview/", StringComparison.OrdinalIgnoreCase) || previews.Contains(path));
    }

    private static string[] ParseLanguages(string value)
    {
        string[] languages = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (languages.Any(language => !Languages.Contains(language)))
        {
            throw new NotSupportedException($"Unsupported Junction game language: {value}.");
        }
        return languages;
    }

    private static string RequiredAttribute(XElement element, string name)
    {
        return element.Attribute(name)?.Value ?? throw new InvalidDataException($"Junction {element.Name} requires {name}.");
    }

    private static void RequireAttributes(XElement element, params string[] allowed)
    {
        if (element.Attributes().Any(attribute => !attribute.IsNamespaceDeclaration && (attribute.Name.Namespace != XNamespace.None || !allowed.Contains(attribute.Name.LocalName, StringComparer.Ordinal))))
        {
            throw Unsupported(element);
        }
    }

    private static void RequireLeaf(XElement element)
    {
        if (element.HasElements)
        {
            throw Unsupported(element);
        }
    }

    private static NotSupportedException Unsupported(XElement element)
    {
        return new NotSupportedException($"Unsupported Junction manifest behavior: {element.Name}.");
    }

    private static byte[] ReadBounded(Stream stream, int limit)
    {
        using MemoryStream output = new();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = stream.Read(buffer)) > 0)
        {
            if (output.Length + count > limit)
            {
                throw new InvalidDataException("Junction mod.xml exceeds the supported 4 MiB limit.");
            }
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    [GeneratedRegex(@"^\s*([^\s=<>!]+)\s*(==|!=|<>|>=|<=|=|>|<)\s*(-?\d+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex OptionCondition();

    [GeneratedRegex(@"^([^=<>!]+)(!=|>=|<=|=|>|<)\s*(-?\d+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SeventhHeavenOptionCondition();
}
