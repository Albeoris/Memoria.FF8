using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;

namespace Memoria.FF8.App.Tests;

internal static class ManagedNativeModFixture
{
    internal static (string Path, RemoteModEntry Entry) Create(string directory, string version, OfficialModComponent component, IReadOnlyDictionary<string, byte[]> files)
    {
        Dictionary<string, byte[]> payload = new(files)
        {
            [NativeModDescriptor.FileName] = JsonSerializer.SerializeToUtf8Bytes(new
            {
                id = component.Id,
                name = component.Name,
                package = component.GroupId,
                description = new { en = component.Description }
            })
        };
        OfficialModFile[] inventory = payload.Select(file => new OfficialModFile(file.Key, file.Value.Length, Digest(file.Value), false)).ToArray();
        string engineVersionRange = $"[{EngineBuildMetadata.CompatibilityVersion},)";
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new
        {
            schemaVersion = 1,
            sourceId = OfficialModCatalog.SourceId,
            componentId = component.Id,
            runtimePackageId = component.RuntimePackageId,
            version,
            engineVersionRange,
            target = component.Target,
            files = inventory
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, $"{component.Id}-{version}-{Guid.NewGuid():N}.zip");
        using (ZipArchive archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(archive, "mod.manifest.json", manifest);
            foreach ((string name, byte[] bytes) in payload)
            {
                Write(archive, "payload/" + name, bytes);
            }
        }
        OfficialModArtifact artifact = new("https://example.invalid/mod.zip", new FileInfo(path).Length, manifest.Length + inventory.Sum(file => file.Size), Digest(File.ReadAllBytes(path)));
        component = component with { Latest = new(version, engineVersionRange, component.Id + "-v" + version, "Fixture", artifact) };
        return (path, new(OfficialModCatalog.SourceId, component.CatalogId, component.Name, version) { Official = component });
    }

    internal static ModPackageInstallResult ApplyLive(GameResourceHost host, string path, RemoteModEntry entry, CancellationToken token, Action? pump = null)
    {
        ModPackageInstaller installer = host.PackageInstaller;
        ModPackageInstallResult? previous = installer.GetStatus(entry);
        ModPackageInstallPlan plan = installer.InspectAsync(path, entry, token).GetAwaiter().GetResult();
        ModPackageInstallResult staged = installer.RequestInstallAsync(plan, cancellationToken: token, enableOnAcceptance: previous is null, expectUnowned: previous is null).GetAwaiter().GetResult();
        Assert.True(staged.RestartRequired);
        using (IDisposable capture = Assert.IsAssignableFrom<IDisposable>(ModDirectoryResourceLease.TryAcquireGenerationCapture(installer.ModsRoot)))
        {
            ModPackageInstallResult applied = Assert.Single(installer.ApplyLiveChanges());
            Assert.True(applied.Installed, applied.Error);
            Assert.Equal(plan.PackageId, Assert.Single(installer.ReadPendingLiveApplications()).PackageId);
        }

        Stopwatch wait = Stopwatch.StartNew();
        TimeSpan timeout = TimeSpan.FromSeconds(15);
        ModPackageInstallResult current = Assert.IsType<ModPackageInstallResult>(installer.GetStatus(entry));
        // The resource host publishes on its owning thread.
        while (current is { AwaitingValidation: true } or { RestartRequired: true })
        {
            if (wait.Elapsed >= timeout)
            {
                Assert.Fail($"Package {entry.Version} did not settle. Resource update: {host.Mods.View.Outcome}. {string.Join(" | ", host.Mods.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}"))}");
            }
            if (pump is null)
            {
                host.Pump(force: true);
            }
            else
            {
                pump();
            }
            Task.Delay(TimeSpan.FromMilliseconds(20), token).GetAwaiter().GetResult();
            current = Assert.IsType<ModPackageInstallResult>(installer.GetStatus(entry));
        }
        return current;
    }

    private static void Write(ZipArchive archive, string name, byte[] bytes)
    {
        using Stream stream = archive.CreateEntry(name).Open();
        stream.Write(bytes);
    }

    private static string Digest(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));
}
