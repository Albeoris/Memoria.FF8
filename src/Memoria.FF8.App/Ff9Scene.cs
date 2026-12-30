using System.ComponentModel;
using Memoria.FF8.Media;
using Memoria.FF8.GameUi;
using Memoria.FF8.Rendering;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff9Scene : IDisposable
{
    private readonly GraphicsDevice device;
    private readonly PcmAudioOutput audio;
    private readonly bool audioEnabled;
    private readonly Ff9Resources resources;
    private UiPreferences preferences;
    private readonly string mediaToolsDirectory;
    private readonly Ff9FieldRenderer field;
    private FieldSideBarBlur? fieldSideBarBlur;
    private readonly Ff9WorldRenderer world;
    private readonly Ff9BattleRenderer combat;
    private Ff9BattleSwirl? battleEntry;
    private readonly GpuTriangleRenderer triangles;
    private readonly SpriteBatch batch;
    private readonly SystemTextRenderer text;
    private UnitySpriteSheet windows;
    private UnitySpriteSheet? alternateWindows;
    private readonly UnitySpriteSheet general;
    private readonly Dictionary<UnityTexture2D, Texture2D> uiTextures = [];
    private MovieState? playing;
    private MoviePresentation? movie;
    private MovieBackground? movieBackground;
    private int renderedMovieFrame = -1;
    private string? movieError;
    private bool suspended;
    private long renderedTick = -1;
    private Rectangle renderedBounds;
    private string? notice;
    private double noticeSeconds;

    public Ff9Scene(GraphicsDevice device, PcmAudioOutput audio, Ff9Resources resources, string mediaToolsDirectory, UiPreferences preferences, bool audioEnabled)
    {
        this.audioEnabled = audioEnabled;
        this.device = device;
        this.audio = audio;
        this.resources = resources;
        Blackjack = new Ff9Blackjack(resources);
        this.preferences = preferences;
        this.mediaToolsDirectory = mediaToolsDirectory;
        field = new Ff9FieldRenderer(resources);
        world = new Ff9WorldRenderer(resources);
        combat = new Ff9BattleRenderer(resources, () => new GpuTriangleRenderer(device));
        triangles = new GpuTriangleRenderer(device);
        batch = new SpriteBatch(device);
        text = new SystemTextRenderer(device) { FontFamily = preferences.DialogueFontFamily };
        windows = LoadWindowAtlas(preferences.Ff9BlueWindows);
        general = new UnitySpriteSheet(device, resources.ReadUiAtlas("General Atlas"));
    }

    internal SpriteBatch Batch => batch;
    internal Func<PartyMember, string>? GuestName { get; set; }

    private UnitySpriteSheet LoadWindowAtlas(bool blue)
    {
        return new UnitySpriteSheet(device, resources.ReadUiAtlas(blue ? "Blue Atlas" : "Gray Atlas"));
    }

    internal void ApplyPreferences(UiPreferences updated)
    {
        if (preferences.Ff9BlueWindows != updated.Ff9BlueWindows)
        {
            alternateWindows ??= LoadWindowAtlas(updated.Ff9BlueWindows);
            (windows, alternateWindows) = (alternateWindows, windows);
        }
        preferences = updated;
    }

    internal void SetCrossoverAppearance(CrossoverAppearance? appearance)
    {
        if (!ReferenceEquals(guestArtwork, appearance))
        {
            ReleaseGuestPortraits();
            guestArtwork = appearance;
        }
        field.AppearanceProvider = appearance;
        world.AppearanceProvider = appearance;
        combat.AppearanceProvider = appearance;
    }

    public int MovieTicks => movie is { HasFrame: true } && playing != null ? MovieTicksAt(playing.Timing, movie.MediaFrame, movie.PositionSeconds) : 0;

    internal static int MovieTicksAt(MovieTiming timing, int frame, double seconds)
    {
        // The audio clock may have advanced since the last frame was decoded.
        // Do not run field cuts or finish the movie ahead of the displayed image.
        int first = FirstMovieTick(timing, frame);
        int next = FirstMovieTick(timing, frame + 1);
        int limit = frame + 1 == timing.FrameCount ? next : next - 1;
        return Math.Clamp((int)(seconds * Ff9Session.FieldTicksPerSecond), Math.Min(first, limit), limit);
    }

    private static int FirstMovieTick(MovieTiming timing, int frame)
    {
        long ticks = frame * (long)Ff9Session.FieldTicksPerSecond * timing.RateDenominator;
        return checked((int)((ticks + timing.RateNumerator - 1) / timing.RateNumerator));
    }

    public int TickRate(Ff9Session session)
    {
        bool combatFrame = result != null ? resultTicks < ResultDelay : session.Battle != null && battleEntry == null;
        return combatFrame ? Ff9Session.BattleTicksPerSecond : Ff9Session.FieldTicksPerSecond;
    }

    private Texture2D UiTexture(UnityTexture2D source)
    {
        if (!uiTextures.TryGetValue(source, out Texture2D? texture))
        {
            texture = UnitySpriteSheet.CreateTexture(device, source);
            uiTextures.Add(source, texture);
        }
        return texture;
    }

    public void BeginBattleEntry(Ff9Session session)
    {
        battleEntry?.Dispose();
        battleEntry = new Ff9BattleSwirl(session.RandomEncounter, session.World != null, session.State.Dialogs.Count != 0, Random.Shared.Next(2) == 1);
        renderedTick = -1;
    }

    public bool AdvanceBattleOpening(Ff9Session session)
    {
        if (session.Battle is not { Entering: true } battle)
        {
            return false;
        }
        PrepareBattleAudio(battle);
        if (battleEntry != null)
        {
            battleEntry.Advance();
            if (battleEntry.SoundDue)
            {
                battleAudio?.PlayEncounter();
            }
            if (!battleEntry.Complete)
            {
                return true;
            }
            battleEntry.Dispose();
            battleEntry = null;
            renderedTick = -1;
            return true;
        }
        if (!combat.AdvanceOpening(battle, session))
        {
            return false;
        }
        renderedTick = -1;
        return true;
    }

    public void UpdateMovie(Ff9Session session, bool pause)
    {
        if (session.State.Movie is not { Playing: true, Ended: false } current)
        {
            CloseMovie();
            return;
        }

        if (!ReferenceEquals(current, playing))
        {
            CloseMovie();
            playing = current;
            try
            {
                string path = resources.MoviePath(current.Id);
                movieBackground = session.PlayingMovieBackground;
                double position = current.Ticks / (double)Ff9Session.FieldTicksPerSecond;
                MovieInformation information = ReadMovieInformation(path, current.Timing);
                // The external stream shares the decoder's seek, pause and playback clock.
                Ff9AudioSource? track = audioEnabled ? resources.MovieAudio(current.Id) : null;
                movie = new MoviePresentation(device, audio, mediaToolsDirectory, path, position, information, audioEnabled, externalAudioPath: track == null ? null : Ff9FieldAudio.DecoderInput(track), timelineStartFrame: current.Frame);
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or InvalidDataException)
            {
                movieError = ex.Message;
            }
        }

        if (movie == null)
        {
            return;
        }

        if (pause != suspended)
        {
            suspended = pause;
            if (pause)
            {
                movie.Suspend();
            }
            else
            {
                movie.Resume();
            }
        }

        movie.Update();
        if (!string.IsNullOrWhiteSpace(movie.Error))
        {
            movieError = movie.Error;
            movie.Dispose();
            movie = null;
        }
    }

    public void CloseMovie()
    {
        if (playing == null)
        {
            return;
        }
        movie?.Dispose();
        movie = null;
        movieBackground = null;
        field.ReleaseMovie();
        renderedMovieFrame = -1;
        renderedTick = -1;
        playing = null;
        movieError = null;
        suspended = false;
    }

    public void Notice(string message)
    {
        notice = message;
        noticeSeconds = 3;
    }

    public void Invalidate()
    {
        renderedTick = -1;
        triangles.InvalidatePresentation();
    }

    public void Draw(Ff9Session session, KeyboardInput keyboard, Rectangle bounds, bool paused, bool automatic, TimeSpan elapsed)
    {
        if (bounds.Width < 1 || bounds.Height < 1)
        {
            return;
        }

        UpdatePartyTransition(session.State.Menu, paused ? TimeSpan.Zero : elapsed);
        bool cards = session.State.QuadMist != null;
        if (!cards && session.State.Menu?.Page != PartyPage.Card && cardFrames != null)
        {
            DisposeQuadMist();
        }
        bool showMovie = !cards && !session.GameOver && !ShowingResult && session.State.Movie is { Playing: true, Ended: false };
        bool showField = session.Field.Background != null && session.State.Frame > 0;
        bool showMap = ShowingResult || !cards && !session.GameOver && session.State.Ending == null && !showMovie && (session.Battle != null || showField || session.World != null);
        bool composite = showMovie && movie is { HasFrame: true } && movieBackground?.CameraAt(movie.MediaFrame) != null;
        if (session.World == null)
        {
            world.Unload();
        }
        if (!composite && (session.World != null || session.Field.Background == null))
        {
            field.Unload();
        }
        if (!ShowingResult && session.Battle == null)
        {
            displayedBattle = null;
            combat.Unload();
        }
        if (composite && (renderedMovieFrame != movie!.MediaFrame || session.Progress.Ticks != renderedTick || renderedBounds != bounds))
        {
            field.DrawMovie(triangles, session.Field, session.State, movieBackground!, movie!.MediaFrame, movie.DecodedPixels, movie.Width, movie.Height, movie.FrameRevision, bounds.Width, bounds.Height);
            renderedMovieFrame = movie.MediaFrame;
            renderedTick = session.Progress.Ticks;
            renderedBounds = bounds;
        }
        else if (showMap && (session.Progress.Ticks != renderedTick || renderedBounds != bounds))
        {
            if (result != null)
            {
                combat.Draw(triangles, result, bounds.Width, bounds.Height, resultTicks);
            }
            else if (battleEntry == null && session.Battle is { } battle)
            {
                combat.Draw(triangles, battle, bounds.Width, bounds.Height);
            }
            else if (session.World != null)
            {
                world.Draw(triangles, session, bounds.Width, bounds.Height);
            }
            else
            {
                field.Draw(triangles, session, bounds.Width, bounds.Height);
            }
            renderedTick = session.Progress.Ticks;
            renderedBounds = bounds;
        }

        Texture2D? entry = null;
        if (battleEntry != null)
        {
            System.Numerics.Vector2? anchor = session.World != null ? world.PlayerPosition : field.PlayerPosition(session, bounds.Width, bounds.Height);
            entry = battleEntry.Image(device, batch, triangles.Target, anchor);
        }
        var bars = preferences.BlurFieldSideBars && showMap && entry == null && !ShowingResult && session.Battle == null && session.World == null
            ? FieldSideBarBlur.PrepareForField(ref fieldSideBarBlur, batch, triangles.Target, field.ContentBounds, bounds, linearSampling: true)
            : null;
        device.Clear(Color.Black);
        text.BeginFrame();
        batch.Begin(samplerState: SamplerState.LinearClamp, blendState: BlendState.AlphaBlend);
        try
        {
            if (entry != null)
            {
                batch.Draw(entry, Ff9BattleSwirl.Fit(bounds), Color.White);
            }
            else if (composite)
            {
                batch.Draw(triangles.Target, bounds, Color.White);
            }
            else if (showMovie)
            {
                movie?.Draw(batch, bounds);
            }
            else if (showMap)
            {
                batch.Draw(triangles.Target, bounds, Color.White);
                if (bars is { } sides)
                {
                    fieldSideBarBlur!.Draw(batch, sides.Left, sides.Right);
                }
                if (!ShowingResult && session.World != null && session.Battle == null && session.State.Menu == null)
                {
                    DrawWorldInterface(session, bounds);
                }
            }

            DrawInterface(session, keyboard, bounds, paused, automatic);
        }
        finally
        {
            batch.End();
        }

        noticeSeconds -= elapsed.TotalSeconds;
        if (noticeSeconds <= 0)
        {
            notice = null;
        }
    }

    public void Dispose()
    {
        CloseTitle();
        CloseMovie();
        DisposeBattleAudio();
        SoundEffects.Clear();
        ReleaseGuestPortraits();
        fieldSideBarBlur?.Dispose();
        menuCanvas?.Dispose();
        endingText?.Dispose();
        blackjackCards?.Dispose();
        battleEntry?.Dispose();
        combat.Dispose();
        windows.Dispose();
        alternateWindows?.Dispose();
        general.Dispose();
        icons?.Dispose();
        tutorialIcons?.Dispose();
        faces?.Dispose();
        DisposeWorldInterface();
        foreach (Texture2D texture in uiTextures.Values)
        {
            texture.Dispose();
        }
        uiTextures.Clear();
        DisposeQuadMist();
        text.Dispose();
        uiPixel?.Dispose();
        batch.Dispose();
        triangles.Dispose();
    }
}
