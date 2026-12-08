using Memoria.FF8.Assets;
using Memoria.FF8.Events;
using Memoria.FF8.GameUi;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed class ChocoboJourneyInstalledAudio(ResourceService resources, Func<string, ResourceContent?> findMusic)
{
    private const int VictoryTrack = 1;
    private const int BattleTrack = 5;
    private const int ChocoboTrack = 64;
    private NativeMusicCatalog? catalog;
    private NativeMusicCatalog Catalog => catalog ??= new(resources);

    internal ResourceContent? FindMusic(ChocoboWorldMusic track) => track switch
    {
        ChocoboWorldMusic.Travel => findMusic("music/dmusic/chocoworld.sgt") ?? FindCatalogTrack(ChocoboTrack),
        ChocoboWorldMusic.Battle => FindCatalogTrack(BattleTrack),
        ChocoboWorldMusic.Victory => FindCatalogTrack(VictoryTrack),
        _ => throw new ArgumentOutOfRangeException(nameof(track))
    };

    private ResourceContent? FindCatalogTrack(int track) => findMusic("music/dmusic/" + Path.GetFileName(Catalog.MusicFileResolved(track)));

    internal IReadOnlyList<PcmAudio> ReadEffect(int id)
    {
        if (id == ChocoboJourneyAudio.BattleStartWave)
        {
            ReadOnlySpan<uint> soundIds = NativeBattleMusicEntry.EncounterSoundIds(special: false);
            PcmAudio[] samples = new PcmAudio[soundIds.Length];
            for (int index = 0; index < samples.Length; index++)
            {
                samples[index] = ReadSound(soundIds[index]);
            }
            return samples;
        }
        MenuSound? cue = id switch
        {
            ChocoboJourneyAudio.SceneJingleWave => MenuSound.GuardianForceAbilityLearned,
            ChocoboJourneyAudio.LevelUpWave => MenuSound.LevelUp,
            ChocoboJourneyAudio.RecoveryWave => MenuSound.Recovery,
            ChocoboJourneyAudio.MogArrivalWave => MenuSound.Junction,
            ChocoboJourneyAudio.MogSceneWave => MenuSound.Confirm,
            ChocoboJourneyAudio.FindWave => MenuSound.SaveLoadComplete,
            _ => null
        };
        // The original inn REST operation heals without issuing a sound request.
        return cue is { } menu ? [ReadSound(Catalog.MenuSound((int)menu))] : [];
    }

    private PcmAudio ReadSound(uint effect) => PcmAudioDecoder.ReadSample(resources, EventEngine.MapGlobalSoundSample(effect));

    internal static async Task<PreparedPcmMusic> DecodeMusic(string toolsDirectory, ChocoboWorldMusic track, ResourceContent content, CancellationToken token)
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
        PcmAudio sound = new(pcm, rate, channels);
        return track == ChocoboWorldMusic.Victory
            ? new(sound, new(0, pcm.Length), repeats: false)
            : PreparedPcmMusic.FromVorbis(sound, encoded, PcmMusicRepeat.WholeTrackIfUntagged);
    }
}
