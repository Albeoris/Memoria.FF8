using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

public sealed partial class DemasterTextureResolver
{
    private const string ModelSheetLayout = "native-battle-model-sheet";
    private const string BodySheetLayout = "native-battle-body-sheet";
    private const string ModelSheetPrefix = "textures/battle.fs/hd_new/";
    private const string BaseModelSheetPrefix = "textures/battle.fs/hd/";
    private static readonly Regex modelSheetOwner = new(@"\Abattle/(?<name>c0m[0-9]{3}|d[0-9a-f][cw][0-9]{3})\.dat\z", RegexOptions.CultureInvariant);
    private static readonly Regex modelSheetTarget = new(@"\Atextures/battle\.fs/hd_new/(?<name>c0m[0-9]{3}|d[0-9a-f][cw][0-9]{3})_(?<row>0|[1-5])\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex baseWeaponSheetTarget = new(@"\Atextures/battle\.fs/hd/d[0-9a-f]w[0-9]{3}_0\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private readonly ConditionalWeakTable<PixelImage, ConditionalWeakTable<PixelImage, Dictionary<ModelAtlasPlacement, WeakReference<Lazy<PixelImage>>>>> modelAtlases = new();
    private readonly record struct ModelAtlasPlacement(int PlaneWidth, int FirstY, int? SecondY);

    private TextureReplacement? ResolveModelSheet(TextureBuildContext context)
    {
        if (!TryModelSheetAddress(context, out string stem, out TextureSourceAddress address))
        {
            return null;
        }
        if (address.Owner.Path.StartsWith("battle/c0m", StringComparison.Ordinal))
        {
            int row = int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
            string prefix = stem[..stem.LastIndexOf('_')];
            string owner = ModelSheetPrefix + Path.GetFileNameWithoutExtension(address.Owner.Path);
            if (owner != prefix && FindBank(owner) is { } declared && MonsterBankLayout(declared) is { } explicitLayout)
            {
                return ResolveDeclaredMonsterAtlas(context, declared, address, row, explicitLayout);
            }
            ModFile? bank = FindBank(prefix);
            if (bank is not null && MonsterBankLayout(bank) is { } layout)
            {
                return ResolveDeclaredMonsterAtlas(context, bank, address, row, layout);
            }

            ModFile? FindBank(string name)
            {
                return WithExtensions($"{name}_{row & ~1}").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
            }
        }
        ModFile? file = ModelSheetPaths(context.Source, stem).SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
        if (file is null)
        {
            RejectUnresolvedMonsterOverlap(stem, address);
            return null;
        }
        ValidateExplicitTextureLayout(file);
        DecodedModImage decoded = ModImageDecoder.Decode(file);
        if (address.Owner.Path[9] == 'c')
        {
            return ResolveBodySheet(context, file, stem, address, decoded);
        }
        if (address.Owner.Path.StartsWith("battle/c0m", StringComparison.Ordinal))
        {
            string prefix = stem[..stem.LastIndexOf('_')];
            ModFile? anchor = WithExtensions($"{prefix}_0").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
            if (anchor is not null)
            {
                ValidateExplicitTextureLayout(anchor);
                PixelImage anchorImage = ReferenceEquals(anchor, file) ? decoded.Image : ModImageDecoder.Decode(anchor).Image;
                int planeWidth = ReferenceMonsterPlaneWidth(address, anchorImage, anchor: true) ?? anchorImage.Width;
                if (planeWidth <= 0 || planeWidth % 128 != 0)
                {
                    throw new ModTextureLoadException(anchor.PackageId, anchor.RelativePath, new InvalidDataException("Monster sheet row zero must anchor a positive integral native plane scale."));
                }
                int row = int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
                bool eyeStrip = HasMonsterEyeStrip(address, prefix, file, anchor, anchorImage);
                if (eyeStrip)
                {
                    planeWidth = anchorImage.Height;
                }
                int firstRow = row & ~1;
                ModFile? first = WithExtensions($"{prefix}_{firstRow}").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
                ModFile? second = WithExtensions($"{prefix}_{firstRow + 1}").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
                if (first is not null && second is not null)
                {
                    return ResolveMonsterAtlas(context, file, address, row, first, second, planeWidth, eyeStrip && row == 0);
                }
                return ResolveMonsterMaterialUpload(context, file, address, decoded, planeWidth, row);
            }
            if (ReferenceMonsterPlaneWidth(address, decoded.Image) is int installedPitch)
            {
                int row = int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
                return ResolveMonsterMaterialUpload(context, file, address, decoded, installedPitch, row);
            }
        }
        if (decoded.Image.Width <= 0 || decoded.Image.Height <= 0 || decoded.Image.Width % address.CanvasWidth != 0 || decoded.Image.Height % address.CanvasHeight != 0 || decoded.Image.Width / address.CanvasWidth != decoded.Image.Height / address.CanvasHeight)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Demaster model sheets require equal positive integral scale over their source canvas."));
        }
        List<PixelImage> levels = [];
        foreach (PixelImage mip in decoded.MipLevels)
        {
            if ((long)address.X * mip.Width % address.CanvasWidth != 0 || (long)address.Y * mip.Height % address.CanvasHeight != 0 || (long)address.Width * mip.Width % address.CanvasWidth != 0 || (long)address.Height * mip.Height % address.CanvasHeight != 0)
            {
                break;
            }
            int x = (int)((long)address.X * mip.Width / address.CanvasWidth);
            int y = (int)((long)address.Y * mip.Height / address.CanvasHeight);
            int width = (int)((long)address.Width * mip.Width / address.CanvasWidth);
            int height = (int)((long)address.Height * mip.Height / address.CanvasHeight);
            if (width <= 0 || height <= 0)
            {
                break;
            }
            PixelImage crop = new(width, height);
            for (int row = 0; row < height; row++)
            {
                mip.Pixels.AsSpan((y + row) * mip.Width + x, width).CopyTo(crop.Pixels.AsSpan(row * width, width));
            }
            levels.Add(crop);
        }
        int scale = decoded.Image.Width / address.CanvasWidth;
        bool weapon = address.Owner.Path[9] == 'w';
        int atlasRow = weapon ? NativeBattleCharacterAtlas.WeaponY : 128 * (int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture) & 1);
        TextureNativeBattleSampling sampling = new(weapon ? TextureNativeBattleAllocation.CharacterAtlas : TextureNativeBattleAllocation.MonsterAtlas, ModelAtlas(128 * scale, (decoded.Image, atlasRow * scale)), address.X * scale, (atlasRow + address.Y) * scale, levels[0].Width, levels[0].Height);
        if (!weapon)
        {
            sampling = sampling with { DescriptorPage = 10 + int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture) / 2 };
        }
        return new(levels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", context.LogicalWidth, context.LogicalHeight, levels.AsReadOnly()) { NativeBattleSampling = sampling };
    }

    private bool HasMonsterEyeStrip(TextureSourceAddress address, string prefix, ModFile current, ModFile anchor, PixelImage image)
    {
        if (!address.ModelRowZeroEyeMotion || anchor.TextureLayout is not null || !anchor.PackageId.Equals(current.PackageId, StringComparison.OrdinalIgnoreCase) ||
            !Path.GetExtension(anchor.RelativePath).Equals(".png", StringComparison.OrdinalIgnoreCase) ||
            image.Height <= 0 || image.Height % 128 != 0 || image.Width != 2L * image.Height)
        {
            return false;
        }
        ModFile? adjacent = WithExtensions($"{prefix}_1").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
        if (adjacent is null || adjacent.TextureLayout is not null || !anchor.PackageId.Equals(adjacent.PackageId, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        PixelImage square = ModImageDecoder.Decode(adjacent).Image;
        return square.Width == image.Height && square.Height == image.Height;
    }

    private static int? ReferenceMonsterPlaneWidth(TextureSourceAddress address, PixelImage image, bool anchor = false)
    {
        if (address.ModelSheetReference is not { ImageWidth: > 0, ImageHeight: > 0, PlaneWidth: > 0 } reference)
        {
            return null;
        }
        int width = anchor && reference.AnchorImageWidth > 0 ? reference.AnchorImageWidth : reference.ImageWidth;
        int height = anchor && reference.AnchorImageHeight > 0 ? reference.AnchorImageHeight : reference.ImageHeight;
        if ((long)image.Width * height != (long)image.Height * width || (long)image.Width * reference.PlaneWidth % width != 0)
        {
            return null;
        }
        int pitch = checked((int)((long)image.Width * reference.PlaneWidth / width));
        return pitch > 0 && pitch % 128 == 0 ? pitch : null;
    }

    private static TextureReplacement ResolveDeclaredMonsterAtlas(TextureBuildContext context, ModFile file, TextureSourceAddress address, int row, TextureLayoutMetadata layout)
    {
        ValidateExplicitTextureLayout(file);
        if (layout.Mode != TextureLayoutMode.WholeNativeAtlas || layout.CanvasWidth != 256 || layout.CanvasHeight != 256)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("The declared monster atlas layout must match its native 256x256 paired canvas."));
        }
        DecodedModImage decoded = ModImageDecoder.Decode(file);
        if (decoded.Image.Width <= 0 || decoded.Image.Height <= 0 || decoded.Image.Width % layout.CanvasWidth != 0 || decoded.Image.Height % layout.CanvasHeight != 0 || decoded.Image.Width / layout.CanvasWidth != decoded.Image.Height / layout.CanvasHeight)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Declared monster atlases require equal positive integral scale over their complete native canvas."));
        }
        int queryY = (row & 1) * 128 + address.Y;
        List<PixelImage> levels = [];
        foreach (PixelImage image in decoded.MipLevels)
        {
            if ((long)address.X * image.Width % layout.CanvasWidth != 0 || (long)queryY * image.Height % layout.CanvasHeight != 0 || (long)address.Width * image.Width % layout.CanvasWidth != 0 || (long)address.Height * image.Height % layout.CanvasHeight != 0)
            {
                break;
            }
            int x = (int)((long)address.X * image.Width / layout.CanvasWidth);
            int y = (int)((long)queryY * image.Height / layout.CanvasHeight);
            int width = (int)((long)address.Width * image.Width / layout.CanvasWidth);
            int height = (int)((long)address.Height * image.Height / layout.CanvasHeight);
            if (width <= 0 || height <= 0)
            {
                break;
            }
            PixelImage crop = new(width, height);
            for (int line = 0; line < height; line++)
            {
                image.Pixels.AsSpan((y + line) * image.Width + x, width).CopyTo(crop.Pixels.AsSpan(line * width, width));
            }
            levels.Add(crop);
        }
        TextureNativeBattleSampling sampling = MonsterSampling(address, row, decoded.Image.Width / 2, new(() => decoded.Image));
        return new(levels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", context.LogicalWidth, context.LogicalHeight, levels.AsReadOnly()) { NativeBattleSampling = sampling };
    }

    private void RejectUnresolvedMonsterOverlap(string stem, TextureSourceAddress address)
    {
        if (!address.Owner.Path.StartsWith("battle/c0m", StringComparison.Ordinal))
        {
            return;
        }
        int row = int.Parse(address.Subresource.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture);
        if ((row & 1) == 0)
        {
            return;
        }
        string prefix = stem[..stem.LastIndexOf('_')];
        ModFile? previous = WithExtensions($"{prefix}_{row - 1}").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
        ModFile? anchor = WithExtensions($"{prefix}_0").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
        if (previous is null || anchor is null)
        {
            return;
        }
        ValidateExplicitTextureLayout(previous);
        ValidateExplicitTextureLayout(anchor);
        PixelImage anchorImage = ModImageDecoder.Decode(anchor).Image;
        int pitch = ReferenceMonsterPlaneWidth(address, anchorImage, anchor: true) ?? anchorImage.Width;
        if (pitch <= 0 || pitch % 128 != 0)
        {
            throw new ModTextureLoadException(anchor.PackageId, anchor.RelativePath, new InvalidDataException("Monster sheet row zero must anchor a positive integral native plane scale."));
        }
        PixelImage image = ModImageDecoder.Decode(previous).Image;
        if ((long)address.X * pitch / 128 < image.Width && (long)(128 + address.Y) * pitch / 128 < image.Height)
        {
            throw new ModTextureLoadException(previous.PackageId, previous.RelativePath, new InvalidDataException("An overlapping monster upload requires its original companion pixels to compose the queried material."));
        }
    }

    private TextureReplacement ResolveMonsterMaterialUpload(TextureBuildContext context, ModFile file, TextureSourceAddress address, DecodedModImage decoded, int planeWidth, int row)
    {
        if (decoded.Image.Width <= 0 || decoded.Image.Height <= 0 || (long)decoded.Image.Width > 2L * planeWidth || (long)decoded.Image.Height > (2L - (row & 1)) * planeWidth)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Monster image copies must fit their native paired atlas allocation."));
        }
        List<PixelImage> levels = CropAnchoredPlane(decoded.MipLevels, address, planeWidth, 0);
        TextureNativeBattleSampling sampling = MonsterSampling(address, row, planeWidth, ModelAtlas(planeWidth, (decoded.Image, (row & 1) * planeWidth)));
        return MonsterReplacement(context, file, address, decoded.Image, planeWidth, levels, sampling);
    }

    private TextureReplacement ResolveMonsterAtlas(TextureBuildContext context, ModFile file, TextureSourceAddress address, int row, ModFile first, ModFile second, int planeWidth, bool eyeStrip)
    {
        ModFile[] files = [first, second];
        foreach (ModFile layer in files)
        {
            ValidateExplicitTextureLayout(layer);
        }
        DecodedModImage[] images = files.Select(ModImageDecoder.Decode).ToArray();
        for (int layer = 0; layer < images.Length; layer++)
        {
            PixelImage image = images[layer].Image;
            if (image.Width <= 0 || image.Height <= 0 || (long)image.Width > 2L * planeWidth || (long)image.Height > (2L - layer) * planeWidth)
            {
                throw new ModTextureLoadException(files[layer].PackageId, files[layer].RelativePath, new InvalidDataException("Monster image copies must fit their native paired atlas allocation."));
            }
        }
        int x = checked(address.X * (planeWidth / 128));
        int y = checked(((row & 1) * 128 + address.Y) * (planeWidth / 128));
        int width = checked(address.Width * (planeWidth / 128));
        int height = checked(address.Height * (planeWidth / 128));
        int mipCount = int.MaxValue;
        for (int layer = 0; layer < images.Length; layer++)
        {
            PixelImage image = images[layer].Image;
            if (x < image.Width && y < (long)layer * planeWidth + image.Height && (long)y + height > (long)layer * planeWidth)
            {
                mipCount = Math.Min(mipCount, images[layer].MipLevels.Count);
            }
        }
        if (mipCount == int.MaxValue)
        {
            mipCount = images[row & 1].MipLevels.Count;
        }
        List<PixelImage> levels = [];
        for (int level = 0; level < mipCount; level++)
        {
            int pitch = Math.Max(1, planeWidth >> level);
            if ((long)address.X * pitch % 128 != 0 || (long)address.Y * pitch % 128 != 0 || (long)address.Width * pitch % 128 != 0 || (long)address.Height * pitch % 128 != 0)
            {
                break;
            }
            int queryX = (int)((long)address.X * pitch / 128);
            int queryY = (row & 1) * pitch + (int)((long)address.Y * pitch / 128);
            int cropWidth = (int)((long)address.Width * pitch / 128);
            int cropHeight = (int)((long)address.Height * pitch / 128);
            if (cropWidth <= 0 || cropHeight <= 0)
            {
                break;
            }
            PixelImage? firstLevel = level < images[0].MipLevels.Count ? images[0].MipLevels[level] : null;
            PixelImage? secondLevel = level < images[1].MipLevels.Count ? images[1].MipLevels[level] : null;
            levels.Add(CropModelPlane(firstLevel, queryX, queryY, cropWidth, cropHeight, secondLevel, pitch));
        }
        TextureNativeBattleSampling sampling = MonsterSampling(address, row, planeWidth, ModelAtlas(planeWidth, (images[0].Image, 0), (images[1].Image, planeWidth)));
        return MonsterReplacement(context, file, address, images[row & 1].Image, planeWidth, levels, sampling, eyeStrip);
    }

    private static TextureReplacement MonsterReplacement(TextureBuildContext context, ModFile file, TextureSourceAddress address, PixelImage image, int planeWidth, List<PixelImage> levels, TextureNativeBattleSampling sampling, bool eyeStrip = false)
    {
        IReadOnlyDictionary<string, PixelImage>? variants = null;
        if ((eyeStrip || address.ModelSheetReference?.HasEyePlanes == true) && image.Width == 2L * planeWidth && image.Height <= planeWidth)
        {
            PixelImage closed = CropAnchoredPlane([image], address, planeWidth, 1)[0];
            variants = new Dictionary<string, PixelImage> { ["eyes-closed"] = closed };
            sampling = sampling with { AlternateXOffset = planeWidth };
        }
        return new(levels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", context.LogicalWidth, context.LogicalHeight, levels.AsReadOnly(), variants) { NativeBattleSampling = sampling };
    }

    private static TextureNativeBattleSampling MonsterSampling(TextureSourceAddress address, int row, int planeWidth, Lazy<PixelImage> atlas)
    {
        int scale = planeWidth / 128;
        return new(TextureNativeBattleAllocation.MonsterAtlas, atlas, address.X * scale, (row & 1) * planeWidth + address.Y * scale, address.Width * scale, address.Height * scale) { DescriptorPage = 10 + row / 2 };
    }

    private Lazy<PixelImage> ModelAtlas(int planeWidth, (PixelImage Image, int Y) first, (PixelImage Image, int Y)? second = null)
    {
        // Distinct material crops can bind the same immutable RGBA allocation. Keep the two decoded sources in their upload order.
        var placements = modelAtlases.GetValue(first.Image, static _ => new()).GetValue(second?.Image ?? first.Image, static _ => []);
        ModelAtlasPlacement placement = new(planeWidth, first.Y, second?.Y);
        lock (placements)
        {
            if (placements.TryGetValue(placement, out var cached) && cached.TryGetTarget(out var existing))
            {
                return existing;
            }
            Lazy<PixelImage> atlas = new(() => BuildModelAtlas(planeWidth, second is { } companion ? [first, companion] : [first]));
            placements[placement] = new(atlas);
            return atlas;
        }
    }

    private static PixelImage BuildModelAtlas(int planeWidth, (PixelImage Image, int Y)[] rows)
    {
        int dimension = checked(planeWidth * 2);
        PixelImage atlas = new(dimension, dimension);
        foreach (var (image, y) in rows)
        {
            for (int line = 0; line < image.Height; line++)
            {
                image.Pixels.AsSpan(line * image.Width, image.Width).CopyTo(atlas.Pixels.AsSpan((y + line) * atlas.Width, image.Width));
            }
        }
        return atlas;
    }

    private static List<PixelImage> CropAnchoredPlane(IReadOnlyList<PixelImage> images, TextureSourceAddress address, int planeWidth, int plane)
    {
        List<PixelImage> levels = [];
        for (int level = 0; level < images.Count; level++)
        {
            PixelImage image = images[level];
            int mipPlaneWidth = Math.Max(1, planeWidth >> level);
            if ((long)address.X * mipPlaneWidth % 128 != 0 || (long)address.Y * mipPlaneWidth % 128 != 0 || (long)address.Width * mipPlaneWidth % 128 != 0 || (long)address.Height * mipPlaneWidth % 128 != 0)
            {
                break;
            }
            int sourceX = plane * mipPlaneWidth + (int)((long)address.X * mipPlaneWidth / 128);
            int sourceY = (int)((long)address.Y * mipPlaneWidth / 128);
            int width = (int)((long)address.Width * mipPlaneWidth / 128);
            int height = (int)((long)address.Height * mipPlaneWidth / 128);
            if (width <= 0 || height <= 0)
            {
                break;
            }
            levels.Add(CropModelPlane(image, sourceX, sourceY, width, height));
        }
        return levels;
    }

    private TextureReplacement ResolveBodySheet(TextureBuildContext context, ModFile file, string stem, TextureSourceAddress address, DecodedModImage decoded)
    {
        string prefix = stem[..stem.LastIndexOf('_')];
        int planeWidth = 0;
        PixelImage?[] pair = new PixelImage?[2];
        for (int row = 0; row < 2; row++)
        {
            ModFile? companion = WithExtensions($"{prefix}_{row}").SelectMany(path => catalog.FindAll(ModFormat.Demaster, path)).FirstOrDefault();
            if (companion is null)
            {
                continue;
            }
            ValidateExplicitTextureLayout(companion);
            PixelImage image = ReferenceEquals(companion, file) ? decoded.Image : ModImageDecoder.Decode(companion).Image;
            pair[row] = image;
            if (image.Width <= 0 || image.Width != image.Height || image.Width % 128 != 0)
            {
                continue;
            }
            if (planeWidth != 0 && planeWidth != image.Width)
            {
                throw new ModTextureLoadException(companion.PackageId, companion.RelativePath, new InvalidDataException("Body sheet rows require the same physical width for each native plane."));
            }
            planeWidth = image.Width;
        }
        if (planeWidth == 0 || decoded.Image.Width != planeWidth && (long)decoded.Image.Width != 2L * planeWidth || decoded.Image.Height <= 0 || decoded.Image.Height > planeWidth)
        {
            throw new ModTextureLoadException(file.PackageId, file.RelativePath, new InvalidDataException("Body sheets require a complete square plane in their source row pair, one or two horizontal planes at that scale, and an upload height within the native row."));
        }
        int planeCount = decoded.Image.Width / planeWidth;
        List<PixelImage> levels = CropBodyPlane(decoded.MipLevels, address, planeCount, 0);
        IReadOnlyDictionary<string, PixelImage>? variants = planeCount == 2 ? new Dictionary<string, PixelImage> { ["eyes-closed"] = CropBodyPlane([decoded.Image], address, planeCount, 1)[0] } : null;
        TextureNativeBattleSampling? sampling = null;
        int pitch = planeWidth;
        int scale = pitch / 128;
        int selectedRow = stem[^1] - '0';
        if (pair.All(image => image is null || image.Width <= pitch * 2 && image.Height <= pitch))
        {
            Lazy<PixelImage> atlas = pair[0] is { } top ? ModelAtlas(pitch, (top, 0), pair[1] is { } bottom ? (bottom, pitch) : null) : ModelAtlas(pitch, (pair[1]!, pitch));
            sampling = new(TextureNativeBattleAllocation.CharacterAtlas, atlas, address.X * scale, selectedRow * pitch + address.Y * scale, levels[0].Width, levels[0].Height) { AlternateXOffset = variants is null ? null : pitch };
        }
        return new(levels[0], $"{file.PackageId}/{file.RelativePath}@{file.Revision}", context.LogicalWidth, context.LogicalHeight, levels.AsReadOnly(), variants) { NativeBattleSampling = sampling };
    }

    private static List<PixelImage> CropBodyPlane(IReadOnlyList<PixelImage> images, TextureSourceAddress address, int planeCount, int plane)
    {
        List<PixelImage> levels = [];
        foreach (PixelImage image in images)
        {
            if (image.Width % planeCount != 0)
            {
                break;
            }
            int planeWidth = image.Width / planeCount;
            if ((long)address.X * planeWidth % 128 != 0 || (long)address.Y * planeWidth % 128 != 0 || (long)address.Width * planeWidth % 128 != 0 || (long)address.Height * planeWidth % 128 != 0)
            {
                break;
            }
            int sourceX = plane * planeWidth + (int)((long)address.X * planeWidth / 128);
            int sourceY = (int)((long)address.Y * planeWidth / 128);
            int width = (int)((long)address.Width * planeWidth / 128);
            int height = (int)((long)address.Height * planeWidth / 128);
            if (width <= 0 || height <= 0)
            {
                break;
            }
            levels.Add(CropModelPlane(image, sourceX, sourceY, width, height));
        }
        return levels;
    }

    private static PixelImage CropModelPlane(PixelImage? first, int x, int y, int width, int height, PixelImage? second = null, int secondY = 0)
    {
        // Native sampling can use the full atlas directly, leaving this isolated material image unused.
        PixelImage image = PixelImage.FromDeferredPixels(width, height, () =>
        {
            Rgba32[] pixels = new Rgba32[checked(width * height)];
            CopyLayer(first, 0, pixels);
            CopyLayer(second, secondY, pixels);
            return pixels;
        });
        return TextureImageMemory.RegisterDeferredSources(image, first, second);

        void CopyLayer(PixelImage? layer, int layerY, Rgba32[] pixels)
        {
            if (layer is null)
            {
                return;
            }
            int top = Math.Max(y, layerY);
            int bottom = Math.Min(y + height, layerY + layer.Height);
            int copyWidth = Math.Min(width, layer.Width - x);
            if (copyWidth <= 0 || top >= bottom)
            {
                return;
            }
            ReadOnlySpan<Rgba32> source = layer.Pixels;
            for (int line = top; line < bottom; line++)
            {
                source.Slice((line - layerY) * layer.Width + x, copyWidth).CopyTo(pixels.AsSpan((line - y) * width, copyWidth));
            }
        }
    }

    private static bool TryModelSheetAddress(TextureBuildContext context, out string stem, out TextureSourceAddress address)
    {
        stem = "";
        address = context.NativeSheet!;
        if (context.Layout != "classic-battle" || !HasLayout(context.Source, ModelSheetLayout) || address is null || address.Owner != context.Key.Owner || address.Palette != 0 || context.Key.Palette != 0 || address.Width != context.LogicalWidth || address.Height != context.LogicalHeight || address.Width <= 0 || address.Height <= 0 || address.X < 0 || address.Y < 0 || (long)address.X + address.Width > address.CanvasWidth || (long)address.Y + address.Height > address.CanvasHeight || address.CanvasWidth != 128)
        {
            return false;
        }
        Match owner = modelSheetOwner.Match(address.Owner.Path);
        string member = context.Key.Subresource;
        if (!owner.Success || !member.StartsWith("texture/", StringComparison.Ordinal) || !TryNonnegative(member[8..], out int index) || member != $"texture/{index}" || !address.Subresource.StartsWith("row/", StringComparison.Ordinal) || !TryNonnegative(address.Subresource[4..], out int row) || address.Subresource != $"row/{row}")
        {
            return false;
        }
        string name = owner.Groups["name"].Value;
        if (!SupportsModelSheetName(context.Source, name) || !ValidModelSheetRow(name, row) || address.CanvasHeight != (name[2] == 'w' ? NativeBattleCharacterAtlas.WeaponHeight : 128))
        {
            return false;
        }
        // A monster DAT can use another monster's, a character's or a summon's images.
        // Keep the DAT as the material owner and resolve the entire bank by its source name.
        if (name.StartsWith("c0m", StringComparison.Ordinal) && address.ModelSheetReference?.ImageName is { } imageName)
        {
            name = imageName;
        }
        stem = $"{ModelSheetPrefix}{name}_{row}";
        return true;
    }

    private static bool IsModelSheetTarget(ResourceSourceDescriptor source, string stem)
    {
        if (source.Edition == GameDataEdition.Remastered && baseWeaponSheetTarget.IsMatch(stem))
        {
            return true;
        }
        Match match = modelSheetTarget.Match(stem);
        return match.Success && SupportsModelSheetName(source, match.Groups["name"].Value) && ValidModelSheetRow(match.Groups["name"].Value, match.Groups["row"].Value[0] - '0');
    }

    private static IReadOnlyList<string> ModelSheetPaths(ResourceSourceDescriptor source, string stem)
    {
        string name = stem[ModelSheetPrefix.Length..];
        if (source.Edition == GameDataEdition.Remastered && name[2] == 'w')
        {
            return WithExtensions(stem).Concat(WithExtensions(BaseModelSheetPrefix + name)).ToArray();
        }
        return WithExtensions(stem);
    }

    private static bool SupportsModelSheetName(ResourceSourceDescriptor source, string name)
    {
        return char.ToLowerInvariant(name[0]) != 'd' || char.ToLowerInvariant(name[2]) != 'c' || HasLayout(source, BodySheetLayout);
    }

    private static bool IsModelSheetFamily(string stem)
    {
        return stem.StartsWith(ModelSheetPrefix + "c0m", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(stem, @"\Atextures/battle\.fs/(?:hd_new/d[0-9a-f][cw]|hd/d[0-9a-f]w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    private static bool ValidModelSheetRow(string name, int row)
    {
        return row >= 0 && row <= (name.StartsWith("c0m", StringComparison.OrdinalIgnoreCase) ? 5 : char.ToLowerInvariant(name[2]) == 'w' ? 0 : 1);
    }
}
