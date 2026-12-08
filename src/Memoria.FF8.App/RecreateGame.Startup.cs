using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Media;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class RecreateGame
{
    private readonly StartupSequence startup;
    private MoviePresentation? startupMovie;
    private Task<(string Path, MovieInformation Information, MovieSubtitleTrack? Subtitles)>? startupMovieSource;
    private (int Picture, Task<PixelImage> Decode)? startupArtwork;
    private NativeStartupArtwork.PictureReader? startupArtworkReader;
    private CancellationTokenSource? startupArtworkCancellation;
    private readonly Dictionary<int, Texture2D> startupTextures = [];
    private long? startupArtworkGeneration;
    private bool startupMusicStarted;
    private bool startupFaulted;
    private BlendState? startupSubtract;
    private NativeStartupCreditsFrame? startupCreditFrame;

    private bool UpdateStartup(TimeSpan elapsed, InputFrame input)
    {
        if (!startup.Active)
        {
            return false;
        }
        if (!startup.IsConfigured)
        {
            // A watcher can invalidate preparation before the first catalog is committed.
            if (!startup.TryConfigure(resourceHost!.StartupPolicy, resourceHost.Mods.Catalog.Generation))
            {
                if (!resourceHost.Mods.IsReloadPending && !startupFaulted)
                {
                    startupFaulted = true;
                    error = "Initial mod publication failed before startup. " + string.Join(" ", resourceHost.Mods.Diagnostics.Select(diagnostic => diagnostic.Message));
                    Console.Error.WriteLine(error);
                }
                return true;
            }
            startupFaulted = false;
            error = null;
            if (!startup.Active)
            {
                return false;
            }
        }
        if (startup.HandleInput(input.Confirm, input.Cancel))
        {
            ReleaseStartupStage();
            return true;
        }
        if (startupFaulted)
        {
            return true;
        }
        try
        {
            if (startup.Stage is StartupStage.SquareEnixMovie or StartupStage.PublisherMovie)
            {
                if (startupMovieSource is null)
                {
                    string path = movieClock.ResolveMovieFile("movies/disc04_00h.avi");
                    MovieSubtitleTrack? subtitles = resourceHost?.ResolveMovieSubtitles(4, 0);
                    string directory = movieClock.ToolsDirectory;
                    startupMovieSource = Task.Run(() => (path, FfmpegMovieDecoder.ProbePresentation(directory, path), subtitles));
                }
                if (!startupMovieSource.IsCompleted)
                {
                    return true;
                }
                double start = startup.Stage == StartupStage.PublisherMovie ? StartupSequence.PublisherStartSeconds : 0;
                var source = startupMovieSource.GetAwaiter().GetResult();
                startupMovie ??= new MoviePresentation(GraphicsDevice, audioOutput, movieClock.ToolsDirectory, source.Path, start, source.Information, options.AudioEnabled, subtitles: source.Subtitles);
                startupMovie.Update();
                if (startupMovie.Error is string movieError)
                {
                    throw new InvalidDataException(movieError);
                }
                if (startup.Stage == StartupStage.SquareEnixMovie && startupMovie.PositionSeconds >= StartupSequence.PublisherStartSeconds)
                {
                    startup.Next();
                }
                else if (startupMovie.Finished)
                {
                    startup.Next();
                    ReleaseStartupStage();
                }
                return true;
            }

            long? artworkGeneration = resourceHost?.Resources.CatalogGeneration;
            if (startupArtworkGeneration != artworkGeneration)
            {
                foreach (Texture2D texture in startupTextures.Values)
                {
                    texture.Dispose();
                }
                startupTextures.Clear();
                startupArtworkGeneration = artworkGeneration;
            }
            NativeStartupCreditsFrame frame = SampleStartupPicture(startup.Elapsed);
            if (frame.Finished)
            {
                if (startup.Stage == StartupStage.Credits)
                {
                    fieldAudio?.StopAll();
                    startupMusicStarted = false;
                    startup.RepeatCredits();
                }
                else
                {
                    startup.Next();
                }
                ReleaseStartupStage();
                return true;
            }
            if (!startupTextures.ContainsKey(frame.ResourceIndex))
            {
                PixelImage image;
                if (startup.Stage == StartupStage.AdditionalArtwork)
                {
                    image = startup.Policy.Slides[startup.SlideIndex].Image;
                }
                else if (TryReadStartupPicture(frame.ResourceIndex, out PixelImage? original))
                {
                    image = NativeStartupArtwork.ResolvePicture(frame.ResourceIndex, original!, resourceHost?.Resources);
                }
                else
                {
                    fieldAudio?.Update();
                    return true;
                }
                Texture2D texture = new(GraphicsDevice, image.Width, image.Height);
                texture.SetData(image.Pixels.Select(color => Color.FromNonPremultiplied(color.R, color.G, color.B, color.A)).ToArray());
                startupTextures.Add(frame.ResourceIndex, texture);
            }
            if (startup.Stage == StartupStage.Credits && !startupMusicStarted)
            {
                fieldAudio?.PlayStartupMusic();
                startupMusicStarted = true;
            }
            startupCreditFrame = frame;
            NativeStartupCreditsFrame upcoming = SampleStartupPicture(startup.Elapsed + TimeSpan.FromMilliseconds(500));
            if (!upcoming.Finished && !startupTextures.ContainsKey(upcoming.ResourceIndex) && startupArtwork is null)
            {
                StartStartupPicture(upcoming.ResourceIndex);
            }
            startup.Advance(elapsed);
            fieldAudio?.Update();
        }
        catch (Exception exception)
        {
            startupFaulted = true;
            CaptureErrorIncident(exception, "startup");
            error = exception.Message;
            Console.Error.WriteLine(exception);
        }
        return true;
    }

    private NativeStartupCreditsFrame SampleStartupPicture(TimeSpan elapsed) => startup.Stage switch
    {
        StartupStage.AdditionalArtwork => startup.Policy.Slides[startup.SlideIndex].Sample(-1 - startup.SlideIndex, elapsed),
        StartupStage.SquareLogo => NativeStartupCredits.SampleSquare(elapsed),
        _ => NativeStartupCredits.SampleCredits(elapsed, startup.Policy.SkipCreditsPause)
    };

    private bool TryReadStartupPicture(int index, out PixelImage? image)
    {
        image = null;
        if (startupArtwork is { } pending)
        {
            if (!pending.Decode.IsCompleted)
            {
                return false;
            }
            startupArtwork = null;
            if (pending.Picture == index)
            {
                image = pending.Decode.GetAwaiter().GetResult();
                return true;
            }
            _ = pending.Decode.Exception;
        }
        StartStartupPicture(index);
        return false;
    }

    private void StartStartupPicture(int index)
    {
        startupArtworkCancellation ??= new();
        CancellationToken token = startupArtworkCancellation.Token;
        NativeStartupArtwork.PictureReader reader = startupArtworkReader ??= NativeStartupArtwork.OpenPictures(options.GameDirectory);
        startupArtwork = (index, Task.Run(() => reader.Read(index, token), token));
    }

    private void DrawStartup(Rectangle bounds)
    {
        if (startup.Stage is StartupStage.SquareEnixMovie or StartupStage.PublisherMovie)
        {
            if (startupMovie?.HasFrame == true)
            {
                startupMovie.Draw(batch, bounds);
            }
            return;
        }
        if (startupCreditFrame is not { } frame || !startupTextures.TryGetValue(frame.ResourceIndex, out Texture2D? texture))
        {
            return;
        }
        PixelBounds fit = ViewportLayout.Fit(640, 480, bounds.Width, bounds.Height);
        Rectangle target = new(bounds.X + fit.X, bounds.Y + fit.Y + fit.Height / 12, fit.Width, fit.Height * 5 / 6);
        PixelBounds artwork = startup.Stage == StartupStage.AdditionalArtwork ? ViewportLayout.Fit(texture.Width, texture.Height, target.Width, target.Height)
            : NativeStartupArtwork.PictureBounds(frame.ResourceIndex, texture.Width, texture.Height, target.Width, target.Height);
        batch.Draw(texture, new Rectangle(target.X + artwork.X, target.Y + artwork.Y, artwork.Width, artwork.Height), Color.White);
        // Native5302C0 adds white (mode1) or subtracts intensity (mode2) per color channel.
        startupSubtract ??= new BlendState { ColorBlendFunction = BlendFunction.ReverseSubtract, ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One, AlphaSourceBlend = Blend.Zero, AlphaDestinationBlend = Blend.One };
        batch.End();
        batch.Begin(blendState: frame.OverlayIsWhite ? BlendState.Additive : startupSubtract, samplerState: SamplerState.LinearClamp);
        batch.Draw(pixel, target, new Color(frame.OverlayValue, frame.OverlayValue, frame.OverlayValue, (byte)255));
        batch.End();
        batch.Begin(samplerState: SamplerState.LinearClamp);
    }

    private void ReleaseStartupStage()
    {
        startupMovie?.Dispose();
        startupMovie = null;
        startupMovieSource = null;
        startupCreditFrame = null;
        startupFaulted = false;
        error = null;
        if (!startup.Active)
        {
            DisposeStartup();
        }
    }

    private void EndStartup()
    {
        if (startup.Active)
        {
            startup.Complete();
            ReleaseStartupStage();
        }
    }

    private void DisposeStartup()
    {
        startupMovie?.Dispose();
        startupMovie = null;
        startupMovieSource = null;
        startupArtworkCancellation?.Cancel();
        startupArtworkCancellation?.Dispose();
        startupArtworkCancellation = null;
        NativeStartupArtwork.PictureReader? reader = startupArtworkReader;
        startupArtworkReader = null;
        if (startupArtwork is { } pending)
        {
            _ = pending.Decode.ContinueWith(task =>
            {
                _ = task.Exception;
                reader?.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            startupArtwork = null;
        }
        else
        {
            reader?.Dispose();
        }
        if (startupMusicStarted)
        {
            fieldAudio?.StopAll();
            startupMusicStarted = false;
        }
        foreach (Texture2D texture in startupTextures.Values)
        {
            texture.Dispose();
        }
        startupTextures.Clear();
        startupSubtract?.Dispose();
        startupSubtract = null;
    }
}
