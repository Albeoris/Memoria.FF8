using System.Text;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenManifestLayoutTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();

    private const string DisabledOption = """
        <!--ConfigOption-->
        <Type>Bool</Type>
        <Default>1</Default>
        <ID>Idle_Fix</ID>
        <Name>Idle</Name>
        <Description>Optional pose.</Description>
        <Option Value="0" Name="Off"/>
        <Option Value="1" Name="On"/>
        <!--/ConfigOption-->
        """;

    private const string Models = """
        <PreviewFile>Preview\</PreviewFile>
        <ConfigOption>
          <Type>List</Type><Default>0</Default><ID>Barret</ID><Name>Model</Name>
          <Option Value="0" Name="Original" PreviewFile="Preview\original.png"/>
          <Option Value="1" Name="Replacement"/>
        </ConfigOption>
        <ModFolder Folder="Baret\Models" ActiveWhen="Barret = 1"/>
        """;

    [Fact]
    public async Task DisabledOptionLeavesCatalogIdentityAndExclusionsIntactAfterInstallation()
    {
        Guid other = Guid.NewGuid();
        string path = Archive($"""
            <Name>Animations</Name>
            <Version>2.3</Version>
            <!--ModFolder Folder="unused" ActiveWhen="Idle_Fix=1"/-->
            {DisabledOption}
            <Compatibility><Forbid ModID="{other}">Other animations</Forbid></Compatibility>
            """, "char/aaaa.hrc");
        JunctionModPackage imported = SeventhHeavenModImporter.Open(path);
        Assert.Null(imported.Manifest.Id);
        Assert.Equal("Animations", imported.Name);
        Assert.Empty(imported.Manifest.Options);
        Assert.Equal(other, Assert.Single(imported.Manifest.ForbiddenMods));

        CancellationToken token = TestContext.Current.CancellationToken;
        RemoteModEntry entry = new(SeventhHeavenCatalog.SourceId, Guid.NewGuid(), "Animations", "2.3");
        string mods = Path.Combine(work.FullName, "Mods");
        ModPackageInstaller installer = new(ModPackageInstaller.StateDirectoryFor(mods), mods, "Classic/en", junctionSupported: false);
        ModPackageInstallPlan plan = await installer.InspectAsync(path, entry, token);
        await installer.RequestInstallAsync(plan, cancellationToken: token);
        Assert.True(Assert.Single(installer.RecoverAndApply()).Installed);
        Assert.True(Assert.Single(installer.CompleteStartupApplications([plan.PackageId])).Installed);
        using ModRuntime runtime = new(work.FullName, watch: false, modsDirectory: mods);
        Assert.True(runtime.PreparePending(force: true));
        Assert.True(runtime.CommitPending());
        ModPackage package = Assert.Single(runtime.InstalledPackages);
        Assert.True(package.MatchesCatalogEntry(entry));
        Assert.Equal(other, Assert.Single(package.JunctionMetadata!.ForbiddenMods));
    }

    [Fact]
    public async Task DisabledOptionCannotReplaceADeclaredPackageIdentity()
    {
        Guid declared = Guid.NewGuid();
        string path = Archive($"<ID>{declared}</ID><Version>1</Version>{DisabledOption}", "char/aaaa.hrc");
        Assert.Equal(declared, SeventhHeavenModImporter.Open(path).Manifest.Id);
        ModPackageInstaller installer = new(Path.Combine(work.FullName, "state"), Path.Combine(work.FullName, "Mods"), "Classic/en");
        RemoteModEntry entry = new(SeventhHeavenCatalog.SourceId, Guid.NewGuid(), "Test", "1");
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(path, entry, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DisabledOptionCannotHideLiveConditionsOrUnexpectedElements()
    {
        string referenced = Archive(DisabledOption + """<ModFolder Folder="assets" ActiveWhen="Idle_Fix = 1"/>""", "assets/char/aaaa.hrc");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(referenced));
        string nested = Archive(DisabledOption.Replace("<!--/ConfigOption-->", "<Compatibility/><!--/ConfigOption-->", StringComparison.Ordinal), "char/aaaa.hrc");
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(nested));
        string conflicting = Archive("<ID>" + Guid.NewGuid() + "</ID>" + DisabledOption.Replace("Idle_Fix", Guid.NewGuid().ToString(), StringComparison.Ordinal), "char/aaaa.hrc");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(conflicting));
        string invalid = Archive("<ID>invalid</ID>" + DisabledOption, "char/aaaa.hrc");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(invalid));
    }

    [Fact]
    public void PreviewDirectoryAndMissingRepeatedLetterPreserveTheSelectedModel()
    {
        string path = Archive(Models, "Preview/original.png", "Preview/alternate.png", "BARRET/Models/battle/sbaa");
        Assert.Empty(SeventhHeavenModImporter.Open(path).Files);
        JunctionModPackage package = SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Barret"] = 1 });
        JunctionReplacement selected = Assert.Single(package.Files);
        Assert.Equal("battle/sbaa", selected.RelativePath);
        Assert.Equal("BARRET/Models/battle/sbaa", selected.SourcePath);
    }

    [Fact]
    public void SharedMissingFolderIsResolvedForThePresetToo()
    {
        string path = Archive(Models + """
            <ConfigOption><Type>Bool</Type><Default>1</Default><ID>Preset</ID></ConfigOption>
            <ModFolder Folder="Baret/Models" ActiveWhen="Preset = 1"/>
            """, "Barret/Models/battle/sbaa");
        Assert.Equal("Barret/Models/battle/sbaa", Assert.Single(SeventhHeavenModImporter.Open(path).Files).SourcePath);
    }

    [Fact]
    public void HyphenatedFolderSettingRespectsAnExplicitMatchAndDependency()
    {
        Guid dependency = Guid.NewGuid();
        string manifest = $"""
            <ConfigOption><Type>List</Type><Default>1</Default><ID>Extra-ItemsID</ID><Option Value="1" Name="Enabled"/></ConfigOption>
            <ModFolder Folder="Extra Items" ActiveWhen="Extra ItemsID = 1"/>
            <Compatibility><Require ModID="{dependency}" /></Compatibility>
            """;
        JunctionModPackage selected = SeventhHeavenModImporter.Open(Archive(manifest, "Extra Items/kernel/kernel.bin"));
        Assert.Single(selected.Files);
        Assert.Equal(dependency, Assert.Single(selected.Manifest.RequiredMods));
        const string explicitSetting = """<ConfigOption><Type>Bool</Type><Default>0</Default><ID>Extra ItemsID</ID></ConfigOption>""";
        Assert.Empty(SeventhHeavenModImporter.Open(Archive(manifest + explicitSetting, "Extra Items/kernel/kernel.bin")).Files);
    }

    [Theory]
    [InlineData("../Preview/")]
    [InlineData("Preview//")]
    [InlineData("Preview/../")]
    [InlineData("/Preview/")]
    [InlineData("battle/")]
    public void DirectoryPlaceholdersCannotBypassPathValidation(string preview)
    {
        string path = Archive($"<PreviewFile>{preview}</PreviewFile>", "battle/sbaa");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(path));
    }

    [Theory]
    [InlineData("Preview/plugin.dll")]
    [InlineData("Preview/payload.bin")]
    public void PreviewDirectoryDoesNotHideNonArtwork(string payload)
    {
        string path = Archive("<PreviewFile>Preview/</PreviewFile>", payload, "char/aaaa.hrc");
        Assert.Throws<NotSupportedException>(() => SeventhHeavenModImporter.Open(path));
    }

    [Fact]
    public void MissingFolderCannotStealAnotherChoicesFiles()
    {
        string path = Archive(Models + """<ModFolder Folder="Barret/Models" ActiveWhen="Barret = 0"/>""", "Barret/Models/battle/sbaa");
        Assert.Empty(SeventhHeavenModImporter.Open(path, new Dictionary<string, int> { ["Barret"] = 1 }).Files);
        Assert.Equal("battle/sbaa", Assert.Single(SeventhHeavenModImporter.Open(path).Files).RelativePath);
    }

    [Fact]
    public void CompatibilityOrderingRetainsBothDirectionsWithoutChangingRequirements()
    {
        Guid before = Guid.NewGuid();
        Guid after = Guid.NewGuid();
        Guid required = Guid.NewGuid();
        string path = Archive($"""
            <Compatibility>
              <Require ModID="{required}" />
              <OrderConstraints><After>{after}</After></OrderConstraints>
            </Compatibility>
            <OrderConstraints><Before>{before}</Before></OrderConstraints>
            """, "battle/sbaa");
        JunctionManifestMetadata metadata = SeventhHeavenModImporter.Open(path).Manifest;
        Assert.Equal(required, Assert.Single(metadata.RequiredMods));
        Assert.Equal(before, Assert.Single(metadata.Before));
        Assert.Equal(after, Assert.Single(metadata.After));
        string invalid = Archive("<Compatibility><OrderConstraints><After>bad</After></OrderConstraints></Compatibility>", "battle/sbaa");
        Assert.Throws<InvalidDataException>(() => SeventhHeavenModImporter.Open(invalid));
    }

    private string Archive(string fields, params string[] files)
    {
        string path = Path.Combine(work.FullName, Guid.NewGuid() + ".iro");
        JunctionImporterTests.WriteArchive(path, 0x10002, [("mod.xml", 0, Encoding.UTF8.GetBytes("<ModInfo>" + fields + "</ModInfo>")), .. files.Select(file => (file, 0, new byte[] { 1 }))]);
        return path;
    }

    public void Dispose()
    {
        work.Delete(recursive: true);
    }
}
