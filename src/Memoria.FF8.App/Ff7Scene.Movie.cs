using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;
using Memoria.FF8.Media;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private MoviePresentation? movie;
    private Ff7MovieSource? movieSource;
    private Ff7MovieMetadataCache? movieMetadata;
    private Ff7MovieSource? preparedMovieSource;
    private (long Generation, long? Request, int Id, byte Disc)? preparedMovieIdentity;
    private (long Generation, long? Request, int Id, byte Disc)? movieSourceIdentity;
    private readonly MovieSkipGesture movieSkipGesture = new();
    private (long Generation, long? Request)? movieSkipIdentity;
    private bool movieCompletionPending;
    private RasterizerState? movieOverlayRasterizer;

    internal bool IsMovieBuffering => Session?.World is null && Session?.Battle is null && Session?.Highway is null && Session?.Host.Process.Movie is { Playing: true } && movie?.HasFrame != true;

    private void AdvanceFieldTick()
    {
        CompleteMovieBeforeFieldTick();
        Session!.AdvanceTick(advanceClock: false);
        ObserveBattleEntry();
        CommitScenePresentation();
    }

    private void CompleteMovieBeforeFieldTick()
    {
        if (!movieCompletionPending)
        {
            return;
        }
        // Native movie completion is consumed before the VM in the same field callback.
        // Keep the active video surface until that callback can also resume the script.
        Session!.Host.PublishMovieFrame(movieSource!.NativeFrameCount - 1, true);
        StopMovie();
    }

    private void UpdateMovieSkip(TimeSpan elapsed)
    {
        Ff7Movie? state = Session?.World is null ? Session?.Host.Process.Movie : null;
        var identity = state is { Playing: true } ? (Session!.FieldGeneration, state.RequestId) : ((long, long?)?)null;
        if (movieSkipIdentity != identity)
        {
            movieSkipGesture.Reset();
            movieSkipIdentity = identity;
        }
        if (identity is null || movieCompletionPending || !movieSkipGesture.Update(elapsed, sharedInput.CancelHeld))
        {
            return;
        }
        Ff7MovieSource source = movieSource ?? throw new InvalidOperationException("Movie skipping requires its prepared presentation source.");
        // Skipping pixels and PCM still admits every native movie frame and both
        // 30 Hz field callbacks. Frame-dependent scripts retain their ordinary PCs.
        movie?.Suspend();
        Session!.SetInput(0, 0);
        Session.MovePlayer(0, 0, false);
        for (int frame = state!.Frame + 1; frame < source.NativeFrameCount; frame++)
        {
            if (Session.FieldGeneration != identity.Value.Item1 || Session.Host.Process.Movie is not { Playing: true } active || active.RequestId != state.RequestId)
            {
                break;
            }
            Session.Host.PublishMovieFrame(frame, false);
            PublishMovieCameraFrame(Session.Host, source, frame);
            for (int tick = 0; tick < 2; tick++)
            {
                Session.AdvanceTick(advanceClock: false);
                if (Session.FieldGeneration != identity.Value.Item1 || Session.Host.Process.Movie is not { Playing: true } current || current.RequestId != state.RequestId)
                {
                    break;
                }
            }
        }
        if (Session.FieldGeneration == identity.Value.Item1 && Session.Host.Process.Movie is { Playing: true } remaining && remaining.RequestId == state.RequestId)
        {
            movieCompletionPending = true;
        }
        else
        {
            StopMovie();
        }
        tickRemainder = 0;
        ResetInterpolationPresentation();
        UpdateAudio();
    }

    private void DrawMovieSkipHint(Rectangle bounds)
    {
        if (dialogueCanvas is not null && dialoguePreferences?.Invoke() is { } preferences)
        {
            MovieSkipHint.Draw(dialogueCanvas, new UiRect(bounds.X, bounds.Y, bounds.Width, bounds.Height), Session?.Host.Process.Movie is { Playing: true } ? SceneKind.Movie : SceneKind.Field, movieSkipGesture, sharedInput.BindingPrompt(ControlAction.Cancel), preferences.UiFontFamily);
        }
    }

    private Ff7MovieSource ResolveMovie(int id, out MovieFileRead? selectedFile)
    {
        selectedFile = null;
        if (resolveMovie?.Invoke(id) is { } configured)
        {
            return configured;
        }
        Ff7Session session = Session!;
        Ff7MovieResources resource = session.ReadMovieResources(id);
        MovieFileRead selected = new(resource.Path);
        try
        {
            movieMetadata ??= new(mediaToolsDirectory);
            MovieInformation information = movieMetadata.Read(session.NativeMovieDisc, id, selected);
            IReadOnlyList<PcMovieCamera>? cameras = resource.Cameras;
            (int nativeFrameCount, double logicalRate) = Ff7MovieSource.ReadTimeline(information, resource.IsVideoReplacement, cameras?.Count ?? 0);
            Ff7MovieCameraTrack cameraTrack = new(cameras ?? []);
            Ff7MovieSource source = new(resource.Path, information, nativeFrameCount, logicalRate, frame => cameraTrack.CameraAt(frame), (frame, words) => cameraTrack.Publish(frame, words))
            {
                CameraRecordCount = cameras?.Count ?? 0,
                SnapshotCameraFrame = (frame, words) => cameraTrack.SnapshotAt(frame, words),
                ExternalAudioPath = resource.ExternalAudioPath,
                Voice = Ff7MovieSource.VoiceLayer(resource)
            };
            selectedFile = selected;
            return source;
        }
        catch
        {
            selected.Dispose();
            throw;
        }
    }

    private (long Generation, long? Request, int Id, byte Disc) MovieIdentity(Ff7Movie movie)
    {
        return (Session!.FieldGeneration, movie.RequestId, movie.PreparedId, Session.NativeMovieDisc);
    }

    private Ff7MovieSource PreparedMovieSource(Ff7Movie movie)
    {
        Ff7MovieSource source = PreparedMovieSource(movie, out MovieFileRead? selected);
        selected?.Dispose();
        return source;
    }

    private Ff7MovieSource PreparedMovieSource(Ff7Movie movie, out MovieFileRead? selected)
    {
        selected = null;
        var identity = MovieIdentity(movie);
        if (preparedMovieSource is null || preparedMovieIdentity != identity)
        {
            preparedMovieSource = ResolveMovie(movie.PreparedId, out selected);
            preparedMovieIdentity = identity;
        }
        return preparedMovieSource;
    }

    private void UpdateMovie()
    {
        Ff7Movie? state = Session?.World is null ? Session?.Host.Process.Movie : null;
        if (state is not { Playing: true })
        {
            if (state is null)
            {
                preparedMovieSource = null;
                preparedMovieIdentity = null;
            }
            if (movie is not null)
            {
                StopMovie();
            }
            return;
        }
        if (movie is null || movieSourceIdentity != MovieIdentity(state))
        {
            StopMovie();
            Ff7MovieSource source = PreparedMovieSource(state, out MovieFileRead? selected);
            using MovieFileRead? selectedFile = selected;
            if (source.NativeFrameCount < 1 || !double.IsFinite(source.LogicalFramesPerSecond) || source.LogicalFramesPerSecond <= 0 || source.Information.FrameCount < 1)
            {
                throw new NotSupportedException("FFVII movie presentation requires an exact frame count and a valid movie timeline.");
            }
            movieSource = source;
            movieSourceIdentity = MovieIdentity(state);
            PublishMovieCameraFrame(Session!.Host, source, state.Frame);
            double startSeconds = state.Frame / source.LogicalFramesPerSecond;
            movie = new MoviePresentation(device, audioOutput, mediaToolsDirectory, source.Path, startSeconds, source.Information, audioEnabled: audioEnabled, nativeInformation: source.NativeInformation, selectedFile: selectedFile, externalAudioPath: source.ExternalAudioPath, audioOverlay: source.Voice);
        }
        if (movieCompletionPending)
        {
            return;
        }
        movie.Update((playback, _) =>
        {
            Session!.Host.PublishMovieFrame(playback.FrameIndex, false);
            PublishMovieCameraFrame(Session.Host, movieSource!, playback.FrameIndex);
            return true;
        });
        if (movie.Error is string movieError)
        {
            throw new InvalidDataException($"FFVII movie decoder failed: {movieError}");
        }
        if (movie.Finished)
        {
            movieCompletionPending = true;
        }
    }

    private void PublishCurrentMovieCameraFrame()
    {
        if (error is null && Session?.World is null && Session?.Host.Process.Movie is { Playing: true } state)
        {
            var identity = MovieIdentity(state);
            Ff7MovieSource? source = movieSourceIdentity == identity ? movieSource : preparedMovieIdentity == identity ? preparedMovieSource : null;
            if (source is not null)
            {
                PublishMovieCameraFrame(Session.Host, source, state.Frame);
            }
        }
    }

    internal static void PublishMovieCameraFrame(Ff7FieldHost host, Ff7MovieSource source, int frame)
    {
        if (host.PublishMovieCameraFrame(frame, source.CameraRecordCount) is long words)
        {
            source.PublishCameraFrame?.Invoke(frame, words);
        }
    }

    private PcFieldCamera? CurrentMovieCamera()
    {
        if (Session?.Host.Process.Movie is not { Playing: true } state)
        {
            return null;
        }
        var identity = MovieIdentity(state);
        Ff7MovieSource? source = movieSourceIdentity == identity ? movieSource : preparedMovieIdentity == identity ? preparedMovieSource : null;
        return ResolveMovieCamera(Session.Host, source);
    }

    private PcFieldCamera? BlinkCamera()
    {
        Ff7Session session = Session ?? throw new InvalidOperationException("Native blink presentation requires an attached session.");
        Ff7MovieSource? source = session.Host.Process.Movie is { Playing: true, CameraDisabled: false } state && !session.Host.Process.MovieCameraDisabled ? PreparedMovieSource(state) : null;
        return ResolveBlinkCamera(session.Host, source, session.Field.Cameras[0]);
    }

    internal static PcFieldCamera? ResolveBlinkCamera(Ff7FieldHost host, Ff7MovieSource? source, PcFieldCamera fieldCamera)
    {
        return Ff7NativeMovieCamera.ResolvePresentationCamera(host.Process, fieldCamera, source?.SnapshotCameraFrame);
    }

    internal static PcFieldCamera? ResolveMovieCamera(Ff7FieldHost host, Ff7MovieSource? source)
    {
        Ff7Movie? state = host.Process.Movie;
        if (state is not { Playing: true } || state.CameraDisabled || host.Process.MovieCameraDisabled)
        {
            return null;
        }
        return source?.CameraAtFrame?.Invoke(state.Frame)?.Camera;
    }

    internal static void DrawMovieOverlay(SpriteBatch batch, Texture2D surface, Rectangle destination, Rectangle movieBounds, RasterizerState rasterizer)
    {
        GraphicsDevice device = surface.GraphicsDevice;
        Rectangle previousScissor = device.ScissorRectangle;
        RasterizerState previousRasterizer = device.RasterizerState;
        try
        {
            device.ScissorRectangle = movieBounds;
            batch.Begin(samplerState: SamplerState.PointClamp, blendState: BlendState.AlphaBlend, rasterizerState: rasterizer);
            try
            {
                batch.Draw(surface, destination, Color.White);
            }
            finally
            {
                batch.End();
            }
        }
        finally
        {
            device.ScissorRectangle = previousScissor;
            device.RasterizerState = previousRasterizer;
        }
    }

    private void StopMovie()
    {
        movieCompletionPending = false;
        movie?.Dispose();
        movie = null;
        movieSource = null;
        movieSourceIdentity = null;
    }
}
