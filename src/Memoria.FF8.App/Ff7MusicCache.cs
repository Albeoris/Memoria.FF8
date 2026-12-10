using System.Buffers.Binary;
using System.Security.Cryptography;
using Memoria.FF7.Resources;

namespace Memoria.FF8;

/// <summary>Used by the scene's single audio decode worker. Reopening verifies the currently selected file before reusing its PCM.</summary>
internal sealed class Ff7MusicCache(int byteLimit = 96 * 1024 * 1024)
{
    private readonly LinkedList<Entry> recent = [];
    private long retainedBytes;

    internal Task<(PreparedPcmMusic Music, string Fingerprint)> PrepareAsync(string tools, Ff7Installation installation, string name, PcmMusicRepeat repeat, CancellationToken token)
    {
        string path = Ff7MusicResources.ResolvePath(installation, name);
        if (!File.Exists(path))
        {
            throw new NotSupportedException("FFVII music playback requires the selected installation's original catalog track.");
        }
        if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase) && repeat == PcmMusicRepeat.None)
        {
            repeat = PcmMusicRepeat.OnlyTagged;
        }
        return ReadAsync(tools, path, repeat, token);
    }

    internal async Task<(PreparedPcmMusic Music, string Fingerprint)> ReadAsync(string tools, string path, PcmMusicRepeat repeat, CancellationToken token)
    {
        using FileStream source = new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192, FileOptions.Asynchronous | FileOptions.SequentialScan);
        LinkedListNode<Entry>? cached = recent.First;
        while (cached is not null && cached.Value.Path != path)
        {
            cached = cached.Next;
        }
        if (cached is not null)
        {
            if (source.Length == cached.Value.EncodedLength)
            {
                string fingerprint = Convert.ToHexString(await SHA256.HashDataAsync(source, token).ConfigureAwait(false));
                if (fingerprint == cached.Value.Fingerprint)
                {
                    recent.Remove(cached);
                    recent.AddFirst(cached);
                    return cached.Value.Select(repeat);
                }
                source.Position = 0;
            }
            Remove(cached);
        }

        byte[] encoded = GC.AllocateUninitializedArray<byte>(checked((int)source.Length));
        await source.ReadExactlyAsync(encoded, token).ConfigureAwait(false);
        string digest = Convert.ToHexString(SHA256.HashData(encoded));
        token.ThrowIfCancellationRequested();
        byte[] decoded = await PcmAudioDecoder.DecodeAsync(tools, "pipe:0", encoded, 44100, 2, token, outputCapacity: EstimatePcmLength(encoded)).ConfigureAwait(false);
        PreparedPcmMusic music = encoded.AsSpan().StartsWith("RIFF"u8)
            ? PreparedPcmMusic.FromWave(new(decoded, 44100, 2), encoded, PcmMusicRepeat.OnlyTagged)
            : PreparedPcmMusic.FromVorbis(new(decoded, 44100, 2), encoded, PcmMusicRepeat.OnlyTagged);
        token.ThrowIfCancellationRequested();
        Entry entry = new(path, encoded.Length, digest, music);
        int size = music.Pcm.Bytes.Length;
        if (size <= byteLimit)
        {
            while (retainedBytes + size > byteLimit)
            {
                Remove(recent.Last!);
            }
            recent.AddFirst(entry);
            retainedBytes += size;
        }
        return entry.Select(repeat);
    }

    private void Remove(LinkedListNode<Entry> node)
    {
        retainedBytes -= node.Value.Music.Pcm.Bytes.Length;
        recent.Remove(node);
    }

    // A single native-rate Vorbis stream records its PCM frame count in the final granule.
    // The value sizes the output buffer only. The decoder still determines the exact bytes returned.
    internal static int EstimatePcmLength(ReadOnlySpan<byte> ogg)
    {
        if (ogg.Length < 27 || !ogg.StartsWith("OggS"u8) || ogg[4] != 0)
        {
            return 0;
        }
        int firstPacket = 27 + ogg[26];
        if (firstPacket > ogg.Length - 16 || !ogg[firstPacket..].StartsWith("\x01vorbis"u8) || BinaryPrimitives.ReadInt32LittleEndian(ogg[(firstPacket + 12)..]) != 44100)
        {
            return 0;
        }
        int lastPage = ogg.LastIndexOf("OggS"u8);
        ReadOnlySpan<byte> end = ogg[lastPage..];
        if (end.Length < 27 || end[4] != 0 || (end[5] & 4) == 0 || !end.Slice(14, 4).SequenceEqual(ogg.Slice(14, 4)) || end.Length < 27 + end[26])
        {
            return 0;
        }
        int pageLength = 27 + end[26];
        foreach (byte size in end.Slice(27, end[26]))
        {
            pageLength += size;
        }
        long frames = BinaryPrimitives.ReadInt64LittleEndian(end[6..]);
        return pageLength == end.Length && frames is > 0 and <= 24 * 1024 * 1024 ? (int)frames * 4 : 0;
    }

    private sealed record Entry(string Path, int EncodedLength, string Fingerprint, PreparedPcmMusic Music)
    {
        internal (PreparedPcmMusic Music, string Fingerprint) Select(PcmMusicRepeat repeat)
        {
            bool repeats = repeat == PcmMusicRepeat.WholeTrackIfUntagged || repeat == PcmMusicRepeat.OnlyTagged && Music.Repeats;
            return (repeats == Music.Repeats ? Music : new(Music.Pcm, Music.Loop, repeats), Fingerprint);
        }
    }
}
