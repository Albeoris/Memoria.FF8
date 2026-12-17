using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private const long ColdFieldByteLimit = 64L * 1024 * 1024;
    private const long RevisitableFieldByteLimit = 128L * 1024 * 1024;
    private readonly Dictionary<int, LinkedListNode<CachedField>> fields = [];
    private readonly LinkedList<CachedField> recentFields = [];
    private CachedField? lastUnpinnedField;
    private long fieldCacheCatalogGeneration = -1;
    private bool disposed;

    /// <summary>Loads a field for synchronous inspection. After eviction, previously obtained texture handles retain their last image.</summary>
    public FieldAssets LoadField(int fieldId)
    {
        try
        {
            return ApplyModelOverrides(GetField(fieldId).Field);
        }
        finally
        {
            TrimFieldCache();
        }
    }

    /// <summary>Reads the geometry and source for field authoring, even when its model resources cannot be decoded.</summary>
    public FieldAssets LoadFieldLayout(int fieldId, out string? modelUnavailableReason)
    {
        try
        {
            FieldAssets field = LoadField(fieldId);
            modelUnavailableReason = null;
            return field;
        }
        catch (Exception exception) when (exception is InvalidDataException or FileNotFoundException or NotSupportedException)
        {
            using AssetTextureScope textures = new(resources, measure: true);
            FieldAssets field = BindFieldTextures(DecodeFieldSource(fieldId, loadModels: false), textures);
            modelUnavailableReason = exception.Message;
            return field;
        }
    }

    /// <summary>Keeps live texture bindings available for as long as a scene or model consumer holds the returned lease.</summary>
    public IDisposable PinField(int fieldId, out FieldAssets field)
    {
        return PinField(fieldId, null, out field);
    }

    internal IDisposable PinField(int fieldId, PreparedField? prepared, out FieldAssets field)
    {
        CachedField entry = GetField(fieldId, prepared);
        entry.Pins++;
        try
        {
            field = ApplyModelOverrides(entry.Field);
            TrimFieldCache();
            return new FieldLease(this, entry);
        }
        catch
        {
            ReleaseField(entry);
            throw;
        }
    }

    /// <summary>Retains a borrowed model's textures while leaving the rest of its source field eligible for eviction.</summary>
    public IDisposable PinFieldModel(int fieldId, int modelId, out FieldModel model)
    {
        FieldAssets field = GetField(fieldId).Field;
        IDisposable? textures = null;
        try
        {
            if ((uint)modelId >= field.Models.Count)
            {
                throw new InvalidDataException($"{field.Name}: missing model {modelId}.");
            }
            FieldModel original = field.Models[modelId];
            model = modelOverrides?.Apply($"field/{field.Name}/{modelId}", original) ?? original;
            IReadOnlyList<TextureKey> ownKeys = (model.Textures as ResourceTextureList)?.LiveTextureKeys ?? [];
            IReadOnlyList<TextureKey> nativeKeys = (model.NativeTextureSource?.Textures as ResourceTextureList)?.LiveTextureKeys ?? [];
            textures = resources.RetainTextures(ownKeys.Concat(nativeKeys));
            TrimFieldCache();
            return textures;
        }
        catch
        {
            textures?.Dispose();
            TrimFieldCache();
            throw;
        }
    }

    /// <summary>Rechecks the cold field budget after texture catalog publication.</summary>
    public void TrimFieldCacheAfterCatalogChange()
    {
        if (fieldCacheCatalogGeneration != resources.CatalogGeneration)
        {
            TrimFieldCache();
        }
    }

    internal (int Count, long ColdBytes, int TextureKeys) FieldCacheUsage => (fields.Count, MeasureColdFieldBytes(), recentFields.Sum(entry => entry.Textures.KeyCount));

    private CachedField GetField(int fieldId, PreparedField? prepared = null)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (fields.TryGetValue(fieldId, out LinkedListNode<CachedField>? node))
        {
            recentFields.Remove(node);
            recentFields.AddLast(node);
            return node.Value;
        }
        if (prepared is not null && (prepared.CatalogGeneration != resources.CatalogGeneration || prepared.Decoded.Field.Id != fieldId))
        {
            prepared = null;
        }
        AssetTextureScope textures = new(resources, measure: true, prepared: prepared?.Textures);
        try
        {
            if (prepared?.ConsumedResources is { } consumed)
            {
                resources.RecordConsumedResources(consumed);
            }
            DecodedField decoded = prepared?.Decoded ?? DecodeFieldSource(fieldId);
            FieldAssets field = BindFieldTextures(decoded, textures);
            textures.CompletePreparedRegistration();
            CachedField entry = new(field, decoded, textures, EstimatePreparedFieldBytes(field), resources.CatalogGeneration);
            fields.Add(fieldId, recentFields.AddLast(entry));
            return entry;
        }
        catch
        {
            textures.Dispose();
            throw;
        }
    }

    internal bool HasCachedField(int fieldId) => fields.ContainsKey(fieldId);

    private void ReleaseField(CachedField entry)
    {
        entry.Pins--;
        if (!disposed)
        {
            if (entry.Pins == 0)
            {
                lastUnpinnedField = entry;
                // A room was in use until its last lease ended, even if another field
                // was inspected while that room was pinned.
                LinkedListNode<CachedField> node = fields[entry.Field.Id];
                recentFields.Remove(node);
                recentFields.AddLast(node);
            }
            TrimFieldCache();
        }
    }

    private long MeasureColdFieldBytes()
    {
        return recentFields.Where(entry => entry.Pins == 0).Sum(entry => entry.BaseBytes + entry.Textures.EstimateBytes());
    }

    private void TrimFieldCache()
    {
        long bytes = MeasureColdFieldBytes();
        // Keep a recently departed room available for a return crossing even when
        // its selected texture pack makes it larger than the inspection cache.
        long limit = lastUnpinnedField is { Pins: 0 } previous && previous.BaseBytes + previous.Textures.EstimateBytes() is > ColdFieldByteLimit and <= RevisitableFieldByteLimit
            ? RevisitableFieldByteLimit : ColdFieldByteLimit;
        LinkedListNode<CachedField>? node = recentFields.First;
        while (bytes > limit && node is not null)
        {
            LinkedListNode<CachedField>? next = node.Next;
            CachedField entry = node.Value;
            if (entry.Pins == 0)
            {
                bytes -= entry.BaseBytes + entry.Textures.EstimateBytes();
                fields.Remove(entry.Field.Id);
                recentFields.Remove(node);
                if (ReferenceEquals(lastUnpinnedField, entry))
                {
                    lastUnpinnedField = null;
                    limit = ColdFieldByteLimit;
                }
                entry.Textures.Dispose();
            }
            node = next;
        }
        fieldCacheCatalogGeneration = resources.CatalogGeneration;
    }

    private void ClearFieldCache()
    {
        foreach (CachedField entry in recentFields)
        {
            entry.Textures.Dispose();
        }
        recentFields.Clear();
        fields.Clear();
        lastUnpinnedField = null;
    }

    private AssetTextureScope? GetFieldTextureScope(FieldAssets field)
    {
        return fields.TryGetValue(field.Id, out LinkedListNode<CachedField>? node) && ReferenceEquals(node.Value.Field.Background, field.Background) ? node.Value.Textures : null;
    }

    // The budget approximates managed payload and per-object overhead. Texture registration
    // accounts for decoded RGBA separately, including replacement planes, mips and animation.
    private static long EstimateFieldBytes(FieldAssets field)
    {
        long bytes = 2048 + field.Jsm.LongLength + field.Cameras.Count * 88L + (field.MovieMask?.Triangles.Count ?? 0) * 36L + field.Walkmesh.Triangles.Count * 44L;
        bytes += field.Messages.Sum(message => 32L + message.Length * 2L);
        HashSet<ushort[]> palettes = new(ReferenceEqualityComparer.Instance);
        foreach (BackgroundTile tile in field.Background)
        {
            bytes += 144;
            if (tile.IndexedSource is { } indexed)
            {
                bytes += indexed.Indices.LongLength;
                if (palettes.Add(indexed.PaletteWords))
                {
                    bytes += indexed.PaletteWords.LongLength * sizeof(ushort);
                }
            }
        }
        foreach (FieldModel model in field.Models)
        {
            bytes += EstimateModelBytes(model);
        }
        if (field.NativeRegistration is { } native)
        {
            bytes += native.One.Data.Length + native.MainCharacters.Sum(source => (long)source.Data.Length);
            bytes += native.Directory.Sum(entry => 96L + 4L * (entry.Textures.Length + entry.RawTextureWords.Length));
            if (native.Loader is { } loader)
            {
                bytes += loader.Program.Data.Length + (loader.Colors?.Data.Length ?? 0);
            }
        }
        return bytes;
    }

    private static long EstimateModelBytes(FieldModel model)
    {
        long bytes = 256 + model.Bones.Count * 8L + model.Vertices.Count * 20L;
        bytes += model.Faces.Sum(face => 120L + 4L * face.Vertices.Length + 8L * face.TextureCoordinates.Length + 16L * (face.VertexColors?.Length ?? 0));
        bytes += model.Animations.Sum(animation => 48L + animation.Frames.Sum(frame => 72L + 12L * frame.Rotations.Count));
        if (model.NativeEyes is { } eyes)
        {
            bytes += eyes.Bank.LongLength + (eyes.Texture?.Words.LongLength ?? 0);
        }
        if (model.NativeParts is { } parts)
        {
            bytes += parts.Parts.Count * 112L + parts.SkinBindings.Count * 48L;
        }
        if (model.NativeTextureSource is { } original)
        {
            bytes += EstimateModelBytes(original);
            if (original.Textures is not ResourceTextureList)
            {
                bytes += original.Textures.Sum(image => (long)image.Width * image.Height * 4);
            }
        }
        return bytes;
    }

    private sealed record CachedField(FieldAssets Field, DecodedField Decoded, AssetTextureScope Textures, long BaseBytes, long DecodedCatalogGeneration)
    {
        public int Pins { get; set; }
    }

    private sealed class FieldLease(GameAssets assets, CachedField entry) : IDisposable
    {
        private GameAssets? owner = assets;
        private CachedField? pinned = entry;

        public void Dispose()
        {
            if (owner is { } current && pinned is { } field)
            {
                owner = null;
                pinned = null;
                current.ReleaseField(field);
            }
        }
    }
}
