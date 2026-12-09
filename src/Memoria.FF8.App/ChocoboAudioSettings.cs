using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

[JsonConverter(typeof(JsonStringEnumConverter<ChocoboAudioPreset>))]
internal enum ChocoboAudioPreset
{
    Automatic,
    Classic,
    Memoria,
    Custom
}

internal enum ChocoboAudioCue
{
    Travel,
    Battle,
    Victory,
    SceneJingle,
    MogArrival,
    MogScene
}

internal sealed record ChocoboAudioSettings
{
    public ChocoboAudioPreset Preset { get; init; }
    public ImmutableDictionary<ChocoboAudioCue, int> Tracks { get; init; } = ImmutableDictionary<ChocoboAudioCue, int>.Empty;

    internal int? Track(ChocoboAudioCue cue) => Preset == ChocoboAudioPreset.Custom && Tracks is not null && Tracks.TryGetValue(cue, out int track) ? track : null;

    internal ChocoboAudioSettings WithTrack(ChocoboAudioCue cue, int? track)
    {
        var tracks = Tracks ?? ImmutableDictionary<ChocoboAudioCue, int>.Empty;
        return this with { Tracks = track is int id ? tracks.SetItem(cue, id) : tracks.Remove(cue) };
    }

    internal ChocoboAudioPreset EffectivePreset(bool classicAvailable)
    {
        return Preset switch
        {
            ChocoboAudioPreset.Custom => ChocoboAudioPreset.Custom,
            ChocoboAudioPreset.Memoria => ChocoboAudioPreset.Memoria,
            _ => classicAvailable ? ChocoboAudioPreset.Classic : ChocoboAudioPreset.Memoria
        };
    }

    internal bool PreferOriginal(bool classicAvailable) => Preset switch
    {
        ChocoboAudioPreset.Classic => true,
        ChocoboAudioPreset.Memoria => false,
        _ => classicAvailable
    };

    internal static ChocoboAudioCue Music(ChocoboWorldMusic track) => track switch
    {
        ChocoboWorldMusic.Travel => ChocoboAudioCue.Travel,
        ChocoboWorldMusic.Battle => ChocoboAudioCue.Battle,
        ChocoboWorldMusic.Victory => ChocoboAudioCue.Victory,
        _ => throw new ArgumentOutOfRangeException(nameof(track))
    };

    internal static ChocoboAudioCue? Jingle(int wave) => wave switch
    {
        ChocoboJourneyAudio.SceneJingleWave => ChocoboAudioCue.SceneJingle,
        ChocoboJourneyAudio.MogArrivalWave => ChocoboAudioCue.MogArrival,
        ChocoboJourneyAudio.MogSceneWave => ChocoboAudioCue.MogScene,
        _ => null
    };
}
