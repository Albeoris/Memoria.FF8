using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace Memoria.FF8.Assets;

/// <summary>A frame reference, its duration in simulation ticks, and its signed placement offset.</summary>
internal readonly record struct ChocoboWorldAnimationFrame(int FrameId, int DurationTicks, int OffsetX, int OffsetY);

/// <summary>Checks an imported PC bank's recorded animation channels against a selected Classic executable.</summary>
public static class NativeChocoboWorldAnimationState
{
    private const int BankSize = 256;
    private const int AnimationOffset = 128;
    private const int ChannelSize = 16;
    private const int FrameIdOffset = 4;
    private const int NextFrameWordOffset = 6;
    private const int NextClipOffset = 8;
    private const int FramesRemainingOffset = 9;
    private const int HoldOffset = 10;
    private const int CurrentClipOffset = 11;
    private const int FrameOffsetX = 12;
    private const int FrameOffsetY = 13;
    private const int ClassicImageBase = 0x400000;

    /// <summary>Checks the supplied bank without changing its bytes or interpreting its gameplay phase.</summary>
    public static bool TryValidateImported(string executablePath, ReadOnlySpan<byte> nativeWorld, int selectedBank)
    {
        if (nativeWorld.Length != BankSize * 2 || (uint)selectedBank > 1)
        {
            return false;
        }
        byte[]? executable = NativeChocoboWorldPresentationReader.TryReadRecognizedExecutable(executablePath);
        if (executable is null)
        {
            return false;
        }
        using PEReader pe = new(new MemoryStream(executable, writable: false));
        ReadOnlySpan<byte> animation = nativeWorld.Slice(selectedBank * BankSize + AnimationOffset, BankSize - AnimationOffset);
        for (int offset = 0; offset < animation.Length; offset += ChannelSize)
        {
            ReadOnlySpan<byte> channel = animation.Slice(offset, ChannelSize);
            uint resourceAddress = BinaryPrimitives.ReadUInt32LittleEndian(channel);
            if (resourceAddress == 0)
            {
                continue;
            }
            if (!IsUsableChannel(channel, ReadClips(pe, resourceAddress)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>Returns the updates remaining before the selected native animation channel is ready.</summary>
    public static int? TryReadReadinessTicks(string executablePath, ReadOnlySpan<byte> nativeWorld, int selectedBank, int channelIndex)
    {
        if (nativeWorld.Length != BankSize * 2 || (uint)selectedBank > 1 || (uint)channelIndex >= (BankSize - AnimationOffset) / ChannelSize)
        {
            return null;
        }
        byte[]? executable;
        try
        {
            executable = NativeChocoboWorldPresentationReader.TryReadRecognizedExecutable(executablePath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        if (executable is null)
        {
            return null;
        }
        using PEReader pe = new(new MemoryStream(executable, writable: false));
        return TryReadReadinessTicks(new ChocoboWorldDisplayData(pe), nativeWorld, selectedBank, channelIndex);
    }

    /// <summary>Reads an imported channel against the animation tables selected for this journey.</summary>
    public static int? TryReadReadinessTicks(ChocoboWorldDisplayData displayData, ReadOnlySpan<byte> nativeWorld, int selectedBank, int channelIndex)
    {
        if (nativeWorld.Length != BankSize * 2 || (uint)selectedBank > 1 || (uint)channelIndex >= (BankSize - AnimationOffset) / ChannelSize)
        {
            return null;
        }
        ReadOnlySpan<byte> channel = nativeWorld.Slice(selectedBank * BankSize + AnimationOffset + channelIndex * ChannelSize, ChannelSize);
        uint resourceAddress = BinaryPrimitives.ReadUInt32LittleEndian(channel);
        if (resourceAddress == 0)
        {
            return 0;
        }
        return ReadActiveChannelReadiness(channel, displayData.Bank(resourceAddress));
    }

    internal static ReadOnlySpan<byte> ReadClips(PEReader pe, uint resourceAddress)
    {
        int resourceLength = resourceAddress switch
        {
            0x4167FC => 20,
            0x416810 => 1204,
            0x416CC4 => 1410,
            0x417248 => 218,
            0x417324 => 224,
            _ => 0
        };
        return resourceLength == 0 ? [] : NativeChocoboWorldPresentationReader.ReadSectionData(pe, (int)resourceAddress - ClassicImageBase, resourceLength).AsSpan();
    }

    public static bool IsUsableChannel(ReadOnlySpan<byte> channel, ReadOnlySpan<byte> clips) => ReadActiveChannelReadiness(channel, clips) is not null;

    /// <summary>Starts a clip in an enabled channel, preserving the resource and continuation fields unless the clip is missing.</summary>
    public static bool StartChannel(Span<byte> channel, ReadOnlySpan<byte> clips, int clip)
    {
        if (channel.Length != ChannelSize || BinaryPrimitives.ReadUInt32LittleEndian(channel) == 0 || (uint)clip > byte.MaxValue)
        {
            return false;
        }
        if (!TryReadClipHeader(clips, clip, out int offset, out int frameCount, out bool missing))
        {
            if (missing)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(channel, 0);
            }
            return missing;
        }
        if (frameCount == 0 || !TryReadFrame(clips, ref offset, out ChocoboWorldAnimationFrame first))
        {
            return false;
        }
        int end = offset;
        for (int index = 1; index < frameCount; index++)
        {
            if (!TryReadFrame(clips, ref end, out _))
            {
                return false;
            }
        }
        if (end / 2 > ushort.MaxValue)
        {
            return false;
        }
        WriteChannelFrame(channel, first, offset, frameCount);
        channel[CurrentClipOffset] = (byte)clip;
        return true;
    }

    /// <summary>Advances a valid channel by one tick, including transitions to clip zero. Disabled channels are unchanged.</summary>
    public static bool AdvanceChannel(Span<byte> channel, ReadOnlySpan<byte> clips)
    {
        if (channel.Length != ChannelSize)
        {
            return false;
        }
        if (BinaryPrimitives.ReadUInt32LittleEndian(channel) == 0)
        {
            return true;
        }
        if (ReadActiveChannelReadiness(channel, clips) is null)
        {
            return false;
        }
        if (channel[HoldOffset] > 0)
        {
            channel[HoldOffset]--;
            return true;
        }
        int framesRemaining = channel[FramesRemainingOffset];
        if (framesRemaining == 1)
        {
            return StartChannel(channel, clips, channel[NextClipOffset]);
        }
        int offset = 2 * BinaryPrimitives.ReadUInt16LittleEndian(channel[NextFrameWordOffset..]);
        if (!TryReadFrame(clips, ref offset, out ChocoboWorldAnimationFrame frame) || offset / 2 > ushort.MaxValue)
        {
            return false;
        }
        WriteChannelFrame(channel, frame, offset, framesRemaining - 1);
        return true;
    }

    private static void WriteChannelFrame(Span<byte> channel, ChocoboWorldAnimationFrame frame, int nextOffset, int framesRemaining)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(channel[FrameIdOffset..], (ushort)frame.FrameId);
        BinaryPrimitives.WriteUInt16LittleEndian(channel[NextFrameWordOffset..], (ushort)(nextOffset / 2));
        channel[FramesRemainingOffset] = (byte)framesRemaining;
        channel[HoldOffset] = (byte)(frame.DurationTicks - 1);
        channel[FrameOffsetX] = unchecked((byte)frame.OffsetX);
        channel[FrameOffsetY] = unchecked((byte)frame.OffsetY);
    }

    internal static int? ReadActiveChannelReadiness(ReadOnlySpan<byte> channel, ReadOnlySpan<byte> clips)
    {
        if (channel.Length != ChannelSize || !TryReadClipHeader(clips, channel[CurrentClipOffset], out int offset, out int frameCount, out _))
        {
            return null;
        }
        int framesRemaining = channel[FramesRemainingOffset];
        int framesPassed = frameCount - framesRemaining;
        if (framesRemaining == 0 || framesPassed < 0)
        {
            return null;
        }
        int remaining = channel[HoldOffset];
        for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            if (!TryReadFrame(clips, ref offset, out ChocoboWorldAnimationFrame frame))
            {
                return null;
            }
            if (frameIndex == framesPassed)
            {
                if (BinaryPrimitives.ReadUInt16LittleEndian(channel[FrameIdOffset..]) != frame.FrameId ||
                    BinaryPrimitives.ReadUInt16LittleEndian(channel[NextFrameWordOffset..]) != offset / 2 ||
                    channel[HoldOffset] >= frame.DurationTicks || (sbyte)channel[FrameOffsetX] != frame.OffsetX || (sbyte)channel[FrameOffsetY] != frame.OffsetY)
                {
                    return null;
                }
            }
            else if (frameIndex > framesPassed)
            {
                remaining += frame.DurationTicks;
            }
        }
        return remaining;
    }

    private static bool TryReadClipHeader(ReadOnlySpan<byte> clips, int clipId, out int offset, out int frameCount, out bool missing)
    {
        offset = 0;
        frameCount = 0;
        missing = false;
        if (clips.Length < 4)
        {
            return false;
        }
        int clipCount = BinaryPrimitives.ReadUInt16LittleEndian(clips);
        if (clipCount > clips.Length / 2 - 1)
        {
            return false;
        }
        if ((uint)clipId >= clipCount)
        {
            missing = true;
            return false;
        }
        offset = 2 * BinaryPrimitives.ReadUInt16LittleEndian(clips[(2 + clipId * 2)..]);
        missing = offset == 0;
        if (offset < 2 * (clipCount + 1) || offset > clips.Length - 2)
        {
            return false;
        }
        frameCount = clips[offset];
        offset += 2;
        return true;
    }

    private static bool TryReadFrame(ReadOnlySpan<byte> clips, ref int offset, out ChocoboWorldAnimationFrame frame)
    {
        frame = default;
        if (offset > clips.Length - 2)
        {
            return false;
        }
        ushort descriptor = BinaryPrimitives.ReadUInt16LittleEndian(clips[offset..]);
        int duration = ((descriptor >> 12) & 7) + 1;
        offset += 2;
        if ((descriptor & 0x8000) == 0)
        {
            frame = new(descriptor & 0x0FFF, duration, 0, 0);
            return true;
        }
        if (offset > clips.Length - 2)
        {
            return false;
        }
        int frameId = BinaryPrimitives.ReadUInt16LittleEndian(clips[offset..]);
        frame = new(frameId, duration, ExtendOffset(descriptor), ExtendOffset(descriptor >> 6));
        offset += 2;
        return true;
    }

    private static int ExtendOffset(int value) => ((value & 0x3F) ^ 0x20) - 0x20;
}
