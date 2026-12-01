using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeAudioTests
{
    public static void Run()
    {
        if (Ff7FieldHost.NormalizeNativeMusicTrack(0) != 0 || Ff7FieldHost.NormalizeNativeMusicTrack(1) != 2 || Ff7FieldHost.NormalizeNativeMusicTrack(98) != 98)
        {
            throw new Exception("The admitted native MIDI track alias changed.");
        }
        try
        {
            Ff7FieldHost.NormalizeNativeMusicTrack(99);
            throw new Exception("An absent native music entry was accepted.");
        }
        catch (InvalidDataException)
        {
        }
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP original field music continuation; set MEMORIA_FF7_GAME_DIR.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
        Ff7FieldHost host = new(field, (_, _) => 1, new Ff7FieldProcess { NativeMusicTrack = 2, MusicTicks = 437, SavedNativeMusicTrack = 7, MusicVolume = 83, MusicLock = 1 });
        if (host.ResolveNativeMusicTrack(0) != 2 || host.ResolveNativeMusicTrack(1) != 1)
        {
            throw new Exception("Original AKAO local music identity was lost.");
        }
        host.PlayNativeMusic(1);
        Ff7FieldProcess outgoing = host.CreateNextFieldProcess();
        if (outgoing.NativeMusicTrack != 2 || outgoing.MusicTicks != 437 || outgoing.SavedNativeMusicTrack != 7 || outgoing.MusicVolume != 83 || outgoing.MusicLock != 1 || outgoing.Music is not null || outgoing.Actors.Length != 0)
        {
            throw new Exception("A field change reset global music or retained local field owners.");
        }
        Ff7FieldHost changing = new(field, (_, _) => 1, new Ff7FieldProcess { NativeMusicTrack = 8, MusicTicks = 54, NextFieldMusicTrack = 0 });
        Ff7FieldProcess changed = changing.CreateNextFieldProcess();
        if (changed.NativeMusicTrack != 2 || changed.MusicTicks != 0 || changed.NextFieldMusicTrack != -1)
        {
            throw new Exception("The outgoing field's local next-track identity did not resolve before transition.");
        }
        OpeningScriptMusic(field);
        InstalledOpeningHandover(installation);
    }

    private static void OpeningScriptMusic(Ff7FieldResources field)
    {
        Ff7FieldProcess playing = new() { NativeMusicTrack = 7, NativeMusicRequest = 5, MusicTicks = 437, SavedNativeMusicTrack = 8, MusicVolume = 83 };
        Ff7FieldHost host = new(field, (_, _) => 1, playing, fieldId: 116);
        (FieldCommand Command, int Track)[] requests =
        [
            (new FieldMusicCommand(FieldMusicOperation.Play, 1), 1),
            (new FieldMusicCommand(FieldMusicOperation.SaveCurrentAndPlay, 0), 2),
            (new FieldMusicCommand(FieldMusicOperation.SwapSaved, 1), 1),
            (new FieldMusicChangeCommand(0, 0x18, 30), 2)
        ];
        int requestId = 0;
        foreach (var (command, track) in requests)
        {
            FieldHostReply reply = host.Execute(new(++requestId, 0, 0, 0, command));
            Ff7FieldProcess state = host.Process;
            if (!reply.Completed || state.NativeMusicRequest != track || state.NativeMusicTrack != playing.NativeMusicTrack || state.MusicTicks != playing.MusicTicks || state.SavedNativeMusicTrack != playing.SavedNativeMusicTrack || state.MusicVolume != playing.MusicVolume || state.MusicTransition is not null)
            {
                throw new Exception($"The opening field dispatched {command} or lost the original request bookkeeping.");
            }
        }
    }

    private static void InstalledOpeningHandover(Ff7Installation installation)
    {
        using Ff7Session session = Ff7Session.NewGame(installation);
        for (int tick = 0; tick < 12 && session.Host.Process.Movie is not { Playing: true }; tick++)
        {
            session.AdvanceTick();
        }
        if (session.Host.Process.Movie is not { Playing: true } movie)
        {
            throw new Exception("The original opening movie did not start.");
        }
        for (int frame = movie.Frame; frame < 1760; frame++)
        {
            session.Host.PublishMovieFrame(frame, false);
            session.AdvanceTick();
            session.AdvanceTick();
            if (session.Host.Process.NativeMusicTrack is > 0)
            {
                throw new Exception($"Field music started at opening frame {frame}, before the original frame 1760 cue.");
            }
        }
        if (session.Host.Process.NativeMusicRequest != 1 || session.Host.Process.MusicLock != 1)
        {
            throw new Exception("The original opening script did not record its music request and lock.");
        }
        Ff7SessionSave saved = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(session.Capture()))!;
        using Ff7Session cold = Ff7Session.Restore(installation, saved);
        foreach (Ff7Session continuation in new[] { session, cold })
        {
            continuation.Host.PublishMovieFrame(1760, false);
            continuation.AdvanceTick();
            if (continuation.Host.Process is not { NativeMusicTrack: 2, NativeMusicRequest: 2, MusicLock: 1, Movie.Playing: true })
            {
                throw new Exception("The frame 1760 cue did not start track 2 during the original movie despite the script lock.");
            }
            long firstTick = continuation.Host.Process.MusicTicks;
            continuation.AdvanceTick();
            if (continuation.Host.Process.MusicTicks <= firstTick)
            {
                throw new Exception("A repeated field callback at the same movie frame restarted the music.");
            }
        }
        if (JsonSerializer.Serialize(session.Capture()) != JsonSerializer.Serialize(cold.Capture()))
        {
            throw new Exception("The opening music handover diverged after cold restoration.");
        }
    }
}
