using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyInstalledAudio(ResourceService resources, Func<string, ResourceContent?> findMusic)
{
    private NativeMusicCatalog? catalog;

    internal ResourceContent? FindMusic(ChocoboWorldMusic track) => track switch
    {
        ChocoboWorldMusic.Travel => findMusic("music/dmusic/ogg/chocoworld.ogg") ?? findMusic("music/dmusic/ogg/064s-choco.ogg"),
        ChocoboWorldMusic.Battle => findMusic("music/dmusic/ogg/005s-battle.ogg"),
        _ => throw new ArgumentOutOfRangeException(nameof(track))
    };

    internal PcmAudio? ReadEffect(int id)
    {
        MenuSound? cue = id switch
        {
            ChocoboJourneyAudio.BattleStartWave => MenuSound.BattleCommandCursor,
            ChocoboJourneyAudio.WinWave or ChocoboJourneyAudio.SceneJingleWave => MenuSound.GuardianForceAbilityLearned,
            ChocoboJourneyAudio.LevelUpWave => MenuSound.LevelUp,
            ChocoboJourneyAudio.RecoveryWave => MenuSound.Recovery,
            ChocoboJourneyAudio.RestWave => MenuSound.StatusRecovery,
            ChocoboJourneyAudio.MogArrivalWave => MenuSound.Junction,
            ChocoboJourneyAudio.MogSceneWave => MenuSound.Confirm,
            ChocoboJourneyAudio.FindWave => MenuSound.SaveLoadComplete,
            _ => null
        };
        if (cue is not { } menu)
        {
            return null;
        }
        catalog ??= new NativeMusicCatalog(resources);
        int sample = EventEngine.MapGlobalSoundSample(catalog.MenuSound((int)menu));
        return PcmAudioDecoder.ReadSample(resources, sample);
    }

    internal static async Task<PreparedPcmMusic> DecodeMusic(string toolsDirectory, ResourceContent content, CancellationToken token)
    {
        using Stream source = content.OpenRead();
        if (source.Length is <= 0 or > ChocoboWorldPresentationResource.MaximumMusicBytes)
        {
            throw new InvalidDataException($"Unsupported Chocobo World music size for {content.Provenance}.");
        }
        byte[] encoded = new byte[(int)source.Length];
        await source.ReadExactlyAsync(encoded, token).ConfigureAwait(false);
        const int rate = 44100;
        const int channels = 2;
        byte[] pcm = await PcmAudioDecoder.DecodeAsync(toolsDirectory, "pipe:0", encoded, rate, channels, token).ConfigureAwait(false);
        return PreparedPcmMusic.FromVorbis(new(pcm, rate, channels), encoded, PcmMusicRepeat.WholeTrackIfUntagged);
    }
}
