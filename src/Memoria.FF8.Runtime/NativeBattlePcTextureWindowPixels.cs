using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>The original indexed/direct texture words retained by a cached PC region before VRAM invalidation.</summary>
public sealed record NativeBattlePcTextureWindowPixels([property: JsonRequired] int X, [property: JsonRequired] int Y, [property: JsonRequired] int Width, [property: JsonRequired] int Height, [property: JsonRequired] ImmutableArray<byte> Data)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<NativeBattleTextureSourceRegion>? LiveTextureSources { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<NativeBattleTextureRegistration>? TextureRegistrations { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<NativeBattleSceneCopyRegion>? SceneCopies { get; init; }
    private static readonly ConditionalWeakTable<object, CaptureBucket> Captures = new();

    private sealed class CaptureBucket
    {
        private const int MaximumCaptures = 128;
        private const int MaximumBytes = 16 * 1024 * 1024;
        private readonly object gate = new();
        private readonly ConcurrentDictionary<(int Row, NativeBattlePrimitiveTextureWindow Rectangle), CaptureEntry> captures = new();
        private readonly ConditionalWeakTable<object, CaptureProvenance> publications = new();
        // Animated regions can cycle through several images. Retain only displaced words,
        // never the old publication or its source metadata, within the same byte budget.
        private const int MaximumDisplacedImages = 32;
        private readonly List<ImmutableArray<byte>> displaced = [];
        private int displacedBytes;
        private int bytes;

        private ImmutableArray<byte> CaptureChangedWords(NativeBattlePcTextureWindowPixels previous, NativeBattleEffectTextureState textures)
        {
            int length = previous.Data.Length;
            byte[] rented = ArrayPool<byte>.Shared.Rent(length);
            try
            {
                Span<byte> words = rented.AsSpan(0, length);
                ReadWords(textures, previous.X, previous.Y, previous.Width, words);
                for (int index = 0; index < displaced.Count; index++)
                {
                    ImmutableArray<byte> candidate = displaced[index];
                    if (words.SequenceEqual(candidate.AsSpan()))
                    {
                        displaced.RemoveAt(index);
                        displacedBytes -= length;
                        return candidate;
                    }
                }
                return ImmutableArray.Create<byte>(words);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private void TrimDisplaced()
        {
            while (displaced.Count > MaximumDisplacedImages || displacedBytes > MaximumBytes - bytes)
            {
                displacedBytes -= displaced[0].Length;
                displaced.RemoveAt(0);
            }
        }

        private sealed class CaptureEntry(NativeBattlePcTextureWindowPixels pixels, CaptureProvenance provenance)
        {
            internal NativeBattlePcTextureWindowPixels Pixels { get; } = pixels;
            internal CaptureProvenance Provenance = provenance;
        }

        private sealed class CaptureProvenance(NativeBattleEffectTextureState textures)
        {
            private readonly WeakReference<NativeBattleVramVersion> publication = new((NativeBattleVramVersion)textures.VramPublicationIdentity);
            private readonly ImmutableArray<NativeBattleTextureSourceRegion>? sources = textures.LiveTextureSources;
            private readonly ImmutableArray<NativeBattleTextureRegistration>? registrations = textures.TextureRegistrations;
            private readonly ImmutableArray<byte>? tail = textures.VramReadTail;
            private readonly ImmutableArray<NativeBattleSceneCopyRegion>? sceneCopies = textures.SceneCopies;

            internal bool Matches(NativeBattleEffectTextureState source)
            {
                return SameArray(sources, source.LiveTextureSources) && SameArray(registrations, source.TextureRegistrations) && SameArray(tail, source.VramReadTail) && SameArray(sceneCopies, source.SceneCopies);
            }

            internal bool HasSamePixels(NativeBattlePcTextureWindowPixels pixels, NativeBattleEffectTextureState source, NativeBattleVramVersion current)
            {
                if (!publication.TryGetTarget(out NativeBattleVramVersion? previous) ||
                    (2 * ((pixels.Y + pixels.Height - 1) * 1024 + pixels.X + pixels.Width) > NativeBattleEffectArena.Length && !SameArray(tail, source.VramReadTail)))
                {
                    return HasSameWords(pixels, source);
                }
                if (ReferenceEquals(previous, current))
                {
                    return true;
                }

                int rowLength = 2 * pixels.Width;
                for (int line = 0; line < pixels.Height; line++)
                {
                    int address = 2 * ((pixels.Y + line) * 1024 + pixels.X);
                    int length = Math.Clamp(NativeBattleEffectArena.Length - address, 0, rowLength);
                    if (length > 0 && !previous.HasSameSpan(current, address, length))
                    {
                        return false;
                    }
                }
                return true;
            }

            internal NativeBattlePcTextureWindowPixels BindProvenance(NativeBattlePcTextureWindowPixels pixels, NativeBattleEffectTextureState source)
            {
                bool sameScenes = SameArray(sceneCopies, source.SceneCopies);
                ImmutableArray<NativeBattleSceneCopyRegion>? visibleCopies = sameScenes ? pixels.SceneCopies : NativeBattleSceneCopyProvenance.Intersect(source.SceneCopies, pixels.X, pixels.Y, pixels.Width, pixels.Height);
                bool sameVisibleCopies = visibleCopies is { } after ? pixels.SceneCopies is { } before && after.AsSpan().SequenceEqual(before.AsSpan()) : pixels.SceneCopies is null;
                if (SameArray(sources, source.LiveTextureSources) && SameArray(registrations, source.TextureRegistrations) && sameVisibleCopies)
                {
                    return pixels;
                }

                NativeBattlePcTextureWindowPixels result = pixels with { LiveTextureSources = source.LiveTextureSources, TextureRegistrations = source.TextureRegistrations, SceneCopies = visibleCopies };
                result.Validate();
                return result;
            }

            private static bool SameArray<T>(ImmutableArray<T>? first, ImmutableArray<T>? second) => first.HasValue == second.HasValue && (!first.HasValue || first.GetValueOrDefault().Equals(second.GetValueOrDefault()));
        }

        internal NativeBattlePcTextureWindowPixels Capture(int row, NativeBattlePrimitiveTextureWindow rectangle, NativeBattleEffectTextureState textures)
        {
            NativeBattleVramVersion publication = (NativeBattleVramVersion)textures.VramPublicationIdentity;
            var key = (row, rectangle);
            // The proof only holds its publication weakly. Captures do not pin historical VRAM versions.
            if (publications.TryGetValue(publication, out CaptureProvenance? proof) && proof.Matches(textures) && captures.TryGetValue(key, out CaptureEntry? exact) && ReferenceEquals(Volatile.Read(ref exact.Provenance), proof))
            {
                return exact.Pixels;
            }
            lock (gate)
            {
                if (!publications.TryGetValue(publication, out proof) || !proof.Matches(textures))
                {
                    proof = new(textures);
                    publications.AddOrUpdate(publication, proof);
                }
                bool found = captures.TryGetValue(key, out CaptureEntry? cached);
                if (cached is not null)
                {
                    CaptureProvenance before = cached.Provenance;
                    if (ReferenceEquals(before, proof))
                    {
                        return cached.Pixels;
                    }
                    // Provenance may change on each ordered scene copy even when the indexed
                    // words are unchanged. Keep those bytes and publish the exact new receipt.
                    if (before.HasSamePixels(cached.Pixels, textures, publication))
                    {
                        NativeBattlePcTextureWindowPixels rebound = before.BindProvenance(cached.Pixels, textures);
                        if (ReferenceEquals(rebound, cached.Pixels))
                        {
                            Volatile.Write(ref cached.Provenance, proof);
                        }
                        else
                        {
                            captures[key] = new(rebound, proof);
                        }
                        return rebound;
                    }
                }
                NativeBattlePcTextureWindowPixels result;
                if (cached is null)
                {
                    result = CaptureUncached(row, rectangle, textures);
                }
                else
                {
                    NativeBattlePcTextureWindowPixels previous = cached.Pixels;
                    ImmutableArray<byte> words = CaptureChangedWords(previous, textures);
                    result = CreateCapture(textures, previous.X, previous.Y, previous.Width, previous.Height, words);
                    displaced.Add(previous.Data);
                    displacedBytes += previous.Data.Length;
                }
                int replacedBytes = cached?.Pixels.Data.Length ?? 0;
                if (result.Data.Length > MaximumBytes)
                {
                    if (found)
                    {
                        captures.TryRemove(key, out _);
                        bytes -= replacedBytes;
                    }
                    return result;
                }
                // One bucket covers all96 full-page rows and a bounded set of additional windows.
                // Eviction drops only cache references; published pixel owners remain immutable.
                if ((!found && captures.Count >= MaximumCaptures) || bytes - replacedBytes > MaximumBytes - result.Data.Length)
                {
                    captures.Clear();
                    displaced.Clear();
                    displacedBytes = 0;
                    bytes = 0;
                    replacedBytes = 0;
                }
                captures[key] = new(result, proof);
                bytes += result.Data.Length - replacedBytes;
                TrimDisplaced();
                return result;
            }
        }
    }

    private static readonly ConditionalWeakTable<NativeBattlePcTextureWindowPixels, object> ValidatedPixels = new();
    private static readonly object ValidationReceipt = new();

    public void Validate()
    {
        ValidatedPixels.GetValue(this, static pixels =>
        {
            pixels.ValidateCore();
            return ValidationReceipt;
        });
    }

    private void ValidateCore()
    {
        NativeBattleTextureCopyHistory.Validate(TextureRegistrations);
        if (X is < 0 or >= 1024 || Y is < 0 or >= 512 || Width is < 1 or > 256 || Height is < 1 or > 256 || Y + Height > 512 || 2 * ((Y + Height - 1) * 1024 + X + Width) > NativeBattleEffectArena.Length + NativeBattleEffectTextureState.PcPageReadTailLength || Data.IsDefault || Data.Length != 2 * Width * Height)
        {
            throw new InvalidDataException("Native cached texture words require their exact bounded physical VRAM rectangle and bytes.");
        }
        if (LiveTextureSources is { } sources)
        {
            if (sources.IsDefault)
            {
                throw new InvalidDataException("Native cached texture provenance requires explicit retained source regions.");
            }
            foreach (NativeBattleTextureSourceRegion source in sources)
            {
                source.Validate();
            }
        }
    }

    public ushort ReadWord(int x, int y)
    {
        if (x < X || x >= X + Width || y < Y || y >= Y + Height)
        {
            throw new InvalidDataException("Native cached texture sample leaves its retained pixel-word rectangle.");
        }
        return BinaryPrimitives.ReadUInt16LittleEndian(Data.AsSpan(2 * ((y - Y) * Width + x - X), 2));
    }

    public void ValidateMapping(int row, NativeBattlePrimitiveTextureWindow rectangle)
    {
        Validate();
        RequireMappingBounds(row, rectangle);
        int pixelsPerWord = 4 >> (row / 32);
        if (X != (row & 15) * 64 + rectangle.X / pixelsPerWord || Y != ((row & 31) >> 4) * 256 + rectangle.Y || Width != (rectangle.X % pixelsPerWord + rectangle.Width + pixelsPerWord - 1) / pixelsPerWord || Height != rectangle.Height)
        {
            throw new InvalidDataException("Native cached pixel words disagree with their page-depth row and crop.");
        }
    }

    public static NativeBattlePcTextureWindowPixels Capture(int row, NativeBattlePrimitiveTextureWindow rectangle, NativeBattleEffectTextureState textures)
    {
        ArgumentNullException.ThrowIfNull(textures);
        RequireMappingBounds(row, rectangle);
        CaptureBucket captures = Captures.GetValue(textures.VramCaptureIdentity, static _ => new());
        return captures.Capture(row, rectangle, textures);
    }

    private static bool HasSameWords(NativeBattlePcTextureWindowPixels captured, NativeBattleEffectTextureState textures)
    {
        Span<byte> row = stackalloc byte[512];
        int count = 2 * captured.Width;
        for (int line = 0; line < captured.Height; line++)
        {
            int address = 2 * ((captured.Y + line) * 1024 + captured.X);
            ReadSourceRow(textures, address, row[..count]);
            if (!row[..count].SequenceEqual(captured.Data.AsSpan(line * count, count)))
            {
                return false;
            }
        }
        return true;
    }

    public static void ReadSourceRow(NativeBattleEffectTextureState textures, int address, Span<byte> destination)
    {
        if (address < 0 || address > NativeBattleEffectArena.Length + NativeBattleEffectTextureState.PcPageReadTailLength - destination.Length)
        {
            throw new InvalidDataException("Native PC texture source read leaves its VRAM and retained trailing window.");
        }
        int known = Math.Clamp(NativeBattleEffectArena.Length - address, 0, destination.Length);
        if (known > 0)
        {
            textures.ReadVramInto(address, destination[..known]);
        }
        if (known < destination.Length)
        {
            ImmutableArray<byte> tail = textures.VramReadTail ?? throw new NotSupportedException("Native full-page capture reaches its unobserved trailing read window; explicitly migrate the standalone state.");
            tail.AsSpan().Slice(address + known - NativeBattleEffectArena.Length, destination.Length - known).CopyTo(destination[known..]);
        }
    }

    public static ushort ReadSourceWord(NativeBattleEffectTextureState textures, int x, int y)
    {
        int index = checked(y * 1024 + x);
        if (x < 0 || y < 0 || index > (NativeBattleEffectArena.Length + NativeBattleEffectTextureState.PcPageReadTailLength) / 2 - 1)
        {
            throw new InvalidDataException("Native PC texture source read leaves its VRAM and retained trailing window.");
        }
        if (index < NativeBattleEffectArena.Length / 2)
        {
            return textures.ReadVramWord(index % 1024, index / 1024);
        }
        Span<byte> bytes = stackalloc byte[2];
        ReadSourceRow(textures, index * 2, bytes);
        return BinaryPrimitives.ReadUInt16LittleEndian(bytes);
    }

    private static void RequireMappingBounds(int row, NativeBattlePrimitiveTextureWindow rectangle)
    {
        if (row is < 0 or >= 96)
        {
            throw new InvalidDataException("Native cached texture capture requires its actual page-depth row.");
        }
        if (rectangle.Width <= 0 || rectangle.Height <= 0)
        {
            throw new InvalidDataException("Native cached texture requires a rectangle with positive dimensions.");
        }
    }

    private static NativeBattlePcTextureWindowPixels CaptureUncached(int row, NativeBattlePrimitiveTextureWindow rectangle, NativeBattleEffectTextureState textures)
    {
        int pixelsPerWord = 4 >> (row / 32);
        int x = (row & 15) * 64 + rectangle.X / pixelsPerWord;
        int y = ((row & 31) >> 4) * 256 + rectangle.Y;
        int width = (rectangle.X % pixelsPerWord + rectangle.Width + pixelsPerWord - 1) / pixelsPerWord;
        byte[] data = new byte[2 * width * rectangle.Height];
        ReadWords(textures, x, y, width, data);
        return CreateCapture(textures, x, y, width, rectangle.Height, ImmutableCollectionsMarshal.AsImmutableArray(data));
    }

    private static void ReadWords(NativeBattleEffectTextureState textures, int x, int y, int width, Span<byte> data)
    {
        int count = 2 * width;
        for (int offset = 0; offset < data.Length; offset += count)
        {
            ReadSourceRow(textures, 2 * (y * 1024 + x), data.Slice(offset, count));
            y++;
        }
    }

    private static NativeBattlePcTextureWindowPixels CreateCapture(NativeBattleEffectTextureState textures, int x, int y, int width, int height, ImmutableArray<byte> data)
    {
        NativeBattlePcTextureWindowPixels result = new(x, y, width, height, data) { LiveTextureSources = textures.LiveTextureSources, TextureRegistrations = textures.TextureRegistrations, SceneCopies = NativeBattleSceneCopyProvenance.Intersect(textures.SceneCopies, x, y, width, height) };
        result.Validate();
        return result;
    }
}
