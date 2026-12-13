using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

public sealed partial class GpuTriangleRenderer
{
    private const int MaximumNativeUploadPages = 8;
    private readonly Dictionary<NativeBattleTextureUploadSlot, NativePageUpload> nativePageUploads = [];
    private object? nativePageUploadOwner;
    private long nativePageUploadFrame;

    private sealed class NativePageUpload(PixelImage image, long frame)
    {
        internal readonly WeakReference<PixelImage> Source = new(image);
        internal long LastFrame = frame;
        internal PixelImage? Canvas;
        internal TextureRegionUpdates? Updates;
    }

    private PixelImage NativePageImage(PixelImage source)
    {
        if (NativeBattleTextureUploadSlot.Find(source) is not { } slot || TextureRegionUpdates.Find(source) is not null)
        {
            return source;
        }
        if (!ReferenceEquals(nativePageUploadOwner, slot.Owner))
        {
            ClearNativePageUploads();
            nativePageUploadOwner = slot.Owner;
        }
        if (!nativePageUploads.TryGetValue(slot, out NativePageUpload? page))
        {
            if (nativePageUploads.Count == MaximumNativeUploadPages)
            {
                var oldest = nativePageUploads.MinBy(entry => entry.Value.LastFrame);
                if (oldest.Value.LastFrame == nativePageUploadFrame)
                {
                    return source;
                }
                nativePageUploads.Remove(oldest.Key);
            }
            nativePageUploads.Add(slot, new(source, nativePageUploadFrame));
            return source;
        }
        if (page.Source.TryGetTarget(out PixelImage? previous) && ReferenceEquals(previous, source))
        {
            page.LastFrame = nativePageUploadFrame;
            return page.Canvas ?? source;
        }
        if (page.LastFrame == nativePageUploadFrame)
        {
            // A pending batch can still sample the first version bound during this scene.
            return source;
        }
        page.Source.SetTarget(source);
        page.LastFrame = nativePageUploadFrame;
        if (page.Canvas is null)
        {
            page.Canvas = new(source.Width, source.Height, source.Pixels.ToArray());
            page.Updates = TextureRegionUpdates.Create(page.Canvas);
        }
        else
        {
            UpdateNativePage(page.Canvas, source, page.Updates!);
        }
        return page.Canvas;
    }

    internal static void UpdateNativePage(PixelImage canvas, PixelImage source, TextureRegionUpdates updates)
    {
        const int size = NativeBattleTextureUploadSlot.PageSize;
        ReadOnlySpan<Rgba32> current = source.Pixels;
        Span<Rgba32> stored = canvas.Pixels;
        int left = size;
        int top = size;
        int right = 0;
        int bottom = 0;
        for (int row = 0; row < size; row++)
        {
            int offset = row * size;
            ReadOnlySpan<Rgba32> nextLine = current.Slice(offset, size);
            ReadOnlySpan<Rgba32> oldLine = stored.Slice(offset, size);
            if (nextLine.SequenceEqual(oldLine))
            {
                continue;
            }
            top = Math.Min(top, row);
            bottom = row + 1;
            int start = 0;
            while (start < left && nextLine[start].Equals(oldLine[start]))
            {
                start++;
            }
            left = start;
            int end = size;
            while (end > right && nextLine[end - 1].Equals(oldLine[end - 1]))
            {
                end--;
            }
            right = end;
        }
        if (top == size)
        {
            return;
        }
        for (int row = top; row < bottom; row++)
        {
            int offset = row * size + left;
            current.Slice(offset, right - left).CopyTo(stored.Slice(offset, right - left));
        }
        updates.Publish(new TexturePixelRegion(left, top, right - left, bottom - top));
    }

    private void InvalidateNativePageUpload(PixelImage image)
    {
        if (NativeBattleTextureUploadSlot.Find(image) is { } slot && nativePageUploads.TryGetValue(slot, out NativePageUpload? page)
            && page.Source.TryGetTarget(out PixelImage? source) && ReferenceEquals(image, source))
        {
            page.Source.SetTarget(null!);
        }
    }

    internal void ReleaseBattleContent()
    {
        ClearNativePageUploads();
        presentedTextureImages.Clear();
    }

    private void ClearNativePageUploads()
    {
        nativePageUploads.Clear();
        nativePageUploadOwner = null;
    }
}
