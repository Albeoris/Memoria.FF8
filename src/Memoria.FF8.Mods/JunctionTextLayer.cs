using System.Buffers.Binary;
using Albeoris.Games.FF8.TextEncoding;
using Memoria.FF8.Assets;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

/// <summary>FFNx paired MSD tables address text within the selected data without replacing its gameplay records.</summary>
public static partial class JunctionTextLayer
{
    public static string? TextPath(ModFile file)
    {
        if (file.Format != ModFormat.Junction)
        {
            return null;
        }
        string path = file.RelativePath.Replace('\\', '/').ToLowerInvariant();
        if (path.StartsWith("direct/", StringComparison.Ordinal))
        {
            path = path[7..];
        }
        return path.StartsWith("text/", StringComparison.Ordinal) ? path[5..] : null;
    }

    public static (byte[] Original, byte[] Translation)[] ReadPairs(ModFile file)
    {
        byte[] data = file.ReadBytes();
        int header = data.Length >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(data) : 0;
        if (header <= 0 || header > data.Length || header % 8 != 0)
        {
            throw new InvalidDataException("A translation table must contain pairs of MSD offsets.");
        }
        Dictionary<int, byte[]> strings = [];
        byte[] Text(int index)
        {
            int start = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(index * 4));
            if (strings.TryGetValue(start, out byte[]? value))
            {
                return value;
            }
            int end = start >= header && start < data.Length ? Array.IndexOf(data, (byte)0, start) : -1;
            if (end < 0)
            {
                throw new InvalidDataException($"Invalid translation string {index}.");
            }
            value = data[start..end];
            strings.Add(start, value);
            return value;
        }
        var pairs = new (byte[] Original, byte[] Translation)[header / 8];
        for (int i = 0; i < pairs.Length; i++)
        {
            pairs[i] = (Text(i * 2), Text(i * 2 + 1));
        }
        return pairs;
    }

    public static (byte[] Original, byte[] Translation)[] Words(ModCatalogSnapshot catalog)
    {
        ModFile? file = catalog.Files.FirstOrDefault(file => TextPath(file) == "namedic.msd");
        return file is null ? [] : ReadPairs(file);
    }

    public static byte[]? Read(IResourceSource source, Dictionary<ResourceKey, EncodedResource> resources, ResourceKey key)
    {
        ResourceContent? content = resources.TryGetValue(key, out EncodedResource? selected) ? selected.Content : source.Find(key);
        if (content is null)
        {
            return null;
        }
        using Stream stream = content.OpenRead();
        using MemoryStream bytes = new();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    public static string? TextLanguage(ModCatalogSnapshot catalog, ModFile file)
    {
        return catalog.Packages.FirstOrDefault(package => package.Id == file.PackageId)?.JunctionMetadata?.TextLanguage;
    }

    internal static bool RequiresWesternEscapes(ModCatalogSnapshot catalog, ModFile file, IResourceSource source)
    {
        return source.Descriptor.Language is not ("ja" or "jp") && TextLanguage(catalog, file) == "ja";
    }

    public static void Publish(ModFile file, Dictionary<ResourceKey, EncodedResource> resources, ResourceKey key, byte[] bytes, string? language = null)
    {
        resources[key] = new EncodedResource(key, Path.GetExtension(key.Path)[1..], file.Revision, $"{file.PackageId}:{file.RelativePath}", bytes) { TextLanguage = language };
    }

    public static byte[] Translate(byte[] original, (byte[] Original, byte[] Translation)[] pairs, int position, (byte[] Original, byte[] Translation)[] words, bool japanese = false, bool informationLinks = false)
    {
        byte[] expanded = Expand(original, words);
        if ((uint)position < pairs.Length)
        {
            var pair = pairs[position];
            if (original.AsSpan().SequenceEqual(pair.Original) || pair.Original.Length != 0 && Comparable(expanded) == Comparable(Expand(pair.Original, words)))
            {
                return pair.Translation;
            }
        }
        return japanese ? FF8Encoding.EscapeWesternGlyphs(expanded, informationLinks) : expanded;
    }

    private static string Comparable(byte[] text)
    {
        return NativeTextEncoding.Create("en").GetString(text).TrimEnd(' ');
    }

    private static byte[] Expand(byte[] text, (byte[] Original, byte[] Translation)[] words)
    {
        if (words.Length == 0 || !text.Contains((byte)14))
        {
            return text;
        }
        List<byte> result = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            byte code = text[i];
            if (code is >= 3 and <= 15 or >= 25 and <= 31 && i + 1 < text.Length)
            {
                byte parameter = text[++i];
                int index = parameter - 32;
                if (code == 14 && (uint)index < words.Length && words[index].Original.Length != 0)
                {
                    result.AddRange(words[index].Original);
                    continue;
                }
                result.Add(code);
                result.Add(parameter);
                continue;
            }
            result.Add(code);
        }
        return result.ToArray();
    }
}
