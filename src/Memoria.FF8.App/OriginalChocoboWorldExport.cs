using System.Buffers.Binary;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record OriginalChocoboWorldExport(GameState Source, string Destination, NativePocketStationState? PocketStation, byte[]? Companion, byte[]? PreviousCompanion, byte[]? PreviousMetadata, byte[]? PreviousSlot, bool TrackCompanion, IReadOnlyList<(string Id, string Text)> Losses)
{
    public const string CompanionFileName = "chocorpg.ff8";
    public byte[]? PublishedCompanion => Companion ?? (TrackCompanion ? PreviousCompanion : null);

    public static OriginalChocoboWorldExport Prepare(GameState state, string destination, string? gameDirectory = null, bool? remasteredDestination = null)
    {
        destination = Path.GetFullPath(destination);
        OriginalSavePublication.ValidateDestination(destination);
        string directory = Path.GetDirectoryName(destination)!;
        OriginalSavePublication.Recover(directory);
        bool remastered = remasteredDestination ?? OriginalSaveLocation.IsRemasteredDirectory(directory);
        NativePocketStationState? pocket = state.PocketStation;
        bool away = pocket is not null && !pocket.Raw.IsDefault && pocket.Raw.Length == 64 && (pocket.Flags & 2) != 0;
        byte[]? companion = null;
        byte[]? previousCompanion = null;
        byte[]? previousMetadata = null;
        bool trackCompanion = false;
        List<(string, string)> losses = [];
        if (HasUnstoredChocoboHistory(state))
        {
            losses.Add(("save.chocobo-export.history", "The original slot keeps delivered items. It drops Memoria's provider choice, transfer receipts and history of acquired unique rewards."));
        }
        if (state.ChocoboWorldJourney is { } journey)
        {
            if (pocket is null || journey.IsAway != away || !journey.AssociatedMirror.AsSpan().SequenceEqual(pocket.Raw.AsSpan()))
            {
                throw new InvalidDataException("Boko's journey and FFVIII's mirror disagree. Resolve the journey in Memoria before exporting.");
            }
            if (remastered)
            {
                if (journey.IsAway && journey.Home is not { })
                {
                    throw new NotSupportedException("Choose Home in Chocobo World before exporting this journey to Remastered. The attached journey has no saved home state.");
                }
                if (journey.IsAway)
                {
                    NativePocketStationState home = journey.Home!;
                    pocket = home with { ChocoboName = pocket.ChocoboName ?? home.ChocoboName };
                    pocket.Validate();
                    if ((pocket.Flags & 2) != 0)
                    {
                        throw new InvalidDataException("The saved home mirror still marks Boko as away.");
                    }
                    losses.Add(("save.chocobo-export.remastered-away", "Remastered will load Boko's last home state. The ongoing journey and its unclaimed finds stay in the Memoria save. Cancel and choose Home first to include the finds in the exported inventory."));
                }
                else
                {
                    losses.Add(("save.chocobo-export.remastered-home", "The Remastered slot keeps Boko at home and the current inventory. The Chocobo World save and its Memoria controls stay in the source save."));
                }
            }
            else
            {
                trackCompanion = true;
                previousCompanion = ReadCompanion(directory);
                previousMetadata = ReadIfPresent(Path.Combine(directory, OriginalSaveMetadata.FileName));
                string? classicExecutable = string.IsNullOrWhiteSpace(gameDirectory) ? null : GameAssets.FindChocoboWorldExecutable(gameDirectory);
                byte[] nativeWorld = NativeChocoboWorldExportProjection.WithClassicAnimation(journey.NativeWorld.AsSpan(), classicExecutable);
                companion = PrepareCompanion(nativeWorld, pocket, away, previousCompanion, journey.IdentityChange);
                losses.Add(("save.chocobo-export.classic", "This writes the FFVIII slot and the profile-wide Chocobo World file together. The original companion resumes from its native save data. Memoria retains exact timing, random state and control settings."));
            }
        }
        else if (away)
        {
            if (remastered)
            {
                throw new NotSupportedException("Return Boko home before exporting to Remastered. This save has no recorded home mirror.");
            }
            trackCompanion = true;
            previousCompanion = ReadCompanion(directory);
            if (previousCompanion is null || !NativeChocoboWorldReader.HasPcCompanionEnvelope(previousCompanion) ||
                !MatchesMirror(NativeChocoboWorldReader.Read(previousCompanion), pocket!, away: true) ||
                !MatchesMirror(NativeChocoboWorldReader.ReadPcCompanion(previousCompanion), pocket!, away: true))
            {
                throw new NotSupportedException("An older save marks Boko as away. Select the matching Classic profile or return Boko home before exporting.");
            }
            previousMetadata = ReadIfPresent(Path.Combine(directory, OriginalSaveMetadata.FileName));
        }
        return new(state, destination, pocket, companion, previousCompanion, previousMetadata, ReadIfPresent(destination), trackCompanion, losses);
    }

    public GameState Project(GameState state, string destination)
    {
        if (!string.Equals(Destination, Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase) || !ChocoboWorldTransfers.SameOwners(Source, state) ||
            Losses.Any(loss => loss.Id == "save.chocobo-export.history") != HasUnstoredChocoboHistory(state))
        {
            throw new IOException("Chocobo World or the original save destination changed after review. Review the current save and try again.");
        }
        return state with { PocketStation = PocketStation, ChocoboWorldJourney = null };
    }

    private static bool HasUnstoredChocoboHistory(GameState state) =>
        state.GameplayPreferences.ChocoboWorldMode is not null || state.PendingGameplayPreferences?.ChocoboWorldMode is not null || HasMemoriaOnlyRewardHistory(state);

    private static bool HasMemoriaOnlyRewardHistory(GameState state)
    {
        ChocoboRewardLedger ledger = state.ChocoboRewards;
        if (ledger.NativeImportSources.Count != 0)
        {
            return true;
        }
        if (ledger.AcquiredUniqueRewardIds.Count == 0)
        {
            return false;
        }
        ChocoboRewardLedger stock = new ChocoboRewardLedger().ObserveInventory(state.Economy?.Items ?? []);
        NativeCharacterVitals? vitals = state.CharacterVitals is { GuardianForceRequiresMemoriaFormat: false } native ? native : null;
        foreach (ChocoboRewardDefinition reward in ChocoboRewardCatalog.Entries)
        {
            if (ledger.AcquiredUniqueRewardIds.Contains(reward.Id) && !stock.AcquiredUniqueRewardIds.Contains(reward.Id) &&
                !(reward.TaughtAbilityId is int ability && vitals?.GuardianForces.Any(gf => gf.LearnedBank.Has(ability)) == true))
            {
                return true;
            }
        }
        return false;
    }

    private static byte[] PrepareCompanion(ReadOnlySpan<byte> nativeWorld, NativePocketStationState pocket, bool away, byte[]? previous, ChocoboWorldIdentityChange? identityChange)
    {
        byte[] encoded = NativeChocoboWorldReader.EncodePc(nativeWorld);
        NativeChocoboWorldImport candidate = NativeChocoboWorldReader.Read(encoded);
        NativeChocoboWorldImport resumed = NativeChocoboWorldReader.ReadPcCompanion(encoded);
        if (resumed.SelectedBank != 0 && !nativeWorld[..256].SequenceEqual(nativeWorld[256..]))
        {
            throw new InvalidDataException("The native FFVIII and Chocobo World readers select different journey states.");
        }
        if (!MatchesMirror(candidate, pocket, away, identityChange))
        {
            throw new InvalidDataException("The original slot and companion disagree about Boko's association or transfer status.");
        }
        if (previous is null)
        {
            return encoded;
        }
        NativeChocoboWorldImport existing = NativeChocoboWorldReader.ReadPcCompanion(previous);
        EnsureCanReplace(existing, candidate, identityChange);
        if (existing.SelectedBank == 1 && existing.BackupStructurallyValid)
        {
            EnsureCanReplace(NativeChocoboWorldReader.Read(previous), candidate, identityChange);
        }
        if (existing.RawWorld.AsSpan().SequenceEqual(nativeWorld))
        {
            return NativeChocoboWorldReader.HasPcCompanionEnvelope(previous) ? previous : encoded;
        }
        return encoded;
    }

    private static void EnsureCanReplace(NativeChocoboWorldImport existing, NativeChocoboWorldImport candidate, ChocoboWorldIdentityChange? identityChange)
    {
        bool predecessor = IsPredecessor(candidate, existing.BokoId, identityChange, existing.Revision);
        if (existing.WorldId != candidate.WorldId || existing.BokoId != candidate.BokoId && !predecessor)
        {
            throw new IOException($"The Classic profile already has a different Chocobo World journey. It contains Boko {existing.BokoId:D4} in world {existing.WorldId:X8}, revision {existing.Revision}. The source contains Boko {candidate.BokoId:D4} in world {candidate.WorldId:X8}, revision {candidate.Revision}. Select another destination to preserve the existing journey.");
        }
        uint existingRevision = existing.Revision;
        if (existingRevision != uint.MaxValue && existingRevision >= candidate.Revision && !existing.RawWorld.AsSpan().SequenceEqual(candidate.RawWorld.AsSpan()))
        {
            throw new IOException($"The Classic profile has a different Chocobo World state at this revision or a newer one. World {candidate.WorldId:X8} is at revision {existingRevision} in the profile and {candidate.Revision} in the source. Continue from the profile's world or select another destination.");
        }
    }

    private static bool MatchesMirror(NativeChocoboWorldImport world, NativePocketStationState pocket, bool away, ChocoboWorldIdentityChange? identityChange = null)
    {
        int mirrorBokoId = ReadBokoId(pocket);
        return world.WorldId == pocket.WorldId && (world.BokoId == mirrorBokoId || away && IsPredecessor(world, mirrorBokoId, identityChange)) &&
            (away ? world.RawState[0x0E] is 1 or 2 && world.IsAway : world.RawState[0x0E] == 0);
    }

    private static bool IsPredecessor(NativeChocoboWorldImport current, int bokoId, ChocoboWorldIdentityChange? identityChange, uint? observedRevision = null)
    {
        return identityChange is { } change && change.PreviousBokoId == bokoId && change.LastPreviousRevision < current.Revision &&
            (observedRevision is not uint revision || revision <= change.LastPreviousRevision);
    }

    private static int ReadBokoId(NativePocketStationState pocket)
    {
        ushort encoded = BinaryPrimitives.ReadUInt16LittleEndian(pocket.Raw.AsSpan(0x0C, 2));
        return (encoded & 0x0F) + (encoded >> 4 & 0x0F) * 10 + (encoded >> 8 & 0x7F) * 100;
    }

    private static byte[]? ReadCompanion(string directory)
    {
        string path = Path.Combine(directory, CompanionFileName);
        if (File.Exists(path) && new FileInfo(path).Length > 1024)
        {
            throw new InvalidDataException("The Classic profile's existing Chocobo World file is too large for the PC format.");
        }
        return ReadIfPresent(path);
    }

    internal static byte[]? ReadIfPresent(string path)
    {
        if (Directory.Exists(path))
        {
            throw new IOException("A directory occupies an original save file path.");
        }
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }
}
