using System.Buffers.Binary;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class BattleAssets
{
    internal static TextureSourceAddress? BattleModelSheetAddress(ResourceKey owner, TextureSourceRegion region, int textureCount, bool modelRowZeroEyeMotion = false, TextureModelSheetReference? modelSheetReference = null)
    {
        string name = owner.Path;
        if (region.BitsPerPixel is not (4 or 8) || region.CanvasWidth != 128 || textureCount <= 0)
        {
            return null;
        }
        int row;
        int canvasHeight;
        if (name.Length == 17 && name.StartsWith("battle/c0m", StringComparison.Ordinal) && name.EndsWith(".dat", StringComparison.Ordinal) && AsciiDigits(name.AsSpan(10, 3)))
        {
            if (region.CanvasHeight != 128 || region.X is not (640 or 704 or 768) || region.Y is not (0 or 128))
            {
                return null;
            }
            row = (region.X - 640) / 64 * 2 + region.Y / 128;
            canvasHeight = 128;
        }
        else if (name.Length == 17 && name.StartsWith("battle/d", StringComparison.Ordinal) && char.IsAsciiHexDigit(name[8]) && AsciiDigits(name.AsSpan(10, 3)) && name.EndsWith(".dat", StringComparison.Ordinal))
        {
            if (name[9] == 'c')
            {
                if (region.Y < 0 || region.Y % 128 != 0 || region.CanvasHeight is <= 0 or > 128)
                {
                    return null;
                }
                row = region.Y / 128 & 1;
                canvasHeight = 128;
            }
            else if (name[9] == 'w' && textureCount == 1 && region.CanvasHeight == NativeBattleCharacterAtlas.WeaponHeight)
            {
                row = 0;
                canvasHeight = NativeBattleCharacterAtlas.WeaponHeight;
            }
            else
            {
                return null;
            }
        }
        else
        {
            return null;
        }
        return new TextureSourceAddress(owner, $"row/{row}", 0, 0, 0, region.CanvasWidth, region.CanvasHeight, 128, canvasHeight) { ModelRowZeroEyeMotion = modelRowZeroEyeMotion, ModelSheetReference = modelSheetReference };
    }

    internal static bool HasBattleModelRowZeroEyeMotion(ReadOnlySpan<byte> motion, TextureSourceRegion firstRegion)
    {
        return firstRegion is { X: 640, Y: 0 } && HasBattleModelEyeMotion(motion, firstRegion, 0);
    }

    internal static bool HasBattleModelEyeMotion(ReadOnlySpan<byte> motion, TextureSourceRegion region, int allocationIndex)
    {
        if (region is not { CanvasWidth: 128, CanvasHeight: 128, BitsPerPixel: 4 or 8 } || motion.Length < 2)
        {
            return false;
        }
        int descriptor = BinaryPrimitives.ReadUInt16LittleEndian(motion);
        if (descriptor < 2 || descriptor > motion.Length - 12)
        {
            return false;
        }
        ReadOnlySpan<byte> eye = motion[descriptor..];
        if (eye[0] != allocationIndex || eye[5] != 1 || eye[3] == 0 || eye[4] == 0 || eye.Slice(8, 2).SequenceEqual(eye.Slice(10, 2)))
        {
            return false;
        }
        int wordsPerLine = region.CanvasWidth * region.BitsPerPixel / 16;
        return Fits(eye[1], eye[2], eye[3], eye[4], wordsPerLine) &&
            Fits(eye[8], eye[9], eye[3], eye[4], wordsPerLine) &&
            Fits(eye[10], eye[11], eye[3], eye[4], wordsPerLine);

        static bool Fits(int x, int y, int width, int height, int wordsPerLine)
        {
            return x + width <= wordsPerLine && y + height <= 128;
        }
    }

    private static bool AsciiDigits(ReadOnlySpan<char> value)
    {
        foreach (char character in value)
        {
            if (!char.IsAsciiDigit(character))
            {
                return false;
            }
        }
        return true;
    }
}
