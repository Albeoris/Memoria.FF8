using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class NativeBattleEffect210ResourceValidationTests
{
    private const string Context = "Effect210";

    [Fact]
    public void Tim_requires_two_complete_blocks_and_consumes_the_entire_input()
    {
        byte[] tim = new byte[36];
        WriteDword(tim, 0, 16);
        WriteDword(tim, 4, 9);
        foreach (int block in new[] { 8, 22 })
        {
            WriteDword(tim, block, 14);
            tim[block + 8] = 1;
            tim[block + 10] = 1;
        }
        ImmutableArray<byte> data = [.. tim];
        NativeBattleEffectResourceValidation.ValidateTim(data, 9, Context);
        Assert.Equal("Effect210 texture input has an unexpected TIM header.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectResourceValidation.ValidateTim(data, 8, Context)).Message);
        Assert.Equal("Effect210 TIM block leaves its input.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectResourceValidation.ValidateTim(data.RemoveAt(data.Length - 1), 9, Context)).Message);
        Assert.Equal("Effect210 TIM input has trailing bytes.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectResourceValidation.ValidateTim(data.Add(0), 9, Context)).Message);

        WriteDword(tim, 22, 13);
        Assert.Equal("Effect210 TIM block leaves its input.", Assert.Throws<InvalidDataException>(() => NativeBattleEffectResourceValidation.ValidateTim([.. tim], 9, Context)).Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Geometry_layout_rejects_invalid_header_group_length_and_vertex_offsets(bool act)
    {
        int groupAddress = act ? 20 : 16;
        byte[] bytes = new byte[groupAddress + 32 + 12];
        WriteDword(bytes, 0, (uint)groupAddress);
        WriteDword(bytes, 4, 1);
        if (act)
        {
            WriteDword(bytes, 8, 1);
        }
        WriteDword(bytes, groupAddress, 1);

        int Validate(ImmutableArray<byte> data) => act ? NativeBattleEffectResourceValidation.ValidateGeometry(data, Context) : NativeBattleEffectResourceValidation.ValidateMesh(data, Context);

        Assert.Equal(bytes.Length, Validate([.. bytes]));
        Assert.Equal(bytes.Length, Validate([.. bytes, 0]));

        WriteDword(bytes, 0, (uint)groupAddress + 4);
        string invalidShape = act ? "Effect210 ACT shape rows leave their source." : "Effect210 mesh shape rows leave their source.";
        Assert.Equal(invalidShape, Assert.Throws<InvalidDataException>(() => Validate([.. bytes])).Message);
        WriteDword(bytes, 0, (uint)groupAddress);

        WriteDword(bytes, groupAddress, 10);
        Assert.Equal("Effect210 geometry group leaves its current source.", Assert.Throws<InvalidDataException>(() => Validate([.. bytes])).Message);
        WriteDword(bytes, groupAddress, 1);

        bytes[groupAddress + 8] = 1;
        Assert.Equal("Effect210 face index leaves its physical vertex rows.", Assert.Throws<InvalidDataException>(() => Validate([.. bytes])).Message);
        bytes[groupAddress + 8] = 2;
        Assert.Equal("Effect210 face index leaves its physical vertex rows.", Assert.Throws<InvalidDataException>(() => Validate([.. bytes])).Message);
    }

    private static void WriteDword(byte[] bytes, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(offset, 4), value);
    }
}
