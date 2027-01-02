using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class SceneFeedbackTests
{
    [Theory]
    [InlineData(false, false, 124)]
    [InlineData(false, true, 131)]
    [InlineData(true, false, 186)]
    public void EncounterSoundFiresOnceBeforeTheFirstFeedbackFrame(bool world, bool dialog, int duration)
    {
        using Ff9BattleSwirl transition = new(true, world, dialog, false);
        int sounds = 0;
        for (int tick = 0; tick < duration; tick++)
        {
            Assert.False(transition.Complete);
            transition.Advance();
            Assert.Equal(transition.Frame >= (world ? 26 : 39), transition.MusicDue);
            if (transition.SoundDue)
            {
                Assert.Equal(0, transition.Frame);
                sounds++;
            }
        }
        Assert.Equal(1, sounds);
        Assert.True(transition.Complete);
    }

    [Fact]
    public void EncounterFeedbackMatchesAcrossDrawRatesAndUsesTheSelectedEncounterType()
    {
        using GpuTestDevice gpu = new();
        using SpriteBatch batch = new(gpu.Device);
        using Texture2D source = new(gpu.Device, 200, 112);
        Color[] pattern = new Color[source.Width * source.Height];
        for (int i = 0; i < pattern.Length; i++)
        {
            pattern[i] = new Color(40, i % 23, i / source.Width, 255);
        }
        source.SetData(pattern);
        using RenderTarget2D output = gpu.CreateTarget(220, 130);
        gpu.Device.SetRenderTarget(output);
        Color[] random = Render(true, true);
        Color[] script = Render(false, true);
        Assert.False(script.AsSpan().SequenceEqual(random));
        Assert.True(random.AsSpan().SequenceEqual(Render(true, false)));
        Assert.True(script.AsSpan().SequenceEqual(Render(false, false)));

        Color[] Render(bool encounter, bool drawEachFrame)
        {
            using Ff9BattleSwirl entry = new(encounter, false, false, true);
            for (int i = 0; i < 21; i++)
            {
                entry.Advance();
                if (drawEachFrame)
                {
                    Color[] pixels = Read();
                    if (entry.Frame == 1)
                    {
                        Assert.Equal(Color.Black, pixels[0]);
                        Assert.InRange(pixels[160 * 56 + 80].R, 43, 45);
                    }
                }
            }
            Color[] final = Read();
            Assert.True(final.AsSpan().SequenceEqual(Read()));
            return final;

            Color[] Read()
            {
                Texture2D image = entry.Image(gpu.Device, batch, source, new System.Numerics.Vector2(80, 65));
                Assert.Equal((160, 112), (image.Width, image.Height));
                Assert.Same(output, Assert.Single(gpu.Device.GetRenderTargets()).RenderTarget);
                Color[] pixels = new Color[image.Width * image.Height];
                image.GetData(pixels);
                return pixels;
            }
        }
    }

    [Fact]
    public void SeventhGameRetainsItsOwnTransformAndFreezesTheSourceUntilBlack()
    {
        using GpuTestDevice gpu = new();
        using SpriteBatch batch = new(gpu.Device);
        using RenderTarget2D target = gpu.CreateTarget(160, 120);
        using Texture2D pixel = new(gpu.Device, 1, 1);
        pixel.SetData(new[] { Color.White });
        using Ff7BattleSwirl entry = new();
        int calls = 0;
        Color[] first = Draw();
        Assert.True(entry.Advance(TimeSpan.FromSeconds(0.2)));
        Color[] rotated = Draw();
        Assert.False(first.AsSpan().SequenceEqual(rotated));
        Assert.True(rotated.AsSpan().SequenceEqual(Draw()));
        for (int i = 0; i < 14 && !entry.Complete; i++)
        {
            entry.Advance(TimeSpan.FromSeconds(0.25));
        }
        Assert.True(entry.Complete);
        Assert.All(Draw(), pixel => Assert.Equal(Color.Black, pixel));
        Assert.Equal(1, calls);

        Color[] Draw()
        {
            gpu.Device.SetRenderTarget(target);
            entry.Draw(gpu.Device, batch, target.Bounds, _ =>
            {
                calls++;
                gpu.Device.Clear(new Color(80, 150, 200));
                batch.Begin();
                batch.Draw(pixel, new Rectangle(37, 22, 65, 40), Color.White);
                batch.End();
            });
            return GpuTestDevice.Read(target);
        }
    }
}
