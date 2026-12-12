using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8;

internal sealed record AutoPlayChoiceCheckpointCompaction(string Source, string Manifest, string Snapshot, string ManifestSha256, string SnapshotIndexSha256, string NativeSha256, int RetiredOwners, long AdditionalBytes, bool Published, bool ReusedPublication);

internal sealed partial class AutoPlayCampaignStore
{
    internal AutoPlayChoiceCheckpointCompaction CompactClosedForwardInputCheckpoints(string source, string sourceSha256, string indexSha256, string nativeSha256, long maximumAdditionalBytes, bool previewOnly = false)
    {
        if (!Contains(source) || source.EndsWith(AliasSuffix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Choice checkpoint compaction requires an exact local named source.");
        }
        string sourceName = RequireLocalName(Path.GetFileName(source));
        if (!sourceName.EndsWith(".run.json", StringComparison.Ordinal))
        {
            throw new InvalidDataException("Choice checkpoint compaction requires a named run manifest.");
        }
        byte[] sourceBytes = File.ReadAllBytes(source);
        if (!MatchesHash(sourceBytes, sourceSha256))
        {
            throw new InvalidDataException("The selected compaction source changed.");
        }
        string json = AutoPlayCampaignManifest.Decode(sourceBytes);
        RequireSource(source, json);
        AutoPlayRunState state = JsonSerializer.Deserialize<AutoPlayRunState>(json, AutoPlayController.JsonOptions) ?? throw new InvalidDataException("Empty compaction source.");
        if (state is not { Version: 1, Seed: 1, ForwardOnlyDialogue: true, Error: null, Snapshot: { } sourceSnapshot, SnapshotIndexSha256: not null } || sourceSnapshot != sourceName[..^9] + ".json" || !string.Equals(state.SnapshotIndexSha256, indexSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Compaction requires a supported clean forward-only indexed checkpoint.");
        }
        string sourceIndex = Path.Combine(Directory, RequireLocalName(sourceSnapshot));
        AutoPlayCheckpointStore.VerifyBundleSnapshot(sourceIndex, state.SnapshotIndexSha256);
        string actualNative = AutoPlayCheckpointStore.ReadStream(sourceIndex, stream => Convert.ToHexStringLower(SHA256.HashData(stream)));
        if (!string.Equals(actualNative, nativeSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The native compaction payload differs from the authenticated source.");
        }
        HashSet<string> originalDependencies = new(AutoPlayController.CaptureDependencies(state), StringComparer.OrdinalIgnoreCase);
        AutoPlayCheckpointStore.VerifyCollectionCheckpoints(Directory, originalDependencies, null, holdVerifiedFiles: false);
        string[] oldOwners = state.Coverage.Choices.Select(choice => choice.BeforeCheckpoint ?? string.Empty).ToArray();
        int retired = AutoPlayController.RetireClosedForwardInputChoiceCheckpoints(state);
        if (retired == 0)
        {
            throw new InvalidOperationException("The selected source has no proved obsolete forward input checkpoint owners.");
        }

        string destinationName = sourceName[..^9] + "-forward-input-lifetime.run.json";
        string destinationSnapshot = destinationName[..^9] + ".json";
        string destination = Path.Combine(Directory, destinationName);
        string destinationIndex = Path.Combine(Directory, destinationSnapshot);
        // Preserve unknown optional metadata and every recorded fact verbatim as
        // JSON values. Only references released by the production policy change.
        JsonObject preserved = JsonNode.Parse(json)!.AsObject();
        JsonArray choices = preserved[nameof(AutoPlayRunState.Coverage)]![nameof(AutoPlayPlannerState.Choices)]!.AsArray();
        for (int index = 0; index < state.Coverage.Choices.Count; index++)
        {
            if (oldOwners[index].Length == 0 || state.Coverage.Choices[index].BeforeCheckpoint is not null)
            {
                continue;
            }
            JsonObject choice = choices[index]!.AsObject();
            choice[nameof(AutoPlayChoiceCoverage.BeforeCheckpoint)] = null;
            choice[nameof(AutoPlayChoiceCoverage.ContinuationCheckpoint)] = null;
            choice[nameof(AutoPlayChoiceCoverage.BeforeContext)]![nameof(AutoPlayInputSearchContext.BeforeCheckpoint)] = null;
        }
        preserved[nameof(AutoPlayRunState.Snapshot)] = destinationSnapshot;
        byte[] manifestBytes = AutoPlayCampaignManifest.Encode(JsonSerializer.SerializeToUtf8Bytes(preserved));
        byte[] indexBytes = File.ReadAllBytes(sourceIndex);
        string destinationHash = Convert.ToHexStringLower(SHA256.HashData(manifestBytes));
        if (File.Exists(destination))
        {
            CheckLocalFile(destination);
            CheckLocalFile(destinationIndex);
            if (!File.ReadAllBytes(destination).AsSpan().SequenceEqual(manifestBytes) || !File.ReadAllBytes(destinationIndex).AsSpan().SequenceEqual(indexBytes))
            {
                throw new InvalidDataException("A different publication already occupies the compaction identity.");
            }
            return new(source, destination, destinationIndex, destinationHash, indexSha256, actualNative, retired, 0, true, true);
        }
        CaptureWriteBudget budget = new(maximumAdditionalBytes);
        bool indexExists = File.Exists(destinationIndex);
        if (indexExists)
        {
            CheckLocalFile(destinationIndex);
            if (!File.ReadAllBytes(destinationIndex).AsSpan().SequenceEqual(indexBytes))
            {
                throw new InvalidDataException("An interrupted compaction index differs from its original native index.");
            }
        }
        long newBytes = manifestBytes.LongLength + (indexExists ? 0 : indexBytes.LongLength);
        budget.Reserve(newBytes);
        if (previewOnly)
        {
            return new(source, destination, destinationIndex, destinationHash, indexSha256, actualNative, retired, newBytes, false, false);
        }
        string staging = Path.Combine(Directory, ".bundle-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(staging);
        try
        {
            if (!indexExists)
            {
                string stagedIndex = Path.Combine(staging, destinationSnapshot);
                Write(stagedIndex, indexBytes);
                File.Move(stagedIndex, destinationIndex);
            }
            string stagedManifest = Path.Combine(staging, destinationName);
            Write(stagedManifest, manifestBytes);
            // Publishing the immutable matching manifest is the commit point.
            // An interrupted earlier index is harmless and verified on retry.
            File.Move(stagedManifest, destination);
            AutoPlayCheckpointStore.VerifyBundleSnapshot(destinationIndex, indexSha256);
            if (!File.ReadAllBytes(source).AsSpan().SequenceEqual(sourceBytes))
            {
                throw new InvalidDataException("Original compaction source changed under its writer.");
            }
            return new(source, destination, destinationIndex, destinationHash, indexSha256, actualNative, retired, newBytes, true, false);
        }
        finally
        {
            foreach (string file in System.IO.Directory.EnumerateFiles(staging))
            {
                File.Delete(file);
            }
            System.IO.Directory.Delete(staging);
        }
    }

    private static bool MatchesHash(byte[] bytes, string expected) => string.Equals(Convert.ToHexStringLower(SHA256.HashData(bytes)), expected, StringComparison.OrdinalIgnoreCase);

    private static void Write(string path, byte[] bytes)
    {
        using FileStream stream = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.Write(bytes);
        stream.Flush(true);
    }
}
