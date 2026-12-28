using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7FieldRenderer
{
    private float viewportLeft;
    private float viewportRight;

    public PixelBounds GetContentBounds(int height)
    {
        return FieldViewport.Pixels(new Vector4(viewportLeft, 0, viewportRight, height));
    }

    private Ff7FieldRenderFrame PrepareViewport(int width, int height, Ff7FieldRenderFrame frame)
    {
        viewportLeft = 0;
        viewportRight = width;
        float scale = height / 240f;
        if (width <= 320 * scale || frame.MovieActive)
        {
            return frame;
        }

        PcFieldTriggers bounds = field.Triggers;
        float imageWidth = (bounds.CameraRight - bounds.CameraLeft) * scale;
        if (imageWidth <= 0)
        {
            throw new InvalidDataException("FFVII widescreen presentation requires ordered horizontal camera bounds.");
        }

        float imageLeft = (width - 320 * scale) / 2 + (160 + bounds.CameraLeft + frame.CameraOffsetPixels.X) * scale;
        FieldViewport viewport = FieldViewport.Place(width, imageLeft, imageWidth);
        Vector2 correction = new(viewport.Shift / scale, 0);
        viewportLeft = viewport.Left;
        viewportRight = viewport.Right;
        return frame with
        {
            CameraOffsetPixels = frame.CameraOffsetPixels + correction,
            PlayerPointer = frame.PlayerPointer is { } pointer ? pointer with { Position = pointer.Position + correction } : null
        };
    }
}
