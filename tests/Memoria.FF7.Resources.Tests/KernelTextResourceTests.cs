using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class KernelTextResourceTests
{
    [Fact]
    public void JapaneseGlyphBanksPreserveFieldControlAndDictionaryBoundaries()
    {
        byte[] field = [0xFA, 0, 0xFE, 0, 0xFE, 0xDD, 0xFF, 0, 0xEA, 0xFF];
        Assert.Equal(9, FieldText.FindTerminatedLength(field, japanese: true));
        IReadOnlyList<FieldTextToken> tokens = FieldText.Read(field, japanese: true);
        Assert.Collection(tokens,
            token => Assert.Equal(("必", 1, 0), (token.Text, token.GlyphBank, token.Offset)),
            token => Assert.Equal(("孫", 5, 2), (token.Text, token.GlyphBank, token.Offset)),
            token => Assert.Equal((FieldTextTokenKind.Wait, 255), (token.Kind, token.Argument)),
            token => Assert.Equal(FieldTextTokenKind.CharacterName, token.Kind));
        Assert.Equal(new[] { "必孫", "必孫" }, KernelTextArchive.ReadPlainStrings([4, 0, 9, 0, 0xFA, 0, 0xFE, 0, 0xFF, 0xF9, 4, 0xFF], 2, japanese: true));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0xFA], 1, japanese: true));
        Span<byte> name = stackalloc byte[5];
        Assert.True(FieldText.TryEncodeName("孫必", japanese: true, name));
        Assert.Equal(new byte[] { 0xFE, 0, 0xFA, 0, 0xFF }, name.ToArray());
        Assert.False(FieldText.TryEncodeName("孫必", japanese: true, name[..^1]));
    }

    [Fact]
    public void ArchiveUsesOneBoundedStreamAndExactlyEighteenLengthPrefixedSections()
    {
        byte[] decoded = new byte[18 * 5];
        for (int index = 0; index < 18; index++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(index * 5), 1);
            decoded[index * 5 + 4] = (byte)index;
        }
        IReadOnlyList<ReadOnlyMemory<byte>> sections = KernelTextArchive.Read(LiteralFrame(decoded));
        Assert.Equal(18, sections.Count);
        Assert.All(Enumerable.Range(0, 18), index => Assert.Equal(new byte[] { (byte)index }, sections[index].ToArray()));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.Read(LiteralFrame(decoded[..^5])));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.Read(LiteralFrame([.. decoded, 0])));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.Read(LiteralFrame(decoded), maximumDecodedBytes: decoded.Length - 1));
        decoded[0] = 255;
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.Read(LiteralFrame(decoded)));
    }

    [Fact]
    public void OffsetStringsExpandBackwardDictionariesAndPreserveNativeTermination()
    {
        Assert.Equal(new[] { "ABCD", "ABCD" }, KernelTextArchive.ReadPlainStrings([4, 0, 9, 0, 0x21, 0x22, 0x23, 0x24, 255, 0xF9, 4, 255], 2));
        Assert.Equal(new[] { "ABC", "ABC" }, KernelTextArchive.ReadPlainStrings([4, 0, 8, 0, 0x21, 0x22, 0x23, 255, 0xF9, 3], 2));
        Assert.Equal(new[] { "A" }, KernelTextArchive.ReadPlainStrings([2, 0, 0xF8, 255, 0x21, 255], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([0, 0, 255], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0x21], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0xF9], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0x21, 0xF9, 0, 255], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0xF8], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0xEA, 0], 1));
        Assert.Throws<NotSupportedException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0xEA, 0, 0, 255], 1));
        Assert.Throws<InvalidDataException>(() => KernelTextArchive.ReadPlainStrings([2, 0, 0x21, 0x22, 255], 1, maximumStringBytes: 2));
    }

    [Fact]
    public void OriginalInventoryLabelsUseTheirNativeSectionAndItemNumberRanges()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the kernel menu text check.");
        Ff7KernelTextResources resources = Ff7KernelTextResources.Load(Ff7Installation.Discover(root));
        Assert.Equal(320, resources.ItemNames.Count);
        Assert.Equal(320, resources.ItemDescriptions.Count);
        Assert.Equal("Potion", resources.ItemNames[0]);
        Assert.Equal("Ether", resources.ItemNames[3]);
        Assert.Equal("Buster Sword", resources.ItemNames[128]);
        Assert.Equal("Bronze Bangle", resources.ItemNames[256]);
        Assert.Equal("Power Wrist", resources.ItemNames[288]);
        Assert.Equal("Restores HP by 100", resources.ItemDescriptions[0]);
        Assert.Equal("Initial equipment", resources.ItemDescriptions[128]);
        Assert.Equal(string.Empty, resources.ItemNames[127]);
        Assert.False(resources.ItemNames.ContainsKey(320));
    }

    [Theory]
    [InlineData("en", "Potion", "Attack")]
    [InlineData("de", "Trank", "Angriff")]
    [InlineData("fr", "Potion", "Attaque")]
    [InlineData("es", "Poción", "Atacar")]
    [InlineData("ja", "ポーション", "たたかう")]
    public void InstalledLocalizedSectionsUseTheirSelectedEncoding(string language, string potion, string attack)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original FFVII resources for the localized text check.");
        Assert.SkipWhen(Ff7Installation.Discover(root!).Profile == Ff7InstallationProfile.Steam2013English && language != "en", "Steam 2013 supports English resources only.");
        Ff7Installation installation = Ff7Installation.Discover(root!, language);
        Ff7ResourceLocation location = installation.GetRequired(Ff7ResourceRole.Kernel2);
        IReadOnlyList<ReadOnlyMemory<byte>> sections = KernelTextArchive.Read(File.ReadAllBytes(location.Path));
        Ff7KernelTextCatalog catalog = installation.KernelText;
        Assert.Same(catalog, installation.KernelText);
        bool japanese = language == "ja";
        Check(9, 128, () => catalog.SpellNames);
        Check(9, 0xB8, () => catalog.LimitAbilityNames);
        Check(14, 96, () => catalog.MateriaNames);
        Check(6, 96, () => catalog.MateriaDescriptions);
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        Assert.Same(commands, Ff7BattleCommandResources.Load(installation));
        Assert.Equal(attack, commands.Name(1));
        Assert.Equal(potion, Ff7KernelTextResources.Load(installation).ItemNames[0]);
        Assert.Contains(potion, Ff7BattleSystemMessages.Load(installation).FormatItemMessage(Ff7BattleSystemMessages.PlayerStealSucceeded, 0));
        Assert.Equal(KernelTextArchive.ReadPlainStrings(sections[8].Span, 32, japanese: japanese), Enumerable.Range(0, 32).Select(command => commands.Name((byte)command)));
        Ff7FontResources font = Ff7FontResources.Load(installation);
        Assert.Equal(japanese, font.Japanese);
        if (japanese)
        {
            Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
            IReadOnlyList<FieldTextToken> title = field.Scripts.ReadText(0);
            Assert.Contains(title, token => token.GlyphBank != 0 && token.Text.Any(character => character is >= '\u4E00' and <= '\u9FFF'));
            for (int bank = 0; bank < 6; bank++)
            {
                PcTexture atlas = font.ReadJapaneseAtlas(bank);
                Ff7FontGlyph glyph = font.GetGlyph(16, bank: bank);
                Assert.Equal((1024, 1024, 4), (atlas.Width, atlas.Height, atlas.BytesPerPixel));
                Assert.Equal((0, 64, 64, 64), (glyph.SourceX, glyph.SourceY, glyph.Width, glyph.Height));
            }
        }
        else
        {
            Assert.Equal(12, font.GetGlyph(0x21).Width);
        }
        if (language == "en")
        {
            Ff7ShopResources shop = Ff7ShopResources.Load(installation);
            Assert.Equal(catalog.MateriaNames[0], shop.DescribeMateria(0).Name);
            Assert.Equal(catalog.MateriaDescriptions[0], shop.DescribeMateria(0).Description);
        }

        void Check(int section, int count, Func<IReadOnlyList<string>> current)
        {
            IReadOnlyList<string>? previous = null;
            Exception? error = Record.Exception(() => previous = KernelTextArchive.ReadPlainStrings(sections[section].Span, count, japanese: japanese));
            if (error is not null)
            {
                Exception? currentError = Record.Exception(() => current());
                Assert.Equal((error.GetType(), error.Message), (currentError?.GetType(), currentError?.Message));
                return;
            }
            IReadOnlyList<string> labels = current();
            Assert.Equal(previous, labels);
            Assert.Same(labels, current());
        }
    }

    [Fact]
    public void CatalogDecodesOneArchiveAndDefersValidatingEachRepresentation()
    {
        DirectoryInfo temporary = Directory.CreateTempSubdirectory("memoria-ff7-kernel-text-");
        try
        {
            string field = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "field")).FullName;
            File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
            string kernel = Directory.CreateDirectory(Path.Combine(temporary.FullName, "data", "kernel")).FullName;
            string path = Path.Combine(kernel, "kernel2.bin");
            WriteCatalog(0x21);
            Ff7Installation original = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal("A", original.KernelText.SpellNames[0]);
            Assert.Throws<NotSupportedException>(() => original.KernelText.LimitAbilityNames);
            Assert.Throws<InvalidDataException>(() => Ff7BattleCommandResources.Load(original));
            WriteCatalog(0x22);
            Assert.Equal("A", original.KernelText.MateriaNames[0]);
            Ff7Installation replacement = Ff7Installation.Discover(temporary.FullName);
            Assert.Equal("B", replacement.KernelText.MateriaNames[0]);
            Assert.Equal("B", replacement.KernelText.SpellNames[0]);
            string loose = Path.Combine(temporary.FullName, "catalog.bin");
            WriteCatalog(0x23, loose);
            Ff7Installation selected = original.WithReplacements(new Dictionary<string, string> { ["KERNEL/KERNEL2.BIN"] = loose });
            Assert.Equal("C", selected.KernelText.SpellNames[0]);
            Assert.Equal("A", original.KernelText.SpellNames[0]);

            void WriteCatalog(byte letter, string? target = null)
            {
                byte[] names = new byte[0xB8 * 2 + 5];
                for (int index = 0; index < 0xB8; index++)
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(names.AsSpan(index * 2), (ushort)(0xB8 * 2 + (index < 128 ? 0 : 2)));
                }
                names[0xB8 * 2] = letter;
                names[0xB8 * 2 + 1] = 0xFF;
                names[^3] = 0xEA;
                names[^1] = 0xFF;
                // Give the dynamic entry both native operands and its terminator.
                names = [.. names, 0xFF];
                using MemoryStream data = new();
                using BinaryWriter archive = new(data);
                for (int section = 0; section < 18; section++)
                {
                    byte[] contents = section is 9 or 14 ? names : [];
                    archive.Write(contents.Length);
                    archive.Write(contents);
                }
                File.WriteAllBytes(target ?? path, LiteralFrame(data.ToArray()));
            }
        }
        finally
        {
            temporary.Delete(recursive: true);
        }
    }

    internal static byte[] LiteralFrame(ReadOnlySpan<byte> decoded)
    {
        List<byte> packed = new();
        for (int offset = 0; offset < decoded.Length; offset += 8)
        {
            int count = Math.Min(8, decoded.Length - offset);
            packed.Add((byte)((1 << count) - 1));
            packed.AddRange(decoded.Slice(offset, count).ToArray());
        }
        byte[] framed = new byte[packed.Count + 4];
        BinaryPrimitives.WriteInt32LittleEndian(framed, packed.Count);
        packed.CopyTo(framed, 4);
        return framed;
    }
}
