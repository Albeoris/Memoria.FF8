using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FieldSideBarBlurTests
{
    [Fact]
    public void The_graphics_menu_persists_blur_and_older_configs_default_to_black()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{}");
            UiPreferences preferences = UiPreferences.Load(path);
            Assert.False(preferences.BlurFieldSideBars);
            MenuData data = new();
            data.Settings["Field side bars"] = "Black";
            data.SupportedActions.Add("config:Field side bars");
            MenuController menu = new(() => data, action =>
            {
                preferences = preferences.WithInstallationSetting(action.SubjectId, action.Value, activeGame: true);
                preferences.Save(path);
                data.Settings[action.SubjectId] = action.Value;
            });
            menu.Open("config-graphics");
            menu.SelectEntry("config-graphics", "Field side bars");
            menu.Navigate(MenuInput.Right);
            Assert.True(UiPreferences.Load(path).BlurFieldSideBars);
            menu.Navigate(MenuInput.Left);
            Assert.False(UiPreferences.Load(path).BlurFieldSideBars);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Destinations_follow_asymmetric_clipping_and_preserve_horizontal_bars()
    {
        Rectangle output = new(7, 11, 150, 100);
        var (left, right) = FieldSideBarBlur.GetDestinations(new PixelBounds(0, 5, 80, 40), 100, 50, output);
        Assert.Equal(new Rectangle(7, 21, 0, 80), left);
        Assert.Equal(new Rectangle(127, 21, 30, 80), right);

        (left, right) = FieldSideBarBlur.GetDestinations(new PixelBounds(0, 0, 100, 50), 100, 50, output);
        Assert.Equal(0, left.Width);
        Assert.Equal(0, right.Width);
    }

    [Theory]
    [InlineData(128, 96)]
    [InlineData(321, 241)]
    public void Each_bar_blurs_its_own_edge_and_leaves_the_scene_intact(int width, int height)
    {
        Assert.SkipUnless(GraphicsHostReadiness.Backend == "Direct3D11", "This check uses the offscreen Direct3D11 device.");
        using GpuTestDevice host = new();
        using SpriteBatch batch = new(host.Device);
        using FieldSideBarBlur blur = new(host.Device);
        using Texture2D scene = new(host.Device, 128, 96);
        using RenderTarget2D output = host.CreateTarget(width, height);
        PixelBounds content = new(16, 8, 96, 80);
        Color[] pixels = new Color[scene.Width * scene.Height];
        Array.Fill(pixels, Color.Black);
        for (int y = content.Y; y < content.Y + content.Height; y++)
        {
            int value = y % 2 == 0 ? 80 : 240;
            for (int x = content.X; x < content.X + content.Width; x++)
            {
                pixels[y * scene.Width + x] = x < scene.Width / 2 ? new Color(value, 0, 0, 255) : new Color(0, 0, value, 255);
            }
        }
        scene.SetData(pixels);
        Rectangle frame = new(0, 0, output.Width, output.Height);
        var (left, right) = FieldSideBarBlur.GetDestinations(content, scene.Width, scene.Height, frame, linearSampling: true);
        host.Device.SetRenderTarget(output);
        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.Draw(scene, frame, Color.White);
        batch.End();
        Color[] baseline = GpuTestDevice.Read(output);

        host.Device.SetRenderTarget(output);
        Viewport inset = new(3, 5, width - 10, height - 12);
        host.Device.Viewport = inset;
        blur.Prepare(batch, scene, content, left: true, right: true);
        Assert.Equal(inset, host.Device.Viewport);
        host.Device.Viewport = new Viewport(frame);
        batch.Begin(samplerState: SamplerState.LinearClamp);
        batch.Draw(scene, frame, Color.White);
        blur.Draw(batch, left, right);
        batch.End();

        Color[] result = GpuTestDevice.Read(output);
        for (int y = 0; y < output.Height; y++)
        {
            for (int x = 0; x < output.Width; x++)
            {
                Color pixel = result[y * output.Width + x];
                Color original = baseline[y * output.Width + x];
                if (left.Contains(x, y))
                {
                    Assert.Equal(Color.Black, original);
                    Assert.InRange(pixel.R, 105, 205);
                    Assert.Equal(0, pixel.B);
                }
                else if (right.Contains(x, y))
                {
                    Assert.Equal(Color.Black, original);
                    Assert.InRange(pixel.B, 105, 205);
                    Assert.Equal(0, pixel.R);
                }
                else
                {
                    Assert.Equal(original, pixel);
                }
            }
        }
    }
}
