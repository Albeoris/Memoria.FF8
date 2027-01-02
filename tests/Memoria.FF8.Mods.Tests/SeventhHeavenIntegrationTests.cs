using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Mods.Localization;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods.Tests;

public sealed class SeventhHeavenIntegrationTests : IDisposable
{
    private readonly DirectoryInfo work = Directory.CreateTempSubdirectory();
    private readonly Guid id = Guid.NewGuid();
    private string Mods => Path.Combine(work.FullName, "Mods");
    private string Ff7 => Path.Combine(work.FullName, "VII");
    private RemoteModEntry Entry => new(SeventhHeavenCatalog.SourceId, id, "Test", "1.0");
    private ModPackageInstaller Installer() => new(ModPackageInstaller.StateDirectoryFor(Mods), Mods, "Classic/en", junctionSupported: false);
    private LaunchOptions Options => new() { GameDirectory = work.FullName, Ff7GameDirectory = Ff7, Ff7ResourceLanguage = "en", ModsDirectory = Mods };

    public SeventhHeavenIntegrationTests()
    {
        string data = Path.Combine(Ff7, "data");
        string field = Directory.CreateDirectory(Path.Combine(data, "field")).FullName;
        File.WriteAllBytes(Path.Combine(field, "flevel.lgp"), []);
        File.WriteAllBytes(Path.Combine(field, "char.lgp"), []);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(data, "music_ogg")).FullName, "aseri.ogg"), [5]);
        File.WriteAllBytes(Path.Combine(Directory.CreateDirectory(Path.Combine(data, "battle")).FullName, "kage.dat"), [4, 5]);
    }

    private string WriteArchive(string path, byte value = 7)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string manifest = $"<ModInfo><ID>{id}</ID><Name>Test</Name><Version>1.0</Version></ModInfo>";
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("music/vgmstream/aseri.ogg", 0, [value]), ("battle/kage.dat", 0, [value]));
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallPreviewActivateDisableAndUninstall(bool wrapped)
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string path = WriteArchive(Path.Combine(work.FullName, "package.iro"));
        if (wrapped)
        {
            string outer = Path.Combine(work.FullName, "wrapper.zip");
            using ZipArchive zip = ZipFile.Open(outer, ZipArchiveMode.Create);
            zip.CreateEntryFromFile(path, "package.iro");
            path = outer;
        }

        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, Entry, token);
        Assert.EndsWith(".iro", plan.Destination);
        Assert.StartsWith("SeventhHeaven/", plan.PackageId);
        using (ModPreviewDocument prepared = await installer.OpenPreviewAsync(plan, token))
        {
            await VerifyComparison(prepared, token);
        }
        await installer.RequestInstallAsync(plan, cancellationToken: token);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);
        Assert.True(Installer().GetStatus(Entry)!.CanUninstall);
        using (ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods))
        {
            Publish(mods);
            ModPackage package = Assert.Single(mods.Catalog.Packages);
            Assert.Equal(ModFormat.SeventhHeaven, package.Format);
            Assert.Equal(ModEffectiveStatus.Active, package.Status);
            Assert.True(package.MatchesCatalogEntry(Entry));
            Assert.False(package.MatchesCatalogEntry(Entry with { SourceId = RemoteModCatalogAdapter.SourceId }));
            using ModPreviewDocument installed = ModPreviewDocument.Open(package, token);
            using SeventhHeavenMount mount = new();
            Ff7Installation crossover = mount.Open(Options, mods.Catalog);
            Assert.Equal(7, Track(crossover));
            Assert.Equal(7, Track(mount.Open(Options)));
            Assert.Equal(7, File.ReadAllBytes(crossover.GetRequired(Ff7ResourceRole.BattleShadow).Path)[0]);
            Assert.True(mods.SetEnabled(plan.PackageId, false).Success);
            Publish(mods);
            Assert.Equal(5, Track(mount.Open(Options, mods.Catalog)));
            Assert.Equal(5, Track(mount.Open(Options)));
            Assert.Equal(7, Track(crossover));
            await VerifyComparison(installed, token);
        }
        Installer().RequestUninstall(Entry);
        Assert.False(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.False(File.Exists(plan.Destination));
    }

    [Fact]
    public void LanguageChangesKeepTheMountedResourceGeneration()
    {
        WriteArchive(Path.Combine(Mods, "SeventhHeaven", "A.iro"));
        LocalizationProject project = new()
        {
            Manifest = new() { TargetLanguage = "ru", MappingVersion = "ff7-1", ExtensionData = new() { ["packageName"] = System.Text.Json.JsonSerializer.SerializeToElement("Example") } },
            Entries = [new() { Category = "FF7", File = "ff7.field", Key = "$en_ff7.field_md1stin.0", Target = "Станция" }]
        };
        Ff7Localization.WriteNew(project, Path.Combine(Mods, "Memoria", "Example"), "json", "single", TestContext.Current.CancellationToken);
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        string package = mods.Catalog.Packages.Single(entry => entry.HasFf7Localization).Id;
        Assert.True(mods.SetEnabled(package, true).Success);
        Publish(mods);
        using SeventhHeavenMount mount = new();
        Ff7Installation selected = mount.Open(Options, mods.Catalog);
        Assert.Equal("Станция", selected.Localizer?.Find("ff7.field.md1stin.0"));
        Assert.Equal(7, Track(selected));
        Assert.True(mods.SetEnabled(package, false).Success);
        Publish(mods);
        Ff7Installation original = Ff7Localization.Apply(selected, mods.Catalog);
        Assert.Null(original.Localizer);
        Assert.Equal(7, Track(original));
        Assert.Equal("Станция", selected.Localizer?.Find("ff7.field.md1stin.0"));
    }

    [Fact]
    public void SameIdAndSamePathInBothGamesUseIndependentResources()
    {
        WriteArchive(Path.Combine(Mods, "SeventhHeaven", "A.iro"));
        WriteArchive(Path.Combine(Mods, "SeventhHeaven", "B.iro"), 8);
        string ff8 = Directory.CreateDirectory(Path.Combine(Mods, "Junction", "A")).FullName;
        File.WriteAllText(Path.Combine(ff8, "mod.xml"), $"<ModInfo><ID>{id}</ID><Name>VIII</Name><Version>2</Version></ModInfo>");
        Directory.CreateDirectory(Path.Combine(ff8, "battle"));
        File.WriteAllBytes(Path.Combine(ff8, "battle", "kage.dat"), [9]);
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        using SeventhHeavenMount mount = new();
        Assert.Equal(9, Assert.Single(mods.Catalog.FindAll(ModFormat.Junction, "battle/kage.dat")).ReadBytes()[0]);
        Assert.Equal(7, Track(mount.Open(Options, mods.Catalog)));
        Assert.True(mods.SetEnabled("SeventhHeaven/A.iro", false).Success);
        Publish(mods);
        Assert.Equal(8, Track(mount.Open(Options, mods.Catalog)));
        Assert.Equal(9, Assert.Single(mods.Catalog.FindAll(ModFormat.Junction, "battle/kage.dat")).ReadBytes()[0]);
    }

    [Fact]
    public async Task CharacterGeometryComparisonOpensTheOriginalArchiveAndTheSelectedMember()
    {
        byte[] triangle = new byte[128 + 36 + 28 + 56];
        BinaryPrimitives.WriteInt32LittleEndian(triangle.AsSpan(12), 3);
        BinaryPrimitives.WriteInt32LittleEndian(triangle.AsSpan(36), 1);
        BinaryPrimitives.WriteInt32LittleEndian(triangle.AsSpan(52), 1);
        BinaryPrimitives.WriteSingleLittleEndian(triangle.AsSpan(140), 1);
        BinaryPrimitives.WriteSingleLittleEndian(triangle.AsSpan(156), 1);
        triangle[172] = 1;
        triangle[174] = 2;
        triangle[200] = 1;
        triangle[208] = 3;
        WriteLgp("field/char.lgp", "hand.p", triangle);

        BinaryPrimitives.WriteSingleLittleEndian(triangle.AsSpan(140), 2);
        string folder = Directory.CreateDirectory(Path.Combine(Mods, "SeventhHeaven", "Mesh")).FullName;
        File.WriteAllText(Path.Combine(folder, "mod.xml"), "<ModInfo><Name>Model</Name></ModInfo>");
        Directory.CreateDirectory(Path.Combine(folder, "char"));
        File.WriteAllBytes(Path.Combine(folder, "char", "hand.p"), triangle);
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        CancellationToken token = TestContext.Current.CancellationToken;
        using ModPreviewDocument preview = ModPreviewDocument.Open(Assert.Single(mods.Catalog.Packages), token);
        ModPreviewResourcesProfile profile = new(work.FullName) { Ff7GameDirectory = Ff7, Ff7ResourceLanguage = "en" };
        ModPreviewComparison comparison = await preview.CompareAsync(Assert.Single(preview.Entries), profile, token);
        Assert.Equal(1, comparison.Before.Model!.Meshes.Single().Vertices[1].Position.X);
        Assert.Equal(2, comparison.After.Model!.Meshes.Single().Vertices[1].Position.X);
        using SeventhHeavenMount mount = new();
        using var archive = mount.Open(Options, mods.Catalog).OpenArchive(Ff7ResourceRole.CharacterArchive);
        Assert.Equal(triangle, archive.ReadEntry(Assert.Single(archive.Find("hand.p"))));
    }

    [Fact]
    public async Task OnlyMissingIdentityFieldsComeFromTheManagedCatalog()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string path = Path.Combine(work.FullName, "anonymous.iro");
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, "<ModInfo><Name>Music</Name></ModInfo>"u8.ToArray()), ("music/vgmstream/aseri.ogg", 0, [8]));
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, Entry, token);
        await installer.RequestInstallAsync(plan, cancellationToken: token);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Installer().CompleteStartupApplications([plan.PackageId]);
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        ModPackage package = Assert.Single(mods.Catalog.Packages);
        Assert.True(package.MatchesCatalogEntry(Entry));
        Assert.Equal(Entry.Version, package.JunctionMetadata!.Version);
        Assert.Null(SeventhHeavenModImporter.Open(path).Manifest.Id);
        string other = WriteArchive(Path.Combine(work.FullName, "known.iro"));
        await Assert.ThrowsAsync<InvalidDataException>(() => installer.InspectAsync(other, Entry with { Id = Guid.NewGuid() }, token));
    }

    [Fact]
    public void MovieFoldersResolveCameraAndVideoAliasesWithoutAuthoringIndexes()
    {
        string path = Path.Combine(work.FullName, "movies.iro");
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, "<ModInfo><ModFolder Folder=\"common\" /></ModInfo>"u8.ToArray()),
            ("common/cd/moviecam.lgp", 0, [1]), ("common/movies/moviecam.lgp", 0, [2]),
            ("common/movies/BL_proxy/ending1.avi/free_run.blen_tc", 0, [3]), ("common/movies/BL_proxy/ending1.avi/proxy_100.avi", 0, [3]), ("common/bike.avi", 0, [4]));
        JunctionModPackage package = SeventhHeavenModImporter.Open(path);
        Assert.Equal(2, package.Files.Count);
        Assert.Contains(package.Files, file => file.RelativePath == "movies/bike.avi");
        using Stream camera = Assert.Single(package.Files, file => file.RelativePath == "cd/moviecam.lgp").OpenRead();
        Assert.Equal(1, camera.ReadByte());
    }

    private void WriteLgp(string path, string member, byte[] data)
    {
        byte[] lgp = new byte[3645 + 24 + data.Length];
        "SQUARESOFT"u8.CopyTo(lgp.AsSpan(2));
        lgp[12] = 1;
        Encoding.ASCII.GetBytes(member, lgp.AsSpan(16, 20));
        BinaryPrimitives.WriteInt32LittleEndian(lgp.AsSpan(36), 3645);
        Encoding.ASCII.GetBytes(member, lgp.AsSpan(3645, 20));
        BinaryPrimitives.WriteInt32LittleEndian(lgp.AsSpan(3665), data.Length);
        data.CopyTo(lgp, 3669);
        string file = Path.Combine(Ff7, "data", path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file, lgp);
    }

    private static byte[] Texture(uint color)
    {
        byte[] tex = new byte[0xEC + 8 + 1];
        tex[0] = 1;
        tex[0x30] = 2;
        tex[0x34] = 1;
        tex[0x3C] = 1;
        tex[0x40] = 1;
        tex[0x58] = 2;
        tex[0x68] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(0xEC), color);
        BinaryPrimitives.WriteUInt32LittleEndian(tex.AsSpan(0xF0), 0xFF00FF00);
        return tex;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OpeningCreditsAloneInstallAndMountNativeOrExternalArtwork(bool external)
    {
        const uint original = 0xFFFF0000;
        const uint replacement = 0xFF0C2238;
        WriteLgp("cd/cr_us.lgp", "opback_a.tex", Texture(original));
        PixelImage image = new(8, 4);
        Array.Fill(image.Pixels, new Rgba32(12, 34, 56, 255));
        string path = Path.Combine(work.FullName, "titles.iro");
        string manifest = $"<ModInfo><ID>{id}</ID><Name>Titles</Name><Version>1.0</Version></ModInfo>";
        string address = external ? "cr/opback_a_00.png" : "cr/opback_a.tex";
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), (address, 0, external ? LocalizationArtworkExporter.EncodePng(image) : Texture(replacement)));
        CancellationToken token = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, Entry, token);
        Assert.False(plan.RequiresConfiguration);
        await installer.RequestInstallAsync(plan, cancellationToken: token);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);

        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(mods.Catalog.Packages).Status);
        using SeventhHeavenMount mount = new();
        PcTexture selected = mount.Open(Options, mods.Catalog).ReadTexture("cr/opback_a.tex");
        if (external)
        {
            PcTextureImage artwork = Assert.IsType<PcTextureImage>(selected.GetExternalImage());
            Assert.Equal((8, 4), (artwork.Width, artwork.Height));
            Assert.Equal(replacement, artwork.Argb.Span[0]);
            Assert.Equal(original, selected.Palettes[0][0]);
        }
        else
        {
            Assert.Equal(replacement, selected.Palettes[0][0]);
        }
        Assert.True(mods.SetEnabled(plan.PackageId, false).Success);
        Publish(mods);
        PcTexture restored = mount.Open(Options, mods.Catalog).ReadTexture("cr/opback_a.tex");
        Assert.Equal(original, restored.Palettes[0][0]);
        Assert.Null(restored.GetExternalImage());
    }

    [Fact]
    public async Task TextureComparisonAndPlaybackUseTheSelectedPaletteWithoutCroppingOrOverwritingOtherPalettes()
    {
        string battle = Path.Combine(Ff7, "data", "battle");
        byte[] tex = Texture(0xFFFF0000);
        File.WriteAllBytes(Path.Combine(battle, "seffect1.tex"), tex);
        PixelImage image = new(8, 4);
        Array.Fill(image.Pixels, new Rgba32(12, 34, 56, 255));
        string path = Path.Combine(Mods, "SeventhHeaven", "Textures.iro");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, "<ModInfo />"u8.ToArray()), ("SEFFECT1_01.PNG", 0, LocalizationArtworkExporter.EncodePng(image)));
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        CancellationToken token = TestContext.Current.CancellationToken;
        using ModPreviewDocument preview = ModPreviewDocument.Open(Assert.Single(mods.Catalog.Packages), token);
        ModPreviewResourcesProfile profile = new(work.FullName) { Ff7GameDirectory = Ff7, Ff7ResourceLanguage = "en" };
        ModPreviewComparison comparison = await preview.CompareAsync(Assert.Single(preview.Entries), profile, token);
        Assert.Equal(new Rgba32(0, 255, 0, 255), comparison.Before.Image!.Pixels.Single());
        Assert.Equal((8, 4), (comparison.After.Image!.Width, comparison.After.Image.Height));
        using SeventhHeavenMount mount = new();
        PcTexture selected = mount.Open(Options, mods.Catalog).ReadTexture("battle/seffect1.tex");
        Assert.Null(selected.GetExternalImage(0));
        PcTextureImage replacement = Assert.IsType<PcTextureImage>(selected.GetExternalImage(1));
        Assert.Equal((8, 4), (replacement.Width, replacement.Height));
        Assert.Equal(0xFF0C2238u, replacement.Argb.Span[^1]);
        Assert.Equal(tex, File.ReadAllBytes(Path.Combine(battle, "seffect1.tex")));
    }

    [Fact]
    public void MediaFilesAreResolvedOnlyOnFirstPlayback()
    {
        int calls = 0;
        string source = Path.Combine(work.FullName, "replacement.ogg");
        File.WriteAllBytes(source, [7]);
        Ff7Installation installation = Ff7Installation.Discover(Ff7, "en").WithReplacementSources(new Dictionary<string, Func<string>>
        {
            ["music/vgmstream/aseri.ogg"] = () =>
            {
                calls++;
                return source;
            },
            ["movies/intro.avi"] = () => throw new InvalidOperationException("The movie was not requested.")
        });
        Assert.Equal(0, calls);
        Assert.Equal(7, Track(installation));
        Assert.Equal(7, Track(installation));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task OptionalOnlyReplacementWaitsForConfigurationBeforeActivation()
    {
        string path = Path.Combine(work.FullName, "choice.iro");
        string manifest = $"""
            <ModInfo>
              <ID>{id}</ID><Version>1</Version>
              <ConfigOption><ID>Track</ID><Type>List</Type><Default>0</Default>
                <Option Value="0" Name="Original" />
                <Option Value="1" Name="Alternate" />
              </ConfigOption>
              <ModFolder Folder="alternate" ActiveWhen="Track=1" />
            </ModInfo>
            """;
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("alternate/music/vgmstream/aseri.ogg", 0, [8]));
        CancellationToken token = TestContext.Current.CancellationToken;
        ModPackageInstaller installer = Installer();
        ModPackageInstallPlan plan = await installer.InspectAsync(path, Entry, token);
        Assert.True(plan.RequiresConfiguration);
        await installer.RequestInstallAsync(plan, cancellationToken: token);
        Assert.True(Assert.Single(Installer().RecoverAndApply()).Installed);
        Assert.True(Assert.Single(Installer().CompleteStartupApplications([plan.PackageId])).Installed);
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        Publish(mods);
        Assert.Equal(ModEffectiveStatus.Disabled, Assert.Single(mods.Catalog.Packages).Status);
        ModConfiguration.WriteJunctionOption(plan.Destination + ".ini", "Track", 1);
        Assert.True(mods.SetEnabled(plan.PackageId, true).Success);
        Publish(mods);
        using SeventhHeavenMount mount = new();
        Assert.Equal(8, Track(mount.Open(Options, mods.Catalog)));
    }

    [Fact]
    public async Task InactiveExecutablePayloadIsNeverInstalled()
    {
        string path = Path.Combine(work.FullName, "patch.iro");
        string manifest = $"<ModInfo><ID>{id}</ID><Version>1</Version><ModFolder Folder=\"assets\" /></ModInfo>";
        JunctionImporterTests.WriteArchive(path, 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("assets/music/vgmstream/aseri.ogg", 0, [7]), ("inactive/hext/test.txt", 0, [1]));
        await Assert.ThrowsAsync<NotSupportedException>(() => Installer().InspectAsync(path, Entry, TestContext.Current.CancellationToken));
        Assert.False(Directory.Exists(Path.Combine(Mods, "SeventhHeaven")));
    }

    private async Task VerifyComparison(ModPreviewDocument preview, CancellationToken token)
    {
        ModPreviewResourcesProfile profile = new(work.FullName) { Ff7GameDirectory = Ff7, Ff7ResourceLanguage = "en" };
        Assert.Equal(2, preview.CreateComparisonTree(profile).Branches.Count);
        ModPreviewComparison data = await preview.CompareAsync(Assert.Single(preview.Entries, item => !item.IsMedia), profile, token);
        Assert.NotEqual(data.Before.Text, data.After.Text);
        using ModPreviewMediaSources media = await preview.OpenMediaAsync(Assert.Single(preview.Entries, item => item.IsMedia), profile, token);
        Assert.Equal(5, File.ReadAllBytes(media.Before!.Path!)[0]);
        Assert.Equal(7, media.After.Read!()[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConditionalFoldersOverrideStaticFilesAndTrackSessionState(bool archive)
    {
        WriteLgp("battle/battle.lgp", "ruaa", [0]);
        const string manifest = """
            <ModInfo>
              <ConfigOption><Type>Bool</Type><ID>Visible</ID><Default>1</Default></ConfigOption>
              <ModFolder Folder="base"/>
              <Conditional Folder="base/first">
                <ActiveWhen><and><option>Visible = 1</option><GameLanguage>EN</GameLanguage></and></ActiveWhen>
                <And>
                  <RuntimeVar Var="FieldID" Values="120..125"/>
                  <RuntimeVar Var="PPV" Values="1,0x21"/>
                  <Not><RuntimeVar Var="CloudWeapon" Values="3"/></Not>
                </And>
              </Conditional>
              <Conditional Folder="alternate" ActiveWhen="Visible = 1">
                <RuntimeVar Var="CloudWeapon" Values="3"/>
                <Or ApplyTo="battle\RUAA">
                  <RuntimeVar Var="BarretWeapon" Values="9"/>
                  <RuntimeVar Var="AerisWeapon" Values="15"/>
                  <RuntimeVar Var="CidWeapon" Values="25"/>
                </Or>
              </Conditional>
            </ModInfo>
            """;
        string folder = Directory.CreateDirectory(Path.Combine(Mods, "SeventhHeaven")).FullName;
        (string Name, int Flags, byte[] Bytes)[] payload =
        [
            ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)),
            ("base/battle/ruaa", 0, [1]),
            ("base/first/battle/ruaa", 0, [2]),
            ("alternate/battle/ruaa", 0, [3])
        ];
        if (archive)
        {
            JunctionImporterTests.WriteArchive(Path.Combine(folder, "conditional.iro"), 0x10002, payload);
        }
        else
        {
            foreach ((string name, _, byte[] bytes) in payload)
            {
                string path = Path.Combine(folder, "conditional", name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
        }
        using SeventhHeavenMount mount = new();
        Ff7Installation initial = mount.Open(Options).WithLocalizer(null);
        static byte Model(Ff7Installation resources)
        {
            using LgpArchive archive = resources.OpenArchive(Ff7ResourceRole.BattleArchive);
            return archive.ReadEntry(Assert.Single(archive.Find("ruaa")))[0];
        }

        Ff7ResourceContext state = new(120, 1, 0, 0, 0, 0);
        Ff7Installation first = initial.ForContext(state);
        Assert.True(initial.HasConditionalReplacements);
        Assert.Equal(1, Model(initial));
        Assert.Equal(2, Model(first));
        Assert.Same(first, first.ForContext(state with { FieldId = 125, PPV = 33 }));
        Assert.Same(initial, first.ForContext(state with { PPV = 32 }));
        Assert.Same(initial, first.ForContext(state with { FieldId = 126 }));
        Assert.Same(initial, first.ForContext(state with { CloudWeapon = 3 }));
        Assert.Equal(2, Model(initial.ForContext(state with { BarretWeapon = 9 })));
        Assert.Equal(3, Model(first.ForContext(state with { BarretWeapon = 9, PPV = 2 })));
        Assert.Equal(3, Model(first.ForContext(state with { AerisWeapon = 15, FieldId = 119 })));
        Assert.Equal(3, Model(first.ForContext(state with { CidWeapon = 25, CloudWeapon = 3 })));
        Assert.Equal(2, Model(first));
    }

    [Fact]
    public void PackagePriorityAndManifestReloadKeepOlderSelectionsIndependent()
    {
        WriteLgp("battle/battle.lgp", "ruaa", [0]);
        string directory = Directory.CreateDirectory(Path.Combine(Mods, "SeventhHeaven", "A")).FullName;
        string variant = Directory.CreateDirectory(Path.Combine(directory, "alternate", "battle")).FullName;
        File.WriteAllBytes(Path.Combine(variant, "ruaa"), [1]);
        void SetField(int field)
        {
            File.WriteAllText(Path.Combine(directory, "mod.xml"), $"""<ModInfo><Conditional Folder="alternate"><RuntimeVar Var="FieldID" Values="{field}"/></Conditional></ModInfo>""");
        }
        SetField(120);
        JunctionImporterTests.WriteArchive(Path.Combine(Mods, "SeventhHeaven", "B.iro"), 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes("<ModInfo/>")), ("battle/ruaa", 0, [2]));
        using ModRuntime mods = new(work.FullName, watch: false, modsDirectory: Mods);
        using SeventhHeavenMount mount = new();
        Publish(mods);
        Ff7Installation first = mount.Open(Options, mods.Catalog);
        static byte Read(Ff7Installation installation, int field)
        {
            using LgpArchive archive = installation.ForContext(new(field, 0, 0, 0, 0, 0)).OpenArchive(Ff7ResourceRole.BattleArchive);
            return archive.ReadEntry(Assert.Single(archive.Find("ruaa")))[0];
        }
        Assert.Equal(1, Read(first, 120));
        Assert.Equal(2, Read(first, 121));
        SetField(121);
        mods.RequestRefresh();
        Publish(mods);
        Ff7Installation second = mount.Open(Options, mods.Catalog);
        Assert.Equal(2, Read(second, 120));
        Assert.Equal(1, Read(second, 121));
        Assert.Equal(1, Read(first, 120));
    }

    [Fact]
    public void OriginalImageConditionsResolveBeforeTheFirstSession()
    {
        string? game = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrEmpty(game), "Requires original FFVII game data.");
        const string manifest = """
            <ModInfo>
              <Conditional Folder="original">
                <And>
                  <RuntimeVar Var="Byte:0x719C60" Values="137"/>
                  <RuntimeVar Var="Byte:0x914B1D" Values="0"/>
                </And>
              </Conditional>
              <Conditional Folder="other"><RuntimeVar Var="Byte:0x914B1A" Values="1"/></Conditional>
            </ModInfo>
            """;
        string folder = Directory.CreateDirectory(Path.Combine(Mods, "SeventhHeaven")).FullName;
        JunctionImporterTests.WriteArchive(Path.Combine(folder, "data.iro"), 0x10002, ("mod.xml", 0, Encoding.UTF8.GetBytes(manifest)), ("original/kernel/kernel2.bin", 0, [9]), ("original/kernel/kernel.bonez", 0, [3]), ("other/kernel/kernel2.bin", 0, [7]), ("kernel/kernel2.bin", 0, [5]));
        using SeventhHeavenMount mount = new();
        Ff7Installation selected = mount.Open(new LaunchOptions { GameDirectory = work.FullName, Ff7GameDirectory = game, Ff7ResourceLanguage = "en", ModsDirectory = Mods });
        Assert.False(selected.HasConditionalReplacements);
        Assert.Equal(9, File.ReadAllBytes(selected.GetRequired(Ff7ResourceRole.Kernel2).Path)[0]);
        Assert.Equal(0, selected.ReadOriginalModMarker(0x914B20));
        Assert.Equal(0, selected.ReadOriginalModMarker(0x914B1A));
        Assert.Equal(0, selected.ReadOriginalModMarker(0x913FAE));
        Assert.Equal(14, selected.ReadOriginalModMarker(0x92229B));
        Assert.Throws<NotSupportedException>(() => selected.ReadOriginalModMarker(0x400000));
    }

    private static byte Track(Ff7Installation installation) => File.ReadAllBytes(Ff7MusicResources.ResolvePath(installation, "aseri"))[0];

    private static void Publish(ModRuntime mods)
    {
        Assert.True(mods.PreparePending(force: true));
        Assert.True(mods.CommitPending());
    }

    public void Dispose()
    {
        work.Delete(true);
    }
}
