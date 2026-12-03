using System.Buffers.Binary;
using System.Reflection.PortableExecutable;

namespace Memoria.FF8.Assets;

/// <summary>Checks an imported PC bank's recorded animation channels against a selected Classic executable.</summary>
public static class NativeChocoboWorldAnimationState
{
    private const int BankSize = 256;
    private const int AnimationOffset = 128;
    private const int ChannelSize = 16;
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
            if (!IsValidActiveChannel(channel, ReadClips(pe, resourceAddress)))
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
        ReadOnlySpan<byte> channel = nativeWorld.Slice(selectedBank * BankSize + AnimationOffset + channelIndex * ChannelSize, ChannelSize);
        uint resourceAddress = BinaryPrimitives.ReadUInt32LittleEndian(channel);
        if (resourceAddress == 0)
        {
            return 0;
        }
        using PEReader pe = new(new MemoryStream(executable, writable: false));
        return ReadActiveChannelReadiness(channel, ReadClips(pe, resourceAddress));
    }

    private static ReadOnlySpan<byte> ReadClips(PEReader pe, uint resourceAddress)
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

    internal static bool IsValidActiveChannel(ReadOnlySpan<byte> channel, ReadOnlySpan<byte> clips) => ReadActiveChannelReadiness(channel, clips) is not null;

    internal static int? ReadActiveChannelReadiness(ReadOnlySpan<byte> channel, ReadOnlySpan<byte> clips)
    {
        if (channel.Length != ChannelSize || clips.Length < 4)
        {
            return null;
        }
        int clip = channel[11];
        int clipCount = BinaryPrimitives.ReadUInt16LittleEndian(clips);
        if (clip >= clipCount || clipCount > clips.Length / 2 - 1)
        {
            return null;
        }
        int offset = 2 * BinaryPrimitives.ReadUInt16LittleEndian(clips[(2 + clip * 2)..]);
        if (offset < 2 * (clipCount + 1) || offset > clips.Length - 2)
        {
            return null;
        }
        int framesRemaining = channel[9];
        int frameCount = clips[offset];
        int framesPassed = frameCount - framesRemaining;
        if (framesRemaining == 0 || framesPassed < 0)
        {
            return null;
        }
        int remaining = channel[10];
        offset += 2;
        for (int frameIndex = 0; frameIndex < frameCount; frameIndex++)
        {
            if (offset > clips.Length - 2)
            {
                return null;
            }
            ushort frame = BinaryPrimitives.ReadUInt16LittleEndian(clips[offset..]);
            int frameId = frame & 0x0FFF;
            int hold = (frame >> 12) & 7;
            byte x = 0;
            byte y = 0;
            offset += 2;
            if ((frame & 0x8000) != 0)
            {
                if (offset > clips.Length - 2)
                {
                    return null;
                }
                x = ExtendOffset(frame);
                y = ExtendOffset(frame >> 6);
                frameId = BinaryPrimitives.ReadUInt16LittleEndian(clips[offset..]);
                offset += 2;
            }
            if (frameIndex == framesPassed)
            {
                if (BinaryPrimitives.ReadUInt16LittleEndian(channel[4..]) != frameId ||
                    BinaryPrimitives.ReadUInt16LittleEndian(channel[6..]) != offset / 2 ||
                    channel[10] > hold || channel[12] != x || channel[13] != y)
                {
                    return null;
                }
            }
            else if (frameIndex > framesPassed)
            {
                remaining += 1 + hold;
            }
        }
        return remaining;
    }

    private static byte ExtendOffset(int value) => (byte)(((value & 0x3F) ^ 0x20) - 0x20);
}
