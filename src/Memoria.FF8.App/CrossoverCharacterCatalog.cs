using System.Security.Cryptography;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed record CharacterAnimationGap(string Resource, string Reason)
{
    internal bool MappingOnly { get; init; }
    internal int? UndiscoveredStoryCharacter { get; init; }
}
internal sealed record CharacterCompatibility(int SupportedClips, int TotalClips, IReadOnlyList<CharacterAnimationGap> Missing)
{
    internal IReadOnlyList<CharacterAnimationGap> ExcludedSources { get; init; } = [];
    internal double Percentage => TotalClips == 0 ? 0 : 100d * SupportedClips / TotalClips;
    internal string Summary => $"{Percentage:0.#}% ({SupportedClips}/{TotalClips} native field body clips)";
    internal static string ColorName(double percentage) => percentage == 100 ? "Cyan" : percentage > 75 ? "Green" : percentage >= 50 ? "Yellow" : percentage >= 25 ? "Orange" : "Red";
}

/// <summary>Installed-resource coverage. A supported clip means every original integer sample can execute the shared retarget adapter; it is not artistic certification.</summary>
internal sealed class CrossoverCharacterCatalog(Ff7Installation installation, GameAssets assets, CancellationToken cancellationToken = default)
{
    private readonly Dictionary<(int Story, int Appearance), CharacterCompatibility> compatibility = [];
    private readonly Dictionary<int, IReadOnlyList<PcFieldModelDescriptor>> storyDescriptors = [];
    private bool discovered;
    private readonly List<CharacterAnimationGap> excludedSources = [];

    internal static readonly string[] StoryNames = ["Cloud", "Barret", "Tifa", "Aerith", "Red XIII", "Yuffie", "Cait Sith", "Vincent", "Cid"];
    internal static readonly string[] AppearanceNames = ["Squall", "Zell", "Irvine", "Quistis", "Rinoa", "Selphie", "Seifer", "Edea", "Laguna", "Kiros", "Ward"];

    internal static int IdentifyStoryCharacter(PcFieldModelDescriptor descriptor)
    {
        string hrc = Path.GetFileNameWithoutExtension(descriptor.Hrc).ToLowerInvariant();
        int known = hrc switch
        {
            "aaaa" or "clgd" => 0,
            "acgd" => 1,
            "aagb" => 2,
            "auff" => 3,
            "adda" => 4,
            "abjb" => 5,
            "aebc" => 6,
            "aehd" => 7,
            "abda" => 8,
            _ => -1
        };
        if (known >= 0)
        {
            return known;
        }
        int marker = descriptor.Name.IndexOf("main_", StringComparison.OrdinalIgnoreCase);
        return marker < 0 ? -1 : IdentifyStoryCharacter(descriptor.Name[marker..]);
    }

    internal static int IdentifyStoryCharacter(string name)
    {
        string value = Path.GetFileNameWithoutExtension(name).ToLowerInvariant();
        string[][] names = [["cloud", "cloudup"], ["barret", "barre", "ballet"], ["tifa"], ["aerith", "aeris", "earith", "earis"], ["red13", "redxiii", "red"], ["yuffie", "yufi", "yuffi"], ["caitsith", "cait", "ketto", "ketcy"], ["vincent", "vinc"], ["cid"]];
        for (int character = 0; character < names.Length; character++)
        {
            if (names[character].Any(value.Contains))
            {
                return character;
            }
        }
        return -1;
    }

    internal static int IdentifyCoverageStoryCharacter(string fieldName, int modelIndex, PcFieldModelDescriptor descriptor, ReadOnlySpan<byte> scripts)
    {
        // NG-142: These original objects have no party identity despite the descriptor names.
        string? nativeScriptHash = (fieldName.ToLowerInvariant(), modelIndex, descriptor.Name.ToLowerInvariant(), descriptor.Hrc.ToLowerInvariant()) switch
        {
            ("blackbgb", 2, "blackbgbfieldbg_bcloud.char", "brib.hrc") => "A875757EF40553F34E54F1121E6DAF540540DE75BB9E15C7054B3D049C00E5EB",
            ("mkt_ia", 10, "mkt_iaweapon_tifa_w.char", "doga.hrc") => "D8EB23279AEC97B7FAE26D60ECC6E70085EA3ADA85D82DD3518E1DB96674D71C",
            ("junbin4", 9, "junbin4junon_r_ketcy.char", "fbge.hrc") => "6C07BB176302114DB511F8078CF20E98F688C54F32B879647900BF999DB4F517",
            _ => null
        };
        if (nativeScriptHash is not null && Convert.ToHexString(SHA256.HashData(scripts)) == nativeScriptHash)
        {
            return -1;
        }
        string name = descriptor.Name;
        if (name.StartsWith(fieldName, StringComparison.OrdinalIgnoreCase))
        {
            name = name[fieldName.Length..];
        }
        return IdentifyStoryCharacter(name);
    }

    internal CharacterCompatibility GetCompatibility(int story, int appearance)
    {
        if (compatibility.TryGetValue((story, appearance), out CharacterCompatibility? known))
        {
            return known;
        }
        Discover();
        Dictionary<string, CharacterAnimationGap?> coverage = new(StringComparer.OrdinalIgnoreCase);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelLoader loader = new(archive);
        var groups = (storyDescriptors.GetValueOrDefault(story) ?? []).Where(descriptor => descriptor.Animations.Count != 0)
            .GroupBy(descriptor => (Rig: MemberName(descriptor.Hrc, ".hrc"), Neutral: MemberName(descriptor.Animations[0], ".a")));
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] animations = group.SelectMany(descriptor => descriptor.Animations).DistinctBy(animation => MemberName(animation, ".a")).ToArray();
            PcFieldModelDescriptor selected = group.First();
            string neutral = selected.Animations[0];
            foreach (string animation in animations)
            {
                coverage.TryAdd(Identity(animation), null);
            }
            try
            {
                Ff7FieldModelResources original = loader.Load(selected with { Animations = [neutral] });
                Ff7ModelAppearance profile = Ff7ModelAppearance.CreateFieldCharacter(assets, appearance, selected, original);
                Ff7FieldModelResources? all;
                try
                {
                    all = loader.Load(selected with { Animations = animations });
                }
                catch (Exception exception) when (CoverageError(exception))
                {
                    // Attribute an unreadable member to its own clip.
                    all = null;
                }
                foreach (string animation in animations)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string identity = Identity(animation);
                    if (coverage[identity] is not null)
                    {
                        continue;
                    }
                    try
                    {
                        string member = MemberName(animation, ".a");
                        Ff7FieldModelResources clipOwner = all ?? loader.Load(selected with { Animations = [animation] });
                        profile.ValidateNativeClip(clipOwner, clipOwner.Animations[member], member);
                    }
                    catch (Ff7AppearanceMappingException exception)
                    {
                        coverage[identity] = new(identity, exception.Message) { MappingOnly = true };
                    }
                    catch (Exception exception) when (CoverageError(exception))
                    {
                        coverage[identity] = new(identity, exception.Message);
                    }
                }
            }
            catch (Exception exception) when (CoverageError(exception))
            {
                foreach (string animation in animations)
                {
                    string identity = Identity(animation);
                    coverage[identity] ??= new(identity, exception.Message);
                }
            }

            string Identity(string animation) => group.Key.Rig + "/" + MemberName(animation, ".a");
        }
        List<CharacterAnimationGap> missing = coverage.Values.OfType<CharacterAnimationGap>().ToList();
        int total = coverage.Count;
        int supported = total - missing.Count;
        if (total == 0)
        {
            missing.Add(new(StoryNames[story], "No named native field descriptor was discovered; coverage is unknown, represented as 0%.") { UndiscoveredStoryCharacter = story });
        }
        CharacterCompatibility result = new(supported, total, missing.AsReadOnly()) { ExcludedSources = excludedSources.AsReadOnly() };
        compatibility.Add((story, appearance), result);
        return result;
    }

    private static string MemberName(string resource, string extension) => Path.ChangeExtension(Path.GetFileName(resource), extension).ToLowerInvariant();

    private static bool CoverageError(Exception exception) => exception is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or ArgumentException;

    private void Discover()
    {
        if (discovered)
        {
            return;
        }
        Dictionary<int, List<PcFieldModelDescriptor>> descriptors = [];
        using LgpArchive fields = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.FieldArchive).Path);
        HashSet<string> mapNames = PcFieldMapList.Read(fields.ReadEntry(fields.Find("maplist").Single())).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (LgpEntry entry in fields.Entries.Where(entry => mapNames.Contains(entry.FullPath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                PcFieldFile field = PcFieldFile.ReadCompressed(fields.ReadEntry(entry));
                PcFieldModels models = PcFieldModels.Read(field.GetSection(PcFieldSectionKind.Models).Span);
                ReadOnlySpan<byte> scripts = field.GetSection(PcFieldSectionKind.ScriptAndText).Span;
                string fieldName = Path.GetFileNameWithoutExtension(entry.FullPath);
                for (int modelIndex = 0; modelIndex < models.Models.Count; modelIndex++)
                {
                    PcFieldModelDescriptor descriptor = models.Models[modelIndex];
                    int story = IdentifyCoverageStoryCharacter(fieldName, modelIndex, descriptor, scripts);
                    if (story >= 0)
                    {
                        if (!descriptors.TryGetValue(story, out List<PcFieldModelDescriptor>? list))
                        {
                            descriptors.Add(story, list = []);
                        }
                        list.Add(descriptor);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException)
            {
                excludedSources.Add(new(entry.FullPath, exception.Message));
            }
        }
        foreach (var pair in descriptors)
        {
            storyDescriptors.Add(pair.Key, pair.Value.AsReadOnly());
        }
        discovered = true;
    }
}
