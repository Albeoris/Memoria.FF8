using System.Numerics;

namespace Memoria.FF9.Formats;

public sealed record FieldCamera(int Width, int Height, int FocalLength, int CenterX, int CenterY, int MinX, int MaxX, int MinY, int MaxY, int DepthOffset, Matrix4x4 WorldToCamera)
{
    // Both the field table and the movie sectors start with this 36-byte projection.
    internal static FieldCamera ReadProjection(ReadOnlySpan<byte> camera, int width, int height)
    {
        // Transpose the packed Q12 rotation for System.Numerics row-vector transforms.
        Matrix4x4 transform = new(
            camera.I16(2) / 4096f, camera.I16(8) / 4096f, camera.I16(14) / 4096f, 0,
            camera.I16(4) / 4096f, camera.I16(10) / 4096f, camera.I16(16) / 4096f, 0,
            camera.I16(6) / 4096f, camera.I16(12) / 4096f, camera.I16(18) / 4096f, 0,
            camera.I32(20), camera.I32(24), camera.I32(28), 1);
        return new FieldCamera(width, height, camera.U16(0), camera.I16(32), camera.I16(34), 0, 0, 0, 0, 0, transform);
    }

    // BGI coordinates and full-camera logical pixels both use positive Y down.
    public bool TryProject(Vector3 worldPosition, out Vector3 projected)
    {
        Vector3 view = Vector3.Transform(worldPosition, WorldToCamera);
        if (view.Z <= 0)
        {
            projected = default;
            return false;
        }

        float scale = FocalLength / view.Z;
        projected = new Vector3(Width / 2f + CenterX + view.X * scale, Height / 2f + CenterY + view.Y * scale, view.Z);
        return true;
    }
}

public enum FieldBlend
{
    Normal,
    Alpha,
    Add,
    Subtract,
    AddQuarter
}

public readonly record struct FieldSprite(int AtlasIndex, int X, int Y, int Depth, FieldBlend Blend, uint TexturePage, uint TextureRegion);

public readonly record struct OverlayPosition(int X, int Y, int Depth);

public sealed record FieldOverlay(int CameraIndex, int Flags, int Width, int Height, int X, int Y, int Depth, int ScrollX, int ScrollY, int Viewport, IReadOnlyList<FieldSprite> Sprites)
{
    public OverlayPosition Origin { get; init; } = new(X, Y, Depth);
    public IReadOnlyList<FieldSprite>? SeparateSprites { get; init; }
    public int MinX { get; init; } = short.MinValue;
    public int MaxX { get; init; } = short.MaxValue;
    public int MinY { get; init; } = short.MinValue;
    public int MaxY { get; init; } = short.MaxValue;
    public bool OffsetAlongX { get; init; }
    public bool IsVisible => (Flags & 2) != 0;
}

public readonly record struct FieldAnimationFrame(int OverlayIndex, int Wait);
public sealed record FieldAnimation(int CameraIndex, int Flags, int StartFrame, int Rate, int Counter, IReadOnlyList<FieldAnimationFrame> Frames);
public readonly record struct FieldLight(Vector3 Position, byte Red, byte Green, byte Blue, int CameraIndex);

public sealed record FieldBackground(int X, int Y, int Depth, int DepthShift, IReadOnlyList<FieldCamera> Cameras, IReadOnlyList<FieldOverlay> Overlays, IReadOnlyList<FieldAnimation> Animations, IReadOnlyList<FieldLight> Lights)
{
    // The overlay register wraps as a word. Its transform uses the signed
    // local coordinate before inheriting the scene origin and tile offsets.
    public int OverlayDepth(int register) => Depth + unchecked((short)register);

    public static FieldBackground Parse(ReadOnlySpan<byte> data)
    {
        FieldData field = new(data, 52);
        ReadOnlySpan<byte> header = field.Header;
        FieldCamera[] cameras = ReadCameras(field, header.I32(24), header.U16(10));
        FieldOverlay[] overlays = ReadOverlays(field, header.I32(16), header.U16(6), cameras.Length);
        FieldAnimation[] animations = ReadAnimations(field, header.I32(12), header.U16(4), cameras.Length, overlays.Length);
        FieldLight[] lights = ReadLights(field, header.I32(20), header.U16(8), cameras.Length);
        return new FieldBackground(header.I16(36), header.I16(38), header.I16(30), header.U16(2), cameras, overlays, animations, lights);
    }

    private static FieldCamera[] ReadCameras(FieldData field, int offset, int count)
    {
        if (count == 0)
        {
            throw new InvalidDataException("A field background requires at least one camera.");
        }

        ReadOnlySpan<byte> table = field.Table(offset, count, 52);
        FieldCamera[] cameras = new FieldCamera[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> camera = table.Slice(i * 52, 52);
            int width = camera.I16(36);
            int height = camera.I16(38);
            if (width <= 0 || height <= 0)
            {
                throw new InvalidDataException($"Invalid field camera dimensions {width}×{height}.");
            }

            cameras[i] = FieldCamera.ReadProjection(camera, width, height) with
            {
                MinX = camera.I16(40),
                MaxX = camera.I16(42),
                MinY = camera.I16(44),
                MaxY = camera.I16(46),
                DepthOffset = camera.I32(48)
            };
        }

        return cameras;
    }

    private static FieldOverlay[] ReadOverlays(FieldData field, int offset, int count, int cameraCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 56);
        FieldOverlay[] overlays = new FieldOverlay[count];
        int atlasIndex = 0;
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> overlay = table.Slice(i * 56, 56);
            int camera = FieldNumbers.Index(overlay[36], cameraCount, "overlay camera");
            int spriteCount = overlay.U16(38);
            ReadOnlySpan<byte> locations = field.Table(overlay.I32(40), spriteCount, 4);
            ReadOnlySpan<byte> parameters = field.Table(overlay.I32(44), spriteCount, 8);
            FieldSprite[] sprites = new FieldSprite[spriteCount];
            for (int j = 0; j < spriteCount; j++)
            {
                int position = locations.I32(j * 4);
                uint page = (uint)parameters.I32(j * 8);
                uint region = (uint)parameters.I32(j * 8 + 4);
                FieldBlend blend = (region & (1u << 28)) == 0 ? FieldBlend.Normal : FieldBlend.Alpha + (int)(page >> 22 & 3);
                sprites[j] = new FieldSprite(atlasIndex++, position >>> 22, position >> 12 & 1023, position & 4095, blend, page, region);
            }

            overlays[i] = new FieldOverlay(camera, overlay[0], overlay.U16(4), overlay.U16(6), overlay.I16(12), overlay.I16(14), overlay.U16(1) & 4095, overlay.I16(28), overlay.I16(30), overlay[37] >> 1, sprites)
            {
                Origin = new OverlayPosition(overlay.I16(8), overlay.I16(10), overlay.U16(2) >> 4),
                OffsetAlongX = (overlay[37] & 1) != 0,
                MinX = overlay.I16(16),
                MaxX = overlay.I16(18),
                MinY = overlay.I16(20),
                MaxY = overlay.I16(22)
            };
        }

        return overlays;
    }

    private static FieldAnimation[] ReadAnimations(FieldData field, int offset, int count, int cameraCount, int overlayCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 16);
        FieldAnimation[] animations = new FieldAnimation[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> animation = table.Slice(i * 16, 16);
            int camera = FieldNumbers.Index(animation[4], cameraCount, "animation camera");
            int frameCount = animation.I32(0) >>> 8;
            ReadOnlySpan<byte> sequence = field.Table(animation.I32(12), frameCount, 2);
            FieldAnimationFrame[] frames = new FieldAnimationFrame[frameCount];
            for (int j = 0; j < frameCount; j++)
            {
                int target = FieldNumbers.Index(sequence[j * 2], overlayCount, "animation overlay");
                frames[j] = new FieldAnimationFrame(target, (sbyte)sequence[j * 2 + 1]);
            }

            animations[i] = new FieldAnimation(camera, animation[0], animation.I32(4) >>> 8, animation.I16(8), animation.U16(10), frames);
        }

        return animations;
    }

    private static FieldLight[] ReadLights(FieldData field, int offset, int count, int cameraCount)
    {
        ReadOnlySpan<byte> table = field.Table(offset, count, 12);
        FieldLight[] lights = new FieldLight[count];
        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> light = table.Slice(i * 12, 12);
            lights[i] = new FieldLight(light.Position(0), light[8], light[9], light[10], FieldNumbers.Index(light[11], cameraCount, "light camera"));
        }

        return lights;
    }
}
