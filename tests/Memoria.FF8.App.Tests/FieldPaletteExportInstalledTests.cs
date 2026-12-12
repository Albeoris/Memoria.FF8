using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Memoria.FF8.Assets;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class FieldPaletteExportInstalledTests
{
    [Fact]
    public void OriginalFieldExportsPreservePlainArtworkAndRequireAnExecutedSlotForPaletteAlternatives()
    {
        string pagePath = TestResources.FixturePath("field-train-page");
        using InstalledBattleResourceFixture fixture = new();
        using GameAssets assets = new(TestResources.GameDirectory, resources: fixture.Host.Resources);
        string directory = Path.Combine(Path.GetTempPath(), "memoria-field-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            TextureBuildContext[] contexts = assets.LoadAddressableCatalogTextureUnit(new("ff8", "field/bvtr_1/bvtr_1.mim", "workspace"))!.Where(context => context.Layout == "classic-field-tile").ToArray();
            TextureBuildContext light = Assert.Single(contexts, context => context.Key.Subresource == "tile/1128");
            NotSupportedException ambiguity = Assert.Throws<NotSupportedException>(() => assets.Resources.ResolveForExport(light));
            Assert.Contains("tile/1128", ambiguity.Message);
            TextureCatalogEntry entry = Assert.IsType<TextureCatalogEntry>(assets.FindCatalogTextureTarget(TextureTarget.FromContext(light), TestContext.Current.CancellationToken));
            Assert.Throws<NotSupportedException>(() => TextureExchange.Export(assets, new[] { entry }, directory, resolved: true, cancellationToken: TestContext.Current.CancellationToken));
            string workspace = Path.Combine(directory, "ambiguous.ora");
            Assert.Throws<NotSupportedException>(() => assets.ExportFieldTextureWorkspace("bvtr_1", workspace, TestContext.Current.CancellationToken, resolved: true));
            Assert.False(Directory.Exists(directory));

            TextureSourceSnapshot[] captured = contexts.Select(context =>
            {
                TextureBuildContext selected = context.WithNativePaletteSlot(context.Key == light.Key ? 2 : 0);
                return new TextureSourceSnapshot(selected, assets.Resources.ResolveForExport(selected), assets.Resources.Generation) { InstalledOriginal = assets.Resources.ResolveOriginalForExport(selected) };
            }).ToArray();
            TextureSourceSnapshot selectedLight = Assert.Single(captured, snapshot => snapshot.Context.Key == light.Key);
            string imagePath = Assert.Single(TextureExchange.Export(assets, new[] { selectedLight }, Path.Combine(directory, "selected"), resolved: true, cancellationToken: TestContext.Current.CancellationToken).Files);
            Assert.Equal(selectedLight.Resolved.Image[0, 0].R, TextureImageDecoder.Decode(File.ReadAllBytes(imagePath), imagePath).Image[0, 0].R);
            Assert.Equal(TextureTarget.FromContext(light), TextureExchange.ReadMetadata(imagePath)!.Target);
            string capturedWorkspace = Path.Combine(directory, "captured.ora");
            assets.ExportFieldTextureWorkspace("bvtr_1", capturedWorkspace, TestContext.Current.CancellationToken, resolved: true, capturedSources: captured.ToDictionary(snapshot => snapshot.Target));
            TextureWorkspaceTile restoredLight = Assert.Single(assets.ImportFieldTextureWorkspace(capturedWorkspace, TestContext.Current.CancellationToken), tile => tile.Target == selectedLight.Target);
            Assert.Equal(selectedLight.Resolved.Image[0, 0].R, restoredLight.Image[0, 0].R);

            ModFile[] plain = fixture.Host.Mods.Catalog.Files.Where(file => Regex.IsMatch(file.RelativePath, @"\Atextures/field_bg/bv/bvtr_1/bvtr_1_[0-9]+\.dds\z", RegexOptions.CultureInvariant)).GroupBy(file => file.RelativePath).Select(group => group.First()).ToArray();
            ModFile supplied = Assert.Single(plain, file => file.RelativePath.EndsWith("/bvtr_1_0.dds", StringComparison.Ordinal));
            Assert.Equal(SHA256.HashData(File.ReadAllBytes(pagePath)), SHA256.HashData(supplied.ReadBytes()));
            assets.Resources.Prepare(new DemasterTextureResolver(new(1, [], plain))).Commit();
            string plainWorkspace = Path.Combine(directory, "plain.ora");
            assets.ValidateFieldTextureWorkspaceExport("bvtr_1", resolved: true, cancellationToken: TestContext.Current.CancellationToken);
            assets.ExportFieldTextureWorkspace("bvtr_1", plainWorkspace, TestContext.Current.CancellationToken, resolved: true);
            TextureWorkspaceTile plainLight = Assert.Single(assets.ImportFieldTextureWorkspace(plainWorkspace, TestContext.Current.CancellationToken), tile => tile.Target == selectedLight.Target);
            Assert.Equal(assets.Resources.ResolveForExport(light).Image[0, 0].R, plainLight.Image[0, 0].R);
            Assert.True(plainLight.Image.Width > 16);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
