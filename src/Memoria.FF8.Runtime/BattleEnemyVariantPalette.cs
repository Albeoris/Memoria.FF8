using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed record BattleEnemyVariantPalette(int Model, uint SourcePaletteDigest, ImmutableArray<ushort> Colors);

public static class BattleEnemyVariantPalettes
{
    public static NativeBattleGraphicsResource Apply(NativeBattleGraphicsResource resource, int model, IReadOnlyList<BattleEnemyVariantPalette> replacements)
    {
        if (resource.BodyTexturePack is not { } body || resource.ModelLoadSources is not { } sources)
        {
            throw new InvalidDataException("A battle enemy palette requires its installed body texture pack and DAT.");
        }
        ImmutableArray<BattleEnemyVariantPalette> selected = replacements.Where(item => item.Model == model).ToImmutableArray();
        return resource with
        {
            BodyTexturePack = body with { Data = ApplyPack(body.Data.AsSpan(), selected) },
            ModelLoadSources = sources.Select(source => source.ModelId == model + 16 && !source.Linked ? ApplyDat(source, selected) : source).ToImmutableArray()
        };
    }

    private static NativeBattleModelDatSource ApplyDat(NativeBattleModelDatSource source, ImmutableArray<BattleEnemyVariantPalette> replacements)
    {
        int textureStart = source.Section(10);
        int textureLength = source.Section(11) - textureStart;
        byte[] bytes = source.Bytes.ToArray();
        ApplyPack(source.Bytes.AsSpan(textureStart, textureLength), replacements).AsSpan().CopyTo(bytes.AsSpan(textureStart, textureLength));
        return source with { Bytes = bytes.ToImmutableArray() };
    }

    internal static ImmutableArray<byte> ApplyPack(ReadOnlySpan<byte> original, ImmutableArray<BattleEnemyVariantPalette> replacements)
    {
        if (original.Length < 4)
        {
            throw new InvalidDataException("A battle enemy texture pack has no image directory.");
        }
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(original);
        if (count > 64 || 4 + 4 * count > original.Length)
        {
            throw new InvalidDataException("A battle enemy texture pack has an invalid image directory.");
        }
        byte[] result = original.ToArray();
        for (int index = 0; index < count; index++)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(original[(4 + 4 * index)..]);
            if (offset < 4 + 4 * count || offset > original.Length - 8 || BinaryPrimitives.ReadUInt32LittleEndian(original[offset..]) != 16)
            {
                throw new InvalidDataException("A battle enemy texture pack references an invalid TIM image.");
            }
            if ((original[offset + 4] & 8) == 0)
            {
                continue;
            }
            if (offset > original.Length - 20)
            {
                throw new InvalidDataException("A battle enemy TIM palette has no complete header.");
            }
            int width = BinaryPrimitives.ReadUInt16LittleEndian(original[(offset + 16)..]);
            int height = BinaryPrimitives.ReadUInt16LittleEndian(original[(offset + 18)..]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(original[(offset + 8)..]);
            long colors = (long)width * height;
            if (colors is < 1 or > 4096 || length != 12 + colors * 2 || length > original.Length - offset - 8)
            {
                throw new InvalidDataException("A battle enemy TIM palette has an invalid color bank.");
            }
            int start = offset + 20;
            ReadOnlySpan<byte> source = original.Slice(start, (int)colors * 2);
            uint digest = SourceDigest(source);
            BattleEnemyVariantPalette? replacement = replacements.SingleOrDefault(item => item.SourcePaletteDigest == digest && item.Colors.Length == colors);
            if (replacement is not null)
            {
                for (int color = 0; color < colors; color++)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(start + color * 2), replacement.Colors[color]);
                }
                continue;
            }
            RotateChannels(source, result.AsSpan(start, source.Length));
        }
        return result.ToImmutableArray();
    }

    private static uint SourceDigest(ReadOnlySpan<byte> colors)
    {
        uint digest = 2166136261;
        foreach (byte value in colors)
        {
            digest = unchecked((digest ^ value) * 16777619u);
        }
        return digest;
    }

    private static void RotateChannels(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        for (int index = 0; index < source.Length; index += 2)
        {
            ushort color = BinaryPrimitives.ReadUInt16LittleEndian(source[index..]);
            ushort rotated = (ushort)((color & 0x8000) | (color & 31) << 10 | color >> 5 & 1023);
            BinaryPrimitives.WriteUInt16LittleEndian(destination[index..], rotated);
        }
    }
}
