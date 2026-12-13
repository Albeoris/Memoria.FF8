using System.Buffers.Binary;
using System.Reflection.PortableExecutable;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Remastered;

public sealed partial class RemasteredGameDataSource
{
    private sealed record ImageBinding(string Path, bool EyeVariants, TextureNativeBattleAllocation? BattleAllocation = null, int AtlasY = 0, int? DescriptorPage = null, string? CompanionPath = null);
    private readonly Dictionary<TextureKey, ImageBinding> imageBindings = [];
    private readonly FieldModelSheetCache<(ImageBinding Binding, int Width, int Height, long Revision)> modelSheets = new();
    private string[]? fieldNames;
    private Dictionary<uint, double>? modelVertexDivisors;

    private bool UsesAlphaObject(ResourceKey owner)
    {
        string[] parts = owner.Path.Split('/');
        if (parts.Length != 3 || parts[0] != "field")
        {
            return false;
        }
        if (fieldNames is null)
        {
            ResourceContent maps = Find(new ResourceKey("field/mapdata/maplist")) ?? throw new InvalidDataException("The field catalog is unavailable.");
            using Stream stream = maps.OpenRead();
            fieldNames = System.Text.Encoding.ASCII.GetString(Read(stream)).Replace("\r", "").Split('\n');
        }
        return NativeFieldModelTextureSheets.Variant("o006", Array.IndexOf(fieldNames, parts[1])) == "alpha";
    }

    public IReadOnlyList<FieldModel> ReadModels(ResourceKey owner, byte[] one, Func<string, byte[]> mainCharacter, Action<NativeFieldOneModelEntry>? retainEntry = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return FieldModelReader.Read(one, mainCharacter, retainEntry).Select((model, index) => PrepareFieldModel(owner, model, index)).ToArray();
    }

    public FieldModel ReadModel(ResourceKey owner, byte[] one, Func<string, byte[]> mainCharacter, int index)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return PrepareFieldModel(owner, FieldModelReader.ReadSingle(one, mainCharacter, index), index);
    }

    private FieldModel PrepareFieldModel(ResourceKey owner, FieldModel sourceModel, int index)
    {
        FieldModel model = NormalizeModelVertices(sourceModel);
        if (model.Name.Length < 4)
        {
            throw new InvalidDataException("A field model has no complete logical name.");
        }
        string name = model.Name[..4].ToLowerInvariant();
        if (name[0] == 'c')
        {
            name = "n" + name[1..];
        }
        if (name == "o006" && UsesAlphaObject(owner))
        {
            model = model with { TextureSourceVariant = "alpha" };
        }
        for (int texture = 0; texture < model.Textures.Count; texture++)
        {
            if (texture >= model.TextureRegions.Count)
            {
                throw new NotSupportedException("A field model texture has no source rectangle metadata.");
            }
            // HD suffixes identify source materials; TIM rectangles identify their VRAM allocation.
            string stem = $"{name}_{texture}" + (name == "o006" && UsesAlphaObject(owner) ? "_alpha" : "");
            string preferred = $"textures/field.fs/field_hd_new/{stem}.png";
            string fallback = $"textures/field.fs/field_hd/{stem}.png";
            string? path = Contains(preferred) ? preferred : Contains(fallback) ? fallback : null;
            TextureKey key = new(owner, $"model/{index}/texture/{texture}");
            if (path is not null)
            {
                imageBindings[key] = new ImageBinding(path, true);
            }
            else
            {
                imageBindings.Remove(key);
            }
        }
        return model;
    }

    private FieldModel NormalizeModelVertices(FieldModel model)
    {
        if (model.Name.Length < 4 || model.Name.Skip(1).Take(3).Any(character => character is < '0' or > '9'))
        {
            throw new InvalidDataException("A field model has no native four-character identity.");
        }
        uint identity = checked((uint)(model.Name[0] * 1000 + (model.Name[1] - '0') * 100 + (model.Name[2] - '0') * 10 + model.Name[3] - '0'));
        modelVertexDivisors ??= ReadModelVertexDivisors();
        double divisor = modelVertexDivisors.GetValueOrDefault(identity, 1d);
        if (divisor == 1d)
        {
            return model;
        }
        // Native precision correction divides local coordinates before bone rotation and translation.
        return model with { Vertices = model.Vertices.Select(vertex => vertex with { Position = new((float)(vertex.Position.X / divisor), (float)(vertex.Position.Y / divisor), (float)(vertex.Position.Z / divisor)) }).ToArray() };
    }

    private Dictionary<uint, double> ReadModelVertexDivisors()
    {
        using FileStream file = OpenAuthenticatedRuntimeCode();
        using PEReader image = new(file);
        const uint address = 0x11771CE8;
        const int recordCount = 142;
        byte[] records = image.GetSectionData(checked((int)(address - image.PEHeaders.PEHeader!.ImageBase))).GetContent(0, recordCount * 16).ToArray();
        Dictionary<uint, double> result = [];
        for (int index = 0; index < recordCount; index++)
        {
            ReadOnlySpan<byte> record = records.AsSpan(index * 16, 16);
            uint identity = BinaryPrimitives.ReadUInt32LittleEndian(record);
            double divisor = BitConverter.ToDouble(record[8..]);
            if (identity == uint.MaxValue)
            {
                if (index != recordCount - 1 || divisor != 1d)
                {
                    throw new InvalidDataException("Native field model precision table has an invalid terminating default.");
                }
                return result;
            }
            if (!double.IsFinite(divisor) || divisor <= 0 || !result.TryAdd(identity, divisor))
            {
                throw new InvalidDataException("Native field model precision table has an invalid identity or divisor.");
            }
        }
        throw new InvalidDataException("Native field model precision table has no terminating default.");
    }

    public BattleModel ReadModel(ResourceKey owner, byte[] content)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        string name = Path.GetFileNameWithoutExtension(owner.Path);
        BattleModel model = BattleResourceReader.ReadModel(Path.GetFileName(owner.Path), SelectBattleModelBytes(owner, content));
        ClearBattleImageBindings(owner);
        model = BindBattleMonsterImages(owner, name, model);
        if (name.Length == 6 && name[0] == 'd' && name[2] == 'c')
        {
            string preferred = $"textures/battle.fs/hd_new/{name}";
            string fallback = $"textures/battle.fs/hd/{name}";
            string? stem = Contains(preferred + "_0.png") && Contains(preferred + "_1.png") ? preferred : Contains(fallback + "_0.png") && Contains(fallback + "_1.png") ? fallback : null;
            if (stem is not null)
            {
                for (int texture = 0; texture < model.Textures.Count; texture++)
                {
                    int row = model.TextureRegions[texture].Y / 128 & 1;
                    imageBindings[new TextureKey(owner, $"texture/{texture}")] = new ImageBinding($"{stem}_{row}.png", true, TextureNativeBattleAllocation.CharacterAtlas, row * 384, CompanionPath: $"{stem}_{1 - row}.png");
                }
            }
        }
        return model;
    }

    public bool CanCacheMissing(TextureBuildContext context)
    {
        // These keys are separate from the model bindings populated during asset loading.
        return context.Layout switch
        {
            "native-effect-texture" => context.Key.Subresource.StartsWith("effect/", StringComparison.Ordinal),
            "native-pc-texture-upload" => context.Key.Subresource.StartsWith("upload/", StringComparison.Ordinal),
            "native-battle-gf-atlas" => context.Key.Subresource.StartsWith("atlas/", StringComparison.Ordinal),
            _ => false
        };
    }

    public TextureReplacement? Resolve(TextureBuildContext context)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (context.Layout == "native-battle-gf-atlas")
        {
            return ResolveStockGfAtlas(context);
        }
        if (UseAuthoredBattleTexture(context))
        {
            return null;
        }
        if (ResolveArtwork(context) is { } artwork)
        {
            return artwork;
        }
        ImageBinding? binding = FieldModelImageBinding(context);
        if (binding is null && !imageBindings.TryGetValue(context.Key, out binding))
        {
            return null;
        }
        ExternalFile file = FindExternalFile(binding.Path) ?? throw new FileNotFoundException($"Mounted resource '{binding.Path}' is unavailable.");
        TextureReplacement Prepare() => ReadModelSheet(binding, file, context.LogicalWidth, context.LogicalHeight);
        TextureReplacement replacement = context.Layout is "classic-field-model" or "classic-battle"
            ? modelSheets.Read((binding, context.LogicalWidth, context.LogicalHeight, file.Revision), Prepare)
            : Prepare();
        if (context.Layout == "classic-battle")
        {
            PixelImage image = CopyModelImage(replacement.Image);
            IReadOnlyDictionary<string, PixelImage>? variants = replacement.Variants?.ToDictionary(pair => pair.Key, pair => CopyModelImage(pair.Value));
            replacement = replacement with { Image = image, MipLevels = [image], Variants = variants };
        }
        return replacement with { Provenance = $"{Descriptor.Id}:{context.Key}" };
    }

    private static PixelImage CopyModelImage(PixelImage image) => new(image.Width, image.Height, image.Pixels.ToArray());

    private TextureReplacement ReadModelSheet(ImageBinding binding, ExternalFile file, int logicalWidth, int logicalHeight)
    {
        using Stream stream = file.OpenRead();
        DecodedTextureImage decoded = TextureImageDecoder.Decode(Read(stream), binding.Path);
        PixelImage image = decoded.Image;
        IReadOnlyDictionary<string, PixelImage>? variants = null;
        const int nativeScale = 3;
        const int nativeRowWidth = NativeBattleModelPlaneWidth;
        int width = checked(logicalWidth * nativeScale);
        int height = checked(logicalHeight * nativeScale);
        if (width != nativeRowWidth || image.Width is not (nativeRowWidth or nativeRowWidth * 2) || image.Height > nativeRowWidth)
        {
            throw new NotSupportedException($"The selected model image {binding.Path} ({image.Width}x{image.Height}) does not fit the native texture row {logicalWidth}x{logicalHeight} at scale {nativeScale}.");
        }
        if (binding.EyeVariants && image.Width == nativeRowWidth * 2)
        {
            variants = new Dictionary<string, PixelImage> { ["eyes-closed"] = RowPlane(image, nativeRowWidth, width, height) };
        }
        TextureNativeBattleSampling? sampling = null;
        if (binding.BattleAllocation is { } allocation)
        {
            PixelImage decodedImage = image;
            Lazy<PixelImage> atlas = new(() => ReadBattleModelAtlas(binding, decodedImage));
            sampling = new(allocation, atlas, 0, binding.AtlasY, width, height) { DescriptorPage = binding.DescriptorPage, AlternateXOffset = variants is null ? null : nativeRowWidth };
        }
        image = RowPlane(image, 0, width, height);
        return new TextureReplacement(image, file.Origin, logicalWidth, logicalHeight, [image], variants) { NativeBattleSampling = sampling };
    }

    private PixelImage ReadBattleModelAtlas(ImageBinding binding, PixelImage selected)
    {
        const int atlasSize = 768;
        const int rowHeight = NativeBattleModelPlaneWidth;
        PixelImage atlas = new(atlasSize, atlasSize);
        CopyRow(selected, binding.AtlasY);
        if (binding.CompanionPath is { } companionPath && FindExternalFile(companionPath) is { } companion)
        {
            using Stream stream = companion.OpenRead();
            CopyRow(TextureImageDecoder.Decode(Read(stream), companionPath).Image, rowHeight - binding.AtlasY);
        }
        return atlas;

        void CopyRow(PixelImage image, int y)
        {
            if (image.Width > atlasSize || image.Height > Math.Min(rowHeight, atlasSize - y))
            {
                throw new InvalidDataException("The selected battle image leaves its native atlas allocation.");
            }
            for (int row = 0; row < image.Height; row++)
            {
                image.Pixels.AsSpan(row * image.Width, image.Width).CopyTo(atlas.Pixels.AsSpan((y + row) * atlas.Width, image.Width));
            }
        }
    }

    private static PixelImage RowPlane(PixelImage source, int x, int width, int height)
    {
        if (x == 0 && source.Width == width && source.Height == height)
        {
            return source;
        }
        // Native uploads each image into a fixed atlas row. Unuploaded GL storage is unspecified;
        // the managed backing allocation uses transparent pixels for that uncovered area.
        Rgba32[] pixels = new Rgba32[checked(width * height)];
        for (int row = 0; row < Math.Min(source.Height, height); row++)
        {
            source.Pixels.AsSpan(row * source.Width + x, width).CopyTo(pixels.AsSpan(row * width));
        }
        return new PixelImage(width, height, pixels);
    }
}
