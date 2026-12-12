using Memoria.FF8.Audio;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class FieldAudioPresentation
{
    private AudioDecodeQueue? decodeQueue;
    private readonly HashSet<int> pendingDialogueDecodes = [];
    private bool audioDisposed;
    internal Func<string, byte[]?, CancellationToken, Task<PcmAudio>>? DecodeOverride { get; init; }
    internal Func<PcmAudioOutput>? OutputFactory { get; init; }
    internal bool OwnsSoundOutput { get; init; } = true;
    private AudioDecodeQueue Decoder => decodeQueue ??= !audioDisposed ? new AudioDecodeQueue(ReportOutputFailure) : throw new ObjectDisposedException(nameof(FieldAudioPresentation));

    private async Task<PcmAudio> DecodeAsync(string path, byte[]? input, CancellationToken token)
    {
        if (DecodeOverride is { } decode)
        {
            return await decode(path, input, token).ConfigureAwait(false);
        }
        byte[] pcm = await PcmAudioDecoder.DecodeAsync(toolsDirectory, path, input, 44100, 2, token).ConfigureAwait(false);
        return new PcmAudio(pcm, 44100, 2);
    }

    private void CancelMusicDecode(MusicKind kind)
    {
        if (kind == MusicKind.Midi)
        {
            segmentDecodeQueue?.Cancel(kind);
        }
        if (kind != MusicKind.None)
        {
            decodeQueue?.Cancel(kind);
        }
    }

    internal void QueueStreamMusic(string path, int slot, int track, int volume, bool repeatUntagged, ResourceContent? mounted = null)
    {
        MusicKind kind = NativeMusicRouting.Mode46B530(track) == NativeMusicPlaybackMode.Midi ? MusicKind.Midi : MusicKind.Stream;
        BeginMusicSelection(kind, slot, track, volume);
        try
        {
            Decoder.Queue(kind, async token =>
            {
                if (Path.GetExtension(path).Equals(".ogg", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] encoded;
                    if (mounted is null)
                    {
                        encoded = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                    }
                    else
                    {
                        using Stream content = mounted.OpenRead();
                        encoded = new byte[checked((int)content.Length)];
                        await content.ReadExactlyAsync(encoded, token).ConfigureAwait(false);
                    }
                    PcmAudio decoded = await DecodeAsync("pipe:0", encoded, token).ConfigureAwait(false);
                    return PreparedPcmMusic.FromVorbis(decoded, encoded, repeatUntagged ? PcmMusicRepeat.WholeTrackIfUntagged : PcmMusicRepeat.OnlyTagged);
                }
                PcmAudio pcm = await DecodeAsync(path, null, token).ConfigureAwait(false);
                return new PreparedPcmMusic(pcm, new(0, pcm.Bytes.Length), repeats: true);
            }, prepared =>
            {
                int selectedVolume = Math.Clamp((int)(kind == MusicKind.Midi ? midiVolume : streamVolume), 0, 127);
                int gain = ExternalGain(kind, selectedVolume, 100);
                externalMusic[(int)kind]?.Dispose();
                externalMusic[(int)kind] = StartPcmMusic(prepared, slot, track, gain, 100);
                Console.WriteLine($"field-music=Playing track={track} slot={slot} file={Path.GetFileName(path)} loop={prepared.Loop.StartByte}:{prepared.Loop.EndByte} repeats={prepared.Repeats}");
            }, exception => MusicDecodeFailed(slot, exception));
        }
        catch
        {
            musicKinds[slot] = MusicKind.None;
            musicIds[slot] = -1;
            throw;
        }
    }

    private void BeginMusicSelection(MusicKind kind, int slot, int track, int volume)
    {
        ResetMusicBackend(kind, slot);
        musicKinds[slot] = kind;
        musicIds[slot] = track;
        if (kind == MusicKind.Midi)
        {
            midiVolume = volume;
            midiRamp = null;
        }
        else
        {
            streamVolume = volume;
            streamRamp = null;
        }
        nativeMidiPaused = false;
    }

    private void MusicDecodeFailed(int slot, Exception exception)
    {
        musicBackendOwners.Remove(musicKinds[slot]);
        if (musicKinds[slot] == MusicKind.Midi)
        {
            midiRamp = null;
            if (segmentMusicSlot == slot)
            {
                StopSegmentMusic();
            }
        }
        musicKinds[slot] = MusicKind.None;
        musicIds[slot] = -1;
        ReportOutputFailure(exception);
    }

    private readonly record struct DialogueDecodeOwner(int Channel);
}
