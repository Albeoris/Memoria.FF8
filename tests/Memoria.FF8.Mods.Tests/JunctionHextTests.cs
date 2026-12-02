using System.Security.Cryptography;
using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class JunctionHextTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "junction-hext-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SemanticVectorsPreserveGeneralRepeatedHeadingsAndInheritedDirectives()
    {
        const string input = "\uFEFF600000:1000\r\n+400000\r\n120 = 11 22\r\n\r\n# Repeated\r\n{ Description }\r\n# 12A = FF\r\n128 = A1:0x10 # Annotation\r\n\r\n# Repeated\r\n\r\n144 - 3 = 10\r\n\r\n142 = 20\r\n# Empty\r\n";
        JunctionHextDocument document = Parse(input);
        Assert.True(document.IsComplete);
        Assert.Empty(document.Diagnostics);
        Assert.Equal(Encoding.UTF8.GetByteCount(input), document.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input))), document.SourceDigest);
        Assert.Equal(new[] { "General", "Repeated", "Repeated" }, document.Sections.Select(section => section.Heading));
        JunctionHextSection general = document.Sections[0];
        Assert.Equal("413bb0d00904c79cf494478234c96a39408d26eef1e707ddaef952880f0339ca", general.WriteFingerprint);
        Assert.Equal("8f4d49ffcba5c6df0c23bacf16355f0b26811f847ea5d6e1e1578f8c690db75d", general.DirectiveFingerprint);
        Assert.Equal(0, general.Context.AddressOrigin);
        Assert.Equal(new JunctionHextSource("vector.txt", 1, 4), general.Source);
        JunctionHextSection first = document.Sections[1];
        Assert.Equal(new[] { "Description", "12A = FF" }, first.Descriptions);
        Assert.Equal(0x400000, first.Context.AddressOrigin);
        Assert.Equal(0x400000u, first.Context.ImageBase);
        Assert.Equal(new JunctionHextProtection(0x600000, 0x1000), Assert.Single(first.Context.ProtectionRequests));
        Assert.Equal("2757d0065a6884c17293bde3df228a93b0ae04e25b7558b7949bf0efe4266163", first.WriteFingerprint);
        Assert.Null(first.DirectiveFingerprint);
        JunctionHextWrite write = Assert.Single(first.Writes);
        Assert.Equal(0x128u, write.Rva);
        Assert.Equal(16, write.Length);
        Assert.Equal(new JunctionHextSource("vector.txt", 8, 8), write.Source);
        Assert.Equal(new uint[] { 0x141, 0x142 }, document.Sections[2].Writes.Select(write => write.Rva));
    }

    [Fact]
    public void CanonicalWritesIgnoreDisplayAndRespondToDataAddressAndRecordChanges()
    {
        JunctionHextSection original = Parse("+400000\n# Old\n120 = AB,CD\n").Sections[1];
        JunctionHextSection renamed = Parse("+400000\r\n\r\n. New\r\n120 = ab cd # note", "moved.txt").Sections[1];
        Assert.Equal(original.WriteFingerprint, renamed.WriteFingerprint);
        Assert.NotEqual(original.SourceDigest, renamed.SourceDigest);
        Assert.NotEqual(original.WriteFingerprint, Parse("+400000\n# Old\n120 = AB CE").Sections[1].WriteFingerprint);
        Assert.NotEqual(original.WriteFingerprint, Parse("+400001\n# Old\n120 = AB CD").Sections[1].WriteFingerprint);
        Assert.NotEqual(original.WriteFingerprint, Parse("+400000\n# Old\n120 = AB\n121 = CD").Sections[1].WriteFingerprint);
        Assert.Empty(Parse("# Old\n# A missing operation.").Sections);
        Assert.Equal("General", Assert.Single(Parse("400120 = AB CD").Sections).Heading);
        Assert.Null(Assert.Single(Parse("+400000").Sections).WriteFingerprint);
        Assert.NotNull(Assert.Single(Parse("+400000").Sections).DirectiveFingerprint);
    }

    [Fact]
    public void BlockCommentCloserDoesNotReclassifyCommentedWrites()
    {
        JunctionHextDocument document = Parse("{{ opening }}\n400120 = DE\n}}\n400121 = AD\n");
        Assert.True(document.IsComplete);
        Assert.Equal(0x121u, Assert.Single(Assert.Single(document.Sections).Writes).Rva);
    }

    [Theory]
    [InlineData("+WHOOPS")]
    [InlineData("400100^ = AA")]
    [InlineData("400100 = GG")]
    [InlineData("7FFFFFFF = 12 34")]
    [InlineData("400100 = 10:4194304")]
    [InlineData("!checkpoint")]
    public void MalformedOrUnboundedSourceIndeterminatesOnlyItsTarget(string operation)
    {
        JunctionHextDocument invalid = Parse($"400080 = BB\n# Broken\n{operation}\n");
        Assert.False(invalid.IsComplete);
        Assert.Equal(3, Assert.Single(invalid.Diagnostics).Source.StartLine);
        Assert.True(invalid.Sections[0].IsValid);
        Assert.False(invalid.Sections[1].IsValid);
        JunctionHextAnalysis result = JunctionHextOverlap.Analyze([("A", invalid), ("B", Parse("400080 = BB", "other.txt", "other-profile"))]);
        Assert.Equal(JunctionHext.ClassicEnglishNv, Assert.Single(result.IndeterminateProfiles));
        Assert.Empty(result.Conflicts);
    }

    [Fact]
    public void AllIntervalOwnersParticipateIncludingGeneralAndSelfOverlap()
    {
        JunctionHextDocument a = Parse("400100 = AA AA AA AA\n400102 = AA AA\n# Disjoint\n400104 = AA\n", "a.txt");
        JunctionHextDocument b = Parse("# B\n400102 = AA\n400103 = AA\n", "b.txt");
        JunctionHextDocument c = Parse("# C\n400103 = AA\n", "c.txt");
        JunctionHextDocument d = Parse("# Other\n400103 = AA", "d.txt", "other-profile");
        JunctionHextAnalysis result = JunctionHextOverlap.Analyze([("A", a), ("B", b), ("C", c), ("D", d)]);
        Assert.Empty(result.IndeterminateProfiles);
        Assert.Equal(new[] { ("A", "A"), ("A", "B"), ("A", "C"), ("B", "C") }, result.Conflicts.Select(conflict => (conflict.First.PackageId, conflict.Second.PackageId)));
        JunctionHextIntersection self = Assert.Single(result.Conflicts[0].Intersections);
        Assert.Equal((0x102u, 0x104UL), (self.StartRva, self.EndRva));
        Assert.Equal((1, 2), (self.First.StartLine, self.Second.StartLine));
        Assert.Equal(4, result.Conflicts[1].Intersections.Count);
        Assert.Equal("General", result.Conflicts[1].First.Section.Heading);
    }

    [Fact]
    public void ImportUsesSelectedFoldersAndKeepsHextOutOfReplacementFiles()
    {
        Write("mod.xml", """
            <ModInfo>
                <ConfigOption><ID>Mode</ID><Type>List</Type><Default>1</Default><Option Value="1">One</Option><Option Value="2">Two</Option></ConfigOption>
                <ModFolder Folder="One" ActiveWhen="Mode = 1"/>
                <ModFolder Folder="Two" ActiveWhen="Mode = 2"/>
            </ModInfo>
            """);
        Write("One/hext/ff8/en_nv/patch.txt", "400100 = 01");
        Write("Two/hext/ff8/en_nv/patch.txt", "400100 = 02");
        Write("One/movies/test.cam", "ordinary replacement");
        Write("Two/movies/test.cam", "alternate replacement");
        JunctionModPackage first = JunctionModImporter.Open(root);
        JunctionModPackage second = JunctionModImporter.Open(root, new Dictionary<string, int> { ["Mode"] = 2 });
        Assert.Equal("One/movies/test.cam", Assert.Single(first.Files).SourcePath);
        Assert.Equal("Two/movies/test.cam", Assert.Single(second.Files).SourcePath);
        JunctionHextDocument firstPatch = Assert.Single(first.HextDocuments);
        JunctionHextDocument secondPatch = Assert.Single(second.HextDocuments);
        Assert.NotEqual(Assert.Single(firstPatch.Sections).WriteFingerprint, Assert.Single(secondPatch.Sections).WriteFingerprint);
        Assert.Empty(first.HextAnalysis.Conflicts);
        Assert.Empty(second.HextAnalysis.Conflicts);
        Assert.Empty(first.Manifest.GameplayOverrides);
    }

    [Fact]
    public void RuntimeRescansIdenticalTimestampsAndReportsCrossPackageConflictUnderBothParents()
    {
        Write("Mods/Junction/One/mod.xml", "<ModInfo><Name>One</Name></ModInfo>");
        Write("Mods/Junction/Two/mod.xml", "<ModInfo><Name>Two</Name></ModInfo>");
        Write("Mods/Junction/One/movies/test.cam", "ordinary replacement");
        Write("Mods/Junction/One/hext/ff8/en_nv/patch.txt", "# One\n400100 = AA AA");
        string second = Write("Mods/Junction/Two/hext/ff8/en_nv/patch.txt", "# Two\n400101 = AA AA");
        using ModRuntime runtime = new(root, watch: false);
        Publish(runtime);

        Assert.Equal("Junction/One", Assert.Single(runtime.Catalog.Files).PackageId);
        Assert.All(runtime.Catalog.Packages, package =>
        {
            Assert.True(package.RequestedEnabled);
            Assert.Equal(package.Id == "Junction/One" ? ModEffectiveStatus.Active : ModEffectiveStatus.NoUsableEntries, package.Status);
            Assert.Single(package.JunctionHextConflicts);
            Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.PackageId == package.Id && diagnostic.Code == "junction-hext-overlap" && diagnostic.Message.Contains("0x101", StringComparison.Ordinal));
        });

        long generation = runtime.Catalog.Generation;
        DateTime stamp = File.GetLastWriteTimeUtc(second);
        File.WriteAllText(second, "# Two\n400102 = AA AA");
        File.SetLastWriteTimeUtc(second, stamp);
        runtime.RequestRefresh();
        Publish(runtime);
        Assert.True(runtime.Catalog.Generation > generation);
        Assert.DoesNotContain(runtime.Diagnostics, diagnostic => diagnostic.Code == "junction-hext-overlap");
        Assert.All(runtime.Catalog.Packages, package => Assert.Empty(package.JunctionHextConflicts));
        Assert.Equal("Junction/One", Assert.Single(runtime.Catalog.Files).PackageId);
    }

    [Fact]
    public void UnknownBoundsOnePackageWithholdSameProfileRecognitionForAnother()
    {
        Write("Mods/Junction/One/mod.xml", "<ModInfo><Name>One</Name></ModInfo>");
        Write("Mods/Junction/Two/mod.xml", "<ModInfo><Name>Two</Name></ModInfo>");
        Write("Mods/Junction/One/hext/ff8/en_nv/patch.txt", "400100 = AA AA");
        Write("Mods/Junction/Two/hext/ff8/en_nv/patch.hext", "400100^ = AA");
        using ModRuntime runtime = new(root, watch: false);
        Publish(runtime);
        Assert.All(runtime.Catalog.Packages, package => Assert.Equal(JunctionHext.ClassicEnglishNv, Assert.Single(package.JunctionHextIndeterminateProfiles)));
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.PackageId == "Junction/Two" && diagnostic.Code == "junction-hext-syntax");
        Assert.True(runtime.SetEnabled("Junction/Two", false).Success);
        Publish(runtime);
        Assert.All(runtime.Catalog.Packages, package => Assert.Empty(package.JunctionHextIndeterminateProfiles));
        Assert.DoesNotContain(runtime.Diagnostics, diagnostic => diagnostic.Code == "junction-hext-indeterminate");
        ModPackage disabled = Assert.Single(runtime.Catalog.Packages, package => package.Id == "Junction/Two");
        Assert.Equal(ModEffectiveStatus.Disabled, disabled.Status);
        Assert.Equal(CompatibilitySupport.Partial, disabled.Compatibility!.Support);
        Assert.Contains(runtime.Diagnostics, diagnostic => diagnostic.PackageId == disabled.Id && diagnostic.Code == "junction-hext-syntax");

        Assert.True(runtime.SetEnabled(disabled.Id, true).Success);
        Publish(runtime);
        Assert.All(runtime.Catalog.Packages, package => Assert.Equal(JunctionHext.ClassicEnglishNv, Assert.Single(package.JunctionHextIndeterminateProfiles)));
    }

    private static JunctionHextDocument Parse(string source, string path = "vector.txt", string profile = JunctionHext.ClassicEnglishNv)
    {
        using MemoryStream stream = new(Encoding.UTF8.GetBytes(source));
        return JunctionHext.Read(stream, path, profile);
    }

    private static void Publish(ModRuntime runtime)
    {
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
    }

    private string Write(string path, string content)
    {
        string file = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
        return file;
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
