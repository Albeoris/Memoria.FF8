using System.Buffers.Binary;
using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Resources.Tests;

public sealed class ResourceReaderTests
{
    [Theory]
    [InlineData(@"DATA\lang-de\kernel\kernel.bin")]
    [InlineData("data/battle/battle.lgp")]
    [InlineData("battle/scene.bin")]
    [InlineData("battle.lgp/RTAA")]
    [InlineData("char/AAAA.hrc")]
    [InlineData("direct/magic.lgp/ff7/data/battle/limit/pose/model.p")]
    [InlineData("flevel/md1stin")]
    [InlineData("flevel.lgp/md1stin.chunk.3")]
    [InlineData("high/aaaa.adr")]
    [InlineData("chocobo/chocobo.wat")]
    [InlineData("data/wm/WM0.MAP")]
    [InlineData("world/wm0.ev")]
    [InlineData("data/music_ogg/bat.ogg")]
    [InlineData("music/vgmstream/bat.ogg")]
    [InlineData("data/movies/opening.avi")]
    [InlineData("movies/opening.ogg")]
    [InlineData("movies/opening.wav")]
    [InlineData("cr/name1_a_00.dds")]
    [InlineData("menu/zeni_h_00.DDS")]
    [InlineData("disc/e_over_a_00.dds")]
    [InlineData("world/dfx_25.png")]
    [InlineData("magic/ff7/data/battle/special/koudan2/koudan00_01.bmp")]
    [InlineData("chocobo/aa_00.png")]
    [InlineData("high/nuaa_00.dds")]
    public void RecognizesSupportedVirtualResources(string path)
    {
        Assert.True(Ff7Installation.SupportsReplacement(path));
    }

    [Theory]
    [InlineData("data/../kernel/kernel.bin")]
    [InlineData("/data/kernel/kernel.bin")]
    [InlineData("ff7.exe")]
    [InlineData("hext/patch.txt")]
    [InlineData("battle.lgp/RTAA.dll")]
    [InlineData("battle/RTAA.png")]
    [InlineData("char.exe/aaaa.hrc")]
    [InlineData("flevel/room.chunk.0")]
    [InlineData("flevel.lgp/room.chunk.10")]
    [InlineData("data/field/wrong.lgp")]
    [InlineData("data/lang-xx/kernel/kernel.bin")]
    [InlineData("music/vgmstream/../bat.ogg")]
    [InlineData("movies/opening.flac")]
    [InlineData("movies/../opening.ogg")]
    [InlineData("menu/../foo_00.dds")]
    [InlineData("ReShadePreset.ini")]
    public void RejectsUnsupportedOrUnsafeResourceNames(string path)
    {
        Assert.False(Ff7Installation.SupportsReplacement(path));
    }

    [Fact]
    public void LzssReadsLiteralsOverlappingCopiesAndZeroDictionary()
    {
        Assert.Equal("ABCABCABC", Encoding.ASCII.GetString(Lzss.DecodeRaw([7, 65, 66, 67, 0xEE, 0xF3])));
        Assert.Equal(new byte[3], Lzss.DecodeRaw([0, 0, 0]));
        Assert.Equal("AAAAAA", Encoding.ASCII.GetString(Lzss.DecodeRaw([1, 65, 0xEE, 0xF2])));
        Assert.Empty(Lzss.DecodeRaw([]));
        Assert.Equal(new byte[] { 65 }, Lzss.DecodeLengthFramed([2, 0, 0, 0, 1, 65]));
    }

    [Fact]
    public void LzssRejectsTruncationLengthMismatchAndOutputBomb()
    {
        Assert.Throws<InvalidDataException>(() => Lzss.DecodeRaw([0]));
        Assert.Throws<InvalidDataException>(() => Lzss.DecodeRaw([0, 1]));
        Assert.Throws<InvalidDataException>(() => Lzss.DecodeLengthFramed([1, 0, 0, 0, 1, 65]));
        Assert.Throws<InvalidDataException>(() => Lzss.DecodeRaw([0, 0, 0x0F], 17));
    }

    [Fact]
    public void LzssDictionaryWrapRetainsMostRecentWindow()
    {
        using MemoryStream compressed = new();
        byte[] expected = Enumerable.Range(0, 5000).Select(index => (byte)(index % 251)).ToArray();
        for (int i = 0; i < expected.Length; i += 8)
        {
            compressed.WriteByte(255);
            compressed.Write(expected, i, 8);
        }
        int reference = (0xFEE + expected.Length - 3) & 0xFFF;
        compressed.WriteByte(0);
        compressed.WriteByte((byte)reference);
        compressed.WriteByte((byte)((reference >> 4) & 0xF0));
        Assert.Equal(expected.Concat(expected[^3..]), Lzss.DecodeRaw(compressed.ToArray()));
    }

    [Fact]
    public void LgpPreservesDuplicateNamesConflictPathsAndDirectoryIdentity()
    {
        using MemoryStream source = BuildArchive();
        using LgpArchive archive = new(source, true);
        Assert.Equal(3, archive.Entries.Count);
        Assert.Equal(2, archive.Find("one/file").Count);
        Assert.Single(archive.Find("TWO\\FILE"));
        Assert.Equal(new byte[] { 1 }, archive.ReadEntry(archive.Entries[0]));
        Assert.Equal(new byte[] { 3 }, archive.ReadEntry(archive.Entries[2]));
        byte[] prefix = new byte[1];
        archive.ReadEntryPrefix(archive.Entries[2], prefix);
        Assert.Equal(new byte[] { 3 }, prefix);
        Assert.Throws<InvalidDataException>(() => archive.ReadEntry(archive.Entries[0], 0));
        Assert.Throws<ArgumentException>(() => archive.ReadEntry(archive.Entries[0] with { }));
        Assert.Throws<ArgumentException>(() => archive.ReadEntryPrefix(archive.Entries[0] with { }, prefix));
        Assert.Throws<ArgumentException>(() => archive.ReadEntryPrefix(archive.Entries[0], new byte[2]));
        Assert.True(source.CanRead);
    }

    [Fact]
    public void LooseMembersKeepDirectoryIdentityAndBoundsAcrossIndependentReaders()
    {
        DirectoryInfo temp = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(temp.FullName, "archive.lgp");
            string file = Path.Combine(temp.FullName, "replacement");
            using MemoryStream source = BuildArchive();
            File.WriteAllBytes(path, source.ToArray());
            File.WriteAllBytes(file, [7, 8, 9]);
            LgpReplacements replacements = new(new Dictionary<string, string> { [@"TWO\FILE"] = file, ["new/part"] = file });
            Assert.Throws<InvalidDataException>(() => LgpArchive.Open(path, maximumEntries: 3, replacements: replacements));
            using LgpArchive archive = LgpArchive.Open(path, replacements: replacements);
            using LgpArchive reader = archive.ForkReader();
            archive.Dispose();
            LgpEntry selected = Assert.Single(reader.Find("two/file"));
            Assert.Equal((1, 3), (selected.Index, selected.Length));
            Assert.Equal(new byte[] { 7, 8, 9 }, reader.ReadEntry(selected));
            byte[] prefix = new byte[2];
            reader.ReadEntryPrefix(selected, prefix);
            Assert.Equal(new byte[] { 7, 8 }, prefix);
            Assert.Equal(new byte[] { 7, 8, 9 }, reader.ReadEntry(Assert.Single(reader.Find("NEW/PART"))));
            Assert.Equal(new byte[] { 1, 3 }, reader.Find("one/file").Select(entry => reader.ReadEntry(entry).Single()));
            Assert.Throws<InvalidDataException>(() => reader.ReadEntry(selected, maximumBytes: 2));
            Assert.Throws<ArgumentException>(() => reader.ReadEntryPrefix(selected, new byte[4]));
            File.WriteAllBytes(file, [0]);
            Assert.Throws<InvalidDataException>(() => reader.ReadEntry(selected));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void LgpFixedNamesPreserveAsciiPaddingHeaderChecksAndDuplicateOrder()
    {
        using MemoryStream source = BuildArchive();
        byte[] bytes = source.ToArray();
        const int conflictTable = 16 + 3 * 27 + 3600 + 2 + 2;
        for (int index = 0; index < 3; index++)
        {
            int row = 16 + index * 27;
            int header = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(row + 20));
            "f?le  \0unused"u8.CopyTo(bytes.AsSpan(row));
            "F!LE \0ignored"u8.CopyTo(bytes.AsSpan(header));
            bytes[header + 1] = 0xff;
        }
        "ONE/  \0unused"u8.CopyTo(bytes.AsSpan(conflictTable + 130));
        using (LgpArchive archive = new(new MemoryStream(bytes)))
        {
            IReadOnlyList<LgpEntry> matches = archive.Find("ONE\\F?LE");
            Assert.Equal(new[] { 0, 1, 2 }, matches.Select(entry => entry.Index));
            Assert.All(matches, entry => Assert.Equal("f?le", entry.Name));
            Assert.Same(matches, archive.Find("one/f?le"));
        }

        int firstHeader = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(36));
        bytes[firstHeader + 1] = (byte)'x';
        InvalidDataException failure = Assert.Throws<InvalidDataException>(() => new LgpArchive(new MemoryStream(bytes)));
        Assert.Equal("LGP member 0 name or length is invalid.", failure.Message);
    }

    [Fact]
    public void AnimationFrameCountValidatesTheSameDimensionsWithoutReadingThePayload()
    {
        byte[] clip = new byte[PcFieldAnimation.HeaderSize + 48];
        WriteHeader(1, 2, 0);
        Assert.Equal(PcFieldAnimation.Read(clip).Frames.Count, PcFieldAnimation.ReadFrameCount(clip.AsSpan(0, PcFieldAnimation.HeaderSize), clip.Length));
        Assert.Throws<InvalidDataException>(() => PcFieldAnimation.ReadFrameCount(clip.AsSpan(0, PcFieldAnimation.HeaderSize - 1), clip.Length));
        foreach (var (version, count, bones, length) in new (uint, uint, uint, int)[] { (2, 2, 0, clip.Length), (1, 0, 0, clip.Length), (1, 2, 1, clip.Length), (1, 2, 0, clip.Length - 1) })
        {
            WriteHeader(version, count, bones);
            var full = Assert.Throws<InvalidDataException>(() => PcFieldAnimation.Read(clip.AsSpan(0, length)));
            var header = Assert.Throws<InvalidDataException>(() => PcFieldAnimation.ReadFrameCount(clip.AsSpan(0, PcFieldAnimation.HeaderSize), length));
            Assert.Equal(full.Message, header.Message);
        }

        void WriteHeader(uint version, uint count, uint bones)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(clip, version);
            BinaryPrimitives.WriteUInt32LittleEndian(clip.AsSpan(4), count);
            BinaryPrimitives.WriteUInt32LittleEndian(clip.AsSpan(8), bones);
        }
    }

    [Fact]
    public void LgpRejectsOversizedDirectoryInvalidConflictAndMemberBounds()
    {
        using MemoryStream source = BuildArchive();
        Assert.Throws<InvalidDataException>(() => new LgpArchive(source, true, 2));
        byte[] bytes = source.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16 + 81 + 3600 + 2 + 2 + 128), 90);
        Assert.Throws<InvalidDataException>(() => new LgpArchive(new MemoryStream(bytes)));
        bytes = source.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(36), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => new LgpArchive(new MemoryStream(bytes)));
        Assert.Throws<InvalidDataException>(() => new LgpArchive(new MemoryStream([0, 0])));
    }

    [Theory]
    [InlineData(Ff7ResourceRole.BattleArchive)]
    [InlineData(Ff7ResourceRole.MagicArchive)]
    public void InstalledLgpIndexMatchesThePreviousLookupForEveryPath(Ff7ResourceRole role)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select installed FFVII resources for archive lookup equivalence.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(role).Path);
        var entries = archive.Entries.Select(entry => (Path: entry.FullPath, Entry: entry)).ToArray();
        foreach (string path in entries.Select(entry => entry.Path).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            LgpEntry[] expected = entries.Where(entry => StringComparer.OrdinalIgnoreCase.Equals(entry.Path, path)).Select(entry => entry.Entry).ToArray();
            Assert.Equal(expected, archive.Find(path));
            Assert.Equal(expected, archive.Find(path.ToUpperInvariant().Replace('/', '\\')));
        }
        Assert.Empty(archive.Find("not-present/in-this/archive.lgp"));
        Assert.Empty(archive.Find("/" + entries[0].Path));
        Assert.Throws<ArgumentNullException>(() => archive.Find(null!));
    }

    [Fact]
    public void LgpIndependentReadersOwnTheirStreamsAndKeepTheirValidatedCatalog()
    {
        string directory = Path.Combine(Path.GetTempPath(), "memoria-lgp-reader-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "fixture.lgp");
        try
        {
            using MemoryStream fixture = BuildArchive();
            File.WriteAllBytes(path, fixture.ToArray());
            using LgpArchive parent = LgpArchive.Open(path);
            using LgpArchive first = parent.ForkReader();
            using LgpArchive second = parent.ForkReader();
            Assert.Equal(OperatingSystem.IsWindows(), ReferenceEquals(parent.Entries, first.Entries));
            if (OperatingSystem.IsWindows())
            {
                Assert.Throws<IOException>(() => File.Open(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete).Dispose());
                Assert.Throws<IOException>(() => File.Move(path, path + ".moved"));
            }
            parent.Dispose();
            Assert.Throws<ObjectDisposedException>(() => parent.ForkReader());
            Parallel.For(0, 64, index =>
            {
                LgpArchive reader = index % 2 == 0 ? first : second;
                int member = index % 3;
                Assert.Equal(new[] { 0, 2 }, reader.Find("ONE\\file").Select(entry => entry.Index));
                Assert.Equal(new byte[] { checked((byte)(member + 1)) }, reader.ReadEntry(reader.Entries[member]));
            });
            if (OperatingSystem.IsWindows())
            {
                Assert.Same(first.Find("one/file"), second.Find("ONE\\FILE"));
            }
            Parallel.Invoke(first.Dispose, () =>
            {
                for (int step = 0; step < 32; step++)
                {
                    Assert.Equal(new byte[] { 3 }, second.ReadEntry(second.Entries[2]));
                }
            });
            using LgpArchive child = second.ForkReader();
            second.Dispose();
            Assert.Equal(new byte[] { 1 }, child.ReadEntry(child.Entries[0]));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void LgpFreshOpenRevalidatesChangedSourceAfterReadersClose()
    {
        string path = Path.Combine(Path.GetTempPath(), "memoria-lgp-epoch-" + Guid.NewGuid().ToString("N") + ".lgp");
        try
        {
            using MemoryStream fixture = BuildArchive();
            File.WriteAllBytes(path, fixture.ToArray());
            using (LgpArchive parent = LgpArchive.Open(path))
            {
                using LgpArchive reader = parent.ForkReader();
                if (OperatingSystem.IsWindows())
                {
                    parent.Dispose();
                    Assert.Throws<IOException>(() => File.WriteAllBytes(path, [0, 0]));
                    Assert.Throws<IOException>(() => File.Move(path, path + ".moved"));
                }
            }
            File.WriteAllBytes(path, [0, 0]);
            Assert.Throws<InvalidDataException>(() => LgpArchive.Open(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void PcFieldPreservesHeaderAndSectionPayloadAndRejectsOverlap()
    {
        byte[] decoded = new byte[42 + 9 * 5];
        BinaryPrimitives.WriteUInt16LittleEndian(decoded, 7);
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(2), 9);
        for (int i = 0; i < 9; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(6 + i * 4), (uint)(42 + i * 5));
            BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(42 + i * 5), 1);
            decoded[46 + i * 5] = (byte)i;
        }
        PcFieldFile field = PcFieldFile.ReadDecoded(decoded);
        Assert.Equal(7, field.ReservedHeader);
        Assert.Equal(new byte[] { 8 }, field.GetSection(PcFieldSectionKind.Background).ToArray());
        decoded[^1] = 123;
        Assert.Equal(new byte[] { 8 }, field.GetSection(PcFieldSectionKind.Background).ToArray());
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(10), 42);
        Assert.Throws<InvalidDataException>(() => PcFieldFile.ReadDecoded(decoded));
        Assert.Throws<InvalidDataException>(() => PcFieldFile.ReadDecoded(new byte[42]));
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(10), 47);
        BinaryPrimitives.WriteUInt32LittleEndian(decoded.AsSpan(42), uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => PcFieldFile.ReadDecoded(decoded));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DiscoverySupportsClassicAndNestedLayoutsAndLocalizedRoles(bool nested)
    {
        string root = Path.Combine(Path.GetTempPath(), "Memoria.FF7.Resources.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            string data = nested ? Path.Combine(root, "ff7", "workingdir", "data") : Path.Combine(root, "data");
            Directory.CreateDirectory(Path.Combine(data, "field"));
            Directory.CreateDirectory(Path.Combine(data, "lang-de", "kernel"));
            File.WriteAllBytes(Path.Combine(data, "field", "gflevel.lgp"), []);
            File.WriteAllBytes(Path.Combine(data, "field", "char.lgp"), []);
            File.WriteAllBytes(Path.Combine(data, "lang-de", "kernel", "kernel.bin"), []);
            Ff7Installation installation = Ff7Installation.Discover(root, "de");
            Assert.Equal(nested ? Ff7InstallationLayout.SteamWorkingDirectory : Ff7InstallationLayout.ClassicPc, installation.Layout);
            Assert.Contains("lang-de", installation.GetRequired(Ff7ResourceRole.Kernel).Path);
            string overrideFile = Path.Combine(root, "override.bin");
            File.WriteAllBytes(overrideFile, [1]);
            Ff7Installation selected = installation.WithReplacements(new Dictionary<string, string>
            {
                ["DATA/kernel/KERNEL.BIN"] = overrideFile,
                ["data/lang-en/kernel/kernel.bin"] = Path.Combine(root, "other.bin")
            });
            Assert.Equal(overrideFile, selected.GetRequired(Ff7ResourceRole.Kernel).Path);
            using Stream? original = selected.OpenOriginal("kernel/kernel.bin");
            Assert.Equal(installation.GetRequired(Ff7ResourceRole.Kernel).Path, Assert.IsType<FileStream>(original).Name);
            Assert.Null(selected.OpenOriginal("data/lang-fr/kernel/kernel.bin"));
            Assert.Null(selected.OpenOriginal("movies/opening.avi"));
            Assert.Null(selected.OpenOriginal("music/vgmstream/bat.ogg"));
            Assert.Throws<InvalidDataException>(() => installation.WithReplacements(new Dictionary<string, string> { ["kernel/kernel.bin"] = "relative.bin" }));
            Assert.Throws<NotSupportedException>(() => installation.WithReplacements(new Dictionary<string, string> { ["hext/patch.txt"] = overrideFile }));
            Assert.Throws<InvalidDataException>(() => Ff7Installation.Discover(root, "en"));
            Assert.Throws<NotSupportedException>(() => Ff7Installation.Discover(root, "unknown"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    [Fact]
    public void OptionalInstalledOpeningFieldHasBoundedNineSectionContainer()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Set MEMORIA_FF7_GAME_DIR to explicitly authorize read-only installed-resource validation.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.FieldArchive).Path);
        LgpEntry entry = Assert.Single(archive.Find("md1stin"));
        PcFieldFile field = PcFieldFile.ReadCompressed(archive.ReadEntry(entry));
        Assert.Equal(9, field.Sections.Count);
        Assert.All(field.Sections, section => Assert.True(section.Length > 0));
        Console.WriteLine($"Profile {installation.Layout}/{installation.Language}; roles {installation.Resources.Count}; field archive members {archive.Entries.Count}; md1stin compressed {entry.Length}; decoded {field.DecodedLength}; header {field.ReservedHeader}.");
        foreach (PcFieldSection section in field.Sections)
        {
            Console.WriteLine($"{section.Kind}: header={section.HeaderOffset}, data={section.DataOffset}, length={section.Length}");
        }
        Ff7ResourceRole[] archiveRoles = [Ff7ResourceRole.CharacterArchive, Ff7ResourceRole.BattleArchive, Ff7ResourceRole.MagicArchive, Ff7ResourceRole.MenuArchive, Ff7ResourceRole.WorldArchive];
        foreach (Ff7ResourceRole role in archiveRoles)
        {
            using LgpArchive resource = LgpArchive.Open(installation.GetRequired(role).Path);
            Assert.NotEmpty(resource.Entries);
            Console.WriteLine($"{role}: members={resource.Entries.Count}, conflict-path members={resource.Entries.Count(member => member.ConflictGroup != 0)}");
        }
    }

    private static MemoryStream BuildArchive()
    {
        MemoryStream stream = new();
        using BinaryWriter writer = new(stream, Encoding.ASCII, true);
        writer.Write((ushort)0);
        writer.Write(Encoding.ASCII.GetBytes("SQUARESOFT"));
        writer.Write(3);
        int dataStart = 16 + 81 + 3600 + 2 + 2 + 3 * 130;
        for (int i = 0; i < 3; i++)
        {
            Name("file", 20);
            writer.Write(dataStart + i * 25);
            writer.Write((byte)14);
            writer.Write((ushort)1);
        }
        writer.Write(new byte[3600]);
        writer.Write((ushort)1);
        writer.Write((ushort)3);
        for (int i = 0; i < 3; i++)
        {
            Name(i == 1 ? "two" : "one", 128);
            writer.Write((ushort)i);
        }
        for (int i = 0; i < 3; i++)
        {
            Name("file", 20);
            writer.Write(1);
            writer.Write((byte)(i + 1));
        }
        stream.Position = 0;
        return stream;

        void Name(string name, int length)
        {
            byte[] bytes = new byte[length];
            Encoding.ASCII.GetBytes(name).CopyTo(bytes, 0);
            writer.Write(bytes);
        }
    }
}
