using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8;

internal sealed partial class CrossoverAppearance
{
    private readonly Dictionary<(SessionGame Origin, int Character), PixelImage> portraits = [];
    private NativeMenuArtwork? eighthArtwork;
    private UnityUiAtlas? ninthFaces;
    private PixelImage? ninthPixels;

    internal string? GuestName(int storyCharacter)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!mappings.TryGetValue(storyCharacter, out CharacterAppearanceMapping? mapping))
        {
            return null;
        }
        int character = mapping.AppearanceCharacter;
        return mapping.AppearanceGame switch
        {
            SessionGame.Ff7 => Ff7CharacterDisplayName.Resolve(ff7Save!.Progress.Characters, character, installation: Ff7!),
            SessionGame.Ff8 => CrossoverGuestFieldVitals.ReadGuestName(ff8Save!, character),
            SessionGame.Ff9 => ff9!.Session.CharacterName(ff9.Member(character)),
            _ => throw new NotSupportedException($"Unsupported character source {mapping.AppearanceGame}.")
        };
    }

    internal IReadOnlyDictionary<int, string> DialogueNames(string encoded, IReadOnlyDictionary<int, string> original)
    {
        if (!encoded.Contains("{Char ", StringComparison.Ordinal) && !encoded.Contains("{Name ", StringComparison.Ordinal))
        {
            return original;
        }
        Dictionary<int, string>? names = null;
        foreach (int character in mappings.Keys)
        {
            int subject = GameNames.CharacterSubject(character);
            if (original.TryGetValue(subject, out string? chosen) && chosen != GameNames.DefaultName(subject))
            {
                continue;
            }
            if (GuestName(character) is { } name && GameNames.IsValidDraft(name) && !name.Contains('{') && !name.Contains('}'))
            {
                names ??= new(original);
                names[subject] = name;
            }
        }
        return names ?? original;
    }

    internal PixelImage? Portrait(int storyCharacter)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!mappings.TryGetValue(storyCharacter, out CharacterAppearanceMapping? mapping))
        {
            return null;
        }
        return SourcePortrait(mapping.AppearanceGame, mapping.AppearanceCharacter);
    }

    internal PixelImage SourcePortrait(SessionGame origin, int character)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!portraits.TryGetValue((origin, character), out PixelImage? portrait))
        {
            portrait = origin switch
            {
                SessionGame.Ff7 => DecodePortrait(Ff7!.GetMenuPortrait(character)),
                SessionGame.Ff8 => (eighthArtwork ??= NativeMenuArtwork.LoadForCurrentPublication(ff8Host!.Resources)).GetCharacterPortrait(character),
                SessionGame.Ff9 => NinthPortrait(character),
                _ => throw new NotSupportedException($"Unsupported portrait source {origin}.")
            };
            portraits.Add((origin, character), portrait);
        }
        return portrait;
    }

    internal static PixelImage DecodePortrait(Ff7MenuPortrait portrait)
    {
        PixelImage image = new(portrait.Width, portrait.Height);
        ReadOnlySpan<uint> pixels = portrait.Pixels.Span;
        for (int index = 0; index < image.Pixels.Length; index++)
        {
            uint value = pixels[index];
            image.Pixels[index] = new((byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24));
        }
        return image;
    }

    private PixelImage NinthPortrait(int character)
    {
        ninthFaces ??= ff9!.Resources.ReadUiAtlas("Face Atlas");
        ninthPixels ??= UnityTextureCache.Decode(ninthFaces.Texture);
        string name = ff9!.Resources.Catalog.Portraits[ff9.Member(character).SerialId];
        UnityUiSprite sprite = ninthFaces.Sprites[name];
        PixelImage image = new(sprite.Width, sprite.Height);
        for (int y = 0; y < sprite.Height; y++)
        {
            Array.Copy(ninthPixels.Pixels, (sprite.Y + y) * ninthPixels.Width + sprite.X, image.Pixels, y * sprite.Width, sprite.Width);
        }
        return image;
    }
}
