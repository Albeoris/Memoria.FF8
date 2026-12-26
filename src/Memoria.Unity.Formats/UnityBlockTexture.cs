using System.Buffers.Binary;

namespace Memoria.Unity.Formats;

/// <summary>Decodes BC1 and BC3 directly to RGBA without intermediate block or image arrays.</summary>
internal static class UnityBlockTexture
{
    internal static void Decode(ReadOnlySpan<byte> source, int width, int height, bool alphaBlock, Span<byte> destination)
    {
        // BC1 uses the endpoint order to select either three colors and transparency
        // or four opaque colors. BC3 always uses four and carries a separate alpha block.
        Span<uint> colors = stackalloc uint[4];
        Span<byte> alpha = stackalloc byte[8];
        for (int y = 0; y < height; y += 4)
        {
            int rows = Math.Min(4, height - y);
            for (int x = 0; x < width; x += 4)
            {
                ulong alphaBits = 0;
                if (alphaBlock)
                {
                    // Selectors occupy three bits per texel, least significant first.
                    alpha[0] = source[0];
                    alpha[1] = source[1];
                    int steps = alpha[0] > alpha[1] ? 7 : 5;
                    alpha[6] = 0;
                    alpha[7] = 255;
                    for (int i = 1; i < steps; i++)
                    {
                        alpha[i + 1] = (byte)(((steps - i) * alpha[0] + i * alpha[1] + steps / 2) / steps);
                    }
                    alphaBits = BinaryPrimitives.ReadUInt64LittleEndian(source) >> 16;
                    source = source[8..];
                }

                int first = BinaryPrimitives.ReadUInt16LittleEndian(source);
                int second = BinaryPrimitives.ReadUInt16LittleEndian(source[2..]);
                uint high = alphaBlock ? 0u : 0xFF000000u;
                colors[0] = Expand(first) | high;
                colors[1] = Expand(second) | high;
                if (first > second || alphaBlock)
                {
                    colors[2] = Mix(colors[0], colors[1], 2) | high;
                    colors[3] = Mix(colors[1], colors[0], 2) | high;
                }
                else
                {
                    colors[2] = Mix(colors[0], colors[1], 1) | high;
                    colors[3] = 0;
                }

                // The last block can be partial on either axis. Flip only the actual
                // pixel rows from Unity's bottom-up storage while writing the final image.
                int columns = Math.Min(4, width - x);
                for (int row = 0; row < rows; row++)
                {
                    Span<byte> pixels = destination.Slice(((height - y - row - 1) * width + x) * 4, columns * 4);
                    int indices = source[4 + row];
                    for (int col = 0; col < columns; col++)
                    {
                        uint color = colors[indices >> (2 * col) & 3];
                        if (alphaBlock)
                        {
                            color |= (uint)alpha[(int)(alphaBits >> (3 * col)) & 7] << 24;
                        }
                        BinaryPrimitives.WriteUInt32LittleEndian(pixels[(col * 4)..], color);
                    }
                    alphaBits >>= 12;
                }
                source = source[8..];
            }
        }

        static uint Expand(int rgb565)
        {
            uint r = (uint)(rgb565 >> 11);
            uint g = (uint)(rgb565 >> 5 & 63);
            uint b = (uint)(rgb565 & 31);
            return (r << 3 | r >> 2) | (g << 2 | g >> 4) << 8 | (b << 3 | b >> 2) << 16;
        }

        static uint Mix(uint a, uint b, uint weight)
        {
            uint r = ((a & 255) * weight + (b & 255)) / (weight + 1);
            uint g = ((a >> 8 & 255) * weight + (b >> 8 & 255)) / (weight + 1);
            uint blue = ((a >> 16 & 255) * weight + (b >> 16 & 255)) / (weight + 1);
            return r | g << 8 | blue << 16;
        }
    }
}
