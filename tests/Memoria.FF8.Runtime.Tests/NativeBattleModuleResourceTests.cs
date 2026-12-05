using System.Buffers.Binary;
using System.Collections.Immutable;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleModuleResourceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WholeSpriteValidationStillRejectsMalformedUnselectedFrame(bool invalidPointer)
    {
        byte[] bytes = TwoFrames();
        if (invalidPointer)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), ushort.MaxValue);
        }
        else
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 0xFFFFFFFF);
        }
        NativeBattleModuleResource sprite = new(0, 0, 0, 0, bytes.ToImmutableArray());

        Assert.Throws<InvalidDataException>(sprite.Validate);
        Assert.Throws<InvalidDataException>(() => sprite.ProjectedFrame571C80(1));
    }

    [Fact]
    public void RequestedFrameRetainsOriginalSignedNextExtendedFlagAndImmutableQuads()
    {
        byte[] bytes = TwoFrames();
        NativeBattleModuleResource sprite = new(0, 0, 0, 0, bytes.ToImmutableArray());
        sprite.Validate();

        NativeBattleModuleSpriteFrame first = sprite.SpriteFrame(0);
        NativeBattleModuleSpriteFrame last = sprite.ProjectedFrame571C80(1);
        Assert.Equal((short)40, first.NextOffset);
        Assert.True(first.ExtendedPacket);
        Assert.Equal(bytes.AsSpan(20, 20).ToArray(), first.Quads.ToArray());
        Assert.Equal(short.MinValue, last.NextOffset);
        Assert.False(last.ExtendedPacket);
        Assert.Equal(bytes.AsSpan(44, 20).ToArray(), last.Quads.ToArray());
        Assert.Throws<InvalidDataException>(() => sprite.ProjectedFrame571C80(-1));
        Assert.Throws<InvalidDataException>(() => sprite.ProjectedFrame571C80(2));
    }

    private static byte[] TwoFrames()
    {
        byte[] bytes = new byte[64];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 40);
        BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(14), short.MinValue);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 0x80000001);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40), 1);
        for (int index = 0; index < 20; index++)
        {
            bytes[20 + index] = (byte)(100 + index);
            bytes[44 + index] = (byte)(20 - index);
        }
        return bytes;
    }
}
