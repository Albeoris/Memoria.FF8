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
        // The opening B8 command in the initializer selects the animated patch on the composed page.
        const int openingCopyCommand = 0x1338;
        ReadOnlySpan<byte> original = initial[0].Data.AsSpan();
        if (original.Length < openingCopyCommand + 8 || (Word(original, openingCopyCommand) & 0x1FF) != 0xB8)
        {
            return [];
        }
        int selector = Word(original, openingCopyCommand + 2);
        int index = Word(original, openingCopyCommand + 4);
        int period = Word(original, openingCopyCommand + 6);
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
        short copyWidth = animation[3];
        short copyHeight = animation[4];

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
        NativeBattleEffectTextureRectangle patchOwner = rectangles[1];
        if (copyWidth <= 0 || copyHeight <= 0 || !Contains(patchOwner, destX, destY, copyWidth, copyHeight))
        {
            return [];
        }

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
        ImmutableArray<NativeBattleEffectHeapAllocation> files = slots.ToImmutableArray();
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
        HashSet<(short X, short Y)> copies = [];
        const ushort page = (EdenPageX >> 6) | ((EdenPageY & 256) >> 4) | 128;
        for (int frame = 0; frame < period; frame++)
        {
            short x = checked((short)(anchorX + animation[5 + frame * 2]));
            short y = checked((short)(anchorY + animation[6 + frame * 2]));
            if (!Contains(patchOwner, x, y, copyWidth, copyHeight) || x < destX + copyWidth && destX < x + copyWidth && y < destY + copyHeight && destY < y + copyHeight)
            {
                return [];
            }
            if (!copies.Add((x, y)))
            {
                continue;
            }
            state = state.EnqueueCopy505EB0(x, y, copyWidth, copyHeight, destX, destY).Drain505D20().State;
            foreach (int member in cluts)
            {
                NativeBattleEffectTextureRectangle palette = resources.Rectangle(member, clut: true);
                ushort clut = (ushort)((palette.X >> 4) | (palette.Y << 6));
                uploads.Add(Create(state, page, clut, 0, 0, 256, 256, null)!);
            }
        }
        return uploads;
    }

    private static int Dword(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadInt32LittleEndian(source[offset..]);
    private static ushort Word(ReadOnlySpan<byte> source, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(source[offset..]);

    private static bool Contains(NativeBattleEffectTextureRectangle rectangle, int x, int y, int width, int height)
    {
        return x >= rectangle.X && y >= rectangle.Y && x + width <= rectangle.X + rectangle.Width && y + height <= rectangle.Y + rectangle.Height;
    }
}
