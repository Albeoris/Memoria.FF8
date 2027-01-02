using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>Source coordinates refer to the original TEX atlas, including when a larger replacement is bound.</summary>
public readonly record struct Ff7OpeningCreditSprite(PcTexture Texture, int SourceX, int SourceY, int SourceWidth, int SourceHeight, float X, float Y, float Width, float Height, float Opacity, bool Additive)
{
    public bool Shadow { get; init; }
}

/// <summary>Samples the three independently clocked sections after the startup movies.</summary>
public sealed partial class Ff7OpeningCredits
{
    public const int CanvasWidth = 640;
    public const int CanvasHeight = 480;
    public const int ExplosionDurationMilliseconds = 2000;
    private const int UpdatesPerSecond = 61;
    private const int LeadInMilliseconds = 3000;
    private const int NameFadeTicks = 64;
    private const int HoldTicks = UpdatesPerSecond;
    private const int LogoCaptionMilliseconds = 3000;
    private const int LogoFadeMilliseconds = LogoCaptionMilliseconds + 16000;

    private readonly PcTexture[] textures;
    private readonly Page[] pages;

    private Ff7OpeningCredits(PcTexture[] textures, Page[] pages)
    {
        this.textures = textures;
        this.pages = pages;
        ExplosionStartMilliseconds = LeadInMilliseconds + Milliseconds(pages[^1].EndTick);
    }

    public int MusicStartMilliseconds => 0;
    public int ExplosionStartMilliseconds { get; }
    public int LogoDurationMilliseconds => LogoFadeMilliseconds + Milliseconds(26);

    private static int Milliseconds(int ticks) => (ticks * 1000 + UpdatesPerSecond - 1) / UpdatesPerSecond;
    private static int Ticks(int milliseconds) => milliseconds * UpdatesPerSecond / 1000;

    public IReadOnlyList<Ff7OpeningCreditSprite> Sample(int elapsedMilliseconds)
    {
        if (elapsedMilliseconds < LeadInMilliseconds || elapsedMilliseconds >= ExplosionStartMilliseconds)
        {
            return [];
        }

        int tick = Ticks(elapsedMilliseconds - LeadInMilliseconds);
        Page page = pages.First(value => tick < value.EndTick);
        int local = tick - page.StartTick;
        int fade = Math.Max(0, local - page.MotionTicks);
        if (fade >= 4)
        {
            fade = Math.Max(3, fade - HoldTicks);
        }
        float visibility = Math.Min(1, (tick + 2) * 10 / 255f);
        float shadow = Math.Min(160, 256 - fade * 4) / 255f;
        float light = (255 - fade * 4) / 255f;
        List<Ff7OpeningCreditSprite> sprites = new(6 + page.Lines.Length * 2);
        for (int tile = 0; tile < 6; tile++)
        {
            int x = tile % 3 * 256;
            int y = tile / 3 * 256;
            int width = Math.Min(256, CanvasWidth - x);
            int height = Math.Min(256, CanvasHeight - y);
            sprites.Add(new(textures[tile], 0, 0, width, height, x, y, width, height, visibility, false));
        }
        foreach (Line line in page.Lines)
        {
            sprites.Add(line.Sample(textures[line.Atlas], local, true, shadow * visibility));
        }
        foreach (Line line in page.Lines)
        {
            sprites.Add(line.Sample(textures[line.Atlas], local, false, light * visibility));
        }
        return sprites;
    }

    public IReadOnlyList<Ff7OpeningCreditSprite> SampleExplosion(int elapsedMilliseconds)
    {
        if ((uint)elapsedMilliseconds >= ExplosionDurationMilliseconds)
        {
            return [];
        }
        int frame = elapsedMilliseconds * 15 / 1000;
        return Logo(frame / 30f, 0);
    }

    public IReadOnlyList<Ff7OpeningCreditSprite> SampleLogo(int elapsedMilliseconds)
    {
        if ((uint)elapsedMilliseconds >= LogoDurationMilliseconds)
        {
            return [];
        }
        float fade = elapsedMilliseconds < LogoFadeMilliseconds ? 1 : Math.Max(0, 1 - (Ticks(elapsedMilliseconds - LogoFadeMilliseconds) + 1) * 10 / 255f);
        float caption = elapsedMilliseconds < LogoCaptionMilliseconds ? 0 : Math.Min(1, (Ticks(elapsedMilliseconds - LogoCaptionMilliseconds) + 1) * 4 / 255f);
        return Logo(fade, fade * caption);
    }

    public int LogoMusicVolume(int elapsedMilliseconds)
    {
        if ((uint)elapsedMilliseconds >= LogoDurationMilliseconds)
        {
            return 0;
        }
        return 127 - Math.Max(0, elapsedMilliseconds - LogoFadeMilliseconds) * 127 / 1000;
    }

    private IReadOnlyList<Ff7OpeningCreditSprite> Logo(float opacity, float caption)
    {
        List<Ff7OpeningCreditSprite> sprites = new(7)
        {
            new(textures[6], 0, 0, 256, 256, 0, 20, 256, 256, opacity, false),
            new(textures[7], 0, 0, 256, 256, 256, 20, 256, 256, opacity, false),
            new(textures[8], 0, 0, 128, 256, 512, 20, 128, 256, opacity, false),
            new(textures[8], 128, 0, 128, 64, 128, 276, 128, 64, opacity, false),
            new(textures[9], 0, 0, 64, 64, 256, 276, 64, 64, opacity, false)
        };
        if (caption > 0)
        {
            sprites.Add(new(textures[8], 128, 96, 128, 32, 160, 408, 128, 32, caption, false));
            sprites.Add(new(textures[9], 0, 96, 192, 32, 288, 408, 192, 32, caption, false));
        }
        return sprites;
    }

    private sealed record Page(int StartTick, int MotionTicks, Line[] Lines)
    {
        public int EndTick => StartTick + MotionTicks + HoldTicks + NameFadeTicks;
    }

    private readonly record struct Motion(int X, int Y, int DeltaX, int DeltaY, int Delay, int Distance)
    {
        public int Speed => Math.Abs(DeltaX) + Math.Abs(DeltaY);
        public int SettledTick => Delay + Distance / Speed + 1;

        // A following strip moves on the same update that brings the leader within its travel distance.
        public int FollowDelay(int distance) => Delay + Math.Max(0, (Distance - distance - 1) / Speed);
    }

    private sealed record Line(int Atlas, int Top, int Height, Motion Letters, Motion Shadow)
    {
        public Ff7OpeningCreditSprite Sample(PcTexture texture, int tick, bool shadow, float opacity)
        {
            Motion motion = shadow ? Shadow : Letters;
            int distance = Math.Min(motion.Distance, Math.Max(0, tick - motion.Delay) * motion.Speed);
            int x = motion.X + distance * Math.Sign(motion.DeltaX);
            int y = motion.Y + distance * Math.Sign(motion.DeltaY);
            return new(texture, 0, Top, 256, Height, x, y, 256, Height, opacity, !shadow) { Shadow = shadow };
        }
    }
}
