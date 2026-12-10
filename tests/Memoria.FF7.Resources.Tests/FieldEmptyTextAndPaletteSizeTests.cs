using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class FieldEmptyTextAndPaletteSizeTests
{
    [Fact]
    public void PaletteDimensionsBoundThePayloadIndependentlyOfItsAdvisorySize()
    {
        byte[] source = new byte[12 + 256 * 16 * 2];
        BinaryPrimitives.WriteUInt32LittleEndian(source, 12 + 256 * 15 * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(8), 256);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(10), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(source.Length - 2), 0x7FFF);

        PcFieldPalettes palettes = PcFieldPalettes.Read(source);
        Assert.Equal(16, palettes.Palettes.Count);
        Assert.Equal(0x7FFF, palettes.Palettes[15][255]);
        Assert.Throws<InvalidDataException>(() => PcFieldPalettes.Read(source.AsSpan(0, source.Length - 2)));
        Assert.Throws<InvalidDataException>(() => PcFieldPalettes.Read([.. source, 0, 0]));
    }

    [Fact]
    public void EmptyTextAllocationCanContainOnlyOneZeroPaddingByte()
    {
        const ushort code = 104;
        const ushort text = code + 1;
        byte[] source = new byte[text + 1];
        BinaryPrimitives.WriteUInt16LittleEndian(source, 0x0502);
        source[2] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(4), text);
        BinaryPrimitives.WriteInt16LittleEndian(source.AsSpan(8), 512);
        for (int script = 0; script < 32; script++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(40 + script * 2), code);
        }
        PcFieldScripts scripts = PcFieldScripts.Read(source);
        Assert.Empty(scripts.Texts);
        Assert.Equal(text, scripts.TextOffset);
        Assert.Equal(code, scripts.Entities[0].ScriptOffsets[0]);
        source[text] = 1;
        Assert.Throws<InvalidDataException>(() => PcFieldScripts.Read(source));
    }

    [Theory]
    [InlineData("onna_4")]
    [InlineData("nivgate3")]
    public void InstalledFieldsParseThroughAllStaticConsumers(string name)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the field format checks.");
        foreach (string language in Ff7Installation.AvailableLanguages(root!))
        {
            Ff7FieldResources field = Ff7FieldResources.Load(Ff7Installation.Discover(root!, language), name);
            foreach (ReadOnlyMemory<byte> text in field.Scripts.Texts)
            {
                _ = FieldText.Read(text.Span, language == "ja");
            }
            ushort[][] rows = field.Palettes.CreateCachedBackgroundRows(field.Background);
            Assert.Equal(field.Palettes.Palettes.Count, rows.Length);
            Assert.NotEmpty(field.Scripts.Entities);
            Assert.NotEmpty(field.Walkmesh);
        }
    }
}
