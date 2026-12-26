using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;

namespace Memoria.FF8.Rendering;

/// <summary>Identifies one committed media frame within a single playback lifetime.</summary>
public readonly record struct MovieFrameRevision(object Owner, long Revision);

/// <summary>Shares a persistent movie texture across field draws, including repeated draws of a paused frame.</summary>
internal sealed class MovieFrameTexture
{
    private PixelImage? image;
    private TextureRegionUpdates? updates;
    private MovieFrameRevision? current;

    public PixelImage Update(ReadOnlySpan<byte> pixels, int width, int height, MovieFrameRevision? revision)
    {
        if (width <= 0 || height <= 0 || pixels.Length != checked(width * height * 4))
        {
            throw new InvalidDataException("Movie compositing requires a complete decoded RGBA frame.");
        }
        if (image == null || image.Width != width || image.Height != height)
        {
            image = new PixelImage(width, height);
            updates = TextureRegionUpdates.Create(image);
            current = null;
        }
        if (revision is not { } next || current is not { } previous || !ReferenceEquals(previous.Owner, next.Owner) || previous.Revision != next.Revision)
        {
            MemoryMarshal.Cast<byte, Rgba32>(pixels).CopyTo(image.Pixels);
            updates!.PublishFull(image);
            current = revision;
        }
        return image;
    }
}
