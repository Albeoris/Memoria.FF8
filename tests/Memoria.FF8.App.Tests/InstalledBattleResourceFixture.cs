using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.FF8.App.Tests;

public sealed class InstalledBattleResourceFixture : IDisposable
{
    private readonly string output = Path.Combine(Path.GetTempPath(), "Memoria.FF8-installed-battle-" + Guid.NewGuid().ToString("N"));
    internal GameResourceHost Host { get; }
    internal bool HasInstalledDemaster { get; }

    public InstalledBattleResourceFixture() : this(TestResources.GameDirectory)
    {
    }

    internal InstalledBattleResourceFixture(string directory)
    {
        string mods = Path.Combine(output, "Mods");
        Directory.CreateDirectory(mods);
        HasInstalledDemaster = Directory.Exists(Path.Combine(directory, "DEMASTER_EXP"));
        if (HasInstalledDemaster)
        {
            File.WriteAllText(Path.Combine(mods, "DEMASTER_EXP.ini"), "enabled = 1" + Environment.NewLine);
        }
        Host = new(directory, applicationBaseDirectory: output, watch: false, modLocations: new ModDirectories(mods, [mods], mods, mods));
        if (HasInstalledDemaster)
        {
            Assert.Contains(Host.Mods.Catalog.Packages, package => package.Id == ModRuntime.InstalledDemasterPackageId && package.Status == ModEffectiveStatus.Active);
        }
    }

    public void Dispose()
    {
        Host.Dispose();
        Directory.Delete(output, recursive: true);
    }
}
