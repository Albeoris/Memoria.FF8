using System.Buffers.Binary;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

internal static partial class NativeBattlePcTextureUploadSource
{
    internal static IReadOnlyList<TextureSourceUpload> GilgameshOpeningPages(GameAssets game)
    {
        NativeBattleGilgameshModelResources models = game.ReadNativeGilgameshModelResources();
        NativeBattleGilgameshOpeningResources opening = game.ReadNativeGilgameshOpeningResources();
        NativeBattleEffectTextureState seeded = NativeBattleEffectTextureState.FromColdProcess().EnqueueTim505E30(models.InitializerTim).State;
        NativeBattleEffectTextureDrain drained = seeded.Drain505D20();
        if (drained.Uploads is not [var palette, var image])
        {
            return [];
        }

        HashSet<(ushort Page, ushort Clut)> seen = [];
        List<TextureSourceUpload> uploads = [];
        foreach (NativeBattleStaticMeshResource mesh in new[] { opening.BaseMesh, opening.RingA, opening.RingB, opening.SpireA, opening.SpireB })
        {
            // These are the textured 572200 face layouts. The first UV word owns CLUT and the second owns TPAGE.
            foreach ((int group, int stride) in new (int, int)[] { (2, 20), (3, 24), (6, 28), (7, 36) })
            {
                (int offset, int count) = NativeBattleIceMeshVertices.Group(mesh.Bytes.AsSpan(), group);
                for (int face = 0; face < count; face++)
                {
                    ReadOnlySpan<byte> record = mesh.Bytes.AsSpan(offset + stride * face, stride);
                    ushort page = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(record[18..]) & 0x19F);
                    ushort clut = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(record[14..]) & 0x7FFF);
                    if (seen.Add((page, clut)) && CoversGilgameshOpeningPage(page, clut, image, palette))
                    {
                        uploads.Add(Create(drained.State, page, clut, 0, 0, 256, 256, null)!);
                    }
                }
            }
        }
        return uploads;
    }

    private static bool CoversGilgameshOpeningPage(ushort page, ushort clut, NativeBattleEffectVramUpload image, NativeBattleEffectVramUpload palette)
    {
        int x = (page & 15) * 64;
        int y = (page & 16) * 16;
        int paletteX = (clut & 63) * 16;
        int paletteY = clut >> 6;
        return (page & 0x180) == 128 && x >= image.X && x + 128 <= image.X + image.Width && y >= image.Y && y + 256 <= image.Y + image.Height &&
            paletteX >= palette.X && paletteX + 256 <= palette.X + palette.Width && paletteY >= palette.Y && paletteY < palette.Y + palette.Height;
    }
}
