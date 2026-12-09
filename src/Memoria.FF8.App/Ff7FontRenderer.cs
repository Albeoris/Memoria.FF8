using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed class Ff7FontRenderer : IDisposable
{
    private readonly Ff7FontResources resources;
    private readonly Texture2D[] atlases = new Texture2D[8];
    private readonly Texture2D?[] japaneseAtlases = new Texture2D?[6];
    private readonly GraphicsDevice device;
    private static readonly Color[] JapaneseColors = [Color.Gray, Color.LightBlue, Color.Red, Color.Violet, Color.LimeGreen, Color.Cyan, Color.Yellow, Color.White];

    public Ff7FontRenderer(GraphicsDevice device, Ff7FontResources resources)
    {
        this.device = device;
        this.resources = resources;
        if (resources.Japanese)
        {
            return;
        }
        for (int color = 0; color < atlases.Length; color++)
        {
            TimTexture atlas = resources.Atlas;
            IReadOnlyList<ushort> palette = atlas.Palettes[color * 2];
            Color[] pixels = new Color[atlas.Width * atlas.Height];
            for (int y = 0; y < atlas.Height; y++)
            {
                for (int x = 0; x < atlas.Width; x++)
                {
                    ushort value = palette[atlas.GetPixel(x, y)];
                    pixels[y * atlas.Width + x] = value == 0 ? Color.Transparent : new Color((byte)((value & 31) * 255 / 31), (byte)(((value >> 5) & 31) * 255 / 31), (byte)(((value >> 10) & 31) * 255 / 31), (byte)255);
                }
            }
            Texture2D texture = new(device, atlas.Width, atlas.Height);
            texture.SetData(pixels);
            atlases[color] = texture;
        }
    }

    public bool Japanese => resources.Japanese;

    public float DrawGlyph(SpriteBatch batch, byte code, Vector2 position, Vector2 scale, int color = 7, bool fixedSpacing = false, Rectangle? clip = null, int bank = 0)
    {
        Ff7FontGlyph glyph = resources.GetGlyph(code, color, fixedSpacing, bank);
        Rectangle source = new(glyph.SourceX, glyph.SourceY, glyph.Width, glyph.Height);
        Vector2 target = position + new Vector2(glyph.LeftPadding * scale.X, 0);
        Texture2D atlas = resources.Japanese ? japaneseAtlases[bank] ??= UploadJapaneseAtlas(bank) : atlases[color];
        Color tint = resources.Japanese ? JapaneseColors[color] : Color.White;
        Vector2 drawScale = resources.Japanese ? scale * (12f / 64f) : scale;
        if (clip is Rectangle bounds)
        {
            SpriteRegionDrawing.DrawClipped(batch, atlas, target, source, tint, bounds, drawScale);
        }
        else
        {
            batch.Draw(atlas, target, source, tint, 0, Vector2.Zero, drawScale, SpriteEffects.None, 0);
        }
        return glyph.Advance * scale.X;
    }

    public void DrawPlain(SpriteBatch batch, string text, Vector2 position, Vector2 scale, int color = 7, Rectangle? clip = null)
    {
        float origin = position.X;
        foreach (Rune character in text.EnumerateRunes())
        {
            if (character.Value == '\n')
            {
                position.X = origin;
                position.Y += Ff7FontResources.LineHeight * scale.Y;
            }
            else
            {
                var (bank, code) = PlainGlyph(character);
                position.X += DrawGlyph(batch, code, position, scale, color, clip: clip, bank: bank);
            }
        }
    }

    public float MeasurePlain(string text)
    {
        return text.EnumerateRunes().Sum(character =>
        {
            var (bank, code) = PlainGlyph(character);
            return resources.GetGlyph(code, bank: bank).Advance;
        });
    }

    private (int Bank, byte Code) PlainGlyph(Rune character)
    {
        if (resources.Japanese)
        {
            char glyph = character.Value switch
            {
                >= 'a' and <= 'z' => char.ToUpperInvariant((char)character.Value),
                '>' => '→',
                _ => character.IsBmp ? (char)character.Value : '?'
            };
            return FieldText.TryEncodeJapaneseGlyph(glyph, out int bank, out byte code) ? (bank, code) : (0, (byte)0xAF);
        }
        return (0, character.Value is >= ' ' and <= '~' ? (byte)(character.Value - 32) : (byte)31);
    }

    private Texture2D UploadJapaneseAtlas(int bank)
    {
        var image = Ff7TextureDecoder.Decode(resources.ReadJapaneseAtlas(bank));
        Color[] pixels = image.Pixels.Select(pixel => Color.FromNonPremultiplied(pixel.R, pixel.G, pixel.B, pixel.A)).ToArray();
        Texture2D atlas = new(device, image.Width, image.Height);
        atlas.SetData(pixels);
        return atlas;
    }

    public void Dispose()
    {
        foreach (Texture2D? atlas in atlases)
        {
            atlas?.Dispose();
        }
        foreach (Texture2D? atlas in japaneseAtlases)
        {
            atlas?.Dispose();
        }
    }
}
