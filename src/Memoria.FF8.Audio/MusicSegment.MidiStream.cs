using System.Buffers.Binary;

namespace Memoria.FF8.Audio;

public sealed partial class MusicSegment
{
    private MusicSegment(int ticksPerQuarter, int length, List<SegmentEvent> events, List<SegmentTempo> tempos)
    {
        this.ticksPerQuarter = ticksPerQuarter;
        Length = length;
        LoopEnd = length;
        Repeats = uint.MaxValue;
        Events = events.AsReadOnly();
        (tempoChanges, tempoStarts) = BuildTempoTimeline(tempos);
        Tempos = Array.AsReadOnly(tempoChanges);
        TimeSignatures = [new SegmentTimeSignature(0, 4, 4)];
    }

    /// <summary>Reads a repeating packed WinMM stream containing channel messages and tempo events.</summary>
    public static MusicSegment ReadMidiStream(ReadOnlySpan<byte> data, int ticksPerQuarter)
    {
        const int eventBytes = 12;
        if (ticksPerQuarter is <= 0 or > 0x7fff || data.Length % eventBytes != 0)
        {
            throw new InvalidDataException("Invalid MIDI stream division or event alignment.");
        }
        int tick = 0;
        List<SegmentEvent> events = [];
        List<SegmentTempo> tempos = [];
        Dictionary<(int Channel, int Key), int> activeNotes = [];
        for (int offset = 0; offset < data.Length; offset += eventBytes)
        {
            ReadOnlySpan<byte> entry = data.Slice(offset, eventBytes);
            tick = checked(tick + (int)BinaryPrimitives.ReadUInt32LittleEndian(entry));
            if (BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]) != 0)
            {
                throw new NotSupportedException("MIDI stream events must use stream ID zero.");
            }
            uint message = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]);
            int kind = (int)(message >> 24) & ~0x40;
            if (kind == 1)
            {
                uint microseconds = message & 0x00ff_ffff;
                if (microseconds == 0)
                {
                    throw new InvalidDataException("MIDI stream tempo must be positive.");
                }
                tempos.Add(new SegmentTempo(tick, 60_000_000d / microseconds));
            }
            else if (kind == 0)
            {
                ReadMidiChannelEvent(events, activeNotes, tick, (int)message & 0x00ff_ffff);
            }
            else if (kind != 2)
            {
                throw new NotSupportedException($"Unsupported MIDI stream event type {kind}.");
            }
        }
        if (tick <= 0 || activeNotes.Count != 0)
        {
            throw new InvalidDataException("MIDI stream requires a positive duration and matched note releases.");
        }
        return new MusicSegment(ticksPerQuarter, tick, events, tempos);
    }

    private static void ReadMidiChannelEvent(List<SegmentEvent> events, Dictionary<(int Channel, int Key), int> activeNotes, int tick, int message)
    {
        int status = message & 0xf0;
        int channel = message & 0xf;
        int data1 = (message >> 8) & 0xff;
        int data2 = message >> 16;
        if (data1 > 127 || data2 > 127)
        {
            throw new InvalidDataException("MIDI stream channel data must use seven bits.");
        }
        switch (status)
        {
            case 0x80:
            case 0x90 when data2 == 0:
                if (!activeNotes.Remove((channel, data1), out int index))
                {
                    throw new InvalidDataException("MIDI stream release has no matching note.");
                }
                SegmentEvent attack = events[index];
                events[index] = attack with { Duration = tick - attack.Tick };
                break;
            case 0x90:
                if (!activeNotes.TryAdd((channel, data1), events.Count))
                {
                    throw new NotSupportedException("Overlapping notes with the same MIDI channel and key are unsupported.");
                }
                events.Add(new SegmentEvent(tick, channel, status, data1, data2));
                break;
            case 0xb0 when data1 is 7 or 10 || data1 == 0 && data2 == 0:
                events.Add(new SegmentEvent(tick, channel, status, data1, data2));
                break;
            case 0xc0:
                uint patch = (uint)data1 | (channel == 9 ? 0x8000_0000u : 0);
                events.Add(new SegmentEvent(tick, channel, status, 0, 0, Patch: patch, Flags: 3));
                break;
            case 0xe0:
                events.Add(new SegmentEvent(tick, channel, status, 0, data1 | data2 << 7));
                break;
            default:
                throw new NotSupportedException($"Unsupported MIDI channel message {status:X2}.");
        }
    }
}
