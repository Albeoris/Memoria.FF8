using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleResourceFixture : IDisposable
{
    private readonly string output = Path.Combine(Path.GetTempPath(), "Memoria.FF8-installed-battle-" + Guid.NewGuid().ToString("N"));
    internal GameResourceHost Host { get; }
    internal bool HasInstalledDemaster { get; }
    internal ModDirectories ModLocations { get; }

    public InstalledBattleResourceFixture() : this(TestResources.GameDirectory)
    {
    }

    internal InstalledBattleResourceFixture(string directory, string? applicationBaseDirectory = null)
    {
        try
        {
            string mods = Path.Combine(output, "Mods");
            Directory.CreateDirectory(mods);
            HasInstalledDemaster = Directory.Exists(Path.Combine(directory, "DEMASTER_EXP"));
            if (HasInstalledDemaster)
            {
                File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
            }
            string? additionalMods = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TEST_MODS_DIRECTORY");
            ModLocations = new(mods, string.IsNullOrWhiteSpace(additionalMods) ? [mods] : [mods, additionalMods], mods, mods);
            Host = new(directory, applicationBaseDirectory: applicationBaseDirectory ?? output, watch: false, modLocations: ModLocations);
            string? expectedPackage = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TEST_PACKAGE_ID");
            if (!string.IsNullOrWhiteSpace(expectedPackage))
            {
                Assert.Contains(Host.Mods.Catalog.Packages, package => package.Id == expectedPackage && package.Status == ModEffectiveStatus.Active);
                string? expectedSource = Environment.GetEnvironmentVariable("MEMORIA_FF8_BATTLE_TEST_PACKAGE_SOURCE");
                if (!string.IsNullOrWhiteSpace(expectedSource))
                {
                    ModFile sampled = Host.Mods.Catalog.Files.First(file => file.PackageId == expectedPackage && Path.GetExtension(file.RelativePath) is ".dds" or ".png");
                    Assert.Equal(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(expectedSource, sampled.RelativePath))), System.Security.Cryptography.SHA256.HashData(sampled.ReadBytes()));
                }
            }
            if (HasInstalledDemaster)
            {
                Assert.Contains(Host.Mods.Catalog.Packages, package => package.Id == ModRuntime.InstalledDemasterPackageId && package.Status == ModEffectiveStatus.Active);
            }
        }
        catch
        {
            Host?.Dispose();
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
            throw;
        }
    }

    public void Dispose()
    {
        Host.Dispose();
        Directory.Delete(output, recursive: true);
    }
}
