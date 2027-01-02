using System.Collections.Frozen;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

internal enum Ff7InstallationLayout
{
    ClassicPc,
    SteamWorkingDirectory
}

internal enum Ff7InstallationProfile
{
    UnverifiedClassicPc,
    CurrentDigital,
    Steam2013English
}

public enum Ff7ResourceRole
{
    FieldArchive,
    CharacterArchive,
    BattleArchive,
    MagicArchive,
    WorldArchive,
    MenuArchive,
    Kernel,
    Kernel2,
    BattleScenes,
    SoundData,
    SoundIndex,
    Movies,
    Music,
    MovieCameraArchive,
    Window,
    BattleCamera0,
    BattleCamera1,
    BattleCamera2,
    BattleShadow,
    MidiArchive,
    WorldMap0,
    WorldMap2,
    WorldMap3
}

public sealed record Ff7ResourceLocation(Ff7ResourceRole Role, string Path);

public sealed record Ff7ModOptions(bool AdvancedBlinking = false, bool ExternalOpeningMusic = false, bool ExternalSfx = false, bool CenterExternalSfx = false, bool Footsteps = false);

public sealed partial class Ff7Installation
{
    private static readonly string[] OfficialLanguages = ["en", "fr", "de", "es", "ja"];
    private readonly string? resourceCompatibilityIdentity;
    private readonly Lazy<Ff7PcExecutableImage> pcExecutableImage;
    private readonly Lazy<Ff7KernelTextCatalog> kernelText;
    private readonly Lazy<IReadOnlyDictionary<string, string>> executableText;
    private readonly Lazy<IReadOnlyDictionary<string, string>> originalExecutableText;
    private readonly Lazy<IReadOnlyDictionary<string, string>> initialNames;
    private readonly Lazy<Ff7CharacterNamingResources> characterNaming;
    private readonly Lazy<IReadOnlyDictionary<string, Lazy<Ff7MenuPortrait>>> menuPortraits;

    private Ff7Installation(string root, string data, string language, Ff7InstallationLayout layout, Ff7InstallationProfile profile, IReadOnlyList<Ff7ResourceLocation> resources, Replacements? replacements = null, Lazy<Ff7PcExecutableImage>? executable = null)
    {
        RootDirectory = root;
        DataDirectory = data;
        Language = language;
        Layout = layout;
        Profile = profile;
        // These persisted identifiers belong to the resource data sets, including existing exact saves.
        resourceCompatibilityIdentity = profile switch
        {
            Ff7InstallationProfile.CurrentDigital => "SteamWorkingDirectory",
            Ff7InstallationProfile.Steam2013English => "ClassicPc",
            _ => null
        };
        installedResources = resources;
        this.replacements = replacements;
        Resources = replacements is null ? resources : Array.AsReadOnly(resources.Select(SelectResource).ToArray());
        pcExecutableImage = executable ?? new(() => Ff7PcExecutableImage.Load(RootDirectory, Profile));
        kernelText = new(() => new(GetRequired(Ff7ResourceRole.Kernel2).Path, Language, Localizer));
        originalExecutableText = new(() => Ff7GameTextExport.Executable(this).ToFrozenDictionary(StringComparer.Ordinal));
        initialNames = new(() => Ff7GameTextExport.Characters(File.ReadAllBytes(GetRequired(Ff7ResourceRole.Kernel).Path), Language == "ja"));
        characterNaming = new(() => Ff7CharacterNamingResources.Load(this));
        executableText = new(() => Localizer is null ? originalExecutableText.Value : originalExecutableText.Value.ToFrozenDictionary(pair => pair.Key, pair => Localizer.Find(pair.Key) ?? pair.Value, StringComparer.Ordinal));
        menuPortraits = new(() => Ff7MenuResources.PreparePortraits(this));
    }

    public IFf7TextLocalizer? Localizer { get; private init; }

    public Ff7ModOptions ModOptions { get; private init; } = new();

    public bool AdvancedBlinking => ModOptions.AdvancedBlinking;
    public bool ExternalOpeningMusic => ModOptions.ExternalOpeningMusic;

    public Ff7Installation WithAdvancedBlinking(bool enabled) => WithModOptions(ModOptions with { AdvancedBlinking = enabled });

    public Ff7Installation WithModOptions(Ff7ModOptions options) => WithOptions(Localizer, options);

    public Ff7Installation WithLocalizer(IFf7TextLocalizer? localizer) => WithOptions(localizer, ModOptions);

    private Ff7Installation WithOptions(IFf7TextLocalizer? localizer, Ff7ModOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new Ff7Installation(RootDirectory, DataDirectory, Language, Layout, Profile, installedResources, replacements, pcExecutableImage)
        {
            Localizer = localizer,
            ModOptions = options,
            SourceTable = SourceTable,
            ActiveConditions = ActiveConditions,
            BaseSelection = BaseSelection?.WithOptions(localizer, options)
        };
    }

    public string RootDirectory { get; }
    public string DataDirectory { get; }
    public string Language { get; }
    public string ResourceCompatibilityIdentity => resourceCompatibilityIdentity ?? throw new InvalidDataException("The selected FFVII resources have no supported gameplay compatibility contract.");
    internal Ff7InstallationLayout Layout { get; }
    internal Ff7InstallationProfile Profile { get; }
    internal bool SupportsResourceLanguage => Profile != Ff7InstallationProfile.Steam2013English || Language == "en";
    internal bool HasDigitalDiscMedia => Profile is Ff7InstallationProfile.CurrentDigital or Ff7InstallationProfile.Steam2013English;
    public IReadOnlyList<Ff7ResourceLocation> Resources { get; }
    internal Ff7PcExecutableImage PcExecutableImage => pcExecutableImage.Value;
    public Ff7KernelTextCatalog KernelText => kernelText.Value;
    public IReadOnlyDictionary<string, string> ExecutableText => executableText.Value;
    public Ff7CharacterNamingResources CharacterNaming => characterNaming.Value;
    internal IReadOnlyDictionary<string, string> OriginalExecutableText => originalExecutableText.Value;

    public bool IsInitialName(int slot, string name) => initialNames.Value[Ff7TextKeys.InitialName(slot)] == name;

    /// <summary>Checks an opaque saved data-set identity without converting the saved execution state.</summary>
    public void RequireSaveCompatibility(string identity, string language)
    {
        if (identity != ResourceCompatibilityIdentity)
        {
            throw new InvalidDataException("The FFVII save requires a different resource data set.");
        }
        if (language != Language)
        {
            throw new InvalidDataException($"This FFVII save uses resource language '{language}'. Select that FFVII resource language to continue the saved game.");
        }
    }

    /// <summary>Validates availability of the selected resource provider's native disc identity.</summary>
    public void RequireDiscMedia(byte disc)
    {
        if (disc is < 1 or > 3)
        {
            throw new NotSupportedException("The native disc-change operand does not identify one of the three supported media identities.");
        }
        _ = PcExecutableImage;
        if (!HasDigitalDiscMedia || !Directory.Exists(GetRequired(Ff7ResourceRole.Movies).Path))
        {
            throw new NotSupportedException("Disc change requires the selected digital media backend or an explicit physical-media implementation.");
        }
    }

    /// <summary>Returns the selected portrait for a playable character.</summary>
    public Ff7MenuPortrait GetMenuPortrait(int characterId) => GetMenuPortrait(Ff7MenuResources.PortraitName(characterId));

    /// <summary>Returns a portrait by its menu TEX member name, including the non-character Chocobo portrait.</summary>
    public Ff7MenuPortrait GetMenuPortrait(string memberName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(memberName);
        if (!Ff7MenuResources.IsPortraitTexture(memberName))
        {
            throw new ArgumentException($"FFVII menu member '{memberName}' is not a portrait.", nameof(memberName));
        }
        return replacements?.Portraits.GetValueOrDefault(memberName)?.Value ?? menuPortraits.Value[memberName].Value;
    }

    public Ff7ResourceLocation GetRequired(Ff7ResourceRole role)
    {
        return Resources.SingleOrDefault(resource => resource.Role == role) ?? throw new InvalidDataException($"FF7 resource role {role} is absent in profile {Layout}/{Language}.");
    }

    public static IReadOnlyList<string> AvailableLanguages(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string fullRoot = ResolveRoot(root);
        return OfficialLanguages.Select(language => DiscoverResources(fullRoot, language)).Where(installation => installation.HasDigitalDiscMedia && installation.SupportsResourceLanguage && installation.MissingGameplayResources().Length == 0).Select(installation => installation.Language).ToArray();
    }

    public static Ff7Installation Discover(string root, string? language = "en")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string fullRoot = ResolveRoot(root);
        Ff7Installation? result = null;
        if (language is null)
        {
            foreach (string candidate in OfficialLanguages)
            {
                Ff7Installation installation = DiscoverResources(fullRoot, candidate);
                if (installation.HasDigitalDiscMedia && installation.SupportsResourceLanguage && installation.MissingGameplayResources().Length == 0)
                {
                    result = installation;
                    break;
                }
            }
        }
        result ??= DiscoverResources(fullRoot, language?.Trim().ToLowerInvariant() ?? "en");
        if (!result.SupportsResourceLanguage)
        {
            throw new NotSupportedException("The verified Steam 2013 FF7 profile supports English resources only.");
        }
        result.GetRequired(Ff7ResourceRole.FieldArchive);
        result.GetRequired(Ff7ResourceRole.CharacterArchive);
        return result;
    }

    internal Ff7ResourceRole[] MissingGameplayResources()
    {
        return Enum.GetValues<Ff7ResourceRole>().Except(Resources.Select(resource => resource.Role)).ToArray();
    }

    private static Ff7Installation DiscoverResources(string fullRoot, string language)
    {
        if (!OfficialLanguages.Contains(language))
        {
            throw new NotSupportedException($"FF7 resource language '{language}' is unsupported.");
        }
        string nested = Path.Combine(fullRoot, "ff7", "workingdir", "data");
        Ff7InstallationLayout layout = Directory.Exists(nested) ? Ff7InstallationLayout.SteamWorkingDirectory : Ff7InstallationLayout.ClassicPc;
        Ff7InstallationProfile profile = Ff7InstallationProfile.UnverifiedClassicPc;
        if (layout == Ff7InstallationLayout.SteamWorkingDirectory)
        {
            profile = Ff7InstallationProfile.CurrentDigital;
        }
        else if (File.Exists(Path.Combine(fullRoot, "ff7_en.exe")))
        {
            profile = Ff7InstallationProfile.Steam2013English;
        }
        string data = layout == Ff7InstallationLayout.SteamWorkingDirectory ? nested : Path.Combine(fullRoot, "data");
        List<Ff7ResourceLocation> resources = new();
        AddArchive(Ff7ResourceRole.FieldArchive);
        AddArchive(Ff7ResourceRole.CharacterArchive);
        AddArchive(Ff7ResourceRole.BattleArchive);
        AddArchive(Ff7ResourceRole.MagicArchive);
        AddFile(Ff7ResourceRole.BattleShadow, "battle", "kage.dat");
        AddArchive(Ff7ResourceRole.WorldArchive);
        AddFile(Ff7ResourceRole.WorldMap0, "wm", profile == Ff7InstallationProfile.Steam2013English ? "WM0.MAP" : "wm0.map");
        AddFile(Ff7ResourceRole.WorldMap2, "wm", profile == Ff7InstallationProfile.Steam2013English ? "WM2.MAP" : "wm2.map");
        AddFile(Ff7ResourceRole.WorldMap3, "wm", profile == Ff7InstallationProfile.Steam2013English ? "WM3.MAP" : "wm3.map");
        AddArchive(Ff7ResourceRole.MenuArchive);
        AddArchive(Ff7ResourceRole.MovieCameraArchive);
        AddArchive(Ff7ResourceRole.MidiArchive);
        string localized = Path.Combine(data, $"lang-{language}");
        AddLocalized(Ff7ResourceRole.Kernel, "kernel", profile == Ff7InstallationProfile.Steam2013English ? "KERNEL.BIN" : "kernel.bin");
        AddLocalized(Ff7ResourceRole.Kernel2, "kernel", "kernel2.bin");
        AddLocalized(Ff7ResourceRole.Window, "kernel", profile == Ff7InstallationProfile.Steam2013English ? "WINDOW.BIN" : "window.bin");
        AddLocalized(Ff7ResourceRole.BattleScenes, "battle", "scene.bin");
        AddLocalized(Ff7ResourceRole.BattleCamera0, "battle", "camdat0.bin");
        AddLocalized(Ff7ResourceRole.BattleCamera1, "battle", "camdat1.bin");
        AddLocalized(Ff7ResourceRole.BattleCamera2, "battle", "camdat2.bin");
        AddFile(Ff7ResourceRole.SoundData, "sound", "audio.dat");
        AddFile(Ff7ResourceRole.SoundIndex, "sound", "audio.fmt");
        AddDirectory(Ff7ResourceRole.Movies, Path.Combine(data, "movies"));
        AddDirectory(Ff7ResourceRole.Music, profile != Ff7InstallationProfile.UnverifiedClassicPc || Directory.Exists(Path.Combine(data, "music_ogg")) ? Path.Combine(data, "music_ogg") : Path.Combine(data, "music"));
        return new(fullRoot, data, language, layout, profile, resources.AsReadOnly());

        void AddArchive(Ff7ResourceRole role)
        {
            ArchiveInfo archive = ArchivesByRole[role];
            AddFile(role, archive.Directory, archive.Name(language) + ".lgp");
        }

        void AddFile(Ff7ResourceRole role, string directory, string name)
        {
            string path = Path.Combine(data, directory, name);
            if (File.Exists(path))
            {
                resources.Add(new Ff7ResourceLocation(role, path));
            }
        }

        void AddLocalized(Ff7ResourceRole role, string directory, string name)
        {
            string path = Path.Combine(localized, directory, name);
            if (File.Exists(path))
            {
                resources.Add(new Ff7ResourceLocation(role, path));
            }
            else if (profile == Ff7InstallationProfile.UnverifiedClassicPc)
            {
                AddFile(role, directory, name);
            }
        }

        void AddDirectory(Ff7ResourceRole role, string path)
        {
            if (Directory.Exists(path))
            {
                resources.Add(new Ff7ResourceLocation(role, path));
            }
        }
    }

    private static string ResolveRoot(string selectedDirectory)
    {
        DirectoryInfo selected = new(Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedDirectory)));
        if (!selected.Exists)
        {
            throw new DirectoryNotFoundException("The selected FF7 resource root does not exist.");
        }
        DirectoryInfo directory = selected;
        if (directory.Name.Equals("data", StringComparison.OrdinalIgnoreCase) && directory.Parent is DirectoryInfo parent && parent.Name.Equals("workingdir", StringComparison.OrdinalIgnoreCase))
        {
            directory = parent;
        }
        if (directory.Name.Equals("ff7_1.02", StringComparison.OrdinalIgnoreCase) && directory.Parent is DirectoryInfo resources && resources.Name.Equals("resources", StringComparison.OrdinalIgnoreCase))
        {
            directory = resources;
        }
        DirectoryInfo? engineDirectory = directory.Name.Equals("workingdir", StringComparison.OrdinalIgnoreCase) || directory.Name.Equals("resources", StringComparison.OrdinalIgnoreCase) ? directory.Parent : directory;
        if (engineDirectory?.Name.Equals("ff7", StringComparison.OrdinalIgnoreCase) == true && engineDirectory.Parent is DirectoryInfo installation
            && Directory.Exists(Path.Combine(installation.FullName, "ff7", "workingdir", "data")))
        {
            return installation.FullName;
        }
        return selected.FullName;
    }
}
