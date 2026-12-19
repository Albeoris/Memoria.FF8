using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Resources.Localization;

namespace Memoria.FF8.Mods.Localization;

/// <summary>FFVII has a separate resource language. Each scene retains its accepted translation snapshot.</summary>
public sealed class Ff7Localization : IFf7TextLocalizer
{
    public const string ManifestPath = "ff7/" + LocalizationProjectIO.ManifestRelativePath;
    public static string ProjectDirectory(string directory) => File.Exists(Path.Combine(directory, ManifestPath)) ? Path.Combine(directory, "ff7") : directory;

    private readonly Dictionary<string, string> values = new(StringComparer.Ordinal);

    private readonly HashSet<string> contributors = new(StringComparer.Ordinal);

    internal bool Includes(string packageId) => contributors.Contains(packageId);

    public string? Find(string key) => values.GetValueOrDefault(key);
    public string? Language { get; private set; }

    public static Ff7Installation Apply(Ff7Installation installation, ModCatalogSnapshot catalog)
    {
        var translations = catalog.PreparedFf7Localizations ?? Prepare(catalog);
        Ff7Localization? localization = translations.GetValueOrDefault(installation.Language);
        IFf7TextLocalizer? selected = localization is not null && localization.values.Count > 0 ? localization : null;
        return ReferenceEquals(installation.Localizer, selected) ? installation : installation.WithLocalizer(selected);
    }

    internal static ModPackage Describe(ModPackage package, ICollection<ModDiagnostic> diagnostics)
    {
        try
        {
            string path = LocalizationProjectIO.Resolve(package.ResourceRoot, ManifestPath);
            LocalizationManifest manifest = JsonSerializer.Deserialize<LocalizationManifest>(LocalizationProjectIO.Snapshot(path), LocalizationProjectIO.JsonOptions) ?? throw new InvalidDataException("Empty FFVII translation manifest.");
            return package with { Ff7SourceLanguage = manifest.SourceLanguage, Ff7TargetLanguage = manifest.TargetLanguage };
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            diagnostics.Add(new("Memoria.InvalidFf7Localization", exception.Message, package.Id, ManifestPath));
            return package;
        }
    }

    internal static IReadOnlyDictionary<string, Ff7Localization> Prepare(ModCatalogSnapshot catalog)
    {
        Dictionary<string, Ff7Localization> translations = new(StringComparer.Ordinal);
        foreach (ModFile manifest in catalog.FindAll(ModFormat.Memoria, ManifestPath))
        {
            ModPackage package = catalog.Packages.Single(item => item.Id == manifest.PackageId);
            if (package.Status != ModEffectiveStatus.Active)
            {
                continue;
            }
            try
            {
                LocalizationProject project = LocalizationProjectIO.ReadForAuthoring(Path.Combine(package.ResourceRoot, "ff7"));
                string language = project.Manifest.SourceLanguage;
                if (!translations.TryGetValue(language, out Ff7Localization? result))
                {
                    translations.Add(language, result = new());
                }
                int previous = result.values.Count;
                result.Add(project);
                if (result.values.Count != previous)
                {
                    result.contributors.Add(package.Id);
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                throw new LocalizationPackageException(package.Id, exception);
            }
        }
        return translations;
    }

    private void Add(LocalizationProject project)
    {
        LocalizationManifest manifest = project.Manifest;
        if (manifest.MappingVersion != "ff7-1")
        {
            throw new InvalidDataException("Expected an FFVII translation project.");
        }
        foreach (LocalizationRecord row in project.Entries)
        {
            string key = ResourceKey(row, manifest.SourceLanguage);
            if (!string.IsNullOrEmpty(row.Target))
            {
                values.TryAdd(key, LocalizationValue.RenderTarget(row.Target));
                Language ??= manifest.TargetLanguage;
            }
        }
    }

    public static string ResourceKey(LocalizationRecord row, string language)
    {
        string prefix = "$" + language + "_" + row.File + "_";
        if (row.Category != "FF7" || row.File is not ("ff7.field" or "ff7.world" or "ff7.tutorial" or "ff7.credits" or "ff7.kernel" or "ff7.scene" or "ff7.formation" or "ff7.character" or "ff7.exe" or "ff7.ui") || !row.Key.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{row.Key}: invalid FFVII resource identity.");
        }
        string suffix = row.Key[prefix.Length..];
        return row.File == "ff7.ui" ? SystemTextCatalog.Key(suffix) : row.File + "." + suffix;
    }

    internal static void ValidateText(LocalizationRecord row, string target)
    {
        if (row.File == "ff7.ui")
        {
            string id = row.Key[(row.Key.IndexOf("_ff7.ui_", StringComparison.Ordinal) + "_ff7.ui_".Length)..];
            LocalizationTextValidation.Validate(row with { Category = "System", File = SystemTextCatalog.File, Key = SystemTextCatalog.Key(id) });
            return;
        }
        try
        {
            if (row.File is "ff7.field" or "ff7.world" or "ff7.tutorial")
            {
                IReadOnlyList<FieldTextToken> tokens = Ff7DialogueText.Parse(target);
                if (row.Source is not null)
                {
                    Ff7DialogueText.ValidateParameters(Ff7DialogueText.Parse(row.Source), tokens);
                }
            }
            else if (row.File == "ff7.credits")
            {
                Ff7EndingCredits.ValidateText(target);
            }
            else if (row.File == "ff7.character")
            {
                _ = Runtime.GameNames.Normalize(target);
            }
            else if (row.File is "ff7.kernel" or "ff7.scene" or "ff7.formation")
            {
                _ = Ff7BattleText.Plain(target);
                if (row.Source is not null)
                {
                    Ff7BattleText.ValidateParameters(row.Source, target);
                }
            }
        }
        catch (Exception exception) when (exception is InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException($"{row.Key}: {exception.Message}", exception);
        }
    }

    public static LocalizationProject Export(Ff7Installation installation, string target, string packageName, CancellationToken cancellation = default, IProgress<string>? progress = null)
    {
        string language = installation.Language;
        bool japanese = language == "ja";
        List<LocalizationRecord> rows = [];
        string PathOf(Ff7ResourceRole role) => installation.GetRequired(role).Path;
        byte[] Bytes(Ff7ResourceRole role) => File.ReadAllBytes(PathOf(role));

        void Add(IEnumerable<KeyValuePair<string, string>> records)
        {
            foreach ((string key, string text) in records)
            {
                cancellation.ThrowIfCancellationRequested();
                int separator = key.IndexOf('.', 4);
                string file = key[..separator];
                string suffix = key[(separator + 1)..];
                rows.Add(new() { Category = "FF7", File = file, Key = $"${language}_{file}_{suffix}", Source = text, Target = "" });
            }
        }

        progress?.Report("FFVII · Field dialogue");
        Add(Ff7DialogueExport.Fields(PathOf(Ff7ResourceRole.FieldArchive), japanese, cancellation));
        progress?.Report("FFVII · World, battle and kernel");
        Add(Ff7TutorialText.Export(PathOf(Ff7ResourceRole.FieldArchive), japanese));
        Add(Ff7DialogueExport.World(PathOf(Ff7ResourceRole.WorldArchive), japanese));
        Add(Ff7GameTextExport.Kernel(Bytes(Ff7ResourceRole.Kernel2), japanese));
        Add(Ff7GameTextExport.Characters(Bytes(Ff7ResourceRole.Kernel), japanese));
        Add(Ff7GameTextExport.Scenes(Bytes(Ff7ResourceRole.BattleScenes), japanese));
        progress?.Report("FFVII · Interface and credits");
        Add(Ff7GameTextExport.Executable(installation));
        Add(Ff7EndingCredits.Export(installation));
        Add(SystemTextCatalog.Defaults.Select(pair => KeyValuePair.Create("ff7.ui." + pair.Key, pair.Value)));
        LocalizationProject project = new()
        {
            Manifest = new()
            {
                SourceLanguage = language,
                FieldScriptBaseLanguage = language,
                SourceColumn = $"Source [{language}]",
                TargetLanguage = target,
                MappingVersion = "ff7-1",
                CompatibleVariants = ["FF7:" + language],
                ExtensionData = new() { ["packageName"] = JsonSerializer.SerializeToElement(packageName) }
            },
            Entries = rows
        };
        LocalizationProjectIO.Validate(project);
        return project;
    }

    public static void WriteNew(LocalizationProject project, string destination, string format, string layout, CancellationToken cancellation = default)
    {
        string parent = Path.GetDirectoryName(Path.GetFullPath(destination)) ?? throw new InvalidDataException("An FFVII localization requires a destination folder.");
        string staging = Path.Combine(parent, ".ff7-" + Guid.NewGuid().ToString("N"));
        try
        {
            string content = Path.Combine(staging, "ff7");
            LocalizationProjectIO.WriteNew(project, content, format, layout, cancellation);
            File.Move(Path.Combine(content, "mod.ini"), Path.Combine(staging, "mod.ini"));
            string name = project.Manifest.ExtensionData.TryGetValue("packageName", out JsonElement label) && label.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(label.GetString()) ? label.GetString()! : "FFVII " + project.Manifest.TargetLanguage;
            var descriptor = new { id = "ff7-" + Guid.NewGuid().ToString("N"), name, package = "Memoria", description = new { en = "FINAL FANTASY VII · " + project.Manifest.TargetLanguage }, requiresExplicitEnable = true };
            File.WriteAllBytes(Path.Combine(staging, "mod.json"), LocalizationProjectIO.JsonBytes(descriptor));
            cancellation.ThrowIfCancellationRequested();
            Directory.Move(staging, destination);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }
        }
    }
}
