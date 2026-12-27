using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

/// <summary>One resolved generation of data resources. Names use the provider's virtual asset addresses.</summary>
public sealed class Ff9Content : IDisposable
{
    public PartyChanges Party { get; } = new();
    public Ff9VoiceSettings Voice { get; set; } = new();
    public IFf9VoiceCatalog? VoiceCatalog { get; set; }
    public List<BattleVoiceRule> BattleVoices { get; } = [];
    public bool HasReplacements => streams.Count + data.Count + images.Count + sprites.Count + interfaces.Count + sounds.Count + voices.Count != 0;
    internal bool HasVoices => voices.Count != 0;
    private IDisposable? owner;
    private readonly Dictionary<string, string> streams = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<byte[]>> data = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<UnityTexture2D>> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<UnityTexture2D>> sprites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<UnityUiAtlas, UnityUiAtlas>> interfaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Func<Ff9AudioSource>> sounds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Ff9VoiceKey, Func<Ff9AudioSource>> voices = [];
    private readonly Dictionary<string, int> tileSizes = new(StringComparer.OrdinalIgnoreCase);

    public Ff9Content(IDisposable? owner = null)
    {
        this.owner = owner;
    }

    public void SetStream(string address, string path, int? fieldTileSize = null)
    {
        if (fieldTileSize is < 1 or > 1024)
        {
            throw new InvalidDataException("Invalid field atlas tile size.");
        }
        streams[address] = path;
        tileSizes[address] = fieldTileSize ?? 32;
    }

    public void SetData(string address, Func<byte[]> read) => data[address] = read;
    public void SetTexture(string address, Func<UnityTexture2D> read) => images[address] = read;
    public void SetSound(string address, Func<Ff9AudioSource> read) => sounds[address] = read;
    public void SetVoice(Ff9VoiceKey key, Func<Ff9AudioSource> read) => voices[key] = read;

    public void SetSprite(string name, Func<UnityTexture2D> read) => sprites[name] = read;
    internal UnityTexture2D? Sprite(string name) => sprites.GetValueOrDefault(name)?.Invoke();

    internal Ff9AudioSource? ReadVoice(Ff9VoiceKey key) => voices.GetValueOrDefault(key)?.Invoke();

    public void ApplyAtlas(string name, Func<UnityUiAtlas, UnityUiAtlas> replace)
    {
        interfaces[name] = interfaces.TryGetValue(name, out var previous) ? atlas => replace(previous(atlas)) : replace;
    }

    internal string? StreamPath(string name) => streams.GetValueOrDefault(name);
    internal int TileSize(string bundle) => tileSizes.GetValueOrDefault(bundle, 32);
    internal Ff9AudioSource? Sound(string name) => sounds.GetValueOrDefault(name)?.Invoke();
    internal byte[]? Read(string key) => data.GetValueOrDefault(key)?.Invoke();
    internal UnityUiAtlas Atlas(string name, UnityUiAtlas basis) => interfaces.TryGetValue(name, out var apply) ? apply(basis) : basis;

    internal void Bind(UnityArchive archive)
    {
        if (images.Count == 0 && data.Count == 0)
        {
            return;
        }
        foreach ((string address, UnityObject asset) in archive.Entries)
        {
            if (asset.ClassId == UnityObject.Texture2D && images.TryGetValue(address, out var image))
            {
                archive.ReplaceTexture(asset, image);
            }
            else if (asset.ClassId == UnityObject.TextAsset && data.TryGetValue(address, out var bytes))
            {
                archive.ReplaceTextAsset(asset, bytes);
            }
        }
    }

    public void Dispose()
    {
        Interlocked.Exchange(ref owner, null)?.Dispose();
    }
}
