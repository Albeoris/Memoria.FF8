using System.Buffers.Binary;

namespace Memoria.FF8.Assets.Tests;

public sealed class EnemySetAddrTests
{
    [Theory]
    [InlineData(2, 0)]
    [InlineData(11, 1)]
    [InlineData(11, 2)]
    [InlineData(2, 3)]
    [InlineData(11, 4)]
    public void Reports_the_callback_relative_opcode_and_stops_before_its_operands(int sections, int callback)
    {
        byte[] bytes = Dat(sections, callback, [1, 34, 11, 34, 34, 34, 34]);
        var result = BattleAssets.FindReachableEnemyOpcode(bytes, "en", 34);
        Assert.True(result.HasValue);
        Assert.Equal(callback, result.Value.Callback);
        Assert.Equal(6, result.Value.Offset);
        Assert.Equal("Probe", result.Value.EnemyName);
    }

    [Fact]
    public void Follows_both_if_successors_and_signed_back_edges_without_looping()
    {
        byte[] fallthrough = Dat(11, 1, [2, 3, 0, 0, 34, 0, 1, 0, 34, 0]);
        Assert.Equal(8, BattleAssets.FindReachableEnemyOpcode(fallthrough, "en", 34)?.Offset);
        byte[] skip = Dat(11, 1, [2, 3, 0, 0, 34, 0, 3, 0, 35, 245, 255, 34]);
        Assert.Equal(11, BattleAssets.FindReachableEnemyOpcode(skip, "en", 34)?.Offset);
        byte[] backwards = Dat(11, 1, [35, 3, 0, 34, 0, 0, 35, 250, 255]);
        Assert.Equal(3, BattleAssets.FindReachableEnemyOpcode(backwards, "en", 34)?.Offset);
    }

    [Fact]
    public void If_skip_is_unsigned_and_can_reach_beyond_the_first_64_kibibytes()
    {
        byte[] code = new byte[8 + ushort.MaxValue + 1];
        code[0] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(code.AsSpan(6), ushort.MaxValue);
        code[^1] = 34;
        Assert.Equal(code.Length - 1, BattleAssets.FindReachableEnemyOpcode(Dat(2, 4, code), "en", 34)?.Offset);
    }

    [Fact]
    public void Ignores_operands_unreachable_bytes_and_non_script_data()
    {
        byte[] bytes = Dat(2, 1, [35, 3, 0, 34, 34, 34, 1, 34, 0, 34]);
        bytes[16] = 34;
        bytes[^2] = 34;
        Assert.Null(BattleAssets.FindReachableEnemyOpcode(bytes, "en", 34));
        Assert.Equal(6, BattleAssets.FindReachableEnemyOpcode(bytes, "en", 1)?.Offset);
        Assert.Null(BattleAssets.FindReachableEnemyOpcode(Dat(11, 0, [35, 253, 255, 34]), "en", 34));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(11)]
    public void Allows_valid_empty_sections_and_zero_length_callbacks(int sections)
    {
        Assert.Null(BattleAssets.FindReachableEnemyOpcode(Dat(sections, 3, []), "en", 34));
        Assert.Null(BattleAssets.FindReachableEnemyOpcode(Dat(sections, 3, [], emptySection: true), "en", 34));
    }

    [Theory]
    [InlineData(new byte[] { 35, 0, 0 })]
    [InlineData(new byte[] { 35, 252, 255 })]
    [InlineData(new byte[] { 2, 3, 0, 0, 0, 0, 1, 0, 0 })]
    [InlineData(new byte[] { 1 })]
    [InlineData(new byte[] { 255, 0 })]
    public void Reports_inconclusive_reachable_paths_instead_of_reading_the_next_callback(byte[] code)
    {
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => BattleAssets.FindReachableEnemyOpcode(Dat(11, 2, code), "en", 34));
        Assert.Contains("callback 2", failure.Message);
    }

    [Fact]
    public void Does_not_hide_a_reachable_opcode_behind_an_unreadable_name_or_another_broken_branch()
    {
        byte[] bytes = Dat(2, 1, [2, 3, 0, 0, 0, 0, 3, 0, 35, 255, 127, 34]);
        bytes.AsSpan(16, 24).Fill(0x47);
        var result = BattleAssets.FindReachableEnemyOpcode(bytes, "en", 34);
        Assert.Equal(11, result?.Offset);
        Assert.Null(result?.EnemyName);
    }

    [Fact]
    public void Rejects_truncated_directories_and_out_of_range_offsets()
    {
        byte[] bytes = Dat(11, 2, [0]);
        Assert.Throws<InvalidDataException>(() => BattleAssets.FindReachableEnemyOpcode(bytes[..16], "en", 34));
        int ai = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(32));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(ai + 16), int.MaxValue);
        Assert.Throws<InvalidDataException>(() => BattleAssets.FindReachableEnemyOpcode(bytes, "en", 34));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(ai + 4), int.MinValue);
        Assert.Throws<InvalidDataException>(() => BattleAssets.FindReachableEnemyOpcode(bytes, "en", 34));
    }

    private static byte[] Dat(int sections, int callback, byte[] code, bool emptySection = false)
    {
        int information = (sections + 2) * 4;
        int section = information + 380;
        int script = section + 16;
        int textIndices = script + 20 + code.Length + 4;
        int end = emptySection ? section : textIndices + 4;
        byte[] bytes = new byte[end];
        Write(0, sections);
        int aiIndex = sections == 11 ? 7 : 1;
        for (int index = 0; index <= sections; index++)
        {
            Write(4 + 4 * index, index < aiIndex ? information : index == aiIndex ? section : end);
        }
        NativeTextEncoding.Create("en").GetBytes("Probe").CopyTo(bytes, information);
        if (emptySection)
        {
            return bytes;
        }
        Write(section, 3);
        Write(section + 4, script - section);
        Write(section + 8, textIndices - section);
        Write(section + 12, textIndices + 2 - section);
        int position = script + 20;
        for (int index = 0; index < 5; index++)
        {
            Write(script + index * 4, position - script);
            if (index == callback)
            {
                code.CopyTo(bytes, position);
                position += code.Length;
            }
            else
            {
                position++;
            }
        }
        return bytes;

        void Write(int offset, int value)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), value);
        }
    }
}
