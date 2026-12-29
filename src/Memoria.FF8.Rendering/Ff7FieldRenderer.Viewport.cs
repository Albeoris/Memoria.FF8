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
        if (bounds.CameraRight <= bounds.CameraLeft)
        {
            throw new InvalidDataException("FFVII widescreen presentation requires ordered horizontal camera bounds.");
        }

        FieldCameraMotion motion = frame.CameraMotion ?? new FieldCameraMotion(frame.CameraOffsetPixels);
        FieldViewport viewport = FieldViewport.Track(width, width * 0.5f, scale, bounds.CameraLeft, bounds.CameraRight, motion);
        Vector2 correction = new(viewport.Shift, 0);
        viewportLeft = viewport.Left;
        viewportRight = viewport.Right;
        return frame with
        {
            CameraOffsetPixels = frame.CameraOffsetPixels + correction,
            PlayerPointer = frame.PlayerPointer is { } pointer ? pointer with { Position = pointer.Position + correction } : null
        };
    }
}
