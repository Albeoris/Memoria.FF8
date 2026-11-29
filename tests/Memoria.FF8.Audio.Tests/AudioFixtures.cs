using System.Text;
using Memoria.FF8.Audio;

namespace Memoria.FF8.Tests;

internal static class AudioFixtures
{
    public static DlsBank Bank(int velocityLow = 1, int velocityHigh = 127, bool duplicateLocale = false, bool drum = false, int regionCount = 1)
    {
        return new DlsBank(BankBytes(velocityLow, velocityHigh, duplicateLocale, drum, regionCount));
    }

    public static byte[] BankBytes(int velocityLow = 1, int velocityHigh = 127, bool duplicateLocale = false, bool drum = false, int regionCount = 1)
    {
        byte[] format = Data(w =>
        {
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write(44100);
            w.Write(88200);
            w.Write((ushort)2);
            w.Write((ushort)16);
        });
        byte[] samples = Data(w =>
        {
            for (int i = 0; i < 32; i++)
            {
                w.Write((short)8000);
            }
        });
        byte[] settings = Data(w =>
        {
            w.Write(20);
            w.Write((ushort)60);
            w.Write((short)0);
            w.Write(0);
            w.Write(0);
            w.Write(1);
            w.Write(16);
            w.Write(0);
            w.Write(0);
            w.Write(32);
        });
        byte[] wave = Form("LIST", "wave", Chunk("fmt ", format), Chunk("wsmp", settings), Chunk("data", samples));
        byte[] region = Form("LIST", "rgn ", Chunk("rgnh", Data(w =>
        {
            w.Write((ushort)0);
            w.Write((ushort)127);
            w.Write((ushort)velocityLow);
            w.Write((ushort)velocityHigh);
            w.Write((ushort)0);
            w.Write((ushort)0);
        })), Chunk("wlnk", new byte[12]));
        byte[] art = Data(w =>
        {
            w.Write(8);
            w.Write(1);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0x209);
            w.Write((ushort)0);
            w.Write(-12000 * 65536);
        });
        byte[] instrument = Form("LIST", "ins ", Chunk("insh", Data(w =>
        {
            w.Write(regionCount);
            w.Write(drum ? 0x80000000u : 0);
            w.Write(0);
        })), Form("LIST", "lrgn", Enumerable.Repeat(region, regionCount).ToArray()), Form("LIST", "lart", Chunk("art1", art)));
        byte[] duplicateRegion = Form("LIST", "rgn ", Chunk("rgnh", Data(w =>
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write((ushort)127);
            w.Write((ushort)0);
            w.Write((ushort)0);
        })), Chunk("wlnk", new byte[12]));
        byte[] duplicateInstrument = Form("LIST", "ins ", Chunk("insh", Data(w =>
        {
            w.Write(1);
            w.Write(0);
            w.Write(0);
        })), Form("LIST", "lrgn", duplicateRegion));
        byte[] instruments = duplicateLocale ? Form("LIST", "lins", instrument, duplicateInstrument) : Form("LIST", "lins", instrument);
        return Form("RIFF", "DLS ", Chunk("colh", Data(w => w.Write(duplicateLocale ? 2 : 1))), instruments, Chunk("ptbl", Data(w =>
        {
            w.Write(8);
            w.Write(1);
            w.Write(0);
        })), Form("LIST", "wvpl", wave));

    }

    public static MusicSegment Segment(uint repeats = 0, int loopStart = 0, int loopEnd = 768, int length = 768, int duration = 768, int channel = 0, (int Tick, byte Beats, byte Unit)[]? timeSignatures = null)
    {
        return new MusicSegment(SegmentBytes(repeats, loopStart, loopEnd, length, duration, channel, timeSignatures));
    }

    public static byte[] SegmentBytes(uint repeats = 0, int loopStart = 0, int loopEnd = 768, int length = 768, int duration = 768, int channel = 0, (int Tick, byte Beats, byte Unit)[]? timeSignatures = null, byte? controller = null)
    {
        byte[] header = Data(w =>
        {
            w.Write(repeats);
            w.Write(length);
            w.Write(0);
            w.Write(loopStart);
            w.Write(loopEnd);
            w.Write(0);
        });
        byte[] tempo = Data(w =>
        {
            w.Write(16);
            w.Write(0);
            w.Write(0);
            w.Write(120d);
        });
        byte[] events = Data(w =>
        {
            w.Write(20);
            w.Write(0);
            w.Write(duration);
            w.Write(channel);
            w.Write((short)0);
            w.Write((byte)0x90);
            w.Write((byte)60);
            w.Write((byte)127);
            w.Write(new byte[3]);
        });
        byte[] sequence = Chunk("evtl", events);
        if (controller is byte index)
        {
            byte[] curve = Data(w =>
            {
                w.Write(28);
                byte[] item = new byte[28];
                item[24] = 4;
                item[25] = 1;
                item[26] = index;
                w.Write(item);
            });
            sequence = [.. sequence, .. Chunk("curl", curve)];
        }
        List<byte[]> tracks = [Track("tetr", Chunk("tetr", tempo)), Track("seqt", Chunk("seqt", sequence))];
        if (timeSignatures is not null)
        {
            byte[] signatures = Data(w =>
            {
                w.Write(8);
                foreach (var signature in timeSignatures)
                {
                    w.Write(signature.Tick);
                    w.Write(signature.Beats);
                    w.Write(signature.Unit);
                    w.Write((ushort)0);
                }
            });
            tracks.Add(Track("tims", Chunk("tims", signatures)));
        }
        return Form("RIFF", "DMSG", Chunk("segh", header), Form("LIST", "trkl", tracks.ToArray()));

    }

    public static MusicSegment SystemSegment(byte[] message)
    {
        byte[] header = Data(w =>
        {
            w.Write(0);
            w.Write(768);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(0);
        });
        byte[] system = Data(w =>
        {
            w.Write(0);
            w.Write(0);
            w.Write(message.Length);
            w.Write(message);
        });
        return new MusicSegment(Form("RIFF", "DMSG", Chunk("segh", header), Form("LIST", "trkl", Track("syex", Chunk("syex", system)))));
    }

    private static byte[] Track(string identifier, byte[] payload)
    {
        int suffix = identifier switch
        {
            "tetr" => 0x85,
            "seqt" => 0x86,
            "syex" => 0x87,
            "tims" => 0x88,
            _ => throw new ArgumentException(nameof(identifier))
        };
        byte[] header = Data(w =>
        {
            w.Write(new Guid($"d2ac28{suffix:x2}-b39b-11d1-8704-00600893b1bd").ToByteArray());
            w.Write(0);
            w.Write(1);
            w.Write(Encoding.ASCII.GetBytes(identifier));
            w.Write(0);
        });
        return Form("RIFF", "DMTK", Chunk("trkh", header), payload);
    }

    public static byte[] Form(string id, string type, params byte[][] children)
    {
        return Chunk(id, Encoding.ASCII.GetBytes(type).Concat(children.SelectMany(c => c)).ToArray());

    }

    public static byte[] Chunk(string id, byte[] bytes)
    {
        return Data(w =>
        {
            w.Write(Encoding.ASCII.GetBytes(id));
            w.Write(bytes.Length);
            w.Write(bytes);
            if ((bytes.Length & 1) != 0)
            {
                w.Write((byte)0);
            }
        });

    }

    private static byte[] Data(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        write(writer);
        return stream.ToArray();

    }
}
