using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Memoria.FF8.Runtime;

public sealed class ChocoboWorldAttachmentReviewRequiredException(int slotBokoId, int companionBokoId) : InvalidOperationException(ChocoboText.Create("chocobo.import.boko-association-required").Fallback)
{
    public int SlotBokoId { get; } = slotBokoId;
    public int CompanionBokoId { get; } = companionBokoId;
}

public sealed partial class GameSession
{
    private ChocoboWorldButtons previousJourneyInput;
    private ChocoboWorldButtons syntheticJourneyInput;

    public ChocoboWorldPlayState? ChocoboWorldPlay => State.ChocoboWorldJourney is { IsAway: true } journey && State.PocketStation is { } pocket && journey.AssociatedMirror.AsSpan().SequenceEqual(pocket.Raw.AsSpan()) ? journey.Play : null;

    private NativePocketStationState RequireJourneyMenu()
    {
        if (State.GameplayPreferences.ChocoboWorldMode != ChocoboWorldMode.Memoria)
        {
            throw ChocoboText.Create("chocobo.journey.mode").InvalidOperation();
        }
        if (State.Scene is not (SceneKind.Field or SceneKind.WorldMap) || HasActiveBattle || State.PendingBattleEncounter is not null)
        {
            throw ChocoboText.Create("chocobo.journey.boundary").InvalidOperation();
        }
        if (State.PocketStation is not { } pocket || (pocket.Flags & 1) == 0)
        {
            throw ChocoboText.Create("chocobo.journey.locked").InvalidOperation();
        }
        return pocket;
    }

    private static uint FreshJourneySeed() => BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4));

    public void StartChocoboWorld()
    {
        NativePocketStationState pocket = RequireJourneyMenu();
        if ((pocket.Flags & 2) != 0 || State.ChocoboWorldJourney is { IsAway: true })
        {
            throw ChocoboText.Create("chocobo.journey.attach.help").InvalidOperation();
        }
        ChocoboWorldJourney? previous = State.ChocoboWorldJourney;
        byte[] image = previous?.NativeWorld.ToArray() ?? new byte[512];
        uint previousRevision = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(8));
        Array.Clear(image, 0, 128);
        pocket.Raw.CopyTo(image);
        uint seed = previous?.Play.RandomSeed ?? FreshJourneySeed();
        bool initialize = image[3] == 0;
        uint device = previous?.DeviceId ?? (seed == 0 ? 1u : seed);
        uint world = pocket.WorldId;
        if (world == 0)
        {
            world = (State.Playtime?.Seconds ?? 0) ^ ((State.BattleStatistics?.Victories ?? 0) << 16) ^ (State.Economy?.Gil ?? 0) ^ device;
            if (world == 0)
            {
                world = 1;
            }
        }
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(40), world);
        image[0] |= 2;
        image[1] = pocket.Level >= 100 ? (byte)0 : ChocoboWorldPlayState.Packed(pocket.Level);
        image[13] &= 0x7F;
        image.AsSpan(20, 4).Clear();
        uint pocketRevision = BinaryPrimitives.ReadUInt32LittleEndian(pocket.Raw.AsSpan(8, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(8), Math.Max(pocketRevision == uint.MaxValue ? 0 : pocketRevision, previousRevision));
        ChocoboWorldPlayState play = ChocoboWorldSimulation.Begin(image, seed, initialize, (int)(device % 1000));
        play.Validate();
        byte[] home = pocket.Raw.ToArray();
        if (initialize)
        {
            play.World.AsSpan(0, 64).CopyTo(home);
            home[0] &= 0xFD;
            home[1] = (byte)play.Level;
            home[13] |= 128;
            home[14] = 0;
        }
        byte[] away = (byte[])home.Clone();
        away[0] |= 2;
        BinaryPrimitives.WriteUInt32LittleEndian(away.AsSpan(20), device);
        BinaryPrimitives.WriteUInt32LittleEndian(away.AsSpan(40), world);
        NativePocketStationState mirror = pocket with { Raw = ImmutableArray.CreateRange(away) };
        ChocoboWorldJourney journey = new(play, pocket with { Raw = ImmutableArray.CreateRange(home) }, true, mirror.Raw) { DeviceId = device, IdentityChange = previous?.IdentityChange };
        ChocoboRewardLedger ledger = State.ChocoboRewards;
        NativeChocoboWorldImport outbound = DescribeJourney(play);
        if (ledger.NativeImportSources.TryGetValue(outbound.SourceId, out ChocoboImportReceipt? receipt))
        {
            if (outbound.Revision <= receipt.Revision)
            {
                throw ChocoboText.Create("chocobo.import.revision-stale").InvalidOperation();
            }
            ChocoboImportReceipt next = new(outbound.SourceId, outbound.Revision, receipt.Revision, checked(receipt.Cycle + 1), [0, 0, 0, 0], outbound.ContentSha256);
            ledger = ledger with { NativeImportSources = ledger.NativeImportSources.SetItem(next.SourceId, next) };
        }
        State = State with { PocketStation = mirror, ChocoboWorldJourney = journey, ChocoboRewards = ledger };
        ClearChocoboWorldInput();
    }

    public void AttachChocoboWorld(NativeChocoboWorldImport import, Func<int, int?>? readReadiness = null, bool reviewedIdentity = false)
    {
        NativePocketStationState pocket = RequireJourneyMenu();
        if (State.ChocoboWorldJourney is { IsAway: true } || (pocket.Flags & 2) == 0 || import.RawWorld.IsDefault || import.RawWorld.Length != 512 || import.SelectedBank is not (0 or 1))
        {
            throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        }
        byte[] image = import.RawWorld.ToArray();
        if (import.SelectedBank == 1)
        {
            image.AsSpan(256, 64).CopyTo(image);
            image.AsSpan(384, 128).CopyTo(image.AsSpan(128));
        }
        uint world = BinaryPrimitives.ReadUInt32LittleEndian(image.AsSpan(40));
        if (pocket.WorldId != world || image[14] is not (1 or 2) || (image[0] & 2) == 0)
        {
            throw ChocoboText.Create("chocobo.import.association-required").InvalidOperation();
        }
        ChocoboWorldPlayState play = ChocoboWorldSimulation.Attach(image, FreshJourneySeed(), readReadiness);
        NativeChocoboWorldImport incoming = DescribeJourney(play) with { Revision = BinaryPrimitives.ReadUInt32LittleEndian(import.RawWorld.AsSpan(import.SelectedBank * 256 + 8, 4)) };
        State.ChocoboRewards.NativeImportSources.TryGetValue(incoming.SourceId, out ChocoboImportReceipt? receipt);
        if (ChocoboWorldTransfers.StaleSource(incoming, receipt) is { } stale)
        {
            throw stale.InvalidOperation();
        }
        if (pocket.AssociatedBokoId is int slotBokoId && slotBokoId != incoming.BokoId)
        {
            if (world == 0 || image[14] != 2)
            {
                throw ChocoboText.Create("chocobo.import.association-required").InvalidOperation();
            }
            if (!reviewedIdentity)
            {
                throw new ChocoboWorldAttachmentReviewRequiredException(slotBokoId, incoming.BokoId);
            }
            // An ordinary slot cannot retain the history of a completed ID exchange.
            // Rebind this mirror after review. Other Classic profiles keep their own identity checks.
            pocket = pocket with { Raw = pocket.Raw.SetItem(12, image[12]).SetItem(13, (byte)((pocket.Raw[13] & 128) | image[13])) };
        }
        State = State with { PocketStation = pocket, ChocoboWorldJourney = new(play, null, true, pocket.Raw) { DeviceId = BinaryPrimitives.ReadUInt32LittleEndian(pocket.Raw.AsSpan(20, 4)) } };
        ClearChocoboWorldInput();
    }

    public void ClearChocoboWorldInput()
    {
        previousJourneyInput = ChocoboWorldButtons.None;
        syntheticJourneyInput = ChocoboWorldButtons.None;
    }

    public void ToggleChocoboWorldAutoBattle()
    {
        RequireJourneyMenu();
        if (ChocoboWorldPlay is null)
        {
            throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        }
        ClearChocoboWorldInput();
        State = State with { ChocoboWorldAutoBattle = !State.ChocoboWorldAutoBattle };
    }

    public void TickChocoboWorld(ChocoboWorldButtons held) => TickChocoboWorld(held, null);

    public void TickChocoboWorld(ChocoboWorldButtons held, Func<ChocoboWorldPlayState, ChocoboWorldPlayState, ChocoboWorldDisplayFrame>? advanceDisplay)
    {
        RequireJourneyMenu();
        ChocoboWorldPlayState play = ChocoboWorldPlay ?? throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        ChocoboWorldButtons nextPreviousInput = previousJourneyInput;
        ChocoboWorldButtons nextSyntheticInput = syntheticJourneyInput;
        ChocoboWorldButtons released = previousJourneyInput & ~held;
        if (held == 0 && previousJourneyInput == 0 && play.AcceptsBattleInput && State.ChocoboWorldAutoBattle)
        {
            if (nextSyntheticInput == 0)
            {
                nextSyntheticInput = play.ExpectedDirection;
                held = nextSyntheticInput;
            }
            else
            {
                released = nextSyntheticInput & ~held;
                nextSyntheticInput = 0;
            }
        }
        else
        {
            nextPreviousInput = held;
            nextSyntheticInput = 0;
        }
        ChocoboWorldPlayState next = ChocoboWorldSimulation.Advance(play, held, released);
        if (advanceDisplay is not null)
        {
            ChocoboWorldDisplayFrame frame = advanceDisplay(play, next);
            if (frame.Channels.IsDefault || frame.Channels.Length != 128 || frame.Ground.IsDefault || frame.Ground.Length != 8 || frame.GroundScrollParity > 1 || frame.DamageDisplayAge is > 6 and < byte.MaxValue)
            {
                throw new InvalidDataException("Invalid companion display frame.");
            }
            byte[] image = next.World.ToArray();
            frame.Channels.AsSpan().CopyTo(image.AsSpan(128));
            next = next with { World = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsImmutableArray(image), ScrollingGround = frame.Ground, GroundScrollParity = frame.GroundScrollParity, DamageDisplayAge = frame.DamageDisplayAge };
        }
        ChocoboWorldJourney journey = State.ChocoboWorldJourney! with { Play = next };
        if (play.Phase == ChocoboWorldPhase.OpponentChoice && play.Word(12) != next.Word(12))
        {
            NativeChocoboWorldImport previous = DescribeJourney(play);
            NativeChocoboWorldImport accepted = DescribeJourney(next);
            journey = journey with { IdentityChange = new(previous.BokoId, previous.Revision) };
            state = State with { ChocoboWorldJourney = journey, ChocoboRewards = ChangeJourneyIdentity(State.ChocoboRewards, previous, accepted) };
        }
        else
        {
            state = State with { ChocoboWorldJourney = journey };
        }
        previousJourneyInput = nextPreviousInput;
        syntheticJourneyInput = nextSyntheticInput;
        if (play.AcceptsBattleInput && !next.AcceptsBattleInput)
        {
            syntheticJourneyInput = 0;
        }
    }

    private static ChocoboRewardLedger ChangeJourneyIdentity(ChocoboRewardLedger ledger, NativeChocoboWorldImport previous, NativeChocoboWorldImport accepted)
    {
        ledger.NativeImportSources.TryGetValue(previous.SourceId, out ChocoboImportReceipt? oldReceipt);
        ledger.NativeImportSources.TryGetValue(accepted.SourceId, out ChocoboImportReceipt? priorVisit);
        // Both identities refer to the same physical finds. Retire the old source and
        // carry its already delivered counters into the new one until the player chooses Home.
        ChocoboImportReceipt retired = new(previous.SourceId, previous.Revision, previous.Revision, oldReceipt?.Cycle ?? 0, previous.ClassCounts.Select(count => (byte)count).ToImmutableArray(), previous.ContentSha256);
        ChocoboImportReceipt carried = new(accepted.SourceId, previous.Revision, previous.Revision, checked((priorVisit?.Cycle ?? -1) + 1), oldReceipt?.ConsumedClassCounters ?? [0, 0, 0, 0], accepted.ContentSha256);
        return ledger with { NativeImportSources = ledger.NativeImportSources.SetItem(retired.SourceId, retired).SetItem(carried.SourceId, carried) };
    }

    private static NativeChocoboWorldImport DescribeJourney(ChocoboWorldPlayState play)
    {
        ImmutableArray<byte> world = play.World;
        uint revision = BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(8, 4));
        return new("Memoria", Convert.ToHexString(SHA256.HashData(world.AsSpan())), 0, revision, BinaryPrimitives.ReadUInt32LittleEndian(world.AsSpan(40, 4)), play.BokoId, play.Level, play.Hp, play.MaxHp, world[45], world[0], play.ClassCounts, world[..64], world);
    }

    public ChocoboImportPreview PreviewChocoboWorldHome(NativeChocoboWorldTransferTable table)
    {
        RequireJourneyMenu();
        ChocoboWorldPlayState play = ChocoboWorldPlay ?? throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        NativeChocoboWorldImport import = DescribeJourney(play);
        ChocoboImportPreview preview = ChocoboWorldTransfers.PreviewHome(State, import, table);
        if (preview.Candidate?.PocketStation is not { } home)
        {
            return preview;
        }
        byte[] image = play.World.ToArray();
        image[14] = 0;
        ChocoboWorldPlayState acknowledged = ChocoboWorldSimulation.Acknowledge(play, image);
        ChocoboWorldJourney returned = State.ChocoboWorldJourney! with { Play = acknowledged, Home = home, IsAway = false, AssociatedMirror = home.Raw };
        return preview with { Candidate = preview.Candidate with { ChocoboWorldJourney = returned } };
    }

    public string CommitChocoboWorldHome(ChocoboImportPreview preview)
    {
        if (preview.Candidate is null || !ChocoboWorldTransfers.SameOwners(State, preview.Source))
        {
            throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        }
        ChocoboImportPreview current = PreviewChocoboWorldHome(preview.Table);
        if (current.Candidate is null || !ChocoboWorldTransfers.SameOwners(current.Candidate, preview.Candidate))
        {
            throw ChocoboText.Create("chocobo.import.source-changed").InvalidOperation();
        }
        State = StageChocoboTransferAchievements(current);
        ClearChocoboWorldInput();
        return current.Message;
    }
}
