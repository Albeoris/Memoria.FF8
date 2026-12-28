using System.Runtime.InteropServices;
using System.Text;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF9.Resources;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Mods;

public sealed partial class ModPreviewDocument
{
    private ModPreviewMediaSources ResolveFf9Movie(ModFile file, ModPreviewResourcesProfile profile)
    {
        string name = Path.GetFileName(file.RelativePath);
        string original = Path.Combine(profile.GameDirectory, "StreamingAssets", "ma", file.RelativePath[Ff9ModMount.MovieRoot.Length..]);
        ModPreviewMediaInput? audio = null;
        ModPreviewMediaInput? replacement = null;
        if (Directory.Exists(Path.Combine(profile.GameDirectory, "x64", "FF9_Data")) || Directory.Exists(Path.Combine(profile.GameDirectory, "x86", "FF9_Data")))
        {
            using Ff9Resources resources = new(profile.GameDirectory, profile.Ff9ResourceLanguage ?? "US");
            string movie = Path.GetFileNameWithoutExtension(name);
            if (resources.MovieAudio(movie) is { } track)
            {
                audio = new(movie + ".ogg", null) { Segment = new(track.Path, track.Offset, track.Format.EncodedLength) };
            }
            string sound = Ff9ModMount.SoundRoot + resources.Catalog.MovieSounds.Resolve(movie);
            if ((files.GetValueOrDefault(sound + ".ogg") ?? files.GetValueOrDefault(sound + ".akb.bytes")) is { } overrideFile)
            {
                replacement = Ff9AudioInput(overrideFile);
            }
        }
        ModPreviewMediaInput? before = File.Exists(original) ? new(name, original) { ExternalAudio = audio } : null;
        // Theora movies are regular Ogg streams. Copy only the selected compressed member when the player needs a seekable input.
        ModPreviewMediaInput after = new(name, file.AbsolutePath) { Segment = file.ResolveFileSegment(), CopyTo = file.CopyTo, ExternalAudio = replacement ?? audio };
        return new(null, before, after, true);
    }

    private static string Describe(PartyCatalog catalog, PartyChanges changes)
    {
        StringBuilder text = new();
        void Add<T>(string label, IEnumerable<int> keys, T[] records)
        {
            foreach (int id in keys.Distinct().Order())
            {
                if ((uint)id < records.Length)
                {
                    text.Append(label).Append(" [").Append(id).Append("] ").AppendLine(System.Text.Json.JsonSerializer.Serialize(records[id]));
                }
            }
        }
        Add("Item", changes.Items.Keys.Concat(changes.Icons.Keys), catalog.Items);
        Add("Experience", changes.Growth.Keys, catalog.Experience);
        Add("Growth", changes.Growth.Keys, catalog.Levels);
        Add("Support", changes.SupportCosts.Keys, catalog.Support);
        Add("Base stats", changes.BaseStats.Keys, catalog.BaseStats);
        Add("Action", changes.Abilities.Keys, catalog.Abilities);
        Add("Added status", changes.AddedStatuses.Keys, catalog.AddedStatuses);
        Add("Shop inventory", changes.ShopItems.Keys, catalog.Shops);
        Add("Synthesis", changes.Recipes.Keys, catalog.Recipes);
        Add("Armor", changes.Armor.Keys, catalog.Armor);
        Add("Weapon", changes.Weapons.Keys, catalog.Weapons);
        Add("Abilities", changes.Learnable.Keys, catalog.Learnable);
        return text.ToString();
    }

    private ModPreviewComparison CompareFf9(ModFile file, ModPreviewResourcesProfile profile, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = file.RelativePath;
        string root = profile.GameDirectory;
        if (path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && Directory.Exists(Path.Combine(root, "StreamingAssets")))
        {
            using Ff9Content overlay = new();
            if (Ff9DataAdapter.Apply(overlay.Party, file))
            {
                using Ff9Resources original = new(root);
                using Ff9Resources modified = new(root, content: overlay);
                return new(new(Describe(original.Party, overlay.Party)), new(Describe(modified.Party, overlay.Party)));
            }
        }
        string address = path[(path.IndexOf('/') + 1)..];
        if (path.Contains(Ff9ModMount.AtlasRoot, StringComparison.OrdinalIgnoreCase) || path.Contains(Ff9ModMount.SpriteRoot, StringComparison.OrdinalIgnoreCase))
        {
            if (path.EndsWith(".tpsheet", StringComparison.OrdinalIgnoreCase))
            {
                string picture = path[..^8];
                if (!files.TryGetValue(picture, out ModFile? linked) && !files.TryGetValue(picture + ".png", out linked))
                {
                    throw new InvalidDataException($"Missing texture for {path}.");
                }
                file = linked;
                path = file.RelativePath;
            }
            using Ff9Resources resources = new(root);
            string name = Path.GetFileNameWithoutExtension(path);
            if (!Ff9Resources.IsUiAtlasName(name))
            {
                return new(new(name), ImageSide(Ff9AtlasAdapter.Texture(file)));
            }
            UnityUiAtlas basis = resources.ReadUiAtlas(name);
            ModFile? descriptor = files.GetValueOrDefault(path + ".tpsheet") ?? files.GetValueOrDefault(Path.ChangeExtension(path, ".tpsheet"));
            return CompareFf9Atlas(basis, file, descriptor, token);
        }
        if (path.StartsWith(Ff9ModMount.StreamRoot, StringComparison.OrdinalIgnoreCase) && (address.StartsWith("ma/", StringComparison.OrdinalIgnoreCase) || address.StartsWith("p0data", StringComparison.OrdinalIgnoreCase)))
        {
            string original = Path.Combine(root, "StreamingAssets", address);
            if (address.StartsWith("p0data", StringComparison.OrdinalIgnoreCase) && file.AbsolutePath != null)
            {
                using UnityArchive after = UnityArchive.Open(file.AbsolutePath);
                using UnityArchive? before = File.Exists(original) ? UnityArchive.Open(original) : null;
                string? sample = after.Assets.Keys.FirstOrDefault(name => name.EndsWith("/atlas.png", StringComparison.OrdinalIgnoreCase) && before?.Assets.ContainsKey(name) == true);
                if (sample != null)
                {
                    return new(ImageSide(before!.ReadTexture2D(before.Assets[sample])), ImageSide(after.ReadTexture2D(after.Assets[sample])));
                }
                return new(new($"{before?.Assets.Count ?? 0:N0} assets"), new($"{after.Assets.Count:N0} assets"));
            }
            return new(Summary(original), ReplacementSummary());
        }
        bool embedded = address.StartsWith("embeddedasset/", StringComparison.OrdinalIgnoreCase);
        string ext = Path.GetExtension(address).ToLowerInvariant();
        if (embedded || address.StartsWith("assets/resources/", StringComparison.OrdinalIgnoreCase))
        {
            string data = Directory.Exists(Path.Combine(root, "x64", "FF9_Data")) ? "x64" : "x86";
            IEnumerable<string> sources = embedded ? [Path.Combine(root, data, "FF9_Data", "resources.assets")]
                : Directory.EnumerateFiles(Path.Combine(root, "StreamingAssets"), "p0data*.bin").Order(StringComparer.OrdinalIgnoreCase);
            foreach (string source in sources)
            {
                token.ThrowIfCancellationRequested();
                using UnityArchive archive = UnityArchive.Open(source);
                if (!archive.Assets.TryGetValue(address, out UnityObject? obj))
                {
                    continue;
                }
                if (obj.ClassId == UnityObject.Texture2D)
                {
                    return new(ImageSide(archive.ReadTexture2D(obj)), ImageSide(Ff9AtlasAdapter.Texture(file)));
                }
                if (obj.ClassId == UnityObject.TextAsset)
                {
                    return new(Data(archive.ReadTextAsset(obj)), Data(file.ReadBytes()));
                }
            }
        }
        return new(new("No matching installed file"), ext == ".png" ? ImageSide(Ff9AtlasAdapter.Texture(file)) : ext is ".csv" or ".ini" or ".txt" or ".mes" ? Data(file.ReadBytes()) : ReplacementSummary());

        ModPreviewSide Data(byte[] bytes)
        {
            return ext is ".csv" or ".ini" or ".txt" or ".mes" ? new(Encoding.UTF8.GetString(bytes)) : new($"{bytes.Length:N0} bytes · {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))[..16]}");
        }

        static ModPreviewSide Summary(string path)
        {
            return File.Exists(path) ? new($"{Path.GetFileName(path)} · {new FileInfo(path).Length:N0} bytes") : new("No matching installed file");
        }

        ModPreviewSide ReplacementSummary()
        {
            if (file.AbsolutePath is { } physical)
            {
                return Summary(physical);
            }
            string name = Path.GetFileName(file.RelativePath);
            long? length = file.ContentStamp?.Length ?? file.ResolveFileSegment()?.Length;
            return new(length.HasValue ? $"{name} · {length:N0} bytes" : name);
        }
    }

    internal static ModPreviewComparison CompareFf9Atlas(UnityUiAtlas basis, ModFile picture, ModFile? descriptor, CancellationToken token)
    {
        var layer = Ff9AtlasAdapter.Read(picture, descriptor);
        ModPreviewSide after = ImageSide(layer.Texture);
        if (!layer.Append)
        {
            return new(ImageSide(basis.Texture), after);
        }

        // Appended sheets can move and resize individual sprites. Repack the originals
        // into the same rectangles, leaving additions and unused space transparent.
        PixelImage before = new(layer.Texture.Width, layer.Texture.Height);
        PixelImage? original = null;
        foreach ((string name, UnityUiSprite target) in layer.Sprites)
        {
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(target.Texture, layer.Texture) || !basis.Sprites.TryGetValue(name, out UnityUiSprite? source))
            {
                continue;
            }
            original ??= DecodeFf9Texture(basis.Texture);
            for (int y = 0; y < target.Height; y++)
            {
                int sourceY = source.Y + (2 * y + 1) * source.Height / (2 * target.Height);
                for (int x = 0; x < target.Width; x++)
                {
                    int sourceX = source.X + (2 * x + 1) * source.Width / (2 * target.Width);
                    before[target.X + x, target.Y + y] = original[sourceX, sourceY];
                }
            }
        }
        return new(new($"{basis.Texture.Name} · {before.Width} × {before.Height}", before), after);
    }

    private static ModPreviewSide ImageSide(UnityTexture2D texture)
    {
        return new($"{texture.Name} · {texture.Width} × {texture.Height}", DecodeFf9Texture(texture));
    }

    private static PixelImage DecodeFf9Texture(UnityTexture2D texture)
    {
        PixelImage image = new(texture.Width, texture.Height);
        texture.DecodeRgba32(MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        return image;
    }
}
