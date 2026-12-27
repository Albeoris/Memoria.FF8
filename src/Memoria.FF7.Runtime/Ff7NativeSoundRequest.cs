using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

public sealed record Ff7NativeSoundRequest(int Channel, int Sound, int Pan = 64, bool StopStream = false);

public sealed partial class Ff7FieldHost
{
    public Action<Ff7NativeSoundRequest>? NativeSoundRequested { get; set; }

    public void InitializeNativeMenuAudio()
    {
        SetSoundVolume(5, 0, 127);
    }

    public void SubmitNativeSound(Ff7NativeSoundRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Channel is < 1 or > 5 || request.Sound is < 0 or > 750 || request.Pan is < 0 or > 127)
        {
            throw new InvalidDataException("The native module sound request is invalid.");
        }
        if (request.Sound != 0)
        {
            _ = nativeSoundDescription?.Invoke(request.Sound);
        }
        ApplyNativeSoundStartState(request.Channel, request.Sound, (byte)request.Pan, request.StopStream);
        NativeSoundRequested?.Invoke(request);
        AcknowledgeNativeSoundRestart(request.Channel);
    }

    public void ApplyBattleSoundGain(Ff7BattleSoundReceipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.Channel is < 1 or > 5 || receipt.ChannelGain is not byte gain || gain > 127 || receipt.Sound != 0 || receipt.RawPan || receipt.Pan != 64)
        {
            throw new InvalidDataException("The native battle sound gain request is invalid.");
        }
        SetSoundVolume(receipt.Channel, receipt.ChannelGainDuration, gain);
    }

    public int PrepareBattleSoundPlayback(Ff7BattleSoundReceipt receipt, bool streamed)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!receipt.IsValidRequest() || receipt.Sound > 750 || receipt.PlayCached || receipt.ChannelGain.HasValue || receipt.ReleaseQueueBank.HasValue || streamed && receipt.Sound == 0)
        {
            throw new InvalidDataException("The native battle sound request is invalid.");
        }

        ApplyNativeSoundStartState(receipt.Channel, receipt.Sound, receipt.Pan, receipt.StopStream, !streamed && receipt.Routing == Ff7BattleSoundRouting.PreloadedChannel);
        if (!streamed)
        {
            AcknowledgeNativeSoundRestart(receipt.Channel);
        }
        return ResolveNativeSoundPlaybackPan(receipt.Channel, receipt.Pan, streamed);
    }

    public int ResolveNativeSoundPlaybackPan(Ff7NativeSoundRequest request, bool streamed)
    {
        return ResolveNativeSoundPlaybackPan(request.Channel, request.Pan, streamed);
    }

    private int ResolveNativeSoundPlaybackPan(int channel, int pan, bool streamed)
    {
        if (channel is < 1 or > 5 || pan is < 0 or > 255)
        {
            throw new InvalidDataException("The native module sound pan request is invalid.");
        }
        if (streamed && pan > 127)
        {
            throw new NotSupportedException("FFVII streamed sound panning exceeds the admitted native table.");
        }
        return streamed ? pan : Process.SoundChannelBufferPans[channel - 1]?.Pan ?? Process.SoundChannelPans[channel - 1];
    }
}
