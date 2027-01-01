using System.Globalization;
using System.Xml.Linq;

namespace Memoria.FF8.Mods;

/// <summary>Declarative resource settings and package relationships selected from a Junction manifest.</summary>
public sealed record JunctionSettingConstraint(string? MyId, int? MyValue, Guid ModId, string TheirId, int? Require, IReadOnlyList<int> Forbid);

public enum JunctionGameplaySetting
{
    DrawBonus,
    ApMultiplier,
    ExperienceMultiplier,
    GuardianExperienceMultiplier,
    UnlimitedMagic,
    MaximumDamage,
    RareItemFirst,
    RareItemSecond,
    RareItemThird,
    RareItemFourth,
    UnrestrictedScanRotation
}

public sealed record JunctionGameplayOverride(JunctionGameplaySetting Setting, decimal Value);
public sealed record JunctionOptionValue(string Setting, string Name, int Value);

public sealed record JunctionManifestMetadata
{
    public int ResourcePriority { get; init; }
    public Guid? Id { get; init; }
    public string? Version { get; init; }
    public string? Author { get; init; }
    public bool? ContainsMovies { get; init; }
    public bool? ContainsMusic { get; init; }
    public bool? EnableFfmpegVideos { get; init; }
    public string? VideoExtension { get; init; }
    public bool? UseExternalMusic { get; init; }
    public bool ExternalOpeningMusic { get; init; }
    public IReadOnlyList<SeventhHeavenMarker> SeventhHeavenMarkers { get; internal init; } = [];
    public bool? AdvancedBlinking { get; init; }
    public bool? ExternalSfx { get; init; }
    public bool? CenterExternalSfx { get; init; }
    public bool? Footsteps { get; init; }
    public bool? AnimatedFieldTextures { get; init; }
    public IReadOnlyList<string> DisabledAnimatedFields { get; init; } = [];
    public string? ExternalMusicPath { get; init; }
    public string? ExternalMusicExtension { get; init; }
    public string? PsfBiosPath { get; init; }
    public IReadOnlyDictionary<string, string> PresentationHints { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, int> Options { get; init; } = new Dictionary<string, int>();
    public IReadOnlyList<JunctionOptionValue> OptionValues { get; init; } = [];
    public string? TextLanguage { get; init; }
    public IReadOnlyList<string> GameLanguages { get; init; } = [];
    public IReadOnlyList<JunctionGameplayOverride> GameplayOverrides { get; init; } = Array.Empty<JunctionGameplayOverride>();
    internal IReadOnlyList<JunctionHextSection> ReviewedHextSections { get; init; } = [];
    public IReadOnlyList<JunctionBehavior> Behaviors { get; init; } = Array.Empty<JunctionBehavior>();
    public IReadOnlyList<JunctionSettingConstraint> SettingConstraints { get; init; } = Array.Empty<JunctionSettingConstraint>();
    public IReadOnlyList<Guid> RequiredMods { get; init; } = Array.Empty<Guid>();
    internal IReadOnlyDictionary<Guid, string> RequirementLabels { get; init; } = new Dictionary<Guid, string>();
    public IReadOnlyDictionary<Guid, string> RequiredMinimumVersions { get; init; } = new Dictionary<Guid, string>();
    public IReadOnlyList<Guid> ForbiddenMods { get; init; } = Array.Empty<Guid>();
    public IReadOnlyList<Guid> Before { get; init; } = Array.Empty<Guid>();
    public IReadOnlyList<Guid> After { get; init; } = Array.Empty<Guid>();
    internal IReadOnlyList<string> InertNativeDirectives { get; init; } = [];
    internal IReadOnlyList<string> DeclaredLibraries { get; init; } = [];
    internal IReadOnlyList<string> SelectedLibraries { get; init; } = [];
    internal bool RequiresProfileAdmission { get; init; }
    internal const string ProfileAdmissionMessage = "This Junction package requires a verified compatibility adapter matching its version and patches before its resources can be used.";
}

public static partial class JunctionModImporter
{
    private static JunctionManifestMetadata ReadManifestMetadata(XElement root, ManifestMode mode)
    {
        Guid? id = null;
        string? identity = ReadIdentityText(root, "ID");
        if (!string.IsNullOrWhiteSpace(identity))
        {
            id = ParseModId(identity);
        }
        List<JunctionSettingConstraint> settings = [];
        List<Guid> required = [];
        Dictionary<Guid, string> labels = [];
        Dictionary<Guid, string> minimumVersions = [];
        List<Guid> forbidden = [];
        List<Guid> before = [];
        List<Guid> after = [];
        foreach (XElement compatibility in root.Elements("Compatibility"))
        {
            RequireAttributes(compatibility);
            foreach (XElement requirement in compatibility.Elements())
            {
                if (requirement.Name == "Setting")
                {
                    settings.Add(ReadSettingConstraint(requirement));
                    continue;
                }
                if (requirement.Name != "Require" && requirement.Name != "Forbid")
                {
                    throw Unsupported(requirement);
                }
                bool allowMinimum = requirement.Name == "Require" && mode != ManifestMode.SeventhHeaven;
                RequireAttributes(requirement, allowMinimum ? ["ModID", "MinVersion"] : ["ModID"]);
                RequireLeaf(requirement);
                Guid target = ParseModId(RequiredAttribute(requirement, "ModID"));
                (requirement.Name == "Require" ? required : forbidden).Add(target);
                if (requirement.Name == "Require" && requirement.Value.Trim() is { Length: > 0 and <= 160 } label && !label.Any(char.IsControl))
                {
                    labels.TryAdd(target, label);
                }
                if (requirement.Attribute("MinVersion") is { } attribute)
                {
                    string minimum = attribute.Value.Trim().Replace(',', '.');
                    if (!JunctionModVersion.IsValid(minimum))
                    {
                        throw new InvalidDataException($"Invalid Junction minimum version for required mod {target}.");
                    }
                    if (!minimumVersions.TryGetValue(target, out string? previous) || JunctionModVersion.TryCompare(minimum, previous) > 0)
                    {
                        minimumVersions[target] = minimum;
                    }
                }
            }
        }
        foreach (XElement constraints in root.Elements("OrderConstraints"))
        {
            RequireAttributes(constraints);
            foreach (XElement constraint in constraints.Elements())
            {
                RequireAttributes(constraint);
                RequireLeaf(constraint);
                if (constraint.Name == "Before")
                {
                    before.Add(ParseModId(constraint.Value));
                }
                else if (constraint.Name == "After")
                {
                    after.Add(ParseModId(constraint.Value));
                }
                else
                {
                    throw Unsupported(constraint);
                }
            }
        }
        return new JunctionManifestMetadata
        {
            Id = id,
            Version = ReadIdentityText(root, "Version"),
            Author = ReadIdentityText(root, "Author"),
            ContainsMovies = ReadInformationFlag(root, "ContainsMovies"),
            ContainsMusic = ReadInformationFlag(root, "ContainsMusic"),
            SettingConstraints = settings.AsReadOnly(),
            RequiredMods = Array.AsReadOnly(required.Distinct().ToArray()),
            RequirementLabels = labels.AsReadOnly(),
            RequiredMinimumVersions = minimumVersions.AsReadOnly(),
            ForbiddenMods = Array.AsReadOnly(forbidden.Distinct().ToArray()),
            Before = Array.AsReadOnly(before.Distinct().ToArray()),
            After = Array.AsReadOnly(after.Distinct().ToArray())
        };
    }

    private static string? ReadIdentityText(XElement root, string name)
    {
        XElement[] elements = root.Elements(name).ToArray();
        if (elements.Length > 1)
        {
            throw new InvalidDataException($"Duplicate Junction metadata field: {name}.");
        }
        return elements.SingleOrDefault()?.Value.Trim();
    }

    private static JunctionSettingConstraint ReadSettingConstraint(XElement element)
    {
        RequireAttributes(element);
        string[] allowed = ["MyID", "MyValue", "ModID", "TheirID", "Require", "Forbid"];
        foreach (XElement child in element.Elements())
        {
            if (!allowed.Contains(child.Name.LocalName, StringComparer.Ordinal) || child.Name.Namespace != XNamespace.None)
            {
                throw Unsupported(child);
            }
            RequireAttributes(child);
            RequireLeaf(child);
        }
        string? Read(string name, bool required = false)
        {
            XElement[] nodes = element.Elements(name).ToArray();
            if (nodes.Length > 1 || required && nodes.Length == 0)
            {
                throw new InvalidDataException($"Junction setting constraint requires one {name} field.");
            }
            return nodes.FirstOrDefault()?.Value.Trim();
        }
        int Parse(string value)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : throw new InvalidDataException("Junction setting constraint values must be integers.");
        }
        string? myId = Read("MyID");
        string? myValue = Read("MyValue");
        if ((myId is null) != (myValue is null))
        {
            throw new InvalidDataException("Junction setting constraint MyID and MyValue must be supplied together.");
        }
        string theirId = Read("TheirID", true)!;
        if (theirId.Length == 0)
        {
            throw new InvalidDataException("Junction setting constraint requires a target option ID.");
        }
        string? require = Read("Require");
        return new(string.IsNullOrWhiteSpace(myId) ? null : myId, myValue is null ? null : Parse(myValue), ParseModId(Read("ModID", true)!), theirId, require is null ? null : Parse(require), element.Elements("Forbid").Select(child => Parse(child.Value.Trim())).ToArray());
    }

    private static JunctionManifestMetadata ReadResourceSettings(XElement root, IReadOnlyDictionary<string, int> options, JunctionManifestMetadata metadata, List<string> diagnostics, List<string>? inertNativeDirectives, bool seventhHeaven)
    {
        if (seventhHeaven && SeventhHeavenMusic.TryReadConfiguration(root, options, ref metadata))
        {
            return metadata;
        }
        Dictionary<string, string> selected = new(StringComparer.Ordinal);
        Dictionary<string, string> hints = new(StringComparer.Ordinal);
        foreach (XElement setting in root.Elements("FFNxConfig").Elements())
        {
            string name = setting.Name.LocalName;
            bool fieldList = seventhHeaven && setting.Name == "disable_animated_textures_on_field";
            if (!fieldList)
            {
                RequireLeaf(setting);
            }
            if (inertNativeDirectives is not null && setting.Name.Namespace == XNamespace.None && name is "ff8_fps_limiter" or "use_external_sfx")
            {
                RequireAttributes(setting);
                string requestedValue = setting.Value.Trim();
                if (name == "ff8_fps_limiter" && !uint.TryParse(requestedValue, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    throw new InvalidDataException("Invalid Junction FFNx frame limiter mode.");
                }
                if (name == "use_external_sfx")
                {
                    _ = ParseFlag(requestedValue);
                }
                inertNativeDirectives.Add($"FFNx {name}={requestedValue}");
                continue;
            }
            bool hint = name is "ff8_use_gamepad_icons" or "internal_resolution_scale" or "enable_bilinear";
            bool recognized = seventhHeaven
                ? name is "use_external_music" or "external_music_path" or "external_music_ext" or "use_external_sfx" or "ff7_advanced_blinking" or "external_audio_number_of_channels" or "external_sfx_always_centered" or "ff7_footsteps" or "enable_animated_textures" or "use_animated_textures_v2" or "disable_animated_textures_on_field" or "enable_uncrop"
                : hint || name is "game_language" or "enable_ffmpeg_videos" or "ffmpeg_video_ext" or "use_external_music" or "external_music_path" or "external_music_ext" or "he_bios_path";
            if (setting.Name.Namespace != XNamespace.None || !recognized)
            {
                throw new NotSupportedException($"Unsupported FFNx setting: {setting.Name}.");
            }
            bool active = true;
            foreach (XAttribute attribute in setting.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration))
            {
                if (attribute.Name.Namespace != XNamespace.None || seventhHeaven && !options.Keys.Contains(attribute.Name.LocalName, StringComparer.Ordinal)
                    || !options.TryGetValue(attribute.Name.LocalName, out int actual) || !int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int expected))
                {
                    throw Unsupported(setting);
                }
                active &= actual == expected;
            }
            string value = setting.Value.Trim();
            bool? flag = null;
            if (fieldList)
            {
                if (setting.Elements().Any(child => child.Name != "item" || child.HasElements || child.HasAttributes || !ValidFieldName(child.Value.Trim())) || setting.Nodes().OfType<XText>().Any(text => !string.IsNullOrWhiteSpace(text.Value)))
                {
                    throw Unsupported(setting);
                }
                value = string.Join(",", setting.Elements().Select(item => item.Value.Trim()));
            }
            else if (name == "external_audio_number_of_channels")
            {
                if (value is not ("1" or "2"))
                {
                    throw Unsupported(setting);
                }
            }
            else if (name is "external_music_path" or "he_bios_path")
            {
                value = NormalizePath(value);
                if (value.StartsWith("data/", StringComparison.OrdinalIgnoreCase))
                {
                    value = value[5..];
                }
            }
            else if (name is "ffmpeg_video_ext" or "external_music_ext")
            {
                if (value.Length == 0 || value.Any(character => !char.IsAsciiLetterOrDigit(character)))
                {
                    throw new InvalidDataException("Junction resource extension must contain only ASCII letters and digits.");
                }
                value = value.ToLowerInvariant();
                if (name == "external_music_ext" && value is not ("ogg" or "minipsf" or "psf"))
                {
                    throw new NotSupportedException($"Unsupported external music extension: {value}.");
                }
            }
            else if (name == "game_language")
            {
                value = value switch
                {
                    "1" => "en",
                    "2" => "fr",
                    "3" => "de",
                    "4" => "es",
                    "5" => "it",
                    "6" => "ja",
                    _ => throw new InvalidDataException($"Unsupported Junction game language number: {value}.")
                };
            }
            else if (name == "internal_resolution_scale")
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int scale) || scale < 0)
                {
                    throw new InvalidDataException("Junction internal resolution scale requires a nonnegative integer.");
                }
                value = scale.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                flag = ParseFlag(value);
                value = flag.Value ? "true" : "false";
            }
            if (!active)
            {
                continue;
            }
            if (seventhHeaven)
            {
                // Only settings already satisfied by the built-in resource providers are supported.
                bool supported = name switch
                {
                    "enable_uncrop" => flag == false || setting.Attributes().Count() == 1,
                    "use_external_sfx" => flag == true,
                    "external_audio_number_of_channels" => value == "2",
                    "ff7_advanced_blinking" or "ff7_footsteps" or "external_sfx_always_centered" or "enable_animated_textures" or "use_animated_textures_v2" or "disable_animated_textures_on_field" => true,
                    "use_external_music" => flag == true,
                    "external_music_path" => value.Equals("music/vgmstream", StringComparison.OrdinalIgnoreCase),
                    "external_music_ext" => value == "ogg",
                    _ => false
                };
                if (!supported)
                {
                    throw new NotSupportedException($"Unsupported active 7th Heaven FFNx setting: {name}.");
                }
            }
            if (selected.TryGetValue(name, out string? previous))
            {
                if (previous != value)
                {
                    throw new InvalidDataException($"Conflicting active Junction FFNx setting: {name}.");
                }
                continue;
            }
            selected.Add(name, value);
            if (seventhHeaven && name is not ("use_external_music" or "external_music_path" or "external_music_ext"))
            {
                if (name == "enable_uncrop" && flag == true)
                {
                    hints.Add(name, value);
                    diagnostics.Add($"FFVII uses the original 4:3 viewport. Disable uncropping with option.{setting.Attributes().Single().Name.LocalName} before enabling this package.");
                }
                metadata = name switch
                {
                    "ff7_advanced_blinking" => metadata with { AdvancedBlinking = flag },
                    "use_external_sfx" => metadata with { ExternalSfx = flag },
                    "external_sfx_always_centered" => metadata with { CenterExternalSfx = flag },
                    "ff7_footsteps" => metadata with { Footsteps = flag },
                    "enable_animated_textures" => metadata with { AnimatedFieldTextures = flag },
                    "disable_animated_textures_on_field" => metadata with { DisabledAnimatedFields = value.Split(',', StringSplitOptions.RemoveEmptyEntries) },
                    _ => metadata
                };
            }
            else if (name == "game_language")
            {
                metadata = metadata with { TextLanguage = value };
            }
            else if (hint)
            {
                hints.Add(name, value);
                diagnostics.Add($"Junction FFNx setting {name}={value} is retained as a driver presentation hint. The engine uses its own renderer and input presentation; this setting does not override user preferences.");
            }
            else if (name == "ffmpeg_video_ext")
            {
                metadata = metadata with { VideoExtension = value };
            }
            else if (name == "external_music_path")
            {
                metadata = metadata with { ExternalMusicPath = value };
            }
            else if (name == "external_music_ext")
            {
                metadata = metadata with { ExternalMusicExtension = value };
            }
            else if (name == "he_bios_path")
            {
                metadata = metadata with { PsfBiosPath = value };
            }
            else if (name == "use_external_music")
            {
                metadata = metadata with { UseExternalMusic = flag };
            }
            else
            {
                metadata = metadata with { EnableFfmpegVideos = flag };
                if (flag == false)
                {
                    diagnostics.Add("Junction FFNx setting enable_ffmpeg_videos disables FFmpeg videos, which is not supported; the engine's FFmpeg movie pipeline remains enabled.");
                }
            }
        }
        if (seventhHeaven && selected.TryGetValue("use_animated_textures_v2", out string? v2) && v2 != selected.GetValueOrDefault("enable_animated_textures"))
        {
            throw new NotSupportedException("Inconsistent FFVII field animation settings.");
        }
        return metadata with { PresentationHints = hints };
    }

    private static bool ValidFieldName(string value)
    {
        return value.Length is > 0 and <= 20 && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');
    }

    private static Guid ParseModId(string value)
    {
        return Guid.TryParse(value.Trim(), out Guid id) ? id : throw new InvalidDataException("Junction mod identity must be a GUID.");
    }

    private static bool? ReadInformationFlag(XElement root, string name)
    {
        XElement[] elements = root.Elements(name).ToArray();
        if (elements.Length > 1)
        {
            throw new InvalidDataException($"Duplicate Junction metadata field: {name}.");
        }
        if (elements.Length == 0)
        {
            return null;
        }
        RequireAttributes(elements[0]);
        RequireLeaf(elements[0]);
        return ParseFlag(elements[0].Value.Trim());
    }

    private static bool ParseFlag(string value)
    {
        if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        throw new InvalidDataException($"Junction resource flag must be true, false, 1 or 0: {value}.");
    }

    private static string ResourceFolderPrefix(string folder)
    {
        string first = folder.Split('/')[0];
        return first.Equals("direct", StringComparison.OrdinalIgnoreCase) || first.Equals("data", StringComparison.OrdinalIgnoreCase) || first.Equals("mods", StringComparison.OrdinalIgnoreCase) || first.Equals("movies", StringComparison.OrdinalIgnoreCase) || first.Equals("music", StringComparison.OrdinalIgnoreCase) || first.Equals("field", StringComparison.OrdinalIgnoreCase) || first.Equals("battle", StringComparison.OrdinalIgnoreCase) || first.Equals("textures", StringComparison.OrdinalIgnoreCase) ? folder + "/" : "";
    }
}
