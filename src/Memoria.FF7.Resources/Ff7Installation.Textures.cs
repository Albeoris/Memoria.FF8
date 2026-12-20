using System.Globalization;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7Installation
{
    private readonly record struct TextureAddress(string? ArchiveKey, string Name, int Palette, PcFieldTextureKey? Field = null);

    public PcTextureImage? GetExternalImage(string name, int palette = 0)
    {
        return replacements?.GetExternalImage(name, palette);
    }

    public PcTexture BindTexture(PcTexture texture, string name)
    {
        return replacements?.BindTexture(texture, name) ?? texture;
    }

    /// <summary>Reads an installed TEX through the same archive and palette selection used by the game.</summary>
    public PcTexture ReadTexture(string path)
    {
        if (ParseTarget(path, Language) is not { } target)
        {
            throw new NotSupportedException($"Unsupported FFVII texture '{path}'.");
        }
        if (target.Image?.Field is not null)
        {
            throw new NotSupportedException("Field pages require the selected field background and palette.");
        }
        if (target.Member is null)
        {
            if (!target.File.EndsWith(".tex", StringComparison.Ordinal))
            {
                throw new NotSupportedException($"FFVII resource '{path}' is not a TEX file.");
            }
            return BindTexture(PcTexture.Read(File.ReadAllBytes(ResolveDataFile(target.File))), target.File);
        }
        using LgpArchive archive = LgpArchive.Open(ResolveDataFile(target.File), replacements: replacements?.Members.GetValueOrDefault(target.File));
        IReadOnlyList<LgpEntry> matches = archive.Find(target.Member);
        if (matches.Count != 1)
        {
            throw new InvalidDataException($"FFVII texture '{path}' requires one matching archive member.");
        }
        return archive.ReadTexture(matches[0], target.Image?.Name);
    }

    public static bool IsPortraitReplacement(string path) => ParseTarget(path, null)?.ExternalPortrait == true;

    public static int ReplacementPalette(string path) => ParseTarget(path, null)?.Image?.Palette ?? 0;

    private sealed partial class Replacements
    {
        private readonly Dictionary<string, Dictionary<int, Func<PcTextureImage>>> textures = new(StringComparer.OrdinalIgnoreCase);

        private void AddTexture(TextureAddress address, Func<PcTextureImage> decode)
        {
            if (address.Field is { } field)
            {
                AddFieldTexture(address.Name, field, decode);
                return;
            }
            if (!textures.TryGetValue(address.Name, out Dictionary<int, Func<PcTextureImage>>? palettes))
            {
                palettes = [];
                textures.Add(address.Name, palettes);
            }
            palettes[address.Palette] = decode;
        }

        internal PcTextureImage? GetExternalImage(string name, int palette)
        {
            return textures.GetValueOrDefault(name)?.GetValueOrDefault(palette)?.Invoke();
        }

        internal PcTexture BindTexture(PcTexture texture, string name)
        {
            string key = name.Replace('\\', '/');
            if (key.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
            {
                key = key[..^4];
            }
            if (!textures.TryGetValue(key, out Dictionary<int, Func<PcTextureImage>>? palettes))
            {
                return texture;
            }
            return texture with { ExternalImage = index => palettes.GetValueOrDefault(index)?.Invoke() };
        }
    }

    private static (string Stem, int? Palette) SplitPalette(string member)
    {
        string stem = member[..member.LastIndexOf('.')];
        int separator = stem.LastIndexOf('_');
        if (separator > 0 && stem.Length - separator == 3 && int.TryParse(stem.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out int palette))
        {
            return (stem[..separator], palette);
        }
        return (stem.EndsWith(".tex", StringComparison.Ordinal) ? stem[..^4] : stem, null);
    }

    private static ReplacementTarget? ParseLooseBattleTexture(string name)
    {
        (string stem, int? palette) = SplitPalette(name);
        if (stem is not ("seffect1" or "seffect2" or "seffect3" or "rain7"))
        {
            return null;
        }
        return new($"battle/{stem}.tex", Image: new(null, $"battle/{stem}", palette ?? 0));
    }

    private static ReplacementTarget? ParseExternalTexture(ArchiveInfo archive, string file, string member, string? language)
    {
        (string stem, int? palette) = SplitPalette(member);
        string key = archive.Key;
        if (stem.Length == 0 || stem.Contains('/') && key != "magic" || Path.GetFileName(stem).Length is 0 or > 16)
        {
            return null;
        }
        if (key == "disc" && stem.StartsWith("ff7logo", StringComparison.Ordinal))
        {
            key = "cr";
            file = Archives.Single(info => info.Key == key).File(language ?? "en");
        }
        if (key == "disc" && stem.StartsWith("e_over_l_", StringComparison.Ordinal))
        {
            stem = "e_over_l" + stem["e_over_l_".Length..];
        }
        string original = stem + ".tex";
        if (key == "battle")
        {
            if (ParseLooseBattleTexture(member) is { } loose)
            {
                return loose;
            }
            if (Ff7BattleTextureName.ArchiveMember(stem) is not { } battleMember)
            {
                return null;
            }
            original = battleMember;
        }
        if (key == "menu")
        {
            if (Ff7MenuResources.IsPortraitTexture(original))
            {
                return palette is null or 0 ? new(file, original, ExternalPortrait: true) : null;
            }
            if (stem.EndsWith("_l", StringComparison.Ordinal) && Ff7MenuResources.IsPortraitTexture(stem[..^2] + ".tex"))
            {
                if (palette is > 0)
                {
                    return null;
                }
            }
            else if (palette is null or > 15)
            {
                return null;
            }
        }
        bool splash = (stem is "sibuki1" or "sibuki2" or "sibuki3" or "sibuki4") && palette is null or 0;
        if (key is "moviecam" or "midi" || key == "flevel" && !splash && !stem.StartsWith("hand_", StringComparison.Ordinal))
        {
            return null;
        }
        return new(file, original, Image: new(key, $"{key}/{stem}", palette ?? 0));
    }
}
