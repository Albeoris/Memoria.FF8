using Memoria.FF8.Resources;
using Albeoris.Games.FF8.FlArchives.Abstractions;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Original startup pictures: FF8_EN52FFB0's B91E50 directory and 5305D0 LZS image stream.</summary>
public sealed class NativeStartupArtwork
{
    public const int Width = 640;
    public const int Height = 400;
    public const int SquareLogoResourceIndex = 4;
    public static TextureKey SquareLogoTexture { get; } = new(new("main/square.lzs"), "atlas");
    private readonly Dictionary<int, PixelImage> images;
    private readonly ResourceService? resources;

    private NativeStartupArtwork(Dictionary<int, PixelImage> images, ResourceService? resources)
    {
        this.images = images;
        this.resources = resources;
    }

    public PixelImage Read(int resourceIndex)
    {
        if (!images.TryGetValue(resourceIndex, out PixelImage? image))
        {
            throw new ArgumentOutOfRangeException(nameof(resourceIndex));
        }
        return ResolvePicture(resourceIndex, image, resources);
    }

    public static PixelBounds PictureBounds(int resourceIndex, int pictureWidth, int pictureHeight, int viewWidth, int viewHeight)
    {
        return resourceIndex == SquareLogoResourceIndex ? ViewportLayout.Fit(pictureWidth, pictureHeight, viewWidth, viewHeight) : new(0, 0, viewWidth, viewHeight);
    }

    public static string ResourceName(int resourceIndex)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(resourceIndex, SquareLogoResourceIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(resourceIndex, 33);
        if (resourceIndex == SquareLogoResourceIndex)
        {
            return "square.lzs";
        }
        if (resourceIndex == 33)
        {
            return "ff8.lzs";
        }
        int pair = resourceIndex - 5;
        int group = pair / 4;
        int offset = pair % 4;
        return $"{(offset < 2 ? "name" : "loop")}{group * 2 + offset % 2 + 1:00}.lzs";
    }

    public static NativeStartupArtwork Load(string gameDirectory, ResourceService? resources = null)
    {
        using PictureReader reader = OpenPictures(gameDirectory);
        Dictionary<int, PixelImage> images = [];
        for (int index = SquareLogoResourceIndex; index <= 33; index++)
        {
            images.Add(index, reader.Read(index));
        }
        return new NativeStartupArtwork(images, resources);
    }

    /// <summary>Creates a reader that mounts its original archive on the first requested picture.</summary>
    public static PictureReader OpenPictures(string gameDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        return new(gameDirectory);
    }

    public static PixelImage ResolvePicture(int resourceIndex, PixelImage original, ResourceService? resources)
    {
        string name = ResourceName(resourceIndex);
        TextureKey key = resourceIndex == SquareLogoResourceIndex ? SquareLogoTexture : new(new ResourceKey("main/" + name), "atlas");
        return resources is null ? original : resources.GetTexture(new(key, resources.Source, 1, "native-artwork", Width, Height, () => original)).Value.Image;
    }

    public sealed class PictureReader : IDisposable
    {
        private readonly string gameDirectory;
        private readonly object gate = new();
        private IResourceSource? provider;
        private IFlArchive? archive;
        private bool disposed;

        internal PictureReader(string gameDirectory)
        {
            this.gameDirectory = Path.GetFullPath(gameDirectory);
        }

        public PixelImage Read(int resourceIndex, CancellationToken token = default)
        {
            string name = ResourceName(resourceIndex);
            byte[] bytes;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                token.ThrowIfCancellationRequested();
                provider ??= GameDataSourceFactory.Open(gameDirectory);
                archive ??= ((IGameArchiveSource)provider).OpenArchive("main");
                IFlArchiveEntry entry = GameArchiveCache.FindEntry(archive, name) ?? throw new FileNotFoundException($"Startup artwork '{name}' is unavailable.");
                bytes = GameArchiveCache.ReadEntry(entry);
            }
            token.ThrowIfCancellationRequested();
            return Decode(bytes);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                {
                    return;
                }
                disposed = true;
                try
                {
                    archive?.Dispose();
                }
                finally
                {
                    provider?.Dispose();
                    archive = null;
                    provider = null;
                }
            }
        }
    }

    public static PixelImage Decode(byte[] bytes)
    {
        return NativeLzsArtwork.Decode(bytes, Width, Height);
    }
}
