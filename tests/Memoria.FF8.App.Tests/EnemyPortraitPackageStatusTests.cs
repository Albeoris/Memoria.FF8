using System.Text;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Assets.Remastered;
using Memoria.FF8.Mods;

namespace Memoria.FF8.App.Tests;

public sealed class EnemyPortraitPackageStatusTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "Memoria-EnemyPortraitStatus-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SinglePortraitPackageStaysActiveAfterPublication()
    {
        CreateArchives();
        const string package = "Mods/Memoria/Enemy Portraits";
        Write($"{package}/{NativeModDescriptor.FileName}", JsonSerializer.SerializeToUtf8Bytes(new { id = "fixture-enemy-portraits", name = "Enemy Portraits", package = "Enemy Portraits", description = new { en = "Turn order portraits" } }));
        Write($"{package}/{EnemyPortraitMods.PathFor(28)}", Png(new(200, 40, 40, 255)));

        using GameResourceHost host = new(root, root, watch: false, modsDirectory: Path.Combine(root, "Mods"));
        ModPackage portraits = Assert.Single(host.Mods.Catalog.Packages, candidate => candidate.Name == "Enemy Portraits");
        Assert.Equal(ModEffectiveStatus.Active, portraits.Status);
        Assert.NotNull(EnemyPortraitMods.Find(host.Mods.Catalog, 28));

        // Republish: disable, then enable again. The package must come back Active, not "No usable entries".
        Assert.True(host.Mods.SetEnabled(portraits.Id, false).Success);
        Assert.True(SpinWait.SpinUntil(() => host.Pump(force: true), TimeSpan.FromSeconds(5)));
        Assert.True(host.Mods.SetEnabled(portraits.Id, true).Success);
        Assert.True(SpinWait.SpinUntil(() => host.Pump(force: true), TimeSpan.FromSeconds(5)));
        Assert.Equal(ModEffectiveStatus.Active, Assert.Single(host.Mods.Catalog.Packages, candidate => candidate.Name == "Enemy Portraits").Status);
        Assert.NotNull(EnemyPortraitMods.Find(host.Mods.Catalog, 28));
    }

    private static byte[] Png(Rgba32 color)
    {
        PixelImage image = new(2, 3);
        Array.Fill(image.Pixels, color);
        return LocalizationArtworkExporter.EncodePng(image);
    }

    private void CreateArchives()
    {
        Directory.CreateDirectory(root);
        byte[] logo = Png(new(8, 16, 24, 255));
        byte[] name = Encoding.UTF8.GetBytes(RemasteredGameDataSource.SquareLogoPath);
        using (BinaryWriter main = new(File.Create(Path.Combine(root, "main.zzz"))))
        {
            main.Write(1);
            main.Write(name.Length);
            main.Write(name);
            main.Write((long)(sizeof(int) * 3 + sizeof(long) + name.Length));
            main.Write(logo.Length);
            main.Write(logo);
        }
        File.WriteAllBytes(Path.Combine(root, "other.zzz"), new byte[sizeof(int)]);
    }

    private void Write(string relativePath, byte[] bytes)
    {
        string path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }
}
