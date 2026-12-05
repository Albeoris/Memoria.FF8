using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    private const int EdenLaterFileBank = 0x07D0;
    private const int EdenScrollTileWidth = 32;
    private const int EdenScrollTileHeight = 128;

    internal static IEnumerable<TextureSourceUpload> EdenLaterScrollPages(NativeBattleEffectBinding binding)
    {
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(EdenEffect);
        if (binding.Effect != entry.Effect || binding.Entry != entry.Entry || binding.Initializer != entry.Initializer || binding.CinematicResources is not { } resources)
        {
            yield break;
        }
        ImmutableArray<NativeBattleEffectInitializerAsset> initializers = NativeBattleEffectInitializerPolicy.Assets(binding);
        if (initializers.Length != 2)
        {
            yield break;
        }

        ImmutableArray<byte> program = initializers[0].Data;
        ImmutableArray<NativeBattleEffectHeapAllocation> files = EdenArchiveFiles(entry, resources, initializers);
        NativeBattleWaterScrollPayload lowerLeft = new(30, 416, 384);
        NativeBattleWaterScrollPayload upperRight = new(33, 576, 256);
        bool lowerLeftAuthored = MatchesEdenTileScroll(program.AsSpan(), resources, lowerLeft, instruction: 0x2980, firstRow: 0, step: 4);
        if (lowerLeftAuthored)
        {
            NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
            if (TryQueueEdenTile(ref textures, resources, files, 56, clut: false, new(384, 256, 64, 256)) &&
                TryQueueEdenRawTile(ref textures, program.AsSpan(), resources, files, 0x0798, fileBank: 0, fileSlot: 29, member: 64, new(448, 256, 64, 256)) &&
                TryQueueEdenTile(ref textures, resources, files, 31, clut: false, new(384, 384, 32, 64)) &&
                TryQueueEdenTile(ref textures, resources, files, 30, clut: true, new(320, 251, 256, 1)) &&
                TryQueueEdenTile(ref textures, resources, files, 31, clut: true, new(320, 252, 256, 1)))
            {
                NativeBattleEffectTextureState rowZero = PrepareEdenTileRowZero(textures, resources, files, lowerLeft);
                foreach (TextureSourceUpload upload in RotateEdenTile(rowZero, lowerLeft, 694, 16084, firstRow: 0, step: 4))
                {
                    yield return upload;
                }
                foreach (TextureSourceUpload upload in RotateEdenTile(rowZero, lowerLeft, 182, 16148, firstRow: 0, step: 4))
                {
                    yield return upload;
                }
            }
        }

        if (MatchesEdenTileScroll(program.AsSpan(), resources, upperRight, instruction: 0x2B8C, firstRow: 64, step: 6))
        {
            NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
            if (TryQueueEdenRawTile(ref textures, program.AsSpan(), resources, files, 0x06EA, fileBank: 0, fileSlot: 14, member: 55, new(576, 256, 64, 256)) &&
                TryQueueEdenTile(ref textures, resources, files, 29, clut: false, new(640, 256, 64, 256)) &&
                TryQueueEdenTile(ref textures, resources, files, 33, clut: true, new(320, 254, 256, 1)))
            {
                NativeBattleEffectTextureState rowZero = PrepareEdenTileRowZero(textures, resources, files, upperRight);
                foreach (TextureSourceUpload upload in RotateEdenTile(rowZero, upperRight, 697, 16276, firstRow: 64, step: 6))
                {
                    yield return upload;
                }
            }
        }

        if (lowerLeftAuthored && program.Length >= EdenLaterFileBank + 4 && Word(program.AsSpan(), EdenLaterFileBank) == 0x00B2 && Word(program.AsSpan(), EdenLaterFileBank + 2) == 32)
        {
            NativeBattleEffectTextureState textures = NativeBattleEffectTextureState.FromColdProcess();
            if (TryQueueEdenTile(ref textures, resources, files, 56, clut: false, new(384, 256, 64, 256)) &&
                TryQueueEdenTile(ref textures, resources, files, 31, clut: false, new(384, 384, 32, 64)) &&
                TryQueueEdenRawTile(ref textures, program.AsSpan(), resources, files, 0x082A, fileBank: 32, fileSlot: 40, member: 38, new(480, 256, 32, 256)) &&
                TryQueueEdenRawTile(ref textures, program.AsSpan(), resources, files, 0x0832, fileBank: 32, fileSlot: 41, member: 40, new(448, 256, 32, 256)) &&
                TryQueueEdenRawTile(ref textures, program.AsSpan(), resources, files, 0x0858, fileBank: 32, fileSlot: 45, member: 42, new(384, 256, 64, 128)) &&
                TryQueueEdenTile(ref textures, resources, files, 42, clut: true, new(320, 255, 256, 1)))
            {
                NativeBattleEffectTextureState rowZero = PrepareEdenTileRowZero(textures, resources, files, lowerLeft);
                foreach (TextureSourceUpload upload in RotateEdenTile(rowZero, lowerLeft, 694, 16340, firstRow: 0, step: 4))
                {
                    yield return upload;
                }
            }
        }
    }

    private static bool MatchesEdenTileScroll(ReadOnlySpan<byte> program, NativeBattleCinematicResources resources, NativeBattleWaterScrollPayload payload, int instruction, int firstRow, int step)
    {
        int velocity = instruction + (firstRow == 0 ? 12 : 16);
        if (program.Length < velocity + 4 || Word(program, instruction) != 0x43 || Word(program, instruction + 2) != 21 || Word(program, instruction + 4) != 3 ||
            Word(program, instruction + 6) != payload.TextureId || Word(program, instruction + 8) != payload.DestinationX || Word(program, instruction + 10) != payload.DestinationY ||
            Word(program, velocity) != 0x080B || unchecked((short)Word(program, velocity + 2)) != step * 256)
        {
            return false;
        }
        if (firstRow != 0 && (Word(program, instruction + 12) != 0x080A || Word(program, instruction + 14) != firstRow))
        {
            return false;
        }
        return resources.Rectangle(payload.TextureId, clut: false) is { Width: EdenScrollTileWidth, Height: EdenScrollTileHeight } && resources.BitsPerPixel(payload.TextureId) == 8;
    }

    private static bool TryQueueEdenTile(ref NativeBattleEffectTextureState state, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, int member, bool clut, NativeBattleEffectTextureRectangle expected)
    {
        if (resources.Rectangle(member, clut) != expected)
        {
            return false;
        }
        state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, NativeBattleWater222TexturePair.Resolve(resources, files, member, clut));
        return true;
    }

    private static bool TryQueueEdenRawTile(ref NativeBattleEffectTextureState state, ReadOnlySpan<byte> program, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, int read, int fileBank, int fileSlot, int member, NativeBattleEffectTextureRectangle expected)
    {
        if (program.Length < read + 6 || (uint)fileSlot >= (uint)files.Length)
        {
            return false;
        }
        int opcode = Word(program, read);
        int relativeSlot = (opcode >> 9) & 0x3F;
        if ((opcode & 0x81FF) != 0x8006 || relativeSlot >= 32 || fileBank + relativeSlot != fileSlot || Word(program, read + 2) != 0x8029 || Word(program, read + 4) != member ||
            resources.Rectangle(member, clut: false) != expected || files[fileSlot] is not { } source || source.Data.Length != expected.Width * expected.Height * sizeof(ushort))
        {
            return false;
        }
        state = state.EnqueueRectangle505DF0(expected, source, 0);
        return true;
    }

    private static NativeBattleEffectTextureState PrepareEdenTileRowZero(NativeBattleEffectTextureState state, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectHeapAllocation> files, NativeBattleWaterScrollPayload payload)
    {
        NativeBattleWaterScroll.DrawA9C140(resources, files, payload, 0, 0, write => state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, write.Upload));
        return state.Drain505D20().State;
    }

    private static IEnumerable<TextureSourceUpload> RotateEdenTile(NativeBattleEffectTextureState state, NativeBattleWaterScrollPayload payload, ushort page, ushort clut, int firstRow, int step)
    {
        const int uploadWidth = 256;
        const int uploadHeight = 256;
        const int bytesPerPixel = 4;
        const int pixelsPerWord = 2;
        int tileLeft = (payload.DestinationX - (page & 15) * 64) * pixelsPerWord * bytesPerPixel;
        int tileTop = payload.DestinationY - (page & 16) * 16;
        TextureSourceUpload rowZero = Create(state, page, clut, 0, 0, uploadWidth, uploadHeight, null)!;
        byte[] template = rowZero.ReadPixels(static pixels => pixels.ToArray());
        int current = firstRow;
        do
        {
            int rotation = current;
            yield return new TextureSourceUpload(uploadWidth, uploadHeight, bytesPerPixel, rowZero.NativeMode, (Span<byte> destination) =>
            {
                template.AsSpan().CopyTo(destination);
                CopyEdenTileRotation(template, destination, tileLeft, tileTop, rotation);
            });
            current = (current + step) & (EdenScrollTileHeight - 1);
        }
        while (current != firstRow);
    }

    private static void CopyEdenTileRotation(ReadOnlySpan<byte> template, Span<byte> destination, int tileLeft, int tileTop, int rotation)
    {
        const int rowBytes = 256 * 4;
        const int tileBytes = EdenScrollTileWidth * 2 * 4;
        for (int row = 0; row < EdenScrollTileHeight; row++)
        {
            int sourceStart = (tileTop + ((row + rotation) & (EdenScrollTileHeight - 1))) * rowBytes + tileLeft;
            int destinationStart = (tileTop + row) * rowBytes + tileLeft;
            template.Slice(sourceStart, tileBytes).CopyTo(destination.Slice(destinationStart, tileBytes));
        }
    }
}
