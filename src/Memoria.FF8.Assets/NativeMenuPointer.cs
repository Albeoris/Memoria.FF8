using Memoria.FF8.Resources;
using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Tex;

namespace Memoria.FF8.Assets;

/// <summary>The original right-pointing menu finger, decoded from menu/icon.tex and icon.sp1 entry zero.</summary>
public sealed record NativeMenuPointer(PixelImage Image, int SourceX, int SourceY, int OffsetX, int OffsetY)
{
    public const int Palette = 2;

    public float AspectRatio => (float)Image.Width / Image.Height;

    public static NativeMenuPointer Read(string gameDirectory, ResourceService? resources = null)
    {
        using IResourceSource provider = GameDataSourceFactory.Open(gameDirectory);
        resources ??= new(provider);
        return Read(provider, resources);
    }

    public static NativeMenuPointer Read(ResourceService resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return Read(resources.GetSource<IResourceSource>()!, resources);
    }

    private static NativeMenuPointer Read(IResourceSource provider, ResourceService resources)
    {
        byte[] texture = resources.Read(new ResourceKey("menu/icon.tex"));
        byte[] index = resources.Read(new ResourceKey("menu/icon.sp1"));
        TexFile native = TexFile.Read(texture);
        NativeMenuArtworkDataReader.ValidateIconTexture(native);
        NativeMenuArtworkDataReader.ValidateIconDirectory(index);
        PixelImage original = native.Decode(Palette);
        PixelImage atlas = NativeArtworkTexture.Resolve(provider, new ResourceKey("menu/icon.tex"), original, Palette, resources: resources);
        return ReadAtlas(atlas, index, resources);
    }

    internal static NativeMenuPointer ReadAtlas(PixelImage atlas, ReadOnlySpan<byte> index, ResourceService resources)
    {
        NativeMenuPointer pointer = DecodeAtlas(atlas, index);
        resources.RegisterTextureImageDependencies(pointer.Image, [atlas]);
        return pointer;
    }

    public static NativeMenuPointer Decode(ReadOnlySpan<byte> texture, ReadOnlySpan<byte> index)
    {
        return DecodeAtlas(TexFile.Read(texture).Decode(Palette), index);
    }

    private static NativeMenuPointer DecodeAtlas(PixelImage atlas, ReadOnlySpan<byte> index)
    {
        if (index.Length < 8)
        {
            throw new InvalidDataException("Original menu icon index lacks its first entry.");
        }

        uint count = BinaryPrimitives.ReadUInt32LittleEndian(index);
        int position = BinaryPrimitives.ReadUInt16LittleEndian(index[4..]);
        int parts = BinaryPrimitives.ReadUInt16LittleEndian(index[6..]);
        if (count == 0 || count > (index.Length - 4) / 4 || parts != 1 || position < 4 + count * 4 || position > index.Length - 8)
        {
            throw new InvalidDataException("Original right-pointing menu finger requires one bounded icon.sp1 part.");
        }

        ReadOnlySpan<byte> entry = index.Slice(position, 8);
        int x = entry[0];
        int y = entry[1];
        int width = entry[4];
        int height = entry[6];
        int scale = NativeArtworkTexture.Scale(atlas, 256, 256);
        if (width == 0 || height == 0 || x + width > 256 || y + height > 256)
        {
            throw new InvalidDataException("Original right-pointing menu finger leaves its icon texture.");
        }

        int scaledWidth = width * scale;
        PixelImage image = new(scaledWidth, height * scale);
        for (int row = 0; row < image.Height; row++)
        {
            atlas.Pixels.AsSpan((y * scale + row) * atlas.Width + x * scale, scaledWidth).CopyTo(image.Pixels.AsSpan(row * scaledWidth, scaledWidth));
        }

        return new NativeMenuPointer(image, x, y, unchecked((sbyte)entry[5]), unchecked((sbyte)entry[7]));
    }
}
