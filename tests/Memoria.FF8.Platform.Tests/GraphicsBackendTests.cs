using System.Text.Json;

namespace Memoria.FF8.Platform.Tests;

public sealed class GraphicsBackendTests
{
    [Fact]
    public void PrecedenceAndBoundedFallbackAreDeterministic()
    {
        Assert.Equal(GraphicsBackend.Vulkan, GraphicsBackendSelection.Resolve(GraphicsBackend.Vulkan, GraphicsBackend.Direct3D12));
        Assert.Equal(GraphicsBackend.Direct3D12, GraphicsBackendSelection.Resolve(null, GraphicsBackend.Direct3D12));
        Assert.Equal(GraphicsBackend.Auto, GraphicsBackendSelection.Resolve(null, null));
        Assert.Equal([GraphicsBackend.Direct3D12, GraphicsBackend.Vulkan], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Auto, HostPlatform.Windows, direct3D12Runtime: true));
        Assert.Equal([GraphicsBackend.Vulkan], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Auto, HostPlatform.Windows, direct3D12Runtime: false));
        Assert.Equal([GraphicsBackend.Vulkan], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Auto, HostPlatform.Linux));
        Assert.Equal([GraphicsBackend.Vulkan], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Auto, HostPlatform.MacOS));
        Assert.Equal([GraphicsBackend.Direct3D12], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Direct3D12, HostPlatform.Windows, direct3D12Runtime: true));
        Assert.Equal([GraphicsBackend.Vulkan], GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Vulkan, HostPlatform.Windows));
    }

    [Fact]
    public void RecognizedUnavailableSelectionsFailExplicitlyWithRecovery()
    {
        Assert.Equal(GraphicsBackend.Direct3D12, GraphicsBackendSelection.Parse("Direct3D12"));
        Assert.Equal(GraphicsBackend.Vulkan, GraphicsBackendSelection.Parse("vulkan"));
        Assert.Throws<ArgumentException>(() => GraphicsBackendSelection.Parse("OpenGL"));
        Assert.Throws<ArgumentException>(() => GraphicsBackendSelection.Parse("Direct3D11"));
        Assert.Throws<ArgumentException>(() => GraphicsBackendSelection.Parse("1"));
        Assert.Throws<ArgumentException>(() => GraphicsBackendSelection.Parse("99"));
        Assert.Throws<PlatformNotSupportedException>(() => GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Direct3D12, HostPlatform.MacOS));
        Assert.Contains("Try Auto", Assert.Throws<PlatformNotSupportedException>(() => GraphicsBackendSelection.InitializationOrder(GraphicsBackend.Direct3D12, HostPlatform.Windows, direct3D12Runtime: false)).Message);
        Assert.Equal([GraphicsBackend.Auto, GraphicsBackend.Direct3D12, GraphicsBackend.Vulkan], GraphicsBackendSelection.Available(HostPlatform.Windows, direct3D12Runtime: true));
        Assert.Equal([GraphicsBackend.Auto, GraphicsBackend.Vulkan], GraphicsBackendSelection.Available(HostPlatform.Windows, direct3D12Runtime: false));
        Assert.Equal([GraphicsBackend.Vulkan], GraphicsBackendSelection.Available(HostPlatform.MacOS));
    }

    [Theory]
    [InlineData(true, "\"Direct3D11\"", GraphicsBackend.Direct3D12)]
    [InlineData(false, "\"direct3d11\"", GraphicsBackend.Vulkan)]
    [InlineData(true, "1", GraphicsBackend.Direct3D12)]
    [InlineData(false, "1", GraphicsBackend.Vulkan)]
    [InlineData(true, "\" 1 \"", GraphicsBackend.Direct3D12)]
    [InlineData(false, "\"1\"", GraphicsBackend.Vulkan)]
    public void RetiredPreferencesMigrateOnlyOnceAndPreserveUnknownNestedSettings(bool compatible, string value, GraphicsBackend expected)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, $$$"""{"WindowWidth":1280,"Other":{"Future":[null,true]},"Graphics":{"Backend":{{{value}}},"MsaaSamples":4,"Future":null}}""");
            Assert.Equal(expected, GraphicsBackendPreferences.Read(path, compatible, out bool migrated));
            Assert.True(migrated);
            string migratedText = File.ReadAllText(path);
            Assert.Equal(expected, GraphicsBackendPreferences.Read(path, !compatible, out migrated));
            Assert.False(migrated);
            Assert.Equal(migratedText, File.ReadAllText(path));

            using JsonDocument saved = JsonDocument.Parse(migratedText);
            JsonElement graphics = saved.RootElement.GetProperty("Graphics");
            Assert.Equal(expected.ToString(), graphics.GetProperty("Backend").GetString());
            Assert.Equal(4, graphics.GetProperty("MsaaSamples").GetInt32());
            Assert.Equal(JsonValueKind.Null, graphics.GetProperty("Future").ValueKind);
            Assert.Equal(1280, saved.RootElement.GetProperty("WindowWidth").GetInt32());
            Assert.True(saved.RootElement.GetProperty("Other").GetProperty("Future")[1].GetBoolean());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("{}", GraphicsBackend.Auto)]
    [InlineData("""{"Graphics":{"Backend":0}}""", GraphicsBackend.Auto)]
    [InlineData("""{"Graphics":{"Backend":"Auto"}}""", GraphicsBackend.Auto)]
    [InlineData("""{"Graphics":{"Backend":2}}""", GraphicsBackend.Direct3D12)]
    [InlineData("""{"Graphics":{"Backend":"direct3d12"}}""", GraphicsBackend.Direct3D12)]
    [InlineData("""{"Graphics":{"Backend":3}}""", GraphicsBackend.Vulkan)]
    [InlineData("""{"Graphics":{"Backend":"Vulkan"}}""", GraphicsBackend.Vulkan)]
    public void CurrentPreferencesKeepTheirOriginalRepresentation(string settings, GraphicsBackend expected)
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, settings);
            Assert.Equal(expected, GraphicsBackendPreferences.Read(path, out bool migrated));
            Assert.False(migrated);
            Assert.Equal(settings, File.ReadAllText(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task SimultaneousReadsOnlyReportOneMigration()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            File.WriteAllText(path, """{"Graphics":{"Backend":"Direct3D11"}}""");
            Task<(GraphicsBackend Backend, bool Migrated)>[] reads = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            {
                GraphicsBackend backend = GraphicsBackendPreferences.Read(path, direct3D12Runtime: false, out bool migrated);
                return (backend, migrated);
            }, TestContext.Current.CancellationToken)).ToArray();
            (GraphicsBackend Backend, bool Migrated)[] results = await Task.WhenAll(reads);
            Assert.All(results, result => Assert.Equal(GraphicsBackend.Vulkan, result.Backend));
            Assert.Single(results, result => result.Migrated);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void InvalidPreferencesKeepTheirExistingErrorAndCanBeReset()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            const string invalid = """{"Graphics":{"Backend":"OpenGL","MsaaSamples":4}}""";
            File.WriteAllText(path, invalid);
            Assert.Throws<JsonException>(() => GraphicsBackendPreferences.Read(path));
            Assert.Equal(invalid, File.ReadAllText(path));
            GraphicsBackendPreferences.Write(path, GraphicsBackend.Auto);
            Assert.Equal(GraphicsBackend.Auto, GraphicsBackendPreferences.Read(path, out bool migrated));
            Assert.False(migrated);
            using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(4, saved.RootElement.GetProperty("Graphics").GetProperty("MsaaSamples").GetInt32());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void SharedSettingsPreserveExistingAndUnknownProperties()
    {
        string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            Assert.Equal(GraphicsBackend.Auto, GraphicsBackendPreferences.Read(path));
            File.WriteAllText(path, "{\"WindowWidth\":1280,\"Future\":true,\"Graphics\":{\"MsaaSamples\":4}}");
            Assert.Equal(GraphicsBackend.Auto, GraphicsBackendPreferences.Read(path));
            GraphicsBackendPreferences.Write(path, GraphicsBackend.Vulkan);
            Assert.Equal(GraphicsBackend.Vulkan, GraphicsBackendPreferences.Read(path));
            using JsonDocument saved = JsonDocument.Parse(File.ReadAllText(path));
            Assert.Equal(1280, saved.RootElement.GetProperty("WindowWidth").GetInt32());
            Assert.True(saved.RootElement.GetProperty("Future").GetBoolean());
            Assert.Equal(4, saved.RootElement.GetProperty("Graphics").GetProperty("MsaaSamples").GetInt32());
            Assert.Equal("Vulkan", saved.RootElement.GetProperty("Graphics").GetProperty("Backend").GetString());
            GraphicsBackendPreferences.Write(path, GraphicsBackend.Direct3D12);
            Assert.Equal(GraphicsBackend.Direct3D12, GraphicsBackendPreferences.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
