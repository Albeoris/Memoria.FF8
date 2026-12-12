using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Memoria.FF8;

internal sealed partial class AutoPlayCampaignStore : IDisposable
{
    private const string OwnerMarkerPrefix = ".autoplay-campaign-v1.";
    private const string WriterLock = ".autoplay-writer";
    private const string OwnerWriterLock = ".autoplay-owner-writer";
    private const string AliasSuffix = "-latest.run.json";
    private static readonly Regex OwnedName = new(@"^s[0-9a-f]{32}-(?:latest\.run\.json|[0-9]{10}-[a-z0-9-]+\.(?:json|run\.json|txt))$", RegexOptions.CultureInvariant);
    private static readonly Regex Lineage = new("^[a-z0-9-]{1,96}$", RegexOptions.CultureInvariant);
    private static readonly Regex StagingName = new(@"^\.(?:bundle|failure|checkpoint-write)-[0-9a-f]{32}$", RegexOptions.CultureInvariant);
    private static readonly Regex BlockTemporary = new(@"^[0-9a-f]{64}\.br(?:\.import-[0-9a-f]{32})?\.tmp$", RegexOptions.CultureInvariant);
    private readonly FileStream ownerWriter;
    private readonly FileStream writer;
    private readonly string session = "s" + Guid.NewGuid().ToString("N");
    private int sequence;

    private AutoPlayCampaignStore(string directory, FileStream ownerWriter, FileStream writer)
    {
        Directory = directory;
        this.ownerWriter = ownerWriter;
        this.writer = writer;
    }

    internal string Directory { get; }
    internal string Alias => session + AliasSuffix;
    internal bool HasHistory => System.IO.Directory.EnumerateFiles(Directory, "*-latest.run.json").Any(path => OwnedName.IsMatch(Path.GetFileName(path)));
    internal string NextName(string name) => $"{session}-{checked(++sequence):D10}-{name}";

    public void Dispose()
    {
        writer.Dispose();
        ownerWriter.Dispose();
    }

    internal static AutoPlayCampaignStore Open(string path, string ownerRoot, string lineage)
    {
        if (!Path.IsPathFullyQualified(path) || !Lineage.IsMatch(lineage))
        {
            throw new IOException("Campaign checkpoint reuse requires an absolute directory and a valid owner lineage.");
        }
        string directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        ownerRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ownerRoot));
        string relative = Path.GetRelativePath(ownerRoot, directory);
        if (relative is "." or ".." || Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new IOException("The campaign checkpoint directory must be inside its granted owner root.");
        }
        for (DirectoryInfo? ancestor = new(directory); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (ancestor.Exists && (ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("The campaign checkpoint directory cannot use a redirected path.");
            }
        }

        FileStream ownerWriter = AcquireWriter(Path.Combine(ownerRoot, OwnerWriterLock));
        FileStream? writer = null;
        try
        {
            bool create = !System.IO.Directory.Exists(directory);
            string marker = Path.Combine(directory, OwnerMarkerPrefix + lineage);
            if (create)
            {
                System.IO.Directory.CreateDirectory(directory);
            }
            else
            {
                CheckLocalFile(marker);
                if (System.IO.Directory.EnumerateFiles(directory, OwnerMarkerPrefix + "*").Count() != 1)
                {
                    throw new IOException("Campaign checkpoint ownership is ambiguous.");
                }
            }
            writer = AcquireWriter(Path.Combine(directory, WriterLock));
            if (create)
            {
                if (System.IO.Directory.EnumerateFileSystemEntries(directory).Any(entry => Path.GetFileName(entry) != WriterLock))
                {
                    throw new IOException("A new campaign checkpoint directory must be empty.");
                }
                using FileStream markerFile = new(marker, FileMode.CreateNew, FileAccess.Write);
                markerFile.Flush(true);
            }
            return new(directory, ownerWriter, writer);
        }
        catch
        {
            writer?.Dispose();
            ownerWriter.Dispose();
            throw;
        }
    }

    private static FileStream AcquireWriter(string path)
    {
        if (File.Exists(path))
        {
            CheckLocalFile(path);
        }
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    internal bool Contains(string file)
    {
        return string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Directory, StringComparison.OrdinalIgnoreCase);
    }

    internal string RequireSource(string path, string expectedJson)
    {
        if (!Contains(path))
        {
            throw new IOException("A local campaign resume requires its exact checkpoint directory.");
        }
        string name = RequireLocalName(Path.GetFileName(path));
        if (ReadManifest(Path.Combine(Directory, name)).Json != expectedJson)
        {
            throw new IOException("The campaign source manifest changed before its writer lease was acquired.");
        }
        return name;
    }

    internal byte[] CreateAliasReference(string manifest, ReadOnlySpan<byte> content)
    {
        RequireAliasTarget(Alias, manifest);
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            AutoPlayCampaignAlias = 1,
            Manifest = manifest,
            ManifestSha256 = Convert.ToHexStringLower(SHA256.HashData(content))
        });
    }

    internal static (string Path, string Json) ReadManifest(string path)
    {
        string alias = Path.GetFileName(path);
        if (!IsOwnedAlias(alias))
        {
            return (path, AutoPlayCampaignManifest.Decode(File.ReadAllBytes(path)));
        }

        CheckLocalFile(path);
        string json = File.ReadAllText(path);
        using JsonDocument document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("AutoPlayCampaignAlias", out JsonElement version))
        {
            return (path, json);
        }
        if (document.RootElement.EnumerateObject().Count() != 3 || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number != 1 ||
            !document.RootElement.TryGetProperty("Manifest", out JsonElement manifest) || manifest.ValueKind != JsonValueKind.String ||
            !document.RootElement.TryGetProperty("ManifestSha256", out JsonElement checksum) || checksum.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException("Invalid campaign checkpoint alias. Select a verified named checkpoint to recover.");
        }

        string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
        string name = manifest.GetString()!;
        RequireAliasTarget(alias, name);
        for (DirectoryInfo? ancestor = new(directory); ancestor is not null; ancestor = ancestor.Parent)
        {
            if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new IOException("Campaign checkpoint aliases cannot use a redirected directory.");
            }
        }
        string[] markers = System.IO.Directory.GetFiles(directory, OwnerMarkerPrefix + "*");
        if (markers.Length != 1 || !Lineage.IsMatch(Path.GetFileName(markers[0])[OwnerMarkerPrefix.Length..]))
        {
            throw new InvalidDataException("A campaign checkpoint alias requires its original owned directory.");
        }
        CheckLocalFile(markers[0]);

        string named = Path.Combine(directory, name);
        if (!File.Exists(named))
        {
            throw new InvalidDataException("The campaign checkpoint alias is missing its named checkpoint. Select a verified named checkpoint to recover.");
        }
        CheckLocalFile(named);
        byte[] content = File.ReadAllBytes(named);
        if (checksum.GetString() != Convert.ToHexStringLower(SHA256.HashData(content)))
        {
            throw new InvalidDataException("The campaign checkpoint alias checksum does not match its named checkpoint. Select a verified named checkpoint to recover.");
        }
        return (named, AutoPlayCampaignManifest.Decode(content));
    }

    private static bool IsOwnedAlias(string name) => name.EndsWith(AliasSuffix, StringComparison.Ordinal) && OwnedName.IsMatch(name);

    private static void RequireAliasTarget(string alias, string name)
    {
        if (name != Path.GetFileName(name) || !OwnedName.IsMatch(name) || !name.EndsWith(".run.json", StringComparison.Ordinal) || IsOwnedAlias(name) ||
            !name.StartsWith(alias[..^AliasSuffix.Length] + "-", StringComparison.Ordinal))
        {
            throw new InvalidDataException("A campaign checkpoint alias requires an immutable named manifest from the same session.");
        }
    }

    internal string RequireLocalName(string name)
    {
        if (name != Path.GetFileName(name) || !OwnedName.IsMatch(name))
        {
            throw new InvalidDataException("Campaign checkpoint names require their original owned basename.");
        }
        CheckLocalFile(Path.Combine(Directory, name));
        return name;
    }

    internal void Pin(string manifest)
    {
        string name = RequireLocalName(manifest);
        if (!name.EndsWith(".run.json", StringComparison.Ordinal) || name.EndsWith("-latest.run.json", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Campaign pins require an immutable named run manifest.");
        }
        string path = Path.Combine(Directory, name + ".pin");
        if (File.Exists(path))
        {
            CheckLocalFile(path);
            return;
        }
        using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Flush(true);
    }

    internal sealed class CaptureClosureProof(AutoPlayCampaignStore store) : IDisposable
    {
        internal AutoPlayCampaignStore Store { get; } = store;
        internal AutoPlayCheckpointStore.CollectionVerification Files { get; } = new();

        public void Dispose() => Files.Dispose();
    }

    internal CaptureClosureProof MarkProtectedCaptureClosure(HashSet<string> retained, HashSet<string> manifests, string? source, bool hasPublished, CancellationToken cancellationToken)
    {
        CaptureClosureProof proof = new(this);
        try
        {
            retained = new(retained, StringComparer.OrdinalIgnoreCase);
            // The serial writer may replace its alias while the worker is opening files.
            // Named manifests are immutable and can be verified without opening any alias.
            manifests = new(manifests.Where(name => !name.EndsWith(AliasSuffix, StringComparison.Ordinal)), StringComparer.OrdinalIgnoreCase);
            string? immutableSource = source?.EndsWith(AliasSuffix, StringComparison.Ordinal) == true ? null : source;
            ResolveCollectionRoots(retained, manifests, immutableSource, hasPublished, proof, holdVerifiedFiles: true, cancellationToken);
            AutoPlayCheckpointStore.VerifyCollectionCheckpoints(Directory, retained, proof.Files, holdVerifiedFiles: true, cancellationToken);
            return proof;
        }
        catch
        {
            proof.Dispose();
            throw;
        }
    }

    internal void Collect(HashSet<string> retained, HashSet<string> manifests, string? source, bool hasPublished, CaptureClosureProof? verifiedMark = null)
    {
        if (verifiedMark is not null && !ReferenceEquals(verifiedMark.Store, this))
        {
            throw new InvalidOperationException("Checkpoint closure proof belongs to another campaign writer.");
        }
        string[] names = ResolveCollectionRoots(retained, manifests, source, hasPublished, verifiedMark, holdVerifiedFiles: false);
        IEnumerable<string> obsolete = names.Where(name => OwnedName.IsMatch(name) && !retained.Contains(name) && !manifests.Contains(name));
        AutoPlayCheckpointStore.Collect(Directory, retained, () =>
        {
            foreach (string name in OrderObsoleteNames(obsolete))
            {
                string file = Path.Combine(Directory, name);
                CheckLocalFile(file);
                File.Delete(file);
            }
            CutInterruptedStaging(names);
        }, verifiedMark?.Files, retained);
    }

    private string[] ResolveCollectionRoots(HashSet<string> retained, HashSet<string> manifests, string? source, bool hasPublished, CaptureClosureProof? proof, bool holdVerifiedFiles, CancellationToken cancellationToken = default)
    {
        string[] names = System.IO.Directory.EnumerateFiles(Directory).Select(Path.GetFileName).OfType<string>().ToArray();
        HashSet<string> visited = new(StringComparer.OrdinalIgnoreCase);
        HashSet<string> verifiedSnapshots = new(StringComparer.OrdinalIgnoreCase);
        void VerifyCompact(string path)
        {
            if (proof is null)
            {
                AutoPlayCheckpointStore.VerifyCompactSnapshot(path);
            }
            else
            {
                proof.Files.VerifyCompact(path, holdVerifiedFiles);
            }
        }

        void Keep(string manifest, string? checkedJson = null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (holdVerifiedFiles && manifest.EndsWith(AliasSuffix, StringComparison.Ordinal))
            {
                return;
            }
            RequireLocalName(manifest);
            if (!visited.Add(manifest))
            {
                return;
            }
            manifests.Add(manifest);
            string path = Path.Combine(Directory, manifest);
            if (checkedJson is null)
            {
                var (resolved, json) = ReadManifest(path);
                string actual = Path.GetFileName(resolved);
                if (actual != manifest)
                {
                    Keep(actual, json);
                    return;
                }
                checkedJson = json;
            }
            using JsonDocument document = JsonDocument.Parse(checkedJson);
            AutoPlayRunState state = document.RootElement.Deserialize<AutoPlayRunState>(AutoPlayController.JsonOptions) ?? throw new InvalidDataException("Empty campaign run manifest.");
            if (document.RootElement.GetProperty("Version").GetInt32() != 1 || document.RootElement.GetProperty("Seed").GetInt32() != 1 ||
                !document.RootElement.TryGetProperty("Coverage", out _) || state.Snapshot is not { } snapshot || !snapshot.EndsWith(".json", StringComparison.Ordinal))
            {
                throw new InvalidDataException("Invalid campaign run manifest.");
            }
            string snapshotPath = Path.Combine(Directory, RequireLocalName(snapshot));
            AutoPlayCheckpointStore.VerifyBundleSnapshot(snapshotPath, state.SnapshotIndexSha256);
            if (state.SnapshotIndexSha256 is null)
            {
                VerifyCompact(snapshotPath);
            }
            verifiedSnapshots.Add(snapshot);
            retained.Add(snapshot);
            retained.UnionWith(AutoPlayController.CaptureDependencies(state).Select(RequireLocalName));
            if (state.InterruptedFieldCallbackEntry is { } fallback)
            {
                Keep(fallback);
            }
            if (state.BattleLossRecoveryManifest is { } recovery)
            {
                Keep(recovery);
            }
            string named = snapshot[..^5] + ".run.json";
            if (named != manifest)
            {
                Keep(named);
            }
        }
        foreach (string name in names)
        {
            if (name.EndsWith(".pin", StringComparison.Ordinal))
            {
                CheckLocalFile(Path.Combine(Directory, name));
                Keep(name[..^4]);
            }
            if (OwnedName.IsMatch(name) && (name.Contains("-failure-", StringComparison.Ordinal) || name.Contains("-ending-", StringComparison.Ordinal)) && name.EndsWith(".run.json", StringComparison.Ordinal))
            {
                Keep(name);
            }
            if (!holdVerifiedFiles && OwnedName.IsMatch(name) && name.EndsWith(AliasSuffix, StringComparison.Ordinal) && (!hasPublished || name == Alias || name == source))
            {
                Keep(name);
            }
        }
        if (source is not null)
        {
            Keep(source);
        }
        foreach (string manifest in manifests.ToArray())
        {
            Keep(manifest);
        }

        foreach (string name in retained)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = Path.Combine(Directory, RequireLocalName(name));
            if (!verifiedSnapshots.Contains(name) && !AutoPlayCheckpointStore.IsStored(path))
            {
                VerifyCompact(path);
            }
        }
        return names;
    }

    // An interrupted collection must never leave an alias whose named manifest was already removed.
    internal static IEnumerable<string> OrderObsoleteNames(IEnumerable<string> names)
    {
        return names.OrderBy(name => !name.EndsWith("-latest.run.json", StringComparison.Ordinal))
            .ThenBy(name => !name.EndsWith(".run.json", StringComparison.Ordinal));
    }

    private void CutInterruptedStaging(string[] names)
    {
        foreach (string path in System.IO.Directory.EnumerateDirectories(Directory).Where(path => StagingName.IsMatch(Path.GetFileName(path))))
        {
            DeleteStaging(path);
        }
        foreach (string name in names.Where(IsOwnedTemporary))
        {
            string path = Path.Combine(Directory, name);
            CheckLocalFile(path);
            File.Delete(path);
        }
        string blocks = Path.Combine(Directory, AutoPlayCheckpointStore.BlockDirectoryName);
        if (System.IO.Directory.Exists(blocks))
        {
            foreach (string path in System.IO.Directory.EnumerateFiles(blocks, "*.tmp").Where(path => BlockTemporary.IsMatch(Path.GetFileName(path))))
            {
                CheckLocalFile(path);
                File.Delete(path);
            }
        }
    }

    private static bool IsOwnedTemporary(string name)
    {
        if (!name.EndsWith(".tmp", StringComparison.Ordinal))
        {
            return false;
        }
        int indexSuffix = name.LastIndexOf(".index-", StringComparison.Ordinal);
        return OwnedName.IsMatch(indexSuffix >= 0 ? name[..indexSuffix] : name[..^4]);
    }

    private static void DeleteStaging(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Campaign checkpoint staging cannot use a redirected directory.");
        }
        foreach (string file in System.IO.Directory.EnumerateFiles(path))
        {
            CheckLocalFile(file);
            File.Delete(file);
        }
        foreach (string directory in System.IO.Directory.EnumerateDirectories(path))
        {
            DeleteStaging(directory);
        }
        System.IO.Directory.Delete(path);
    }

    private static void CheckLocalFile(string path)
    {
        FileAttributes attributes = File.GetAttributes(path);
        if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new IOException("Campaign checkpoints require regular files beneath their owned directory.");
        }
    }
}
