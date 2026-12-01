using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.GameUi;
using Memoria.FF8.Mods;
using Memoria.FF8.Resources;

namespace Memoria.FF8.App.Tests;

public sealed class JunctionSelectedResourceInstalledTests
{
    private sealed record ArchiveFixture(string Archive, int SelectedCount, int FieldMetadataCount, int UnmatchedFieldCount, string[] InvalidData, string[] InvalidFields, string[] ArchiveOnlyFields, string[] BattleTextureFallbacks, Dictionary<string, int> FieldModelFallbacks);

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void InstalledArchiveAccountsForSelectedResources(int difficulty)
    {
        string? fixturePath = Environment.GetEnvironmentVariable("MEMORIA_FF8_TEST_FIXTURE_CATALOG");
        Assert.SkipUnless(File.Exists(fixturePath), "Configure the optional fixture catalog.");
        Dictionary<string, string> fixtures = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(fixturePath!))!;
        Assert.SkipUnless(fixtures.TryGetValue("junction-selected-resource-archive", out string? configured), "Configure the optional Junction resource archive.");
        string configuration = Path.GetFullPath(configured!, Path.GetDirectoryName(Path.GetFullPath(fixturePath!))!);
        ArchiveFixture fixture = JsonSerializer.Deserialize<ArchiveFixture>(File.ReadAllText(configuration)) ?? throw new InvalidDataException("Fixture must describe an archive and its expected selected-resource outcome.");
        string archive = Path.GetFullPath(fixture.Archive, Path.GetDirectoryName(configuration)!);
        Assert.SkipUnless(File.Exists(archive), "The optional Junction resource archive is unavailable.");
        using IsolatedFieldGame game = new();
        string temporary = Directory.CreateTempSubdirectory("ff8-junction-resource-").FullName;
        try
        {
            string mods = Directory.CreateDirectory(Path.Combine(temporary, "Mods")).FullName;
            string path = Path.Combine(Directory.CreateDirectory(Path.Combine(mods, "Junction")).FullName, "selected.iroj");
            File.Copy(archive, path);
            File.WriteAllText(path + ".ini", $"enabled = 1\noption.Difficulty = {difficulty}\n");
            using GameResourceHost host = new(game.GameDirectory, watch: false, modsDirectory: mods);
            const string packageId = "Junction/selected.iroj";
            JunctionModPackage selected = JunctionModImporter.Open(archive, new Dictionary<string, int> { ["Difficulty"] = difficulty });
            Assert.Equal(difficulty, selected.Manifest.Options["Difficulty"]);
            Assert.Equal(fixture.SelectedCount, selected.Files.Count);
            Assert.Equal(fixture.FieldMetadataCount, selected.Files.Count(file => JunctionEncodedResources.IsFieldMetadata(file.RelativePath)));
            Assert.Equal(fixture.UnmatchedFieldCount, selected.Files.Count(file => JunctionEncodedResources.IsUnusedFieldMember(file.RelativePath)));
            var mounted = selected.Files.Where(file => !JunctionEncodedResources.IsFieldMetadata(file.RelativePath) && !JunctionEncodedResources.IsUnusedFieldMember(file.RelativePath)).Select(file => (File: file, Key: JunctionEncodedResources.Address(file.RelativePath))).ToArray();
            Assert.All(mounted, item => Assert.True(item.Key.HasValue, $"No runtime address for {item.File.RelativePath}."));
            Assert.Equal(mounted.Length, mounted.Select(item => item.Key).Distinct().Count());
            string[] dataFailures = host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidEncodedResource" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] fieldFailures = host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidFieldResource" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] archiveOnly = host.Mods.Diagnostics.Where(item => item.Code == "Junction.ArchiveOnlyFieldModel" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] battleFallbacks = host.Mods.Diagnostics.Where(item => item.Code == "Junction.BattleTextureFallback" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            string[] fieldFallbacks = host.Mods.Diagnostics.Where(item => item.Code == "Junction.FieldModelFallback" && item.PackageId == packageId).Select(item => ModCatalogSnapshot.NormalizePath(item.RelativePath!)).Distinct().Order().ToArray();
            Assert.Equal(fixture.InvalidData.Order(), dataFailures);
            Assert.Equal(fixture.InvalidFields.Order(), fieldFailures);
            Assert.Equal(fixture.ArchiveOnlyFields.Order(), archiveOnly);
            Assert.Equal(fixture.BattleTextureFallbacks.Order(), battleFallbacks);
            Assert.Equal(fixture.FieldModelFallbacks.Keys.Order(), fieldFallbacks);
            if (dataFailures.Length > 0)
            {
                Assert.Equal(ModUpdateOutcome.Failed, host.Mods.View.Outcome);
                Assert.DoesNotContain(host.Resources.CaptureEncodedResources(), item => item.Content.Provenance.StartsWith(packageId + ":", StringComparison.Ordinal));
                return;
            }
            ModPackage package = Assert.Single(host.Mods.Catalog.Packages, candidate => candidate.Id == packageId);
            Assert.True(package.Status == ModEffectiveStatus.Active, string.Join(Environment.NewLine, host.Mods.Diagnostics.Select(item => $"{item.Code} {item.PackageId} {item.RelativePath} {item.Message}")));
            Assert.Equal(difficulty, package.JunctionMetadata?.Options["Difficulty"]);
            using GameAssets assets = new(game.GameDirectory, resources: host.Resources);
            using GameAssets baseGame = new(game.GameDirectory);
            Dictionary<ResourceKey, ResourceContent> publishedResources = host.Resources.CaptureEncodedResources().ToDictionary(item => item.Key, item => item.Content);
            List<string> failures = [];
            foreach (var item in mounted)
            {
                JunctionReplacement file = item.File;
                ResourceKey key = item.Key!.Value;
                if (fieldFailures.Contains(ModCatalogSnapshot.NormalizePath(file.RelativePath)) || archiveOnly.Contains(ModCatalogSnapshot.NormalizePath(file.RelativePath)))
                {
                    continue;
                }
                using Stream source = file.OpenRead();
                ResourceContent? published = publishedResources.GetValueOrDefault(key);
                if (published is null || published.Provenance != $"{package.Id}:{file.RelativePath}")
                {
                    failures.Add($"{key} fell back to {published?.Provenance ?? "missing"}.");
                    continue;
                }
                using Stream winner = published.OpenRead();
                string pathKey = ModCatalogSnapshot.NormalizePath(file.RelativePath);
                if (battleFallbacks.Contains(pathKey))
                {
                    AssertWholeTextureFallback(Read(source), Read(winner), baseGame.ReadResource(key));
                    continue;
                }
                if (fixture.FieldModelFallbacks.TryGetValue(pathKey, out int model))
                {
                    string field = key.Path.Split('/')[1];
                    FieldAssets installed = baseGame.LoadField(baseGame.ReadFieldLogicResources(field).Id);
                    FieldAssets selectedField = assets.LoadField(assets.ReadFieldLogicResources(field).Id);
                    Assert.Equal(installed.Models[model].Name, selectedField.Models[model].Name);
                    Assert.NotEqual(installed.NativeRegistration?.One.Sha256, selectedField.NativeRegistration?.One.Sha256);
                    continue;
                }
                if (!SHA256.HashData(winner).AsSpan().SequenceEqual(SHA256.HashData(source)))
                {
                    failures.Add($"{key} contains different bytes than the selected entry.");
                }
            }
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, host.Mods.Diagnostics.Where(item => item.Code == "Junction.InvalidFieldResource").Select(item => item.Message).Distinct().Concat(failures)));
            _ = assets.ReadNativeShopDefinitions();
            _ = assets.ReadNativeWeaponShopDefinitions();
            _ = assets.ReadNativeChocoboWorldTransferTable();
            Assert.Equal(6, LiveMenuCatalog.ReadInstalled(assets).MagicSortChoices().Count);
            Assert.Equal(Hash(host.Resources.Read(new("main/init.out"))), assets.ReadNewGameCharacterVitals().InitOutSha256);
            using BattleAssets battle = new(game.GameDirectory, host.Resources);
            Assert.Equal(Hash(host.Resources.Read(new("battle/scene.out"))), battle.EncounterSourceHash);
            using WorldAssets world = new(game.GameDirectory, host.Resources);
            Assert.Equal(Hash(host.Resources.Read(new("world/wmsetus.obj"))), world.AllocationProgramSha256);
        }
        finally
        {
            Directory.Delete(temporary, true);
        }
    }

    private static void AssertWholeTextureFallback(byte[] selected, byte[] published, byte[] installed)
    {
        int selectedTexture = LastTexture(selected);
        int installedTexture = LastTexture(installed);
        Assert.Equal(selected.AsSpan(0, selectedTexture).ToArray(), published.AsSpan(0, selectedTexture).ToArray());
        Assert.Equal(installed.AsSpan(installedTexture).ToArray(), published.AsSpan(selectedTexture).ToArray());
    }

    private static int LastTexture(byte[] bytes)
    {
        int directory = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(44));
        int count = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(directory));
        return directory + BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(directory + count * 4));
    }

    private static byte[] Read(Stream input)
    {
        using MemoryStream data = new();
        input.CopyTo(data);
        return data.ToArray();
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}
