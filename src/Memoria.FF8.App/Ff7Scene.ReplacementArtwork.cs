using Memoria.FF7.Formats;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private readonly Dictionary<string, UiImageSource?> replacementArtwork = new(StringComparer.OrdinalIgnoreCase);
    private MonoGameUiCanvas? replacementCanvas;
    private Texture2D? replacementTitle;
    private bool titleChecked;

    private bool DrawReplacementTitle(SpriteBatch batch, Rectangle bounds)
    {
        if (!titleChecked)
        {
            if (installation.GetExternalImage("menu/buster") is { } image)
            {
                replacementTitle = UploadTexture(image.Width, image.Height, ArtworkColors(image));
            }
            titleChecked = true;
        }
        if (replacementTitle is null)
        {
            return false;
        }
        var fit = Memoria.FF8.Runtime.ViewportLayout.Fit(replacementTitle.Width, replacementTitle.Height, bounds.Width, bounds.Height);
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            batch.Draw(pixel, bounds, Color.Black);
            batch.Draw(replacementTitle, new Rectangle(bounds.X + fit.X, bounds.Y + fit.Y, fit.Width, fit.Height), Color.White);
        }
        finally
        {
            batch.End();
        }
        return true;
    }

    private UiImageSource? ReplacementArtwork(string name)
    {
        if (!ReferenceEquals(replacementCanvas, dialogueCanvas))
        {
            DisposeReplacementArtwork();
            replacementCanvas = dialogueCanvas;
        }
        if (!replacementArtwork.TryGetValue(name, out UiImageSource? result))
        {
            if (replacementCanvas is not null && installation.GetExternalImage(name) is { } image)
            {
                int id = Interlocked.Increment(ref nextNamingPortrait);
                replacementCanvas.RegisterHostImage(id, UploadTexture(image.Width, image.Height, ArtworkColors(image)));
                result = new UiImageSource(UiImageKind.HostArtwork, id);
            }
            replacementArtwork.Add(name, result);
        }
        return result;
    }

    private static Color[] ArtworkColors(PcTextureImage image)
    {
        ReadOnlySpan<uint> source = image.Argb.Span;
        Color[] colors = new Color[source.Length];
        for (int i = 0; i < source.Length; i++)
        {
            uint value = source[i];
            colors[i] = Color.FromNonPremultiplied((byte)(value >> 16), (byte)(value >> 8), (byte)value, (byte)(value >> 24));
        }
        return colors;
    }

    private void DrawGameOverArtwork(IUiCanvas canvas, UiRect bounds)
    {
        // Each row of the PC game-over screen has two 256-pixel pages and one 64-pixel page.
        for (int i = 0; i < 6; i++)
        {
            if (ReplacementArtwork($"disc/e_over_{(char)('a' + i)}") is { } tile)
            {
                canvas.ImageStretched(tile, GameOverTile(bounds, i));
            }
        }
    }

    internal static UiRect GameOverTile(UiRect bounds, int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, 6u);
        int column = index % 3;
        float x = bounds.X + column * 256 * bounds.Width / 576;
        float right = column == 2 ? bounds.Right : bounds.X + (column + 1) * 256 * bounds.Width / 576;
        return new(x, index < 3 ? bounds.Y : bounds.Y + bounds.Height / 2, right - x, bounds.Height / 2);
    }

    private void DisposeReplacementArtwork()
    {
        foreach (UiImageSource? image in replacementArtwork.Values)
        {
            if (image is { } registered)
            {
                replacementCanvas?.UnregisterHostImage(registered.Id);
            }
        }
        replacementArtwork.Clear();
        replacementCanvas = null;
    }
}
