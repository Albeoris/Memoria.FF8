using Memoria.FF8.Resources;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Tex;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Original magazine illustrations composed from mngrp section7 sprite parts and PC mag00..09 TEX atlases.</summary>
public sealed class NativeMagazineArtwork
{
    private sealed record CapturedAtlas(byte[] Native, (byte[] Bytes, string Path)? HighResolution);
    private readonly ResourceService? resources;
    private readonly PixelImage?[] atlases = new PixelImage[10];
    private readonly byte[] index;
    private readonly Lazy<NativeMenuArtwork> menu;
    private readonly CapturedAtlas?[]? capturedAtlases;
    private readonly Dictionary<int, PixelImage> images = [];

    private NativeMagazineArtwork(string gameDirectory, byte[] index, ResourceService? resources, CapturedAtlas?[]? capturedAtlases)
    {
        this.resources = resources;
        this.index = index;
        this.capturedAtlases = capturedAtlases;
        menu = new(() => NativeMenuArtwork.Load(gameDirectory, resources));
    }

    public static NativeMagazineArtwork Load(string gameDirectory, ResourceService? resources = null)
    {
        NativeMagazineArtwork artwork = Read(gameDirectory, resources);
        if (resources is not null)
        {
            for (int atlas = 0; atlas < artwork.atlases.Length; atlas++)
            {
                artwork.atlases[atlas] = artwork.ReadAtlas(atlas);
            }
            _ = artwork.menu.Value;
        }
        return artwork;
    }

    /// <summary>Reads sheets on demand for a consumer that retires them when the resource publication changes.</summary>
    public static NativeMagazineArtwork LoadForCurrentPublication(string gameDirectory, ResourceService resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return Read(gameDirectory, resources);
    }

    private static NativeMagazineArtwork Read(string gameDirectory, ResourceService? resources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        using IResourceSource? provider = resources is null ? GameDataSourceFactory.Open(gameDirectory) : null;
        ResourceService selected = resources ?? new(provider!);
        byte[] content = selected.Read(new("menu/mngrp.bin"));
        byte[] header = selected.Read(new("menu/mngrphd.bin"));
        int offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7 * 8)) - 1);
        int length = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(7 * 8 + 4)));
        if (offset < 0 || length < 4 || offset > content.Length - length)
        {
            throw new InvalidDataException("Magazine sprite section7 lies outside mngrp.bin.");
        }
        CapturedAtlas?[]? captured = null;
        if (provider is not null)
        {
            captured = new CapturedAtlas?[10];
            for (int atlas = 0; atlas < captured.Length; atlas++)
            {
                ResourceKey owner = AtlasKey(atlas);
                captured[atlas] = new(selected.Read(owner), (provider as Remastered.RemasteredGameDataSource)?.SnapshotMenuAtlas(new(owner, "atlas")));
            }
        }
        return new NativeMagazineArtwork(gameDirectory, content.AsSpan(offset, length).ToArray(), resources, captured);
    }

    private PixelImage ReadAtlas(int index)
    {
        if (capturedAtlases?[index] is { } captured)
        {
            PixelImage native = DecodeNativeAtlas(captured.Native);
            if (captured.HighResolution is not { } highResolution)
            {
                return native;
            }
            PixelImage replacement = TextureImageDecoder.Decode(highResolution.Bytes, highResolution.Path).Image;
            _ = NativeArtworkTexture.Scale(replacement, 256, 256);
            return replacement;
        }
        ResourceKey owner = AtlasKey(index);
        ResourceService selected = resources!;
        PixelImage atlas = DecodeNativeAtlas(selected.Read(owner));
        return NativeArtworkTexture.Resolve(selected.GetSource<IResourceSource>()!, owner, atlas, resources: selected);
    }

    private static ResourceKey AtlasKey(int index) => new($"menu/mag{index:00}.tex");

    private static PixelImage DecodeNativeAtlas(byte[] bytes)
    {
        PixelImage atlas = TexFile.Read(bytes).Decode();
        if (atlas.Width != 256 || atlas.Height != 256)
        {
            throw new InvalidDataException("Original magazine atlases must be 256x256 pixels.");
        }
        return atlas;
    }

    public PixelImage GetButtonImage(int buttonBit) => menu.Value.GetOriginalButtonIcon(buttonBit);

    public static byte[] ReadItemIconKinds(byte[] executable)
    {
        if (Convert.ToHexString(SHA256.HashData(executable)) != NativeFieldRuntimeProfile.FF8EnExecutableHash || executable.Length < 0x788024 + 22)
        {
            throw new NotSupportedException("Item icons require the authenticated original English executable.");
        }
        return executable.AsSpan(0x788024, 22).ToArray();
    }

    /// <summary>The native magita paper's mean display color, for procedural paper generation.</summary>
    public static Rgba32 GetPaperColor(byte[] texture)
    {
        PixelImage paper = TexFile.Read(texture).Decode();
        if (paper.Width != 32 || paper.Height != 32 || paper.Pixels.Any(pixel => pixel.A != 255))
        {
            throw new InvalidDataException("Magazine paper requires the original opaque32x32 magita texture.");
        }
        return new Rgba32((byte)Math.Round(paper.Pixels.Average(pixel => pixel.R)), (byte)Math.Round(paper.Pixels.Average(pixel => pixel.G)), (byte)Math.Round(paper.Pixels.Average(pixel => pixel.B)), 255);
    }

    /// <summary>Only mean RGB drives procedural magazine paper; authored patterns and alpha are not sampled.</summary>
    public static Rgba32 GetPaperColor(PixelImage paper)
    {
        if (paper.Pixels.Length == 0)
        {
            throw new InvalidDataException("Magazine paper needs at least one palette sample.");
        }
        long red = 0;
        long green = 0;
        long blue = 0;
        foreach (Rgba32 pixel in paper.Pixels)
        {
            red += pixel.R;
            green += pixel.G;
            blue += pixel.B;
        }
        return new((byte)Math.Round(red / (double)paper.Pixels.Length), (byte)Math.Round(green / (double)paper.Pixels.Length), (byte)Math.Round(blue / (double)paper.Pixels.Length), 255);
    }

    public PixelImage GetImage(int imageId)
    {
        if (!images.TryGetValue(imageId, out PixelImage? image))
        {
            Part[] parts = ReadParts(index, imageId);
            (int width, int height) = GetDimensions(parts);
            int atlasIndex = imageId < 28 ? imageId / 4 : imageId < 34 ? 7 : imageId < 37 ? 8 : 9;
            if (atlases[atlasIndex] is not { } atlas)
            {
                atlas = ReadAtlas(atlasIndex);
                atlases[atlasIndex] = atlas;
                if (capturedAtlases is { } captured)
                {
                    captured[atlasIndex] = null;
                }
            }
            int scale = NativeArtworkTexture.Scale(atlas, 256, 256);
            image = new PixelImage(width * scale, height * scale);
            foreach (Part part in parts)
            {
                for (int y = 0; y < part.Height * scale; y++)
                {
                    for (int x = 0; x < part.Width * scale; x++)
                    {
                        Rgba32 pixel = atlas[part.SourceX * scale + x, part.SourceY * scale + y];
                        if (pixel.A != 0)
                        {
                            image[part.X * scale + x, part.Y * scale + y] = pixel;
                        }
                    }
                }
            }
            resources?.RegisterTextureImageDependencies(image, [atlas]);
            images.Add(imageId, image);
        }
        return image;
    }

    public static (int Width, int Height) GetDimensions(ReadOnlySpan<byte> index, int imageId) => GetDimensions(ReadParts(index, imageId));

    private static (int Width, int Height) GetDimensions(Part[] parts) => (parts.Max(part => part.X + part.Width), parts.Max(part => part.Y + part.Height));

    private static Part[] ReadParts(ReadOnlySpan<byte> index, int imageId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(imageId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(imageId, 40);
        if (index.Length < 4 || BinaryPrimitives.ReadUInt32LittleEndian(index) != 79 || index.Length < 4 + 79 * 4)
        {
            throw new InvalidDataException("Original magazine sprite index requires its79 entries.");
        }
        int offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(index[(4 + imageId * 4)..]));
        if (offset < 4 + 79 * 4 || offset > index.Length - 4)
        {
            throw new InvalidDataException("Magazine sprite offset leaves section7.");
        }
        int count = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(index[offset..]));
        if (count is < 1 or > 2 || offset + 4 > index.Length - count * 12)
        {
            throw new InvalidDataException("Magazine illustration requires one or two bounded native sprite parts.");
        }
        Part[] result = new Part[count];
        for (int id = 0; id < count; id++)
        {
            ReadOnlySpan<byte> part = index.Slice(offset + 4 + id * 12, 12);
            Part value = new(part[0], part[1], BinaryPrimitives.ReadUInt16LittleEndian(part[4..]), BinaryPrimitives.ReadUInt16LittleEndian(part[6..]), (sbyte)part[8], (sbyte)part[9]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(part[2..]) != 0x36A0 || BinaryPrimitives.ReadUInt16LittleEndian(part[10..]) != 0xAE || value.X < 0 || value.Y < 0 || value.Width < 1 || value.Height < 1 || value.SourceX + value.Width > 256 || value.SourceY + value.Height > 256)
            {
                throw new InvalidDataException("Magazine sprite violates its native palette, texture page or atlas bounds.");
            }
            result[id] = value;
        }
        return result;
    }

    private sealed record Part(int SourceX, int SourceY, int Width, int Height, int X, int Y);
}

public sealed partial class GameAssets
{
    public byte[] ReadItemIconKinds() => resources.Read(new ResourceKey("tables/item-icon-kinds"));
}
