namespace Albeoris.Games.FF8.Imaging;

/// <summary>A small, fully managed RGBA image.</summary>
public sealed class PixelImage
{
    public const Int32 MaximumDimension = 16 * 1024;
    public const Int32 MaximumPixelCount = 64 * 1024 * 1024;

    private Rgba32[]? pixels;
    private readonly Lazy<Rgba32[]>? deferredPixels;
    private Int32 exposingDeferredPixels;

    public PixelImage(Int32 width, Int32 height)
        : this(width, height, new Rgba32[GetPixelCount(width, height)])
    {
    }

    public PixelImage(Int32 width, Int32 height, Rgba32[] pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        Int32 pixelCount = GetPixelCount(width, height);
        if (pixels.Length != pixelCount)
        {
            throw new ArgumentException(
                $"A {width}x{height} image requires {pixelCount} pixels, but {pixels.Length} were supplied.",
                nameof(pixels));
        }

        Width = width;
        Height = height;
        this.pixels = pixels;
    }

    private PixelImage(Int32 width, Int32 height, Func<Rgba32[]> readPixels)
    {
        ArgumentNullException.ThrowIfNull(readPixels);
        Int32 pixelCount = GetPixelCount(width, height);
        Width = width;
        Height = height;
        deferredPixels = new Lazy<Rgba32[]>(() =>
        {
            Rgba32[] result = readPixels();
            if (result.Length != pixelCount)
            {
                throw new InvalidOperationException($"A {width}x{height} image requires {pixelCount} pixels, but {result.Length} were supplied.");
            }
            return result;
        });
    }

    /// <summary>Creates an image whose mutable pixel array is allocated on first access.</summary>
    public static PixelImage FromDeferredPixels(Int32 width, Int32 height, Func<Rgba32[]> readPixels)
    {
        return new PixelImage(width, height, readPixels);
    }

    public Int32 Width { get; }
    public Int32 Height { get; }
    public bool HasExposedPixels => pixels is not null || Volatile.Read(ref exposingDeferredPixels) != 0;
    public Rgba32[] Pixels => pixels ?? ExposeDeferredPixels();

    public Rgba32 this[Int32 x, Int32 y]
    {
        get => Pixels[GetIndex(x, y)];
        set => Pixels[GetIndex(x, y)] = value;
    }

    private Rgba32[] ExposeDeferredPixels()
    {
        Volatile.Write(ref exposingDeferredPixels, 1);
        Rgba32[] writable = deferredPixels!.Value;
        pixels = writable;
        return writable;
    }

    private Int32 GetIndex(Int32 x, Int32 y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(x);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(x, Width);
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        return y * Width + x;
    }

    private static Int32 GetPixelCount(Int32 width, Int32 height)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfLessThan(height, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, MaximumDimension);
        ArgumentOutOfRangeException.ThrowIfGreaterThan((Int64)width * height, MaximumPixelCount);
        return checked(width * height);
    }
}
