using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources.Tests;

public sealed class Ff7OpeningCreditsTests
{
    [Fact]
    public void PairedAtlasStripsFollowTheLeadingShadowAndClampToTheirIndependentTargets()
    {
        PcTexture texture = new(256, 256, 1, [], default, default);
        PcTexture[] textures = Enumerable.Repeat(texture, 26).ToArray();
        byte[] ranges = Words(0, 2);
        byte[] coordinates = Words(80, 5, 0, 5, 40, 0, 41, 0, 20, 10, 20, 60, 0, 30, 0, 31);
        byte[] rows = Words(0, BitConverter.SingleToInt32Bits(0.25f), 0, 0);
        int[] steps = new int[32];
        steps[0] = -4;
        steps[8] = 4;
        steps[17] = 4;
        steps[25] = -4;
        Ff7OpeningCredits credits = Ff7OpeningCredits.ReadLayout(textures, ranges, coordinates, rows, Words(steps), 2);
        IReadOnlyList<Ff7OpeningCreditSprite> moving = credits.Sample(3100);
        Assert.Equal(25, moving[6].X);
        Assert.Equal(117, moving[7].Y);
        Assert.Equal(136, moving[8].X);
        Assert.Equal(20, moving[9].Y);
        Assert.Equal(64, moving[9].SourceY);
        IReadOnlyList<Ff7OpeningCreditSprite> held = credits.Sample(3500);
        Assert.Equal(82, held[6].X);
        Assert.Equal(62, held[7].Y);
        Assert.Equal(80, held[8].X);
        Assert.Equal(60, held[9].Y);
        Assert.Throws<InvalidDataException>(() => Ff7OpeningCredits.ReadLayout(textures, Words(0, 4), coordinates, rows, Words(steps), 2));
        Assert.Throws<InvalidDataException>(() => Ff7OpeningCredits.ReadLayout(textures, ranges, coordinates, rows, new byte[128], 2));

        static byte[] Words(params int[] values)
        {
            byte[] data = new byte[values.Length * sizeof(int)];
            for (int index = 0; index < values.Length; index++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(index * sizeof(int)), values[index]);
            }
            return data;
        }
    }

    [Fact]
    public void InstalledPagesUseSeparateLetterAndShadowTracksAndPermitRandomAccess()
    {
        Ff7OpeningCredits credits = Ff7OpeningCredits.Load(Game());
        Assert.Equal(0, credits.MusicStartMilliseconds);
        Assert.Equal(201148, credits.ExplosionStartMilliseconds);
        Assert.Empty(credits.Sample(-1));
        Assert.Empty(credits.Sample(2999));
        IReadOnlyList<Ff7OpeningCreditSprite> start = credits.Sample(3000);
        Assert.Equal(10, start.Count);
        Assert.Equal(640, start[5].X + start[5].Width);
        Assert.Equal(480, start[5].Y + start[5].Height);
        Assert.True(start[6].Shadow);
        Assert.True(start[8].Additive);
        Assert.Same(start[6].Texture, start[8].Texture);
        Assert.Equal(-543, start[6].X);
        Assert.Equal(736, start[8].X);
        Assert.Equal(-539, credits.Sample(3017)[6].X);
        Assert.Equal(736, credits.Sample(3017)[8].X);
        IReadOnlyList<Ff7OpeningCreditSprite> held = credits.Sample(7800);
        Assert.Equal((520f, 17f), (held[6].X, held[6].Y));
        Assert.Equal((375f, 82f), (held[7].X, held[7].Y));
        Assert.Equal((516f, 16f), (held[8].X, held[8].Y));
        Assert.Equal((374f, 80f), (held[9].X, held[9].Y));
        Assert.Equal(held[8].Y + held[8].Height, held[9].Y);
        Assert.Equal(held, credits.Sample(8300));
        Assert.True(credits.Sample(9000)[8].Opacity < held[8].Opacity);
        Assert.Equal(192, credits.Sample(9410)[6].SourceY);
        Assert.Equal(14, credits.Sample(131500).Count);
        Assert.Equal(39, credits.Sample(131500)[13].SourceHeight);
        Assert.Equal(141, credits.Sample(131500)[13].SourceY);
        Assert.Equal(72, credits.Sample(192000)[9].SourceHeight);
        Assert.NotEmpty(credits.Sample(credits.ExplosionStartMilliseconds - 1));
        Assert.Empty(credits.Sample(credits.ExplosionStartMilliseconds));
        Assert.Equal(start, credits.Sample(3000));
    }

    [Fact]
    public void ExplosionLogoAndCaptionHaveSeparateClocksAndTerminateTogetherWithTheMusic()
    {
        Ff7OpeningCredits credits = Ff7OpeningCredits.Load(Game());
        Assert.Empty(credits.SampleExplosion(-1));
        Assert.All(credits.SampleExplosion(0), part => Assert.Equal(0, part.Opacity));
        IReadOnlyList<Ff7OpeningCreditSprite> midway = credits.SampleExplosion(1000);
        Assert.Equal(5, midway.Count);
        Assert.All(midway, part => Assert.Equal(0.5f, part.Opacity));
        Assert.Empty(credits.SampleExplosion(Ff7OpeningCredits.ExplosionDurationMilliseconds));
        Assert.Empty(credits.SampleLogo(-1));
        Assert.Equal(5, credits.SampleLogo(2999).Count);
        IReadOnlyList<Ff7OpeningCreditSprite> logo = credits.SampleLogo(5000);
        Assert.Equal(7, logo.Count);
        Assert.Same(logo[2].Texture, logo[5].Texture);
        Assert.Same(logo[4].Texture, logo[6].Texture);
        Assert.Equal((128, 96, 128, 32), (logo[5].SourceX, logo[5].SourceY, logo[5].SourceWidth, logo[5].SourceHeight));
        Assert.Equal((288f, 408f, 192f, 32f), (logo[6].X, logo[6].Y, logo[6].Width, logo[6].Height));
        Assert.All(logo, part => Assert.Equal(1, part.Opacity));
        Assert.All(credits.SampleLogo(19200), part => Assert.InRange(part.Opacity, 0.4f, 0.6f));
        Assert.Equal(127, credits.LogoMusicVolume(19000));
        Assert.Equal(102, credits.LogoMusicVolume(19200));
        Assert.Equal(19427, credits.LogoDurationMilliseconds);
        Assert.Empty(credits.SampleLogo(credits.LogoDurationMilliseconds));
        Assert.Equal(0, credits.LogoMusicVolume(credits.LogoDurationMilliseconds));
    }

    [Fact]
    public void CreditAndDiscTextureAliasesRemainLazyAfterTheArchiveCloses()
    {
        Ff7Installation original = Game();
        string source = original.GetRequired(Ff7ResourceRole.Kernel).Path;
        int decoded = 0;
        PcTextureImage image = new(1, 1, new uint[] { 0xff124578u });
        Ff7Installation replacement = original.WithReplacements(new Dictionary<string, string>
        {
            ["cr/opback_a_00.dds"] = source,
            ["cr/name1_a_00.png"] = source,
            ["disc/ff7logo_d_00.dds"] = source
        }, decodeTexture: _ =>
        {
            decoded++;
            return image;
        });
        Ff7OpeningCredits credits = Ff7OpeningCredits.Load(replacement);
        IReadOnlyList<Ff7OpeningCreditSprite> page = credits.Sample(7800);
        IReadOnlyList<Ff7OpeningCreditSprite> logo = credits.SampleLogo(5000);
        Assert.Equal(0, decoded);
        Assert.Same(image, page[0].Texture.GetExternalImage());
        Assert.Null(page[1].Texture.GetExternalImage());
        Assert.Same(image, page[6].Texture.GetExternalImage());
        Assert.Same(image, logo[6].Texture.GetExternalImage());
        Assert.Null(logo[5].Texture.GetExternalImage());
        Assert.Equal(3, decoded);
    }

    private static Ff7Installation Game()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(directory), "Select original FFVII resources for the opening credits.");
        return Ff7Installation.Discover(directory!, "en");
    }
}
