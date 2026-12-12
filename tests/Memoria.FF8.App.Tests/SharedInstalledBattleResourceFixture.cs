namespace Memoria.FF8.App.Tests;

public sealed class SharedInstalledBattleResourceFixture : IDisposable
{
    private readonly Lazy<InstalledBattleResourceFixture> fixture = new(() => new InstalledBattleResourceFixture());

    public InstalledBattleResourceFixture Value => fixture.Value;

    public void Dispose()
    {
        if (fixture.IsValueCreated)
        {
            fixture.Value.Dispose();
        }
    }
}
