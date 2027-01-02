using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial record FieldResources(int Id, string Name, byte[] Script, string? BackgroundId, FieldBackground? Background, FieldWalkmesh? Walkmesh, IReadOnlyDictionary<int, string> Messages)
{
    public FieldAnimationBank? Motions { get; init; }
    public VibrationClip? Vibration { get; init; }
    public string[][] TextTables { get; } = FieldMessages.ReadTables(Messages);
    private readonly Dictionary<int, DialogPage[]> pages = [];

    public int PageCount(int id) => Pages(id).Length;

    public DialogPage Page(int id, int index)
    {
        DialogPage[] entries = Pages(id);
        if ((uint)index >= entries.Length)
        {
            throw new InvalidDataException($"Invalid page {index} for message {id} on map {Id}.");
        }
        return entries[index];
    }

    private DialogPage[] Pages(int id)
    {
        if (!pages.TryGetValue(id, out DialogPage[]? value))
        {
            if (!Messages.TryGetValue(id, out string? text))
            {
                throw new InvalidDataException($"Missing field message {id} on map {Id}.");
            }
            pages.Add(id, value = DialogPage.Parse(text));
        }
        return value;
    }
}

public sealed record BattleResources(int Id, byte[] Script, BattleScene Scene, IReadOnlyDictionary<int, string> Messages)
{
    public required Ff9Resources Assets { get; init; }
    public BattleAttachment? Attachment { get; init; }
    public IReadOnlyDictionary<int, BattleSequenceSignal> SequenceSignals { get; init; } = new Dictionary<int, BattleSequenceSignal>();
}

/// <summary>Resolves game identifiers against one installation. Only archive indices and requested assets are read.</summary>
public sealed partial class Ff9Resources : IDisposable
{
    private readonly Ff9Content? content;
    private readonly string streaming;
    private readonly string data;
    private readonly Dictionary<string, UnityArchive> archives = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, UnityArchive> fieldArchives = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, UnityObject>? animations;
    private Dictionary<int, string>? battleScenes;
    private int nextFieldBundle = 1;
    private bool disposed;

    public Ff9Resources(string root, string language = "US", Ff9Content? content = null)
    {
        this.content = content;
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        string installation = Path.GetFullPath(root);
        RootDirectory = installation;
        streaming = Path.Combine(installation, "StreamingAssets");
        data = Path.Combine(installation, "x64", "FF9_Data");
        if (!Directory.Exists(data))
        {
            data = Path.Combine(installation, "x86", "FF9_Data");
        }

        Language = language.ToUpperInvariant();
        if (!SupportsLanguage(Language))
        {
            throw new ArgumentException($"Unsupported event language {language}.", nameof(language));
        }

        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        Catalog = InstalledCatalog.Read(assembly, Language);
        assembly.Position = 0;
        Party = PartyCatalog.Read(assembly);
        content?.Party.Apply(Party);
    }

    public string Language { get; }
    public string RootDirectory { get; }
    public static bool SupportsLanguage(string language) => language is "US" or "UK" or "JP" or "FR" or "GR" or "IT" or "ES";
    public InstalledCatalog Catalog { get; }
    public PartyCatalog Party { get; }

    public FieldResources LoadField(int id)
    {
        if (!Catalog.Backgrounds.TryGetValue(id, out string? background) || !Catalog.Locations.TryGetValue(id, out int location))
        {
            throw new InvalidDataException($"No field resources for map {id}.");
        }

        byte[] script = ReadEvent("field", id);
        FieldBackground? scene = null;
        FieldWalkmesh? mesh = null;
        if (background == "invalidFieldMapID")
        {
            background = null;
        }
        else
        {
            UnityArchive source = FieldArchive(background);
            string prefix = $"assets/resources/fieldmaps/{background}/{background}";
            scene = ReadFieldBackground(background);
            if (source.Assets.TryGetValue($"{prefix}.bgi.bytes", out UnityObject? geometry))
            {
                mesh = FieldWalkmesh.Parse(source.ReadTextAsset(geometry));
            }
        }

        string path = $"embeddedasset/text/{Language}/field/{location}.mes";
        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        IReadOnlyDictionary<int, string> messages = content?.Read(path) is { } replacement
            ? FieldMessages.Parse(replacement)
            : embedded.Assets.TryGetValue(path, out UnityObject? asset)
            ? FieldMessages.Parse(embedded.ReadTextAsset(asset))
            : new Dictionary<int, string>();
        return new FieldResources(id, Catalog.Events[id], script, background, scene, mesh, messages)
        {
            Visuals = background == null ? null : FieldVisuals,
            Vibration = ReadVibration(id),
            Motions = new FieldAnimationBank(this, ReadFieldAnimations(id))
        };
    }

    public BattleResources LoadBattle(int id)
    {
        string name = BattleName(id);
        byte[] script = ReadEvent("battle", name);
        string prefix = $"assets/resources/battlemap/battlescene/{name}";
        BattleScene scene = BattleScene.Read(ReadBytes(Bundle(2), $"{prefix}/dbfile0000.raw16.bytes"));
        byte[] text = ReadBytes(Archive(Path.Combine(data, "resources.assets")), $"embeddedasset/text/{Language}/battle/{id}.mes");
        Dictionary<int, BattleSequenceSignal> signals = [];
        for (int i = 0; i < scene.Attacks.Count; i++)
        {
            if (scene.Attacks[i].VisualId != BattleSequenceSignal.MoonlightSlash)
            {
                continue;
            }

            ReadOnlySpan<byte> sequences = BattleSequence(id).Span;
            int effect = BattleSequenceSignal.ReadInitialEffect(sequences, i);
            if (effect != scene.Attacks[i].VisualId)
            {
                throw new InvalidDataException($"Battle {id} has inconsistent effect references for sequence {i}.");
            }

            byte[] program = ReadBytes(Archive(Path.Combine(data, "resources.assets")), $"specialeffects/ef{effect:D3}");
            signals.Add(i, BattleSequenceSignal.Read(effect, program));
        }

        BattleAttachment? attachment = Catalog.BattleModels.Attachments.TryGetValue(name, out BattleAttachment mount) ? mount : null;
        return new BattleResources(id, script, scene, FieldMessages.Parse(text)) { Assets = this, SequenceSignals = signals, Attachment = attachment };
    }

    public IEnumerable<int> BattleIds => BattleIndex().Keys;

    private string BattleName(int id)
    {
        return BattleIndex().TryGetValue(id, out string? name) ? name : throw new InvalidDataException($"Unknown battle scene {id}.");
    }

    // The formation number is stored in the sequence filename, independent of the event database key.
    private Dictionary<int, string> BattleIndex()
    {
        const string prefix = "assets/resources/battlemap/battlescene/";
        const string suffix = ".raw17.bytes";
        if (battleScenes == null)
        {
            Dictionary<int, string> scenes = [];
            foreach (string path in Bundle(2).Assets.Keys)
            {
                if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                int slash = path.LastIndexOf('/');
                if (slash < prefix.Length || !int.TryParse(path.AsSpan()[(slash + 1)..^suffix.Length], out int number) || !scenes.TryAdd(number, path[prefix.Length..slash]))
                {
                    throw new InvalidDataException($"Invalid or duplicate battle sequence {path}.");
                }
            }
            battleScenes = scenes;
        }
        return battleScenes;
    }

    public VibrationClip? ReadVibration(int id)
    {
        UnityArchive archive = Bundle(7);
        string path = $"assets/resources/commonasset/vibrationdata/{Catalog.Events[id]}.bytes";
        return archive.Assets.TryGetValue(path, out UnityObject? asset) ? VibrationClip.Read(archive.ReadTextAsset(asset)) : null;
    }

    public byte[] ReadEvent(string category, int id)
    {
        if (category.Equals("battle", StringComparison.OrdinalIgnoreCase))
        {
            return ReadEvent("battle", BattleName(id));
        }
        if (!Catalog.Events.TryGetValue(id, out string? name))
        {
            throw new InvalidDataException($"Unknown {category} event {id}.");
        }
        return ReadEvent(category, name);
    }

    private byte[] ReadEvent(string category, string name)
    {
        return ReadBytes(Bundle(7), $"assets/resources/commonasset/eventengine/eventbinary/{category}/{Language}/{name}.eb.bytes");
    }

    public int FieldTileSize(string background) => content?.TileSize(Path.GetFileName(FieldArchive(background).SourcePath)) ?? 32;

    public UnityTexture2D ReadAtlas(string background)
    {
        UnityArchive source = FieldArchive(background);
        string path = $"assets/resources/fieldmaps/{background}/atlas.png";
        return source.ReadTexture2D(Find(source, path));
    }

    public UnityModel ReadModel(int id)
    {
        UnityArchive source = Bundle(4);
        characterModels ??= IndexModels(source);
        if (characterModels.TryGetValue(id, out UnityObject? asset))
        {
            return UnityModel.Read(source, asset);
        }
        throw new FileNotFoundException($"Missing model {id}.");
    }

    public FieldAnimationManifest ReadFieldAnimations(int id)
    {
        string path = $"assets/resources/commonasset/eventengine/eventanimation/{Catalog.Events[id]}.txt.bytes";
        return FieldAnimationManifest.Parse(ReadBytes(Bundle(7), path));
    }

    private Dictionary<string, UnityObject> AnimationIndex()
    {
        if (animations == null)
        {
            UnityArchive source = Bundle(5);
            Dictionary<string, UnityObject> index = new(StringComparer.OrdinalIgnoreCase);
            foreach ((string path, UnityObject asset) in source.Assets)
            {
                if (asset.ClassId == 74 && int.TryParse(Path.GetFileNameWithoutExtension(path), out int key) && Catalog.Animations.TryGetValue(key, out string? name))
                {
                    index.TryAdd(name, asset);
                }
            }
            animations = index;
        }

        return animations;
    }

    public bool HasAnimation(int id) => AnimationIndex().ContainsKey(AnimationName(id));

    internal UnityObject AnimationAsset(string clip)
    {
        return AnimationIndex().TryGetValue(clip, out UnityObject? entry) ? entry : throw new FileNotFoundException($"Missing animation {clip}.");
    }

    internal string AnimationName(int id)
    {
        return Catalog.Animations.TryGetValue(id, out string? clip) ? clip : throw new FileNotFoundException($"Missing animation {id}.");
    }

    public UnityAnimationClip ReadAnimation(int id)
    {
        return UnityAnimationClip.Read(Bundle(5), AnimationAsset(AnimationName(id)));
    }

    public string MoviePath(int id)
    {
        string name = "ma/" + MovieName(id) + ".bytes";
        return content?.StreamPath(name) ?? Path.Combine(streaming, name);
    }

    private string MovieName(int id)
    {
        if (!Catalog.Movies.TryGetValue(id, out string? name) || name.Length == 0 || !name.All(char.IsAsciiLetterOrDigit))
        {
            throw new NotSupportedException($"No installed movie mapping for disc {id >> 8}, movie {id & 255}.");
        }
        return name;
    }

    private UnityArchive FieldArchive(string name)
    {
        const string suffix = ".bgs.bytes";
        while (!fieldArchives.ContainsKey(name) && nextFieldBundle <= 9)
        {
            UnityArchive archive = Bundle(10 + nextFieldBundle);
            nextFieldBundle++;
            foreach (string key in archive.Assets.Keys)
            {
                if (key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    fieldArchives.Add(key[(key.LastIndexOf('/') + 1)..^suffix.Length], archive);
                }
            }
        }
        return fieldArchives.TryGetValue(name, out UnityArchive? found) ? found : throw new FileNotFoundException($"Missing field background {name}.");
    }

    private static UnityObject Find(UnityArchive source, string key)
    {
        return source.Assets.TryGetValue(key, out UnityObject? asset) ? asset : throw new FileNotFoundException($"Missing Unity asset {key}.");
    }

    private byte[] ReadBytes(UnityArchive source, string key)
    {
        return content?.Read(key) ?? source.ReadTextAsset(Find(source, key));
    }

    internal UnityArchive Bundle(int id)
    {
        string name = $"p0data{id}.bin";
        return Archive(content?.StreamPath(name) ?? Path.Combine(streaming, name));
    }

    private UnityArchive Archive(string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!archives.TryGetValue(path, out UnityArchive? archive))
        {
            archive = UnityArchive.Open(path);
            content?.Bind(archive);
            archives.Add(path, archive);
        }
        return archive;
    }

    public void Dispose()
    {
        uiFiles?.Dispose();
        atlases.Clear();
        foreach (UnityArchive archive in archives.Values)
        {
            archive.Dispose();
        }
        archives.Clear();
        fieldArchives.Clear();
        content?.Dispose();
        disposed = true;
    }
}
