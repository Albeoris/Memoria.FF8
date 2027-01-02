using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;

namespace Memoria.FF8.Mods;

public sealed partial class ModPackageInstaller
{
    private sealed record CompatibilityReceipt(int SchemaVersion, CompatibilityRelease Release, IReadOnlyList<OfficialModFile> Files);
    private const string CompatibilityReceiptName = "receipt.json";

    internal void InstallCompatibility(string archive, CompatibilityRelease release, CancellationToken token)
    {
        OfficialModCatalog.ValidateCompatibilityRelease(release);
        string destination = CompatibilityPackages.PathFor(modsRoot, release);
        string parent = Path.GetDirectoryName(destination)!;
        EnsureNoLinks(parent);
        Directory.CreateDirectory(parent);
        string lockPath = Path.Combine(parent, ".install.lock");
        EnsureNoLinks(lockPath);
        using FileStream? installLock = OfficialModCatalog.AcquireCacheLock(lockPath, token).GetAwaiter().GetResult();
        if (installLock is null)
        {
            throw new IOException("A compatibility installation is already in progress. Retry after it completes.");
        }
        token.ThrowIfCancellationRequested();
        if (HasCompatibility(modsRoot, release))
        {
            return;
        }

        string stage = Path.Combine(parent, "." + Guid.NewGuid().ToString("N") + ".staging");
        string previous = stage + ".previous";
        try
        {
            using (FileStream input = File.OpenRead(archive))
            {
                Span<byte> signature = stackalloc byte[4];
                input.ReadExactly(signature);
                input.Position = 0;
                if (!signature.SequenceEqual("PK\x03\x04"u8) || input.Length != release.Latest.Artifact.Size
                    || !Convert.ToHexString(SHA256.HashData(input)).Equals(release.Latest.Artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("The compatibility archive does not match the pinned size and SHA-256.");
                }
            }

            Directory.CreateDirectory(stage);
            ExtractWrapper(archive, stage, token, release.Latest.Artifact.UnpackedSize);
            string payload = Path.Combine(stage, "payload");
            string manifestPath = Path.Combine(stage, "mod.manifest.json");
            if (!Directory.Exists(payload) || SafeFiles(stage).Any(file => !IsWithin(file, payload) && file != manifestPath && file != Path.Combine(stage, "NOTICE.md")))
            {
                throw new InvalidDataException("Unexpected files outside the compatibility payload.");
            }
            if (new FileInfo(manifestPath).Length > 1024 * 1024)
            {
                throw new InvalidDataException("The compatibility archive manifest exceeds its size limit.");
            }
            NativeManifest? manifest = ReadPinnedCompatibilityManifest(manifestPath, release);
            if (manifest is not { SchemaVersion: 1, Files.Count: > 0 } || manifest.SourceId != OfficialModCatalog.SourceId || manifest.ComponentId != release.Id
                || manifest.RuntimePackageId != NativeModDescriptor.RuntimeId(release.Id) || manifest.Version != release.Latest.Version || manifest.EngineVersionRange != release.Latest.EngineVersionRange
                || JsonSerializer.Serialize(manifest.Target, OfficialModCatalog.CompatibilityJson) != JsonSerializer.Serialize(release.Target, OfficialModCatalog.CompatibilityJson))
            {
                throw new InvalidDataException("The compatibility archive manifest does not match the catalog release.");
            }
            ValidateNativeFiles(payload, manifest.Files, token);
            CompatibilityReceipt receipt = new(1, release, manifest.Files);
            InstalledCompatibility staged = ReadCompatibilityPayload(payload, receipt);
            ValidateCompatibilityContent(staged);
            token.ThrowIfCancellationRequested();
            ModConfiguration.WriteAtomic(Path.Combine(stage, CompatibilityReceiptName), JsonSerializer.SerializeToUtf8Bytes(receipt, OfficialModCatalog.CompatibilityJson));

            EnsureNoLinks(destination);
            if (Directory.Exists(destination))
            {
                Directory.Move(destination, previous);
            }
            try
            {
                Directory.Move(stage, destination);
            }
            catch
            {
                if (Directory.Exists(previous) && !Directory.Exists(destination))
                {
                    Directory.Move(previous, destination);
                }
                throw;
            }
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, recursive: true);
            }
            if (Directory.Exists(previous) && Directory.Exists(destination))
            {
                Directory.Delete(previous, recursive: true);
            }
        }
    }

    private static void ValidateCompatibilityContent(InstalledCompatibility installed)
    {
        if (installed.Release.ProfileAdmission?.SourceProfiles is not { } profiles)
        {
            ValidateCompatibilityContent(installed, installed.Manifest.Features);
            return;
        }
        foreach (CompatibilitySourceProfile profile in profiles)
        {
            ValidateCompatibilityContent(installed, installed.Manifest.Features.Where(feature => feature.Profiles is null || feature.Profiles.Contains(profile.Id, StringComparer.Ordinal)));
        }
    }

    private static void ValidateCompatibilityContent(InstalledCompatibility installed, IEnumerable<CompatibilityFeature> features)
    {
        string id = installed.Descriptor.RuntimePackageId;
        ModPackage package = new(id, installed.Descriptor.Name, ModFormat.Memoria, null, true, ModEffectiveStatus.Active, "") { Descriptor = installed.Descriptor };
        ModCatalogSnapshot catalog = new(0, [package], features.SelectMany(feature => feature.Mount ?? []).Distinct()
            .Select(mount => new ModFile(id, ModFormat.Memoria, mount.Contract == FieldScriptMods.Contract ? $"compatibility/{installed.Release.Id}/{mount.Path}" : mount.Path, 0, () => installed.Files[mount.Path])
            {
                CompatibilityDescriptor = installed.Descriptor,
                CompatibilityContract = mount.Contract
            }));
        if (!GuardianForceRules.TryPrepare(catalog, out _, out IReadOnlyList<ModDiagnostic> diagnostics)
            || !AngelWingMods.TryPrepare(catalog, out _, out diagnostics)
            || !CommandSelectionMods.TryPrepare(catalog, out _, out diagnostics)
            || !DrawPointMods.TryPrepare(catalog, out _, out diagnostics)
            || !PostActionHpCostMods.TryPrepare(catalog, out _, out diagnostics)
            || !NativeGameplayRules.TryPrepare(catalog, out _, out diagnostics)
            || !NativeMenuRuleMods.TryPrepare(catalog, out _, out diagnostics)
            || !NativeTutorialUnavailabilityMods.TryPrepare(catalog, out _, out diagnostics)
            || !FieldScriptMods.TryPrepare(catalog, out _, out diagnostics)
            || !BattleDrawMods.TryPrepare(catalog, out BattleDrawMods draw, out diagnostics)
            || !BattleStatusTimingMods.ValidateCompatibilityDocuments(catalog, out diagnostics))
        {
            throw new InvalidDataException(diagnostics[0].Message);
        }
        if (draw.Policy?.Cast is { ConsumeRandom: false } && !installed.Release.RequiredCapabilities.Contains(BattleDrawMods.FixedRollCapability, StringComparer.Ordinal))
        {
            throw new InvalidDataException($"A fixed Draw roll requires declared capability '{BattleDrawMods.FixedRollCapability}'.");
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == CombatFormulaResources.Contract))
        {
            CombatFormulaResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeGunbladeTriggerResources.Contract))
        {
            _ = NativeGunbladeTriggerResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeActionFormulaResources.DamageStagesContract))
        {
            _ = NativeActionFormulaResources.ValidateDamageStage(file.ReadBytes(), out string? requiredCapability);
            if (requiredCapability is not null && !installed.Release.RequiredCapabilities.Contains(requiredCapability, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"The damage stage requires declared capability '{requiredCapability}'.");
            }
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == StartupArtworkSlides.Contract))
        {
            StartupArtworkSlides.ValidateDocument(file);
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeDamagePreparationResources.Contract))
        {
            _ = NativeDamagePreparationResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeEffectPresentationPolicies.Contract))
        {
            _ = NativeEffectPresentationPolicies.Validate(file.ReadBytes(), out string? requiredCapability);
            if (requiredCapability is not null && !installed.Release.RequiredCapabilities.Contains(requiredCapability, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"The effect presentation operation requires declared capability '{requiredCapability}'.");
            }
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeBattleStatusBarrierResources.Contract))
        {
            _ = NativeBattleStatusBarrierResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeBattlePresentationRateResources.Contract))
        {
            _ = NativeBattlePresentationRateResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeBattleStageMotionResources.Contract))
        {
            _ = NativeBattleStageMotionResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeCinematicProgramAliases.Contract))
        {
            _ = NativeCinematicProgramAliases.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeEffectProgramAliases.Contract))
        {
            _ = NativeEffectProgramAliases.Validate(file.ReadBytes(), out string? requiredCapability);
            if (requiredCapability is not null && !installed.Release.RequiredCapabilities.Contains(requiredCapability, StringComparer.Ordinal))
            {
                throw new InvalidDataException($"The effect alias requires declared capability '{requiredCapability}'.");
            }
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeEnemyFixedLevelResources.Contract))
        {
            _ = NativeEnemyFixedLevelResources.Validate(file.ReadBytes());
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == JunctionEncodedResources.GuardianForceAbilityIdentityContract))
        {
            _ = JunctionEncodedResources.ReadGuardianForceAbilityIdentityMap(file);
        }
        foreach (ModFile file in catalog.Files.Where(file => file.CompatibilityContract == NativeStockIdentityResources.Contract))
        {
            _ = NativeStockIdentityResources.ReadDocument(file.ReadBytes());
        }
    }

    internal static bool HasCompatibility(string modsRoot, CompatibilityRelease release)
    {
        try
        {
            string root = CompatibilityPackages.PathFor(modsRoot, release);
            return Directory.Exists(root) && ReadCompatibility(root, release) is not null;
        }
        catch (Exception exception) when (IsCompatibilityStorageError(exception))
        {
            return false;
        }
    }

    internal static bool IsCompatibilityStorageError(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException or NotSupportedException;
    }

    internal static InstalledCompatibility? ReadCompatibility(string root, CompatibilityRelease expected)
    {
        CompatibilityReceipt? receipt = ReadCompatibilityReceipt(root);
        if (receipt is null || !CompatibilityPackages.SameRelease(receipt.Release, expected))
        {
            return null;
        }
        NativeManifest manifest = ReadPinnedCompatibilityManifest(Path.Combine(root, "mod.manifest.json"), expected);
        if (!manifest.Files.SequenceEqual(receipt.Files))
        {
            throw new InvalidDataException("The compatibility file inventory does not match the pinned manifest.");
        }
        return ReadCompatibilityPayload(Path.Combine(root, "payload"), receipt) with { ReceiptRoot = root };
    }

    private static NativeManifest ReadPinnedCompatibilityManifest(string path, CompatibilityRelease release)
    {
        EnsureNoLinks(path);
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 1024 * 1024)
        {
            throw new InvalidDataException("A compatibility archive manifest exceeds its size limit.");
        }
        byte[] raw = new byte[file.Length];
        file.ReadExactly(raw);
        if (!CompatibilityPackages.CheckDigest(raw, release.ManifestSha256))
        {
            throw new InvalidDataException("The compatibility manifest SHA-256 does not match the official catalog.");
        }
        return JsonSerializer.Deserialize<NativeManifest>(raw, OfficialModCatalog.CompatibilityJson) ?? throw new InvalidDataException("A compatibility archive manifest is missing.");
    }

    private static CompatibilityReceipt? ReadCompatibilityReceipt(string root)
    {
        string path = Path.Combine(root, CompatibilityReceiptName);
        EnsureNoLinks(path);
        if (!File.Exists(path))
        {
            return null;
        }
        using FileStream file = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > 2 * 1024 * 1024)
        {
            throw new InvalidDataException("A compatibility receipt exceeds its size limit.");
        }
        CompatibilityReceipt? receipt = JsonSerializer.Deserialize<CompatibilityReceipt>(file, OfficialModCatalog.CompatibilityJson);
        if (receipt is not { SchemaVersion: 1, Files.Count: > 0 and <= 4096 })
        {
            throw new InvalidDataException("The compatibility receipt is incomplete.");
        }
        OfficialModCatalog.ValidateCompatibilityRelease(receipt.Release);
        string? adapterDirectory = Path.GetDirectoryName(root);
        if (Path.GetFileName(adapterDirectory) != receipt.Release.Id || Path.GetFileName(root) != receipt.Release.Latest.Artifact.Sha256.ToLowerInvariant())
        {
            throw new InvalidDataException("The compatibility receipt does not match its installation path.");
        }
        return receipt;
    }

    private static InstalledCompatibility ReadCompatibilityPayload(string payload, CompatibilityReceipt receipt)
    {
        Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
        HashSet<string> normalized = new(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        foreach (OfficialModFile file in receipt.Files)
        {
            if (file is null || file.Mutable || !CompatibilityPackages.IsLogicalPath(file.Path) || !normalized.Add(file.Path) || !OfficialModCatalog.IsDigest(file.Sha256)
                || file.Size < 0 || file.Size > CompatibilityPackages.MaximumUnpackedBytes - total)
            {
                throw new InvalidDataException("Invalid compatibility receipt file inventory.");
            }
            string path = Path.GetFullPath(file.Path, payload);
            EnsureNoLinks(path);
            using FileStream input = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length != file.Size)
            {
                throw new InvalidDataException($"The installed compatibility file '{file.Path}' is missing or damaged.");
            }
            byte[] content = new byte[file.Size];
            input.ReadExactly(content);
            if (!CompatibilityPackages.CheckDigest(content, file.Sha256))
            {
                throw new InvalidDataException($"The installed compatibility file '{file.Path}' is damaged.");
            }
            files.Add(file.Path, content);
            total += file.Size;
        }
        if (!files.TryGetValue(CompatibilityPackages.ManifestName, out byte[]? manifest) || !files.TryGetValue(NativeModDescriptor.FileName, out byte[]? descriptorBytes))
        {
            throw new InvalidDataException("The compatibility payload is missing its descriptor or feature manifest.");
        }
        NativeModDescriptor descriptor = NativeModDescriptor.Read(descriptorBytes);
        if (!descriptor.IsCompatibility || descriptor.Id != receipt.Release.Id)
        {
            throw new InvalidDataException("The compatibility descriptor does not match the pinned adapter.");
        }
        return new(receipt.Release, CompatibilityPackages.ReadManifest(manifest, receipt.Release, receipt.Files), descriptor, files);
    }
}
