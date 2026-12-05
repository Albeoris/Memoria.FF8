using Memoria.FF8.Runtime;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class FpsOverlayLayoutTests
{
    [Fact]
    public void OverlayPixelsMatchFreshLayoutAfterLabelViewportAndFontChanges()
    {
        using GpuTestDevice device = new();
        using SystemTextRenderer text = new(device.Device);
        using SpriteBatch batch = new(device.Device);
        using RenderTarget2D target = device.CreateTarget(640, 480);
        using Texture2D pixel = new(device.Device, 1, 1);
        pixel.SetData(new[] { Color.White });
        FpsOverlayLayout layout = new();
        Rectangle full = new(0, 0, target.Width, target.Height);
        const string first = "FPS: 119.4 | Changes/s: 72.3";
        const string next = "FPS: 59.6 | Changes/s: 36.0";
        Compare(first, full);
        Compare(next, full);
        Rectangle resized = new(30, 20, 430, 340);
        Compare(next, resized);
        text.FontFamily = "Arial";
        Compare(next, resized);

        void Compare(string label, Rectangle bounds)
        {
            float scale = ViewportLayout.UiScale(bounds.Width, bounds.Height);
            float margin = 8 * scale;
            float fontSize = 16 * scale;
            Vector2 size = text.MeasureWrapped(label, fontSize, float.PositiveInfinity);
            Vector2 position = new(bounds.Right - size.X - margin * 2, bounds.Top + margin);
            Rectangle background = new((int)(position.X - margin), (int)position.Y, (int)MathF.Ceiling(size.X + margin * 2), (int)MathF.Ceiling(size.Y));
            Color[] expected = Render(label, new(fontSize, position, background));
            Assert.Contains(expected, color => color != Color.CornflowerBlue);
            Assert.Equal(expected, Render(label, layout.Resolve(label, bounds, text)));
            Assert.Equal(expected, Render(label, layout.Resolve(label, bounds, text)));
        }

        Color[] Render(string label, FpsLabelPlacement placement)
        {
            device.Device.SetRenderTarget(target);
            device.Device.Clear(Color.CornflowerBlue);
            batch.Begin(samplerState: SamplerState.LinearClamp);
            batch.Draw(pixel, placement.Background, Color.Black * 0.75f);
            text.Draw(batch, label, placement.FontSize, placement.Position, Color.White);
            batch.End();
            return GpuTestDevice.Read(target);
        }
    }
}
