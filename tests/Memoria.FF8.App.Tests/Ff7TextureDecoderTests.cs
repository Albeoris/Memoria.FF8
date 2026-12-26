using System.Buffers.Binary;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.App.Tests;

public sealed class Ff7TextureDecoderTests
{
    [Fact]
    public void OpaqueRgb555UsesDeclaredChannelOrder()
    {
        byte[] source = new byte[0xEC + 6];
        Write(0, 1);
        Write(0x3C, 3);
        Write(0x40, 1);
        Write(0xC4, 255);
        Write(0xC8, 4);
        ReadOnlySpan<uint> channels = [16, 2, 5, 5, 5, 1, 31, 992, 31744, 32768, 0, 5, 10, 15, 3, 3, 3, 7];
        for (int i = 0; i < channels.Length; i++)
        {
            Write(0x64 + i * 4, channels[i]);
        }
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0xEC), 0x001F);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0xEE), 0x03E0);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(0xF0), 0x7C00);
        var image = Ff7TextureDecoder.Decode(PcTexture.Read(source));
        Assert.Equal(new Rgba32(248, 0, 0, 255), image[0, 0]);
        Assert.Equal(new Rgba32(0, 248, 0, 255), image[1, 0]);
        Assert.Equal(new Rgba32(0, 0, 248, 255), image[2, 0]);
        Write(0x80, 0x07E0);
        Assert.Throws<NotSupportedException>(() => Ff7TextureDecoder.Decode(PcTexture.Read(source)));

        void Write(int offset, uint value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset), value);
        }
    }
}
