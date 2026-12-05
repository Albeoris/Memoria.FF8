using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    internal const ushort EdenEffect = 206;
    private const int EdenPageX = 640;
    private const int EdenPageY = 256;
    private const int EdenEdgeBytes = 2 * 64;

    internal static ImmutableArray<byte> CaptureEdenOpeningEdge(NativeBattleEffectTextureState entryTextures)
    {
        byte[] edge = new byte[EdenEdgeBytes];
        entryTextures.ReadVramInto(2 * (511 * 1024 + EdenPageX), edge);
        return ImmutableArray.CreateRange(edge);
    }

    internal static IReadOnlyList<TextureSourceUpload> EdenOpeningPages(NativeBattleEffectBinding binding, ImmutableArray<byte> retainedEdge)
    {
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(EdenEffect);
        if (binding.Effect != entry.Effect || binding.Entry != entry.Entry || binding.Initializer != entry.Initializer || binding.CinematicResources is not { } resources || retainedEdge.IsDefaultOrEmpty || retainedEdge.Length != EdenEdgeBytes)
        {
            return [];
        }

        ImmutableArray<NativeBattleEffectInitializerAsset> initial = NativeBattleEffectInitializerPolicy.Assets(binding);
        if (initial.Length != 2)
        {
            return [];
        }
        int[] pixels = [5, 6, 18, 19, 20];
        int[] cluts = [18, 19, 20];
        NativeBattleEffectTextureRectangle[] rectangles = [new(EdenPageX + 64, EdenPageY, 64, 128), new(EdenPageX + 64, EdenPageY + 128, 64, 128), new(EdenPageX, EdenPageY, 64, 85), new(EdenPageX, EdenPageY + 85, 64, 85), new(EdenPageX, EdenPageY + 170, 64, 85)];
        for (int i = 0; i < pixels.Length; i++)
        {
            int member = pixels[i];
            if (resources.Rectangle(member, clut: false) != rectangles[i] || resources.BitsPerPixel(member) != 8)
            {
                return [];
            }
        }
        ImmutableArray<NativeBattleEffectVramCopy> copies = ReadEdenAnimatedCopies(initial[0].Data.AsSpan(), resources, rectangles[1]);
        if (copies.IsEmpty)
        {
            return [];
        }

        ImmutableArray<NativeBattleEffectHeapAllocation> files = EdenArchiveFiles(entry, resources, initial);
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
        // The three left-hand members cover 255 rows. Preserve the final row from the entry's VRAM owner.
        state = state.EnqueueRectangle505DF0(new(EdenPageX, 511, 64, 1), new("retained-native-vram-edge", retainedEdge), 0);
        foreach (int member in pixels)
        {
            state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, NativeBattleWater222TexturePair.Resolve(resources, files, member, clut: false));
        }
        foreach (int member in cluts)
        {
            NativeBattleEffectTextureRectangle palette = resources.Rectangle(member, clut: true);
            if (palette.X != 320 || palette.Y != 264 - member || palette.Width != 256 || palette.Height != 1)
            {
                return [];
            }
            state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, NativeBattleWater222TexturePair.Resolve(resources, files, member, clut: true));
        }
        state = state.Drain505D20().State;

        List<TextureSourceUpload> uploads = [];
        const ushort page = (EdenPageX >> 6) | ((EdenPageY & 256) >> 4) | 128;
        foreach (NativeBattleEffectVramCopy copy in copies)
        {
            state = state.EnqueueCopy505EB0(copy.SourceX, copy.SourceY, copy.Width, copy.Height, copy.DestinationX, copy.DestinationY).Drain505D20().State;
            foreach (int member in cluts)
            {
                NativeBattleEffectTextureRectangle palette = resources.Rectangle(member, clut: true);
                ushort clut = (ushort)((palette.X >> 4) | (palette.Y << 6));
                uploads.Add(Create(state, page, clut, 0, 0, 256, 256, null)!);
            }
        }
        return uploads;
    }

    private static ImmutableArray<NativeBattleEffectVramCopy> ReadEdenAnimatedCopies(ReadOnlySpan<byte> original, NativeBattleCinematicResources resources, NativeBattleEffectTextureRectangle patchOwner)
    {
        const int copyCommand = 0x1338;
        if (original.Length < copyCommand + 8 || (Word(original, copyCommand) & 0x1FF) != 0xB8)
        {
            return [];
        }
        int selector = Word(original, copyCommand + 2);
        int index = Word(original, copyCommand + 4);
        int period = Word(original, copyCommand + 6);
        if (selector != 1 || index != 2 || period != 14 || resources.ReadStatic(resources.TextureProfile.InitializationAddress + resources.InitializationOffset(0x10) + (uint)selector, 1)[0] != 0)
        {
            return [];
        }
        int shapes = Dword(original, 12);
        int shape = checked(shapes + Dword(original, checked(shapes + 4 + selector * 4)));
        int directory = checked(shape + Dword(original, checked(shape + 0x10)));
        int record = checked(directory + original.Slice(checked(directory + index), 1)[0]);
        ReadOnlySpan<byte> animation = original.Slice(record, 5 + period * 2);
        int kind = animation[0];
        if (kind != 5)
        {
            return [];
        }
        int anchorX = Word(resources.ReadStatic((uint)(0x1870FC0 + kind * 2), 2), 0);
        int anchorY = Word(resources.ReadStatic((uint)(0x1870FCC + kind * 2), 2), 0);
        short destX = checked((short)(anchorX + animation[1]));
        short destY = checked((short)(anchorY + animation[2]));
        short width = animation[3];
        short height = animation[4];
        if (width <= 0 || height <= 0 || !Contains(patchOwner, destX, destY, width, height))
        {
            return [];
        }
        HashSet<(short X, short Y)> copies = [];
        ImmutableArray<NativeBattleEffectVramCopy>.Builder selected = ImmutableArray.CreateBuilder<NativeBattleEffectVramCopy>();
        for (int frame = 0; frame < period; frame++)
        {
            short x = checked((short)(anchorX + animation[5 + frame * 2]));
            short y = checked((short)(anchorY + animation[6 + frame * 2]));
            if (!Contains(patchOwner, x, y, width, height) || x < destX + width && destX < x + width && y < destY + height && destY < y + height)
            {
                return [];
            }
            if (copies.Add((x, y)))
            {
                selected.Add(new(x, y, width, height, destX, destY));
            }
        }
        return selected.ToImmutable();
    }

    internal static IEnumerable<TextureSourceUpload> EdenFirstScrollPages(NativeBattleEffectBinding binding)
    {
        return EdenFullPageScroll(binding, second: false);
    }

    internal static IEnumerable<TextureSourceUpload> EdenSecondScrollPages(NativeBattleEffectBinding binding)
    {
        return EdenFullPageScroll(binding, second: true);
    }

    private static IEnumerable<TextureSourceUpload> EdenFullPageScroll(NativeBattleEffectBinding binding, bool second)
    {
        NativeBattleCinematicProfile entry = NativeBattleCinematicProfile.ForEffect(EdenEffect);
        if (binding.Effect != entry.Effect || binding.Entry != entry.Entry || binding.Initializer != entry.Initializer || binding.CinematicResources is not { } resources)
        {
            yield break;
        }
        ImmutableArray<NativeBattleEffectInitializerAsset> initial = NativeBattleEffectInitializerPolicy.Assets(binding);
        if (initial.Length != 2 || !TryReadEdenScroll(initial[0].Data.AsSpan(), second, out NativeBattleWaterScrollPayload? payload, out short step))
        {
            yield break;
        }
        NativeBattleEffectTextureRectangle palette = resources.Rectangle(payload.TextureId, clut: true);
        NativeBattleEffectTextureRectangle source = resources.Rectangle(payload.TextureId, clut: false);
        int paletteY = second ? 254 : 255;
        if (source is not { Width: 64, Height: 256 } || palette is not { X: 320, Width: 256, Height: 1 } || palette.Y != paletteY || resources.BitsPerPixel(payload.TextureId) != 8)
        {
            yield break;
        }

        ImmutableArray<NativeBattleEffectHeapAllocation> files = EdenArchiveFiles(entry, resources, initial);
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
        if (second)
        {
            // The initial file bank supplies the right half before the later bank reuses its rectangle.
            const int rightSource = 14;
            const int rightRead = 0x06EA;
            NativeBattleEffectTextureRectangle right = new(576, 256, 64, 256);
            ReadOnlySpan<byte> original = initial[0].Data.AsSpan();
            if (original.Length < rightRead + 6 || Word(original, rightRead) != 0x9C06 || Word(original, rightRead + 2) != 0x8029 ||
                Word(original, rightRead + 4) != 55 || resources.Rectangle(55, clut: false) != right ||
                files[rightSource] is not { } raw || raw.Data.Length != right.Width * right.Height * sizeof(ushort))
            {
                yield break;
            }
            state = state.EnqueueRectangle505DF0(right, raw, 0);
        }
        else
        {
            const int rightMember = 23;
            if (resources.Rectangle(rightMember, clut: false) is not { X: 512, Y: 256, Width: 64, Height: 256 } || resources.BitsPerPixel(rightMember) != 8)
            {
                yield break;
            }
            state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, NativeBattleWater222TexturePair.Resolve(resources, files, rightMember, clut: false));
        }
        state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, NativeBattleWater222TexturePair.Resolve(resources, files, payload.TextureId, clut: true));
        ushort page = (ushort)((payload.DestinationX >> 6) | ((payload.DestinationY & 256) >> 4) | 128);
        ushort clut = (ushort)((palette.X >> 4) | (palette.Y << 6));
        int row = 0;
        do
        {
            NativeBattleWaterScroll.DrawA9C140(resources, files, payload, (short)row, 0, write => state = NativeBattleWater222TexturePair.Enqueue505DF0(state, files, write.Upload));
            state = state.Drain505D20().State;
            yield return Create(state, page, clut, 0, 0, 256, 256, null)!;
            row = (row + step) & (source.Height - 1);
        }
        while (row != 0);
    }

    private static bool TryReadEdenScroll(ReadOnlySpan<byte> original, bool second, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out NativeBattleWaterScrollPayload? payload, out short step)
    {
        // The kind 21 draw record is followed by a fixed-point Y velocity for the scroll row.
        int draw = second ? 0x2294 : 0x1D04;
        int velocity = draw + 12;
        short member = second ? (short)28 : (short)22;
        short x = second ? (short)512 : (short)448;
        payload = null;
        step = 0;
        if (original.Length < velocity + 4 || Word(original, draw) != 0x43 || Word(original, draw + 2) != 21 || Word(original, draw + 4) != 3 || Word(original, velocity) != 0x080B)
        {
            return false;
        }
        short velocityY = unchecked((short)Word(original, velocity + 2));
        if (Word(original, draw + 6) != member || Word(original, draw + 8) != x || Word(original, draw + 10) != 256 || velocityY == 0 || (velocityY & 0xFF) != 0 || second && velocityY != -0x200)
        {
            return false;
        }
        payload = new(member, x, 256);
        step = (short)(velocityY >> 8);
        return true;
    }

    private static ImmutableArray<NativeBattleEffectHeapAllocation> EdenArchiveFiles(NativeBattleCinematicProfile entry, NativeBattleCinematicResources resources, ImmutableArray<NativeBattleEffectInitializerAsset> initial)
    {
        NativeBattleEffectHeapAllocation[] slots = new NativeBattleEffectHeapAllocation[entry.LastSource - entry.SourceBase + 1];
        foreach (NativeBattleArchiveFile file in resources.Files)
        {
            if (file.FileId >= entry.SourceBase + initial.Length && file.FileId <= entry.LastSource)
            {
                slots[file.FileId - entry.SourceBase] = new(file.Name, file.Bytes);
            }
        }
        for (int i = 0; i < initial.Length; i++)
        {
            slots[i] = new(initial[i].Name, initial[i].Data);
        }
        return slots.ToImmutableArray();
    }

    private static int Dword(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadInt32LittleEndian(source[offset..]);
    private static ushort Word(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(source[offset..]);

    private static bool Contains(NativeBattleEffectTextureRectangle rectangle, int x, int y, int width, int height)
    {
        return x >= rectangle.X && y >= rectangle.Y && x + width <= rectangle.X + rectangle.Width && y + height <= rectangle.Y + rectangle.Height;
    }
}
