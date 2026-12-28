using Memoria.FF8.TitleScene;
using Microsoft.Xna.Framework;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9TitleGraphicsTests
{
    [Fact]
    public void UltrawideSkyContinuesAcrossTheCrystalWithoutReflection()
    {
        using GpuTestDevice gpu = new();
        using TitleSceneRenderer scene = new(gpu.Device, TitleSceneStyle.FinalFantasyIX);
        using var target = gpu.CreateTarget(3440, 1440);
        gpu.Device.SetRenderTarget(target);
        scene.Draw(target.Bounds, 2);
        Color[] pixels = GpuTestDevice.Read(target);

        // Stay in the clear sky above the crystal, inside the two streams of dust.
        int rows = target.Height / 16;
        int offset = target.Width / 32;
        int centerChange = 0;
        int sideChange = 0;
        for (int y = 0; y < rows; y++)
        {
            int center = y * target.Width + target.Width / 2;
            centerChange += Math.Abs(pixels[center - 2].B - pixels[center + 1].B);
            sideChange += Math.Abs(pixels[center - 1 - offset].B - pixels[center + offset].B);
        }

        Assert.True(centerChange < rows, $"Blue level jumped by {centerChange / (double)rows:F2} on average across the center.");
        Assert.True(sideChange > rows, "The sky on opposite sides of the crystal must have distinct cloud detail.");
    }

    [Fact]
    public void MistAndCrystalAdvanceIndependentlyOfGameStateAndRewindExactly()
    {
        using GpuTestDevice gpu = new();
        using TitleSceneRenderer scene = new(gpu.Device, TitleSceneStyle.FinalFantasyIX);
        using var target = gpu.CreateTarget(1280, 720);

        Color[] Render(double seconds)
        {
            gpu.Device.SetRenderTarget(target);
            scene.Draw(target.Bounds, seconds);
            return GpuTestDevice.Read(target);
        }

        Color[] first = Render(0);
        Color[] later = Render(2);
        Assert.True(first.AsSpan().SequenceEqual(Render(0)));
        Assert.True(Changes(new Rectangle(545, 65, 165, 295)) > 4000, "The central crystal must catch the moving light.");
        Assert.True(Changes(new Rectangle(114, 165, 133, 34)) > 140, "The propellers must move above the hull.");
        Assert.True(Changes(new Rectangle(130, 222, 110, 63)) > 700, "The hull must ride the mist.");
        Assert.True(Changes(new Rectangle(270, 264, 96, 66)) > 400, "The near mist must advance.");
        Assert.True(Changes(new Rectangle(50, 20, 200, 125)) > 1000, "Clouds must move above the airship.");
        Assert.True(Changes(new Rectangle(310, 24, 200, 156), goldOnly: true) > 5, "Golden particles must travel between the ship and the crystal.");
        Assert.True(Changes(new Rectangle(0, 495, 1280, 70)) == 0, "Keep the choice area clear.");
        Assert.True(first[116 * 1280 + 1141].B > 180, "The tower beacon must remain on the right.");

        Color[] beforeWrap = Render(1024 - 0.001);
        Color[] afterWrap = Render(1024 + 0.001);
        long totalChange = 0;
        for (int i = 0; i < first.Length; i++)
        {
            totalChange += Math.Abs(beforeWrap[i].B - afterWrap[i].B);
        }
        Assert.InRange((double)totalChange / first.Length, 0, 1);

        int Changes(Rectangle area, bool goldOnly = false)
        {
            int changes = 0;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                for (int x = area.Left; x < area.Right; x++)
                {
                    int i = y * target.Width + x;
                    int difference = Math.Abs(first[i].R - later[i].R) + Math.Abs(first[i].G - later[i].G) + Math.Abs(first[i].B - later[i].B);
                    if (difference > 24 && (!goldOnly || first[i].R > first[i].B + 15))
                    {
                        changes++;
                    }
                }
            }
            return changes;
        }
    }

    [Fact]
    public void TravellingSwellHasBoundedPitchAndHeaveAtTheHull()
    {
        float lowest = float.MaxValue;
        float highest = float.MinValue;
        for (int frame = 0; frame < 60 * 360; frame++)
        {
            double seconds = frame / 60d;
            float stern = PrimaVistaMotion.WaveHeight(-64, seconds);
            float bow = PrimaVistaMotion.WaveHeight(64, seconds);
            Assert.InRange(MathF.Abs(MathF.Atan2(bow - stern, 128)), 0, MathF.PI / 45);
            float heave = (stern + bow) / 2;
            lowest = MathF.Min(lowest, heave);
            highest = MathF.Max(highest, heave);
        }
        Assert.InRange(lowest, -10, -9);
        Assert.InRange(highest, 9, 10);
    }
}
