using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

/// <summary>Presentation only. The native camera, its visibility decisions and its collision history stay with the movement callback.</summary>
internal sealed class WorldOrbitProjection(Func<int, WorldSegment> readSegment)
{
    private const float RadiansPerUnit = MathF.Tau / 4096;
    private const int TargetHeight = 256;
    private const int Clearance = 64;

    internal WorldCamera Apply(WorldCamera camera, Vector3 position, int yaw, WorldOrbitCamera orbit)
    {
        int distance = (int)MathF.Round(-(camera.NativeOffsetZ ?? WorldSkyProjection.FootOffsetZ) * orbit.Zoom);
        // Keep the feet at or above their normal screen position as the camera moves closer.
        int shoulder = -(camera.NativeOffsetY ?? -341);
        if (orbit.Zoom < 1)
        {
            shoulder = Math.Max(0, (int)MathF.Round((shoulder + TargetHeight) * orbit.Zoom) - TargetHeight);
        }
        camera = camera with
        {
            Heading = yaw * RadiansPerUnit,
            TargetPosition = position + Vector3.UnitY * TargetHeight,
            NativeOffsetY = -shoulder,
            NativeOffsetZ = -distance,
            Distance = distance / 16f,
            Orbit = this
        };
        return Resolve(camera, position, orbit.Pitch);
    }

    internal WorldCamera Resolve(WorldCamera camera, Vector3 position, float pitch)
    {
        Vector3 target = camera.TargetPosition!.Value;
        Vector3 direction = new(-MathF.Sin(camera.Heading), 0, MathF.Cos(camera.Heading));
        float distance = -camera.NativeOffsetZ!.Value;
        float shoulder = -camera.NativeOffsetY!.Value;
        float tilt = MathF.Atan2(shoulder, distance);
        float elevation = tilt - pitch * RadiansPerUnit;
        float reach = MathF.Sqrt(distance * distance + shoulder * shoulder) * MathF.Cos(elevation);
        float safeElevation = ClearTerrain(target, direction, reach, elevation);
        if (safeElevation > elevation)
        {
            pitch = (tilt - safeElevation) / RadiansPerUnit;
        }
        return camera with
        {
            NativePitch = (short)MathF.Round(pitch),
            ScriptedFrame = camera.FootFrame(position, pitch),
            PreviousParticleProjection = null,
            ParticleProjectionBlend = 1
        };
    }

    // Native particle corners use X right, Y down and Z forward. The packet builder
    // can retain that convention with the sampled camera-space center as translation.
    internal static void ParticleView(WorldCameraFrame frame, Span<short> view)
    {
        static void Write(Span<short> row, Vector3 axis)
        {
            row[0] = (short)MathF.Round(axis.X * 4096);
            row[1] = (short)MathF.Round(-axis.Y * 4096);
            row[2] = (short)MathF.Round(-axis.Z * 4096);
        }
        Write(view, Vector3.Cross(frame.Forward, frame.Up));
        Write(view[3..], -frame.Up);
        Write(view[6..], frame.Forward);
    }

    internal static Vector3 ParticleCenter(WorldCameraFrame frame, Vector3 position)
    {
        Vector3 relative = new(WorldAssets.Wrap(position.X - frame.Eye.X, WorldAssets.Columns * WorldAssets.SegmentUnits), -position.Y - frame.Eye.Y, WorldAssets.Wrap(position.Z - frame.Eye.Z, WorldAssets.Rows * WorldAssets.SegmentUnits));
        relative.Y = -WorldTerrainCurvature.PresentationHeight(position.Y, Vector3.Dot(relative, frame.Forward)) - frame.Eye.Y;
        return new Vector3(Vector3.Dot(relative, Vector3.Cross(frame.Forward, frame.Up)), -Vector3.Dot(relative, frame.Up), Vector3.Dot(relative, frame.Forward));
    }

    private float ClearTerrain(Vector3 target, Vector3 direction, float reach, float elevation)
    {
        // Work in the same unwrapped image as the actor. Only the segment lookup wraps.
        const int size = WorldAssets.SegmentUnits;
        const int columns = WorldAssets.Columns;
        const int rows = WorldAssets.Rows;
        Vector3 end = target + direction * reach;
        int left = (int)MathF.Floor(MathF.Min(target.X, end.X) / size) + columns / 2;
        int right = (int)MathF.Floor(MathF.Max(target.X, end.X) / size) + columns / 2;
        int top = (int)MathF.Floor(MathF.Min(target.Z, end.Z) / size) + rows / 2;
        int bottom = (int)MathF.Floor(MathF.Max(target.Z, end.Z) / size) + rows / 2;
        for (int row = top; row <= bottom; row++)
        {
            for (int column = left; column <= right; column++)
            {
                int x = (column + columns) % columns;
                int z = (row + rows) % rows;
                WorldSegment segment = readSegment(z * columns + x);
                Vector3 origin = target - new Vector3((column - x) * size, 0, (row - z) * size);
                foreach (WorldTriangle triangle in segment.Triangles)
                {
                    if (MathF.Max(triangle.A.Y, MathF.Max(triangle.B.Y, triangle.C.Y)) + Clearance <= target.Y)
                    {
                        continue;
                    }
                    elevation = MathF.Max(elevation, RequiredElevation(triangle.A - origin, triangle.B - origin, triangle.C - origin, direction, reach));
                }
            }
        }
        return elevation;
    }

    // Slice each triangle by the vertical plane through the arm. Height is linear on
    // the resulting segment, so checking its clipped ends also catches narrow ridges.
    private static float RequiredElevation(Vector3 a, Vector3 b, Vector3 c, Vector3 direction, float reach)
    {
        float sideA = a.X * direction.Z - a.Z * direction.X;
        float sideB = b.X * direction.Z - b.Z * direction.X;
        float sideC = c.X * direction.Z - c.Z * direction.X;
        if ((sideA < 0 && sideB < 0 && sideC < 0) || (sideA > 0 && sideB > 0 && sideC > 0))
        {
            return 0;
        }
        // Put the vertex on the other side of the plane first.
        if (sideA * sideB > 0 || sideA == 0 && sideB * sideC < 0)
        {
            (a, c) = (c, a);
            (sideA, sideC) = (sideC, sideA);
        }
        else if (sideA * sideC > 0)
        {
            (a, b) = (b, a);
            (sideA, sideB) = (sideB, sideA);
        }
        Vector3 start = sideA == sideB ? b : Vector3.Lerp(a, b, sideA / (sideA - sideB));
        Vector3 end = sideA == sideC ? c : Vector3.Lerp(a, c, sideA / (sideA - sideC));
        float near = Vector3.Dot(start, direction);
        float far = Vector3.Dot(end, direction);
        if (near > far)
        {
            (near, far) = (far, near);
            (start, end) = (end, start);
        }
        if (far <= 0 || near > reach)
        {
            return 0;
        }
        float height = start.Y + Clearance;
        float endHeight = end.Y + Clearance;
        if (far > reach)
        {
            endHeight = height + (endHeight - height) * (reach - near) / (far - near);
            far = reach;
        }
        float first = near > 0 && height > 0 ? MathF.Atan2(height, near) : 0;
        float last = endHeight > 0 ? MathF.Atan2(endHeight, far) : 0;
        return MathF.Max(first, last);
    }
}
