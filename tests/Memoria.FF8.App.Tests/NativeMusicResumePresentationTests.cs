using Memoria.FF8.Runtime;
using System.Text.Json;

namespace Memoria.FF8.App.Tests;

[Trait("Category", "GameplayRegression")]
public sealed class NativeMusicResumePresentationTests
{
    [Fact]
    public void Concert_resume_uses_retained_instruments_and_gain_without_an_ordinary_track_fallback()
    {
        NativeMusicPlaybackState playback = NativeMusicPlaybackState.FromColdProcess().SetGain46BB40(0, 63).Concert46B990(4080);
        List<string> calls = [];
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (_, _, _) => Assert.Fail("A concert must use its instrument selection."), (mask, gain) => calls.Add($"{mask}:{gain}"));
        Assert.Equal(new[] { "4080:63" }, calls);
        Assert.Null(playback.Stop46C060(0).ConcertMask);
        Assert.Null(playback.PlayEncoded46B530(0, 7, 63).ConcertMask);
        Assert.Equal(4080u, playback.Stop46C060(1).ConcertMask);
        Assert.Throws<InvalidDataException>(() => (playback with { CurrentMusicId0 = 17 }).Validate());
    }

    [Fact]
    public void Stopped_modes_do_not_restart_track_zero_or_read_unneeded_gain_and_identity()
    {
        Assert.Empty(Trace(new(null, null, null, null) { Mode0 = NativeMusicPlaybackMode.Stopped, Mode1 = NativeMusicPlaybackMode.Stopped }));
    }

    [Theory]
    [InlineData(0, NativeMusicPlaybackMode.Midi)]
    [InlineData(17, NativeMusicPlaybackMode.Midi)]
    [InlineData(3, NativeMusicPlaybackMode.Wave)]
    public void Selected_primary_uses_the_retained_decoded_identity_and_full_gain(int id, NativeMusicPlaybackMode mode)
    {
        Assert.Equal(new[] { $"0:{id}:63" }, Trace(new(63, null, id, null) { Mode0 = mode, Mode1 = NativeMusicPlaybackMode.Stopped }));
    }

    [Fact]
    public void Distinct_native_backends_keep_both_physical_slots()
    {
        Assert.Equal(new[] { "0:17:63", "1:3:42" }, Trace(new(63, 42, 17, 3) { Mode0 = NativeMusicPlaybackMode.Midi, Mode1 = NativeMusicPlaybackMode.Wave }));
    }

    [Theory]
    [InlineData(NativeMusicPlaybackMode.Midi, 17, 41)]
    [InlineData(NativeMusicPlaybackMode.Wave, 3, 6)]
    public void Two_routes_to_the_same_shared_backend_do_not_choose_a_track_by_slot_order(NativeMusicPlaybackMode mode, int first, int second)
    {
        Assert.Throws<NotSupportedException>(() => Trace(new(63, 42, first, second) { Mode0 = mode, Mode1 = mode }));
    }

    [Fact]
    public void Legacy_missing_owner_or_mode_remains_unknown()
    {
        Assert.Throws<NotSupportedException>(() => Trace(null));
        Assert.Throws<NotSupportedException>(() => Trace(new(63, 0, 17, 0)));
        Assert.Throws<NotSupportedException>(() => Trace(new(63, 0, 17, 0) { Mode0 = NativeMusicPlaybackMode.Midi }));
    }

    [Theory]
    [InlineData(43, 63)]
    [InlineData(-1, 63)]
    [InlineData(117, 63)]
    [InlineData(17, 300)]
    public void Unowned_concert_selection_failed_resources_and_outside_table_gains_remain_explicit(int id, int gain)
    {
        Assert.Throws<NotSupportedException>(() => Trace(new(gain, 0, id, 0) { Mode0 = NativeMusicPlaybackMode.Midi, Mode1 = NativeMusicPlaybackMode.Stopped }));
    }

    [Fact]
    public void All_slots_are_preflighted_before_any_device_callback()
    {
        List<string> calls = [];
        NativeMusicPlaybackState malformed = new(63, 42, 17, 6) { Mode0 = NativeMusicPlaybackMode.Midi, Mode1 = NativeMusicPlaybackMode.Midi };
        Assert.Throws<NotSupportedException>(() => Dispatch(malformed, calls));
        Assert.Empty(calls);
        malformed = malformed with { Mode1 = NativeMusicPlaybackMode.Wave, Gain1 = null };
        Assert.Throws<NotSupportedException>(() => Dispatch(malformed, calls));
        Assert.Empty(calls);
        malformed = malformed with { Gain1 = 42, CurrentMusicId1 = 41 };
        Assert.Throws<InvalidDataException>(() => Dispatch(malformed, calls));
        Assert.Empty(calls);
    }

    [Theory]
    [InlineData(NativeMusicPlaybackMode.Midi, 17, 41, 0)]
    [InlineData(NativeMusicPlaybackMode.Midi, 17, 41, 1)]
    [InlineData(NativeMusicPlaybackMode.Wave, 3, 6, 0)]
    [InlineData(NativeMusicPlaybackMode.Wave, 3, 6, 1)]
    public void Same_backend_resumes_only_the_uniquely_captured_matching_owner(NativeMusicPlaybackMode mode, int first, int second, int slot)
    {
        NativeMusicPlaybackState playback = new(63, 42, first, second) { Mode0 = mode, Mode1 = mode };
        GameplaySaveAudioPosition position = new("pcm16-v1", new string('A', 64), "source-frames", 12, 44100, 2, 0, 1000);
        GameplaySaveAudioPresentation positions = new(1, [new(slot, slot == 0 ? first : second, [position])], []);
        List<string> calls = [];
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (selected, id, gain) => calls.Add($"{selected}:{id}:{gain}"), positions: positions);
        Assert.Equal(new[] { slot == 0 ? $"0:{first}:63" : $"1:{second}:42" }, calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Same_backend_rejects_empty_stale_duplicate_or_malformed_position_evidence(int invalid)
    {
        NativeMusicPlaybackState playback = new(63, 42, 17, 41) { Mode0 = NativeMusicPlaybackMode.Midi, Mode1 = NativeMusicPlaybackMode.Midi };
        GameplaySaveAudioPosition position = new("pcm16-v1", new string('A', 64), "source-frames", 12, 44100, 2, 0, 1000);
        GameplaySaveAudioTrack track = new(1, 41, [position]);
        GameplaySaveAudioTrack[] tracks = invalid switch
        {
            0 => [],
            1 => [track with { MusicId = 42 }],
            2 => [track, track],
            3 => [track with { Positions = [position with { Position = -1 }] }],
            _ => [track, new(0, 17, [position])]
        };
        Assert.Throws<NotSupportedException>(() => FieldAudioPresentation.DispatchNativeMusicResume(playback, (_, _, _) => Assert.Fail("Ambiguous metadata cannot dispatch output."), positions: new(1, tracks, [])));
    }

    [Theory]
    [InlineData(NativeMusicPlaybackMode.Midi, 41, 42)]
    [InlineData(NativeMusicPlaybackMode.Wave, 6, 3)]
    public void Serialized_stopped_hint_is_bound_to_matching_logical_selections_and_copies_independently(NativeMusicPlaybackMode mode, int original, int changed)
    {
        NativeMusicPlaybackState playback = new(127, 127, 0, original) { Mode0 = NativeMusicPlaybackMode.Stopped, Mode1 = mode };
        GameplaySaveAudioPresentation saved = new(1, [], []) { MusicBackends = [new(mode, null, original, null)] };
        saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(saved))!;
        GameplaySaveAudioPresentation copy = RecreateGame.CopySavedAudio(saved)!;
        Assert.NotSame(saved.MusicBackends, copy.MusicBackends);
        List<string> calls = [];
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (slot, id, gain) => calls.Add($"{slot}:{id}:{gain}"), positions: saved);
        Assert.Empty(calls);
        FieldAudioPresentation.DispatchNativeMusicResume(playback with { CurrentMusicId1 = changed }, (slot, id, gain) => calls.Add($"{slot}:{id}:{gain}"), positions: saved);
        Assert.Equal(new[] { $"1:{changed}:127" }, calls);
        copy.MusicBackends![0] = new(mode, null, changed, null);
        Assert.Equal(original, Assert.Single(saved.MusicBackends!).Slot1MusicId);
    }

    [Fact]
    public void Old_position_payloads_keep_unknown_stop_ownership_and_valid_live_positions_override_a_stale_stop_hint()
    {
        GameplaySaveAudioPresentation old = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>("{\"Version\":1,\"Music\":[],\"Ambient\":[]}")!;
        Assert.Null(old.MusicBackends);
        Assert.DoesNotContain("MusicBackends", JsonSerializer.Serialize(old));
        NativeMusicPlaybackState playback = new(127, 127, 0, 41) { Mode0 = NativeMusicPlaybackMode.Stopped, Mode1 = NativeMusicPlaybackMode.Midi };
        GameplaySaveAudioPosition position = new("pcm16-v1", new string('A', 64), "source-frames", 12, 44100, 2, 0, 1000);
        GameplaySaveAudioPresentation saved = old with { Music = [new(1, 41, [position])], MusicBackends = [new(NativeMusicPlaybackMode.Midi, null, 41, null)] };
        List<int> calls = [];
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (_, id, _) => calls.Add(id), positions: saved);
        Assert.Equal(new[] { 41 }, calls);
    }

    [Theory]
    [InlineData(NativeMusicPlaybackMode.Midi, 17, 41, 0)]
    [InlineData(NativeMusicPlaybackMode.Midi, 17, 41, 1)]
    [InlineData(NativeMusicPlaybackMode.Wave, 3, 6, 0)]
    [InlineData(NativeMusicPlaybackMode.Wave, 3, 6, 1)]
    public void Matching_pending_owner_resumes_without_positions_and_stale_owner_cannot_resolve_ambiguity(NativeMusicPlaybackMode mode, int first, int second, int slot)
    {
        NativeMusicPlaybackState playback = new(63, 42, first, second) { Mode0 = mode, Mode1 = mode };
        GameplaySaveAudioPresentation saved = new(1, [], []) { MusicBackends = [new(mode, first, second, slot)] };
        saved = JsonSerializer.Deserialize<GameplaySaveAudioPresentation>(JsonSerializer.Serialize(saved))!;
        List<int> calls = [];
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (selected, _, _) => calls.Add(selected), positions: saved);
        Assert.Equal(new[] { slot }, calls);
        GameplaySaveAudioPresentation stale = saved with { MusicBackends = [new(mode, first + 1, second, slot)] };
        Assert.Throws<NotSupportedException>(() => FieldAudioPresentation.DispatchNativeMusicResume(playback, (_, _, _) => Assert.Fail("Stale selection ownership cannot choose a slot."), positions: stale));
    }

    private static List<string> Trace(NativeMusicPlaybackState? playback)
    {
        List<string> calls = [];
        Dispatch(playback, calls);
        return calls;
    }

    private static void Dispatch(NativeMusicPlaybackState? playback, List<string> calls)
    {
        FieldAudioPresentation.DispatchNativeMusicResume(playback, (slot, id, gain) => calls.Add($"{slot}:{id}:{gain}"));
    }
}
