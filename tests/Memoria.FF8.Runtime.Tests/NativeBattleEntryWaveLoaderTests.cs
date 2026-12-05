using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Runtime.Tests;

public sealed class NativeBattleEntryWaveLoaderTests
{
    [Fact]
    public void PhaseZeroRequestsFileA5WithoutReadingPriorCompletionIoOrStaging()
    {
        NativeBattleEntryWaveStep step = NativeBattleEntryWaveLoader.Advance500AC0(0, 0xA7, null, null);
        Assert.Equal(new NativeBattleEntryWaveStep(1, 0xA7, false, true, null, null), step);
        Assert.Equal((ushort)0xA5, NativeBattleEntryWaveLoader.FileId);
        Assert.Equal(0x199B918u, NativeBattleEntryWaveLoader.Destination);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void PendingSignedIoDoesNotReadCurrentStagingOrComplete(int result)
    {
        Assert.Equal(new NativeBattleEntryWaveStep(1, 0xFF, false, false, null, null), NativeBattleEntryWaveLoader.Advance500AC0(1, 0xFF, result, null));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(171164)]
    [InlineData(int.MaxValue)]
    public void ReadyReadsCurrentDirectoryOperandsAndPcStubCompletesSameCallback(int result)
    {
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(NativeBattleEntryWaveLoader.Destination + 4, Dword(0x120)).Write(NativeBattleEntryWaveLoader.Destination + 12, Dword(0xFFFFF700));
        NativeBattleEntryWaveStep step = NativeBattleEntryWaveLoader.Advance500AC0(1, 0, result, staging);
        Assert.Equal((byte)2, step.Phase);
        Assert.Equal((byte)1, step.Completion);
        Assert.True(step.Completed);
        Assert.False(step.RequestFile);
        Assert.Equal(NativeBattleEntryWaveLoader.Destination + 0x120, step.TimAddress);
        Assert.Equal(NativeBattleFileStaging.Address, step.SoundSourceAddress);
        //5011A0 reads neither the sound source nor a DAT count/length header.
        Assert.Throws<NotSupportedException>(() => staging.Read(step.SoundSourceAddress!.Value, 1));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(128, true)]
    [InlineData(255, true)]
    public void PhaseTwoOnlyReadsItsCompletionByte(byte completion, bool completed)
    {
        Assert.Equal(new NativeBattleEntryWaveStep(2, completion, completed, false, null, null), NativeBattleEntryWaveLoader.Advance500AC0(2, completion, null, null));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(255)]
    public void OtherBytePhasesDoNotWrapOrRelease(byte phase)
    {
        Assert.Equal(new NativeBattleEntryWaveStep(phase, 1, false, false, null, null), NativeBattleEntryWaveLoader.Advance500AC0(phase, 1, null, null));
    }

    [Fact]
    public void ReachedUnknownIoOrDirectoryWordsRemainStrict()
    {
        Assert.Throws<NotSupportedException>(() => NativeBattleEntryWaveLoader.Advance500AC0(1, 0, null, null));
        Assert.Throws<NotSupportedException>(() => NativeBattleEntryWaveLoader.Advance500AC0(1, 0, 0, null));
        Assert.Throws<NotSupportedException>(() => NativeBattleEntryWaveLoader.Advance500AC0(1, 0, 0, NativeBattleFileStaging.Unknown().Write(NativeBattleEntryWaveLoader.Destination + 4, Dword(20))));
    }

    [Fact]
    public void QueueRetainsCurrentStagingPointerAcrossJsonAndReadsMutationAtDrain()
    {
        uint address = NativeBattleEntryWaveLoader.Destination + 20;
        byte[] tim = Tim(0x1234);
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(address, tim);
        var queued = NativeBattleEffectTextureState.FromColdProcess().EnqueueStagingTim505E30(staging, address);
        Assert.Equal(address + (uint)tim.Length, queued.NextAddress);
        NativeBattleEffectTextureState restored = NativeBattleStorageSnapshots.Restore(JsonSerializer.Deserialize<NativeBattleEffectTextureState>(JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(queued.State)))!);
        Assert.Null(restored.Slots[0]!.Source);
        Assert.Equal(address, restored.Slots[0]!.StagingAddress);
        Assert.Throws<NotSupportedException>(() => restored.Drain505D20());
        Assert.Throws<NotSupportedException>(() => restored.Drain505D20(stagingSource: NativeBattleFileStaging.Unknown()));
        staging = staging.Write(address + 34, [0xEF, 0xBE]);
        NativeBattleEffectTextureDrain drain = restored.Drain505D20(stagingSource: staging);
        Assert.Equal(2, drain.Uploads.Length);
        Assert.Equal(new byte[] { 0xEF, 0xBE }, drain.Uploads[1].Bytes);
        Assert.Equal(0xBEEF, BinaryPrimitives.ReadUInt16LittleEndian(drain.State.ReadVram().AsSpan(2 * (256 * 1024 + 64))));
        Assert.Equal(0, drain.State.Count);
        Assert.Equal(address, drain.State.Slots[0]!.StagingAddress);
    }

    [Fact]
    public void EveryReusedSourceUnionReplacesTheOldStagingPointer()
    {
        NativeBattleEffectHeapAllocation tim = new("fixture", Tim(0x4321).ToImmutableArray());
        NativeBattleEffectArena arena = new NativeBattleEffectArena([]).Write(128, tim.Data.AsSpan());
        uint address = NativeBattleEntryWaveLoader.Destination + 20;
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(address, tim.Data.AsSpan());
        NativeBattleEffectTextureState drained = NativeBattleEffectTextureState.FromColdProcess().EnqueueStagingTim505E30(staging, address).State.Drain505D20(stagingSource: staging).State;
        NativeBattleEffectTextureState[] replacements =
        [
            drained.EnqueueTim505E30(tim).State,
            drained.EnqueueArenaTim505E30(arena, 128).State,
            drained.EnqueueRectangle505DF0(new(64, 256, 1, 1), new("pixel", [0x21, 0x43])),
            drained.EnqueueCopy505EB0(64, 256, 1, 1, 64, 256)
        ];
        foreach (NativeBattleEffectTextureState replacement in replacements)
        {
            Assert.Null(replacement.Slots[0]!.StagingAddress);
            Assert.DoesNotContain("StagingAddress", JsonSerializer.Serialize(NativeBattleStorageSnapshots.Capture(replacement)));
            Assert.Equal(0x4321, BinaryPrimitives.ReadUInt16LittleEndian(NativeBattleStorageSnapshots.Restore(NativeBattleStorageSnapshots.Capture(replacement)).Drain505D20(arena).State.ReadVram().AsSpan(2 * (256 * 1024 + 64))));
        }
    }

    [Fact]
    public void StagingUploadKeepsOriginal31SuccessfulSlotBoundary()
    {
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(NativeBattleEntryWaveLoader.Destination, Tim(0));
        NativeBattleEffectTextureState state = NativeBattleEffectTextureState.FromColdProcess();
        for (int index = 0; index < 31; index++)
        {
            state = state.EnqueueStagingTim505E30(staging, NativeBattleEntryWaveLoader.Destination).State;
        }
        Assert.Throws<NotSupportedException>(() => state.EnqueueStagingTim505E30(staging, NativeBattleEntryWaveLoader.Destination));
    }

    [Fact]
    public void QueueRequiresActualMutableTimBlocksAndRejectsAmbiguousPointerUnion()
    {
        uint address = NativeBattleEntryWaveLoader.Destination;
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(address, Tim(0));
        Assert.Throws<NotSupportedException>(() => NativeBattleEffectTextureState.FromColdProcess().EnqueueStagingTim505E30(NativeBattleFileStaging.Unknown().Write(address + 8, Dword(14)), address));
        NativeBattleEffectTextureState queued = NativeBattleEffectTextureState.FromColdProcess().EnqueueStagingTim505E30(staging, address).State;
        NativeBattleEffectTextureState ambiguous = queued with { Slots = queued.Slots.SetItem(0, queued.Slots[0]! with { ArenaOffset = 0 }) };
        Assert.Throws<InvalidDataException>(() => ambiguous.Validate());
    }

    [Fact]
    public void InitialIndexedPageMatchesWaveUploadAndRejectsIncompleteOwners()
    {
        const int offset = 20;
        const ushort page = 18;
        const ushort clut = 247 * 64 + 39;
        byte[] waveTim = CommonTim(0xFEDC, 0x3456);
        byte[] archive = new byte[offset + waveTim.Length + 4];
        BinaryPrimitives.WriteUInt32LittleEndian(archive.AsSpan(4), offset);
        waveTim.CopyTo(archive, offset);
        var wave = new NativeBattleArchiveFile(NativeBattleEntryWaveLoader.FileId, "b0wave.dat", archive.ToImmutableArray());
        var common = new NativeBattleEffectInitializerAsset("a8def.tim", CommonTim(0x1111, 0x2222).ToImmutableArray());
        Assert.True(NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave, common, page, clut, out var paletteState, out var pixels));

        NativeBattleTextureFileIdentity owner = NativeBattleSharedEffectTexture.File;
        uint address = NativeBattleEntryWaveLoader.Destination + offset;
        NativeBattleFileStaging staging = NativeBattleFileStaging.Unknown().Write(NativeBattleEntryWaveLoader.Destination, archive);
        var native = NativeBattleEffectTextureState.FromColdProcess().OpenTextureFile(owner).EnqueueTim505E30(new(common.Name, common.Data), identity: owner).State;
        native = native.EnqueueStagingTim505E30(staging, address, owner with { SourceOwner = wave.Name, SourceOffset = offset }).State.Drain505D20(stagingSource: staging).State;
        var actual = NativeBattlePcTextureWindowPixels.Capture(page, new(0, 0, 256, 256), native);
        Assert.Equal(actual.Data.ToArray(), pixels.Data.ToArray());
        Assert.Equal(0xFEDC, pixels.ReadWord(128, 256));
        Assert.Equal(0x3456, paletteState.ReadVramWord(624, 247));
        Assert.Equal(native.ReadVramWord(624, 247), paletteState.ReadVramWord(624, 247));
        Assert.Equal(JsonSerializer.Serialize(actual.LiveTextureSources), JsonSerializer.Serialize(pixels.LiveTextureSources));
        Assert.Equal(JsonSerializer.Serialize(actual.TextureRegistrations), JsonSerializer.Serialize(pixels.TextureRegistrations));

        Assert.False(NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave with { Bytes = wave.Bytes[..^5] }, common, page, clut, out _, out _));
        Assert.False(NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave, common, 20, clut, out _, out _));
        Assert.False(NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave, common, page, clut + 64, out _, out _));
        Assert.False(NativeBattleEntryWaveLoader.TryReadInitialTexturePage(wave, common with { Data = Tim(0).ToImmutableArray() }, page, clut, out _, out _));
    }

    private static byte[] Dword(uint value)
    {
        byte[] result = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(result, value);
        return result;
    }

    private static byte[] Tim(ushort image)
    {
        byte[] bytes = new byte[36];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), 14);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), 256);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(30), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(32), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(34), image);
        return bytes;
    }

    private static byte[] CommonTim(ushort imageWord, ushort paletteWord)
    {
        const int imageBlock = 8 + 12 + 64;
        byte[] bytes = new byte[imageBlock + 12 + 2 * 192 * 256];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 16);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 12 + 64);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 624);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), 246);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(20 + 32), paletteWord);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(imageBlock), bytes.Length - imageBlock);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(imageBlock + 4), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(imageBlock + 6), 256);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(imageBlock + 8), 192);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(imageBlock + 10), 256);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(imageBlock + 12 + 128), imageWord);
        return bytes;
    }
}
