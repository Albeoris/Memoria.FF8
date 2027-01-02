using System.Globalization;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7Installation
{
    public static bool IsFieldTexture(string path) => ParseTarget(path, null)?.Image?.Field is not null;

    public static bool IsAnimatedFieldTexture(string path) => ParseTarget(path, null)?.Image?.Field?.Frame is not null;

    /// <summary>Decodes a field page from the compressed archive member returned by OpenOriginal.</summary>
    public static PcTextureImage? ReadOriginalFieldTexture(string path, ReadOnlySpan<byte> original)
    {
        if (ParseTarget(path, null)?.Image?.Field is not { } address)
        {
            throw new ArgumentException("Expected an FFVII field texture path.", nameof(path));
        }
        PcFieldFile file = PcFieldFile.ReadCompressed(original);
        PcFieldBackground background = PcFieldBackground.Read(file.GetSection(PcFieldSectionKind.Background).Span);
        PcFieldTexturePage? page = background.Textures.SingleOrDefault(texture => texture.Id == address.Page);
        if (page is null)
        {
            return null;
        }
        PcFieldPalettes palettes = PcFieldPalettes.Read(file.GetSection(PcFieldSectionKind.Palettes).Span);
        ushort[][] rows = palettes.CreateCachedBackgroundRows(background);
        if (page.Depth != 2 && address.Palette >= rows.Length)
        {
            return null;
        }
        const int size = PcFieldTexturePixels.Size;
        uint[] pixels = new uint[size * size];
        PcFieldTexturePixels.Decode(page, page.Depth == 2 ? null : rows[address.Palette], pixels);
        return new(size, size, pixels);
    }

    public static bool IsMisplacedFieldTexture(string path)
    {
        string[] parts = path.Replace('\\', '/').ToLowerInvariant().Split('/');
        if (parts is not ["field", var directory, var name] || !ValidFieldName(directory) || Path.GetExtension(name) is not (".png" or ".dds") || name.StartsWith(directory + "_", StringComparison.Ordinal))
        {
            return false;
        }
        for (int i = 1; i < name.Length && i <= 20; i++)
        {
            if (name[i] == '_' && ParseExternalFieldTexture("field/" + name[..i], name, null) is not null)
            {
                return true;
            }
        }
        return false;
    }

    private static bool ValidFieldName(string field) => field.Length is > 0 and <= 20 && field.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static ReplacementTarget? ParseExternalFieldTexture(string directory, string name, string? language)
    {
        string field = directory["field/".Length..];
        if (!ValidFieldName(field) || !name.StartsWith(field + "_", StringComparison.Ordinal))
        {
            return null;
        }
        ReadOnlySpan<char> suffix = Path.GetFileNameWithoutExtension(name.AsSpan())[(field.Length + 1)..];
        // Pages 29 and above reuse the original page names for extra blend passes.
        if (suffix.Length < 5 || suffix[2] != '_' || !int.TryParse(suffix[..2], NumberStyles.None, CultureInfo.InvariantCulture, out int page) || page >= 29 || !int.TryParse(suffix[3..5], NumberStyles.None, CultureInfo.InvariantCulture, out int palette))
        {
            return null;
        }
        ulong? frame = null;
        if (suffix.Length > 5)
        {
            if (suffix[5] != '_' || suffix.Length is < 7 or > 22 || !ulong.TryParse(suffix[6..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong value))
            {
                return null;
            }
            frame = value;
        }
        string file = ArchivesByRole[Ff7ResourceRole.FieldArchive].File(language ?? "en");
        return new(file, field, Image: new("flevel", field, palette, new PcFieldTextureKey(page, palette, frame)));
    }

    private sealed partial class Replacements
    {
        private readonly Dictionary<string, Dictionary<PcFieldTextureKey, Func<PcTextureImage>>> fieldTextures = new(StringComparer.OrdinalIgnoreCase);

        private void AddFieldTexture(string name, PcFieldTextureKey key, Func<PcTextureImage> decode)
        {
            if (!fieldTextures.TryGetValue(name, out Dictionary<PcFieldTextureKey, Func<PcTextureImage>>? pages))
            {
                pages = [];
                fieldTextures.Add(name, pages);
            }
            pages[key] = decode;
        }

        private IReadOnlyDictionary<string, PcFieldTextureSet>? BuildFieldTextures()
        {
            if (fieldTextures.Count == 0)
            {
                return null;
            }
            Dictionary<string, PcFieldTextureSet> result = fieldTextures.ToDictionary(pair => pair.Key, pair => new PcFieldTextureSet(pair.Value), StringComparer.OrdinalIgnoreCase);
            fieldTextures.Clear();
            return result;
        }
    }
}
