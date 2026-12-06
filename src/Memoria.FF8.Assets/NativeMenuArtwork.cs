using Memoria.FF8.Resources;
using System.Buffers.Binary;
using System.Collections.Immutable;
using Albeoris.Games.FF8.Imaging;
using Albeoris.Games.FF8.Imaging.Tex;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Original PC menu portraits and indexed icon sprites, read directly from menu.fs.</summary>
public sealed class NativeMenuArtwork
{
    public const int CharacterCount = 11;
    public const int GuardianForceCount = 16;
    private readonly ResourceService resources;
    private readonly long catalogGeneration;
    private readonly Lazy<PixelImage>[] characters;
    private readonly Lazy<PixelImage>[] guardianForces;
    private readonly Lazy<PixelImage> angeloPortrait;
    private readonly Lazy<PixelImage> chocoboPortrait;
    private readonly Lazy<PixelImage> grieverPortrait;
    private Lazy<IconPaletteBank> iconPalettes;
    private readonly bool hasControllerLayout;
    private readonly byte[] iconIndex;
    private readonly Dictionary<(int Index, int PaletteOffset), PixelImage> icons = [];

    private NativeMenuArtwork(Lazy<PixelImage>[] characters, Lazy<PixelImage>[] guardianForces, Lazy<PixelImage> angeloPortrait, Lazy<PixelImage> chocoboPortrait, Lazy<PixelImage> grieverPortrait, Lazy<IconPaletteBank> iconPalettes, byte[] iconIndex, ResourceService resources, long catalogGeneration)
    {
        this.resources = resources;
        this.catalogGeneration = catalogGeneration;
        this.characters = characters;
        this.guardianForces = guardianForces;
        this.angeloPortrait = angeloPortrait;
        this.chocoboPortrait = chocoboPortrait;
        this.grieverPortrait = grieverPortrait;
        this.iconPalettes = iconPalettes;
        hasControllerLayout = resources.Source.Layouts.Contains("classic-ffnx", StringComparer.Ordinal);
        this.iconIndex = iconIndex;
        IconCount = ReadCount(iconIndex);
    }

    public int IconCount { get; }

    internal bool OwnsPublication(ResourceService owner, long version)
    {
        return ReferenceEquals(resources, owner) && catalogGeneration == version && resources.CatalogGeneration == version;
    }

    internal void AdoptPreparedBattleEntries(NativeMenuArtwork prepared)
    {
        if (!prepared.OwnsPublication(resources, catalogGeneration))
        {
            return;
        }
        foreach (var (key, image) in prepared.icons)
        {
            icons.TryAdd(key, image);
        }
        for (int id = 0; id < characters.Length; id++)
        {
            if (!characters[id].IsValueCreated && prepared.characters[id].IsValueCreated)
            {
                characters[id] = prepared.characters[id];
            }
        }
        if (prepared.iconPalettes.IsValueCreated)
        {
            if (iconPalettes.IsValueCreated)
            {
                iconPalettes.Value.AdoptPreparedPalettes(prepared.iconPalettes.Value);
            }
            else
            {
                iconPalettes = prepared.iconPalettes;
            }
        }
    }

    public bool HasControllerArtwork => hasControllerLayout && iconPalettes.Value.HasReplacementControllerPalette;

    public NativeMenuPointer ReadPointer()
    {
        return NativeMenuPointer.ReadAtlas(iconPalettes.Value.GetPalette(NativeMenuPointer.Palette), iconIndex, resources);
    }

    public PixelImage AngeloPortrait => angeloPortrait.Value;

    public PixelImage ChocoboPortrait => chocoboPortrait.Value;

    public PixelImage GrieverPortrait => grieverPortrait.Value;

    /// <summary>Original controller symbols used in printed Duel combinations, independent of current key bindings.</summary>
    public PixelImage GetOriginalButtonIcon(int buttonBit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(buttonBit);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(buttonBit, 16);
        return DecodeIcon(iconPalettes.Value, iconIndex, 128 + buttonBit, 0, resources);
    }

    /// <summary>Reads a physical controller glyph after the caller has resolved the current binding.</summary>
    public PixelImage GetControllerButtonIcon(int nativeIconId)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(nativeIconId, 128);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(nativeIconId, 139);
        if (!icons.TryGetValue((nativeIconId, 0), out PixelImage? image))
        {
            image = DecodeIcon(iconPalettes.Value, iconIndex, nativeIconId, 0, resources);
            icons.Add((nativeIconId, 0), image);
        }
        return image;
    }
    /// <summary>Native character ID order: Squall, Zell, Irvine, Quistis, Rinoa, Selphie, Seifer, Edea, Laguna, Kiros, Ward.</summary>
    public PixelImage GetCharacterPortrait(int characterId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(characterId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(characterId, CharacterCount);
        return characters[characterId].Value;
    }

    /// <summary>Native junctionable GF ID order, from Quezacotl (0) through Eden (15).</summary>
    public PixelImage GetGuardianForcePortrait(int guardianForceId)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(guardianForceId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(guardianForceId, GuardianForceCount);
        return guardianForces[guardianForceId].Value;
    }

    /// <summary>Composes an icon.sp1 sprite with its original per-part palettes and optional native CLUT offset.</summary>
    public PixelImage GetIcon(int index, int paletteOffset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, IconCount);
        if (index is >= 128 and < 140)
        {
            throw new NotSupportedException("Original menu icons 128 through 139 require the current input binding, rather than a static texture sprite.");
        }
        if (!icons.TryGetValue((index, paletteOffset), out PixelImage? image))
        {
            image = DecodeIcon(iconPalettes.Value, iconIndex, index, paletteOffset, resources);
            icons.Add((index, paletteOffset), image);
        }
        return image;
    }

    internal PixelImage? FindPreparedIcon(int index, int paletteOffset) => icons.GetValueOrDefault((index, paletteOffset));

    public (int X, int Y, int Width, int Height) GetIconBounds(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, IconCount);
        return ReadIconBounds(ReadIconParts(iconIndex, index));
    }

    public static NativeMenuArtwork Load(string gameDirectory, ResourceService? resources = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameDirectory);
        using IResourceSource? ownedSource = resources is null ? GameDataSourceFactory.Open(gameDirectory) : null;
        resources ??= new(ownedSource!);
        return Read(resources, eagerPaletteBank: true);
    }

    /// <summary>Loads icon palettes on demand. The consumer must recreate this artwork after a resource publication changes.</summary>
    public static NativeMenuArtwork LoadForCurrentPublication(ResourceService resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return Read(resources, eagerPaletteBank: false);
    }

    private static NativeMenuArtwork Read(ResourceService resources, bool eagerPaletteBank)
    {
        long catalogGeneration = resources.CatalogGeneration;
        IResourceSource provider = resources.GetSource<IResourceSource>()!;
        Lazy<byte[]> faceIndex = new(() =>
        {
            byte[] faces = resources.Read(new ResourceKey("menu/face.sp2"));
            NativeMenuArtworkDataReader.ValidateFaceDirectory(faces);
            return faces;
        });
        byte[] icons = resources.Read(new ResourceKey("menu/icon.sp1"));
        NativeMenuArtworkDataReader.ValidateIconDirectory(icons);
        Lazy<PixelImage>[] characterAtlases = [Atlas("Face_b00.TEX"), Atlas("Face_b01.TEX")];
        Lazy<PixelImage>[] guardianForceAtlases = [Atlas("Gf_big00.TEX"), Atlas("Gf_big01.TEX")];
        Lazy<PixelImage>[] characters = Enumerable.Range(0, CharacterCount).Select(id => Portrait(characterAtlases, id)).ToArray();
        Lazy<PixelImage>[] guardianForces = Enumerable.Range(0, GuardianForceCount).Select(id => Portrait(guardianForceAtlases, 32 + id)).ToArray();
        Lazy<PixelImage> angelo = Portrait(characterAtlases, 15);
        Lazy<PixelImage> chocobo = Portrait(characterAtlases, 14);
        Lazy<PixelImage> griever = Portrait(characterAtlases, 12);
        Lazy<IconPaletteBank> iconPalettes = new(() => ReadIconPaletteBank(resources, eagerPaletteBank));
        if (eagerPaletteBank)
        {
            _ = iconPalettes.Value;
            foreach (Lazy<PixelImage> portrait in characters.Concat(guardianForces).Concat([angelo, chocobo, griever]))
            {
                _ = portrait.Value;
            }
        }
        return new NativeMenuArtwork(characters, guardianForces, angelo, chocobo, griever, iconPalettes, icons, resources, catalogGeneration);

        Lazy<PixelImage> Atlas(string name) => new(() => ReadPortraitAtlas(provider, resources, name));
        Lazy<PixelImage> Portrait(Lazy<PixelImage>[] atlases, int id) => new(() => DecodePortrait(atlases, faceIndex.Value, id, resources));
    }

    private static IconPaletteBank ReadIconPaletteBank(ResourceService resources, bool eager)
    {
        ResourceKey key = new("menu/icon.tex");
        TexFile original = TexFile.Read(resources.Read(key));
        NativeMenuArtworkDataReader.ValidateIconTexture(original);
        IconPaletteBank bank = new(original, (palette, image) => NativeArtworkTexture.ResolveValue(resources, key, image, palette));
        if (eager)
        {
            bank.PrepareAll();
        }
        return bank;
    }

    private sealed class IconPaletteBank(TexFile original, Func<int, PixelImage, TextureValue> resolve)
    {
        private readonly (PixelImage Image, bool IsReplacement)?[] atlases = new (PixelImage, bool)?[original.Palettes.Count];

        public int Count => atlases.Length;
        public int MinimumScale { get; private set; } = 1;

        internal void AdoptPreparedPalettes(IconPaletteBank prepared)
        {
            for (int index = 0; index < atlases.Length; index++)
            {
                atlases[index] ??= prepared.atlases[index];
            }
            MinimumScale = Math.Max(MinimumScale, prepared.MinimumScale);
        }

        public bool HasReplacementControllerPalette
        {
            get
            {
                _ = GetPalette(4);
                return atlases[4]!.Value.IsReplacement;
            }
        }

        public PixelImage GetPalette(int palette)
        {
            if (atlases[palette] is { } cached)
            {
                return cached.Image;
            }
            PixelImage native = original.Decode(palette);
            TextureValue value = resolve(palette, native);
            atlases[palette] = (value.Image, value.IsReplacement);
            return value.Image;
        }

        public void PrepareAll()
        {
            for (int palette = 0; palette < atlases.Length; palette++)
            {
                MinimumScale = Math.Max(MinimumScale, NativeArtworkTexture.Scale(GetPalette(palette), 256, 256));
            }
        }
    }

    /// <summary>Formats the original current ICON.SP1 parts for the separate native PC UI-immediate path.</summary>
    public ImmutableArray<byte> EncodeNativeIconPackets(int index, int x, int y, uint color, int paletteOffset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, IconCount);
        if (index is >= 128 and < 140)
        {
            throw new NotSupportedException("Native4B76A0 icons128..139 require original4A2F80 current input bindings.");
        }
        return NativeMenuIconPackets.Encode4B76A0(ReadIconParts(iconIndex, index), x, y, color, paletteOffset);
    }

    private static PixelImage DecodePortrait(Lazy<PixelImage>[] atlases, ReadOnlySpan<byte> index, int id, ResourceService? resources)
    {
        int count = ReadCount(index);
        if (id >= count)
        {
            throw new InvalidDataException("Original face.sp2 lacks the requested portrait.");
        }
        int offset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(index[(4 + id * 4)..]));
        if (offset < 4 + count * 4 || offset > index.Length - 16 || BinaryPrimitives.ReadUInt32LittleEndian(index[offset..]) != 1)
        {
            throw new InvalidDataException("Original face.sp2 portrait requires one bounded sprite part.");
        }
        ReadOnlySpan<byte> part = index.Slice(offset + 4, 12);
        int x = part[0];
        int y = part[1] & 127;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(part[4..]);
        int height = BinaryPrimitives.ReadUInt16LittleEndian(part[6..]);
        if (width != 32 || height != 48 || x % 32 != 0 || y is not (0 or 48))
        {
            throw new InvalidDataException("Original portrait does not follow the face.sp2 32x48 cell contract.");
        }
        // Original loader 0x4B3D00 cases 9/10 splits each logical 256x128 sheet into two PC 256x256 textures, at twice the sprite resolution.
        PixelImage atlas = atlases[x / 128].Value;
        int scale = NativeArtworkTexture.Scale(atlas, 256, 256);
        PixelImage result = Crop(atlas, x % 128 * 2 * scale, y * 2 * scale, width * 2 * scale, height * 2 * scale);
        return resources?.RegisterTextureImageDependencies(result, [atlas]) ?? result;
    }

    private static PixelImage DecodeIcon(IconPaletteBank palettes, ReadOnlySpan<byte> index, int id, int paletteOffset, ResourceService? resources)
    {
        ReadOnlySpan<byte> parts = ReadIconParts(index, id);
        int count = parts.Length / 8;
        var (left, top, logicalWidth, logicalHeight) = ReadIconBounds(parts);
        int scale = palettes.MinimumScale;
        for (int i = 0; i < count; i++)
        {
            PixelImage atlas = palettes.GetPalette(ReadPaletteIndex(parts.Slice(i * 8, 8), paletteOffset, palettes.Count));
            scale = Math.Max(scale, NativeArtworkTexture.Scale(atlas, 256, 256));
        }
        PixelImage result = new(logicalWidth * scale, logicalHeight * scale);
        HashSet<PixelImage> sources = new(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> part = parts.Slice(i * 8, 8);
            PixelImage atlas = palettes.GetPalette(ReadPaletteIndex(part, paletteOffset, palettes.Count));
            sources.Add(atlas);
            int atlasScale = NativeArtworkTexture.Scale(atlas, 256, 256);
            int x = (unchecked((sbyte)part[5]) - left) * scale;
            int y = (unchecked((sbyte)part[7]) - top) * scale;
            int width = part[4] * scale;
            int height = part[6] * scale;
            if (width == 0 || height == 0 || (part[0] + part[4]) * atlasScale > atlas.Width || (part[1] + part[6]) * atlasScale > atlas.Height)
            {
                throw new InvalidDataException("Original menu icon part leaves its atlas.");
            }
            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++)
                {
                    Rgba32 pixel = atlas[part[0] * atlasScale + column * atlasScale / scale, part[1] * atlasScale + row * atlasScale / scale];
                    if (pixel.A != 0)
                    {
                        result[x + column, y + row] = pixel;
                    }
                }
            }
        }
        return resources?.RegisterTextureImageDependencies(result, sources) ?? result;
    }

    private static int ReadPaletteIndex(ReadOnlySpan<byte> part, int paletteOffset, int paletteCount)
    {
        int palette = ((BinaryPrimitives.ReadUInt16LittleEndian(part[2..]) >> 6) & 15) + paletteOffset;
        if ((uint)palette >= paletteCount)
        {
            throw new ArgumentOutOfRangeException(nameof(paletteOffset), "Menu icon CLUT offset leaves the original texture palettes.");
        }
        return palette;
    }

    private static (int X, int Y, int Width, int Height) ReadIconBounds(ReadOnlySpan<byte> parts)
    {
        int count = parts.Length / 8;
        int left = int.MaxValue;
        int top = int.MaxValue;
        int right = int.MinValue;
        int bottom = int.MinValue;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> part = parts.Slice(i * 8, 8);
            int x = unchecked((sbyte)part[5]);
            int y = unchecked((sbyte)part[7]);
            left = Math.Min(left, x);
            top = Math.Min(top, y);
            right = Math.Max(right, x + part[4]);
            bottom = Math.Max(bottom, y + part[6]);
        }
        return (left, top, right - left, bottom - top);
    }

    private static ReadOnlySpan<byte> ReadIconParts(ReadOnlySpan<byte> index, int id)
    {
        int offset = BinaryPrimitives.ReadUInt16LittleEndian(index[(4 + id * 4)..]);
        int count = BinaryPrimitives.ReadUInt16LittleEndian(index[(6 + id * 4)..]);
        if (count == 0 || offset < 4 + ReadCount(index) * 4 || count > (index.Length - offset) / 8)
        {
            throw new InvalidDataException("Original menu icon lacks bounded sprite parts.");
        }
        return index.Slice(offset, count * 8);
    }

    private static int ReadCount(ReadOnlySpan<byte> index)
    {
        if (index.Length < 4)
        {
            throw new InvalidDataException("Original menu sprite index lacks its count.");
        }
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(index);
        if (count > (index.Length - 4) / 4)
        {
            throw new InvalidDataException("Original menu sprite index table leaves the file.");
        }
        return (int)count;
    }

    private static PixelImage ReadPortraitAtlas(IResourceSource provider, ResourceService resources, string name)
    {
        ResourceKey owner = new("menu/" + name);
        PixelImage image = NativeMenuArtworkDataReader.DecodePortraitAtlas(TexFile.Read(resources.Read(owner)));
        return NativeArtworkTexture.Resolve(provider, owner, image, resources: resources);
    }

    private static PixelImage Crop(PixelImage source, int x, int y, int width, int height)
    {
        PixelImage result = new(width, height);
        for (int row = 0; row < height; row++)
        {
            source.Pixels.AsSpan((y + row) * source.Width + x, width).CopyTo(result.Pixels.AsSpan(row * width, width));
        }
        return result;
    }
}
