using System.Buffers.Binary;
using System.Collections.Immutable;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

/// <summary>Retimes the keyframe durations in an installed effect camera without changing its control program.</summary>
public static class NativeBattleCameraDurationScale
{
    public static NativeBattleEffectHeapAllocation Apply(NativeBattleEffectHeapAllocation source, int multiplier)
    {
        if (multiplier is < 1 or > 4 || source.Data.IsDefault || source.Data.Length < 8)
        {
            throw new InvalidDataException("A camera duration multiplier requires a complete effect camera and a factor from one to four.");
        }
        int table = BinaryPrimitives.ReadUInt16LittleEndian(source.Data.AsSpan()[4..]);
        if (table < 8 || table > source.Data.Length - 2)
        {
            throw new InvalidDataException("The selected effect has no complete camera track directory.");
        }
        NativeBattleCameraBank bank = new([.. source.Data.AsSpan()[table..]]);
        if (BinaryPrimitives.ReadUInt16LittleEndian(bank.Data.AsSpan()) is 0 or > 16)
        {
            throw new InvalidDataException("The selected camera must have one to sixteen track groups.");
        }

        HashSet<int> tracks = [];
        HashSet<int> written = [];
        byte[] scaled = source.Data.ToArray();
        for (int group = 0; group < 16; group++)
        {
            for (int channel = 0; channel < 8; channel++)
            {
                if (bank.TrackOffset((byte)((group << 4) + channel)) is int track && tracks.Add(track))
                {
                    ReadTrack(table + track);
                }
            }
        }
        return source with { Data = [.. scaled] };

        void ReadTrack(int offset)
        {
            while (true)
            {
                ushort flags = unchecked((ushort)Read(offset));
                offset += sizeof(ushort);
                if (flags == ushort.MaxValue)
                {
                    return;
                }
                // The native layout follows the flags with zero, one or two focal and roll operands.
                offset += 2 * (Math.Max(0, ((flags >> 6) & 3) - 1) + Math.Max(0, ((flags >> 8) & 3) - 1));
                int total = 0;
                int count = 0;
                for (short frames = Read(offset); frames >= 0; frames = Read(offset))
                {
                    total = checked(total + frames * multiplier);
                    if (++count > 32 || total > short.MaxValue / 16 || offset > source.Data.Length - 18)
                    {
                        throw new InvalidDataException("Retimed camera keyframes exceed the native track extent or duration.");
                    }
                    if (written.Add(offset))
                    {
                        BinaryPrimitives.WriteInt16LittleEndian(scaled.AsSpan(offset), checked((short)(frames * multiplier)));
                    }
                    offset += 18;
                }
                offset += sizeof(short);
            }
        }

        short Read(int offset)
        {
            if (offset < table || offset > source.Data.Length - sizeof(short))
            {
                throw new InvalidDataException("A camera keyframe leaves its bounded track resource.");
            }
            return BinaryPrimitives.ReadInt16LittleEndian(source.Data.AsSpan()[offset..]);
        }
    }
}
