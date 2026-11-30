using System.Buffers.Binary;
using Memoria.FF8.Audio;

namespace Memoria.FF8.App.Tests;

public sealed class ExternalMusicPcmTests
{
    [Fact]
    public void OffsetIsMeasuredInWholeInterleavedFrames()
    {
        PcmAudio pcm = new(new byte[44100 * 4 * 2], 44100, 2);
        Assert.Equal(44100 * 4, ExternalMusicPcm.OffsetBytes(pcm, 1));
        Assert.Equal(0, ExternalMusicPcm.OffsetBytes(pcm, 0));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void OffsetMustAddressAFrameInTheDecodedTrack(double seconds)
    {
        Assert.Throws<InvalidDataException>(() => ExternalMusicPcm.OffsetBytes(new PcmAudio(new byte[44100 * 4 * 2], 44100, 2), seconds));
    }

    [Fact]
    public void VorbisLoopTagsUseSourceSamplesAndAcceptThousandsSeparators()
    {
        byte[] ogg = Ogg(22050, "LOOPSTART=22,050", "LOOPEND=44,100");
        ExternalMusicLoop loop = ExternalMusicLoop.Read(ogg, new PcmAudio(new byte[44100 * 4 * 3], 44100, 2));
        Assert.Equal(44100 * 4, loop.StartByte);
        Assert.Equal(44100 * 4 * 2, loop.EndByte);
    }

    [Fact]
    public void UntaggedVorbisLoopsTheWholeTrack()
    {
        Assert.Equal(new ExternalMusicLoop(0, 400), ExternalMusicLoop.Read(Ogg(44100), new PcmAudio(new byte[400], 44100, 2)));
    }

    [Fact]
    public void LoopLengthIsRelativeToLoopStart()
    {
        Assert.Equal(new ExternalMusicLoop(40, 120), ExternalMusicLoop.Read(Ogg(44100, "LOOPSTART=10", "LOOPLENGTH=20"), new PcmAudio(new byte[400], 44100, 2)));
    }

    [Fact]
    public void OutOfRangeLoopTagsFailBeforeDeviceCreation()
    {
        Assert.Throws<InvalidDataException>(() => ExternalMusicLoop.Read(Ogg(44100, "LOOPSTART=100"), new PcmAudio(new byte[400], 44100, 2)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(20, true)]
    public void PreparedMusicRestoresFractionalCursorsForWholeTrackAndTaggedLoops(int loopStart, bool repeating)
    {
        using PcmAudioOutput output = new(new PcmMixer());
        PcmAudio pcm = new(new byte[400], 44100, 2);
        PreparedPcmMusic music = new(pcm, new(loopStart, 320), repeats: true);
        using PcmMusicPlayback playback = music.Start(output, 13.5, repeating, 0, 100, false);
        Assert.Equal(320, music.Pcm.Bytes.Length);
        Assert.Equal((13.5, repeating), playback.CaptureFramePosition(0));
    }

    [Fact]
    public void FiniteMusicResumedAtEndStaysSilentAndRetainsItsCursor()
    {
        PcmMixer mixer = new();
        using PcmAudioOutput output = new(mixer);
        PcmAudio pcm = new(Enumerable.Repeat((byte)0x11, 400).ToArray(), 44100, 2);
        PreparedPcmMusic music = new(pcm, new(20, 320), repeats: false);
        using PcmMusicPlayback playback = music.Start(output, 80, false, 0, 100, false);
        short[] samples = new short[2];
        mixer.Render(samples);
        Assert.Equal(new short[2], samples);
        Assert.Equal((80d, false), playback.CaptureFramePosition(0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UntaggedMusicFollowsTheSelectedSourcePolicy(bool expected)
    {
        PcmMusicRepeat repeat = expected ? PcmMusicRepeat.WholeTrackIfUntagged : PcmMusicRepeat.OnlyTagged;
        PcmAudio pcm = new(new byte[400], 44100, 2);
        Assert.Equal(expected, PreparedPcmMusic.FromVorbis(pcm, Ogg(44100), repeat).Repeats);
    }

    [Fact]
    public void TaggedMusicWrapsInsideOneMixerBufferAndTracksTheQueuedPhase()
    {
        PcmMixer mixer = new(4);
        using PcmAudioOutput output = new(mixer);
        byte[] bytes = new byte[10];
        for (int i = 0; i < 5; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)((i + 1) * 1000));
        }
        PcmAudio pcm = new(bytes, 2, 1);
        PreparedPcmMusic music = PreparedPcmMusic.FromVorbis(pcm, Ogg(2, "LoopStart=1", "LoopEnd=4"), PcmMusicRepeat.OnlyTagged);
        using PcmMusicPlayback playback = music.Start(output, 0, false, 0, 100, false);

        short[] samples = new short[24];
        mixer.Render(samples);
        Assert.Equal(new short[] { 1000, 1500, 2000, 2500, 3000, 3500, 4000, 3000, 2000, 2500, 3000, 3500 }, samples.Where((_, index) => index % 2 == 0).ToArray());
        Assert.Equal((3.5, false), playback.CaptureFramePosition(5));
        Assert.Equal((1d, true), playback.CaptureFramePosition(4));
        Assert.Equal((3d, true), playback.CaptureFramePosition(0));
    }

    internal static byte[] Ogg(int sourceRate, params string[] tags)
    {
        byte[] identity = new byte[30];
        "\x01vorbis"u8.CopyTo(identity);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(identity.AsSpan(12, 4), sourceRate);
        using MemoryStream comments = new();
        using (BinaryWriter writer = new(comments, System.Text.Encoding.UTF8, true))
        {
            writer.Write("\x03vorbis"u8);
            writer.Write(0);
            writer.Write(tags.Length);
            foreach (string tag in tags)
            {
                byte[] bytes = System.Text.Encoding.UTF8.GetBytes(tag);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
        }
        using MemoryStream result = new();
        foreach (byte[] packet in new[] { identity, comments.ToArray() })
        {
            byte[] header = new byte[28];
            "OggS"u8.CopyTo(header);
            header[26] = 1;
            header[27] = checked((byte)packet.Length);
            result.Write(header);
            result.Write(packet);
        }
        return result.ToArray();
    }
}
