using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Media;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7OpeningSequence? opening;
    private Ff7OpeningCredits? openingCredits;
    private readonly Dictionary<PcTexture, Texture2D> openingTextures = new(ReferenceEqualityComparer.Instance);
    private Task<(Ff7MovieResources Resource, MovieInformation Info)?>? openingProbe;

    internal Ff7OpeningStage OpeningStage => opening?.Stage ?? Ff7OpeningStage.Complete;

    internal void BeginOpeningCredits()
    {
        if (!IsTitle || opening is not null)
        {
            throw new InvalidOperationException("FFVII startup requires an idle title screen.");
        }
        opening = new();
    }

    private void UpdateOpeningCredits(TimeSpan elapsed)
    {
        Ff7OpeningSequence sequence = opening!;
        if (sequence.HandleInput(semanticInput))
        {
            StopMovie();
            openingProbe = null;
            sharedInput.SuppressHeldUiInput();
            if (sequence.Stage == Ff7OpeningStage.Complete)
            {
                ReleaseOpeningCredits();
                FinishPreludeAudio();
            }
            return;
        }

        if (sequence.MovieName is { } name)
        {
            UpdatePreludeAudio(sequence.Stage == Ff7OpeningStage.ExplosionMovie);
            if (!UpdateOpeningMovie(name))
            {
                return;
            }
            StopMovie();
            openingProbe = null;
            sequence.Next();
            elapsed = TimeSpan.Zero;
        }
        if (sequence.Stage == Ff7OpeningStage.Credits)
        {
            openingCredits ??= Ff7OpeningCredits.Load(installation);
            UpdatePreludeAudio(true);
            sequence.Advance(elapsed, openingCredits.ExplosionStartMilliseconds);
        }
        else if (sequence.Stage == Ff7OpeningStage.Logo)
        {
            UpdatePreludeAudio(true, openingCredits!.LogoMusicVolume(sequence.Milliseconds));
            sequence.Advance(elapsed, openingCredits.LogoDurationMilliseconds);
            if (sequence.Stage == Ff7OpeningStage.SquareMovie)
            {
                RestartPreludeAudio();
            }
        }
    }

    private bool UpdateOpeningMovie(string name)
    {
        if (movie is null)
        {
            if (openingProbe is null)
            {
                Ff7Installation selected = installation;
                string tools = mediaToolsDirectory;
                openingProbe = Task.Run(() => ProbeOpeningMovie(selected, tools, name));
            }
            if (!openingProbe.IsCompleted)
            {
                return false;
            }
            if (openingProbe.GetAwaiter().GetResult() is not { } source)
            {
                // Some releases omit a publisher film. A replacement can still supply it.
                return true;
            }
            movie = new MoviePresentation(device, audioOutput, mediaToolsDirectory, source.Resource.Path, 0, source.Info, audioEnabled, externalAudioPath: source.Resource.ExternalAudioPath, audioOverlay: Ff7MovieSource.VoiceLayer(source.Resource));
            openingProbe = null;
        }
        movie.Update();
        if (movie.Error is { } failure)
        {
            throw new InvalidDataException(failure);
        }
        return movie.Finished;
    }

    private static (Ff7MovieResources Resource, MovieInformation Info)? ProbeOpeningMovie(Ff7Installation installation, string tools, string name)
    {
        if (Ff7MovieResources.FindOpeningMovie(installation, name) is { } movie)
        {
            return (movie, FfmpegMovieDecoder.ProbePresentation(tools, movie.Path));
        }
        if (name == "explode")
        {
            throw new FileNotFoundException("The FFVII opening credits require the Explode movie.");
        }
        return null;
    }

    private IReadOnlyList<Ff7OpeningCreditSprite> OpeningSprites()
    {
        if (openingCredits is not null && opening is not null)
        {
            switch (opening.Stage)
            {
                case Ff7OpeningStage.Credits:
                    return openingCredits.Sample(opening.Milliseconds);
                case Ff7OpeningStage.ExplosionMovie when movie is { HasFrame: true }:
                    int position = (int)(movie.PositionSeconds / movie.DurationSeconds * Ff7OpeningCredits.ExplosionDurationMilliseconds);
                    return openingCredits.SampleExplosion(Math.Min(position, Ff7OpeningCredits.ExplosionDurationMilliseconds - 1));
                case Ff7OpeningStage.Logo:
                    return openingCredits.SampleLogo(opening.Milliseconds);
            }
        }
        return [];
    }

    private void DrawOpeningCredits(SpriteBatch batch, Rectangle window)
    {
        PixelBounds fit = ViewportLayout.Fit(Ff7OpeningCredits.CanvasWidth, Ff7OpeningCredits.CanvasHeight, window.Width, window.Height);
        Rectangle bounds = new(window.X + fit.X, window.Y + fit.Y, fit.Width, fit.Height);
        Rectangle previousScissor = device.ScissorRectangle;
        RasterizerState previousRasterizer = device.RasterizerState;
        movieOverlayRasterizer ??= new RasterizerState { CullMode = CullMode.None, ScissorTestEnable = true };
        try
        {
            device.ScissorRectangle = window;
            batch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend, SamplerState.LinearClamp, rasterizerState: movieOverlayRasterizer);
            try
            {
                batch.Draw(pixel, window, Color.Black);
                device.ScissorRectangle = bounds;
                movie?.Draw(batch, bounds);
                foreach (Ff7OpeningCreditSprite sprite in OpeningSprites())
                {
                    DrawOpeningSprite(batch, bounds, sprite);
                }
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

    private void DrawOpeningSprite(SpriteBatch batch, Rectangle bounds, Ff7OpeningCreditSprite sprite)
    {
        if (sprite.Opacity <= 0)
        {
            return;
        }
        if (!openingTextures.TryGetValue(sprite.Texture, out Texture2D? texture))
        {
            var image = Ff7TextureDecoder.Decode(sprite.Texture, useColorKey: true, paletteOverride: 0);
            Color[] pixels = image.Pixels.Select(pixel => Color.FromNonPremultiplied(pixel.R, pixel.G, pixel.B, pixel.A)).ToArray();
            texture = UploadTexture(image.Width, image.Height, pixels);
            openingTextures.Add(sprite.Texture, texture);
        }

        int SourceX(int x) => x * texture.Width / sprite.Texture.Width;
        int SourceY(int y) => y * texture.Height / sprite.Texture.Height;
        int TargetX(float x) => bounds.X + (int)MathF.Round(x * bounds.Width / Ff7OpeningCredits.CanvasWidth);
        int TargetY(float y) => bounds.Y + (int)MathF.Round(y * bounds.Height / Ff7OpeningCredits.CanvasHeight);
        int left = SourceX(sprite.SourceX);
        int top = SourceY(sprite.SourceY);
        Rectangle source = new(left, top, SourceX(sprite.SourceX + sprite.SourceWidth) - left, SourceY(sprite.SourceY + sprite.SourceHeight) - top);
        int x = TargetX(sprite.X);
        int y = TargetY(sprite.Y);
        Rectangle target = new(x, y, TargetX(sprite.X + sprite.Width) - x, TargetY(sprite.Y + sprite.Height) - y);
        // Premultiplied alpha with zero source alpha adds the lit pixels without attenuating the background.
        Color color = sprite.Shadow ? Color.Black : sprite.Additive ? new Color(255, 255, 255, 0) : Color.White;
        batch.Draw(texture, target, source, color * sprite.Opacity);
    }

    private void ReleaseOpeningCredits()
    {
        if (opening is null)
        {
            return;
        }
        opening = null;
        openingProbe = null;
        openingCredits = null;
        foreach (Texture2D texture in openingTextures.Values)
        {
            texture.Dispose();
        }
        openingTextures.Clear();
    }
}
