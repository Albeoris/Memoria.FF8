using System.Collections.Immutable;
using System.Numerics;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

public sealed record BattleVisualTriangle(Vector3 A, Vector3 B, Vector3 C, NativeBattleForeignSurface Surface, bool DoubleSided, bool Transparent);
public sealed record BattleVisualSample(IEnumerable<BattleVisualTriangle> Triangles, Matrix4x4? WeaponSocket = null, Matrix4x4? NativeGrip = null);
public delegate BattleVisualSample BattleVisualPose(ImmutableArray<NativeBattleActionMatrix> nativeBones, int slot, int frame, int frameCount);

public sealed partial record NativeBattleGraphicsResource
{
    [JsonIgnore]
    public BattleVisualPose? VisualBody { get; init; }
    [JsonIgnore]
    public BattleVisualPose? VisualWeapon { get; init; }
    [JsonIgnore]
    internal bool UsesBodyVisualSlots { get; init; } = true;
    [JsonIgnore]
    internal bool UsesWeaponVisualSlots { get; init; } = true;
}

public sealed partial record NativeBattleStageSource
{
    [JsonIgnore]
    public IReadOnlyList<BattleVisualTriangle>? VisualStage { get; init; }
}

/// <summary>Builds a presentation command stream after the physical ordering table has executed.</summary>
internal sealed class BattleVisualGeometry
{
    private readonly List<(NativeBattlePrimitiveReference Start, int End)> ranges = [];
    private readonly List<(byte Pass, NativeBattleLogicalCommand Command)> polygons = [];
    private readonly record struct Corner(Vector3 Position, Vector2 Uv, Vector4 Color);

    internal void Hide(NativeBattlePrimitiveReference start, int end)
    {
        if (end > start.ByteOffset)
        {
            ranges.Add((start, end));
        }
    }

    internal void Draw(IEnumerable<BattleVisualTriangle> triangles, NativeBattleActionMatrix basis, NativeBattleCameraProjection projection, uint color, string? actor, NativeBattlePilotVisualIdentity identity, Matrix4x4? attachment = null)
    {
        Matrix4x4 camera = (attachment ?? Matrix4x4.Identity) * NativeBattlePilotVisualGeometry.ViewMatrix(basis);
        float focal = projection.FocalLength ?? throw new InvalidDataException("A battle visual requires the active projection.");
        float near = Math.Max(1, focal / 2);
        bool worldPose = NativeBattlePilotVisualGeometry.CanCaptureWorld(projection);
        Span<Corner> input = stackalloc Corner[3];
        Span<Corner> clipped = stackalloc Corner[4];
        int ordinal = 0;
        foreach (BattleVisualTriangle triangle in triangles)
        {
            Vector3 a = Vector3.Transform(triangle.A, camera);
            Vector3 b = Vector3.Transform(triangle.B, camera);
            Vector3 c = Vector3.Transform(triangle.C, camera);
            int face = checked(ordinal++ * 2);
            if (a.Z >= near && b.Z >= near && c.Z >= near)
            {
                Emit(a, b, c, face, triangle, triangle.Surface, false);
                continue;
            }
            input[0] = new(a, triangle.Surface.Uv[0], triangle.Surface.Colors[0]);
            input[1] = new(b, triangle.Surface.Uv[1], triangle.Surface.Colors[1]);
            input[2] = new(c, triangle.Surface.Uv[2], triangle.Surface.Colors[2]);
            int count = 0;
            Corner previous = input[2];
            foreach (Corner current in input)
            {
                if ((previous.Position.Z >= near) != (current.Position.Z >= near))
                {
                    float t = (near - previous.Position.Z) / (current.Position.Z - previous.Position.Z);
                    clipped[count++] = new(Vector3.Lerp(previous.Position, current.Position, t), Vector2.Lerp(previous.Uv, current.Uv, t), Vector4.Lerp(previous.Color, current.Color, t));
                }
                if (current.Position.Z >= near)
                {
                    clipped[count++] = current;
                }
                previous = current;
            }
            for (int corner = 1; corner + 1 < count; corner++)
            {
                Corner x = clipped[0];
                Corner y = clipped[corner];
                Corner z = clipped[corner + 1];
                NativeBattleForeignSurface surface = new(triangle.Surface.Material, [x.Uv, y.Uv, z.Uv], [x.Color, y.Color, z.Color]);
                Emit(x.Position, y.Position, z.Position, face + corner - 1, triangle, surface, true);
            }
        }

        void Emit(Vector3 a, Vector3 b, Vector3 c, int face, BattleVisualTriangle triangle, NativeBattleForeignSurface surface, bool clippedFace)
        {
            BattleSceneScreenPoint pa = Project(a);
            BattleSceneScreenPoint pb = Project(b);
            BattleSceneScreenPoint pc = Project(c);
            double signedArea = ((double)pb.X - pa.X) * ((double)pc.Y - pa.Y) - ((double)pb.Y - pa.Y) * ((double)pc.X - pa.X);
            if (signedArea == 0 || !triangle.DoubleSided && signedArea < 0)
            {
                return;
            }
            const byte opcode = 0x20;
            int bucket = NativeBattleGeometryPackets.MainSceneTableBase + (Math.Min(Depth(a), Math.Min(Depth(b), Depth(c))) >> NativeBattleGeometryPackets.MainSceneDepthShift);
            Vector3 PilotPoint(Vector3 v, BattleSceneScreenPoint p) => worldPose ? NativeBattlePilotVisualGeometry.CameraToWorld(v, projection) : new(p.X, p.Y, v.Z);
            NativeBattlePilotVisualGeometry pilot = new(identity with { Primitive = face }, PilotPoint(a, pa), PilotPoint(b, pb), PilotPoint(c, pc), default, 3, !clippedFace) { ForeignSurface = surface, ScreenSpace = !worldPose };
            NativeBattleLogicalCommand command = new(new("visual-model", 0, polygons.Count), 0, opcode, [(uint)opcode << 24 | (color & 0xFFFFFF), 0, 0, 0], 0, [Depth(a), Depth(b), Depth(c), 0], null)
            {
                OrderingBucket = bucket,
                ProjectedCoordinates = [pa, pb, pc],
                PilotGeometry = pilot,
                PresentationActorId = actor
            };
            polygons.Add((triangle.Transparent ? (byte)2 : (byte)1, command));
        }

        BattleSceneScreenPoint Project(Vector3 point) => new(Coordinate(projection.OffsetX!.Value + focal * (double)point.X / point.Z), Coordinate(projection.OffsetY!.Value + focal * (double)point.Y / point.Z));
        static int Coordinate(double value) => (int)Math.Clamp(Math.Round(8 * value), int.MinValue, int.MaxValue);
        static int Depth(Vector3 vertex) => (int)Math.Clamp(MathF.Round(vertex.Z), 1, ushort.MaxValue);
    }

    internal NativeBattleResolvedCommandList Present(NativeBattleResolvedCommandList original, NativeBattlePrimitiveDrawMode viewport)
    {
        List<NativeBattleLogicalResolvedCommand> result = [];
        var sorted = polygons.OrderBy(row => row.Pass).ThenByDescending(row => row.Command.OrderingBucket).ToArray();
        int next = 0;
        foreach (NativeBattleLogicalResolvedCommand row in original.Values)
        {
            while (next < sorted.Length && (sorted[next].Pass < row.Pass || sorted[next].Pass == row.Pass && row.Command.OrderingBucket is int bucket && sorted[next].Command.OrderingBucket >= bucket))
            {
                AddVisual();
            }
            NativeBattlePrimitiveReference packet = row.Command.Packet;
            if (row.Pass == 0 || !ranges.Any(range => range.Start.Bank == packet.Bank && range.Start.Buffer == packet.Buffer && packet.ByteOffset >= range.Start.ByteOffset && packet.ByteOffset < range.End))
            {
                result.Add(row);
            }
        }
        while (next < sorted.Length)
        {
            AddVisual();
        }
        return NativeBattleResolvedCommandList.From(result);

        void AddVisual()
        {
            var row = sorted[next++];
            result.Add(new(row.Command, viewport, row.Pass));
        }
    }
}
