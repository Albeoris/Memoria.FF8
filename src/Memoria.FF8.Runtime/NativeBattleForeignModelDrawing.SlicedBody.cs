using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleForeignModelDrawing
{
    private readonly record struct SlicedBodyVertex(NativeBattleVector Position, Vector2 Uv, Vector4 Color);

    internal static NativeBattleGfGeometryBatch DrawSlicedBody(NativeBattleForeignModelGeometry geometry, NativeBattleActionMatrix main, NativeBattleActionMatrix alternate, NativeBattleEffectArena temporary, int planeOffset, NativeBattleCameraProjection projection, NativeBattleScriptedGraphicsMemory registers, uint color, NativeBattlePilotVisualIdentity identity)
    {
        NativeBattleActionMatrix view = projection.View ?? throw new NotSupportedException("Host body slicing requires its current view matrix.");
        NativeBattleActionMatrix meshToLocal = NativeBattleGfMatrices.Compose56C2F0(NativeBattleForeignPlacement.Inverse(main), geometry.World);
        NativeBattleShivaPlane plane = new(Word(0), Word(2), Word(4), Word(6));
        short zsf3 = registers.Zsf3 ?? throw new NotSupportedException("Host body slicing requires its current triangle depth scale.");
        short zsf4 = registers.Zsf4 ?? throw new NotSupportedException("Host body slicing requires its current quad depth scale.");
        ImmutableArray<NativeBattleGfGeometryAttempt>.Builder attempts = ImmutableArray.CreateBuilder<NativeBattleGfGeometryAttempt>();
        int allocated = 0;
        for (int faceIndex = 0; faceIndex < geometry.Faces.Length; faceIndex++)
        {
            NativeBattleForeignModelFace face = geometry.Faces[faceIndex];
            NativeBattleVector[] points = [face.A, face.B, face.C];
            SlicedBodyVertex[] vertices = points.Select((point, index) => new SlicedBodyVertex(NativeBattleGfMatrices.Transform460840(meshToLocal, point), face.Surface.Uv[index], face.Surface.Colors[index])).ToArray();
            NativeBattleModuleProjectedVertex[] projected = points.Select(point => NativeBattleModuleProjection.Project45FE10(view, NativeBattleGfMatrices.Transform460840(geometry.World, point), projection)).ToArray();
            if (((projected[0].Flags | projected[1].Flags | projected[2].Flags) & 0x60000) != 0 || NativeBattleModulePackets.Nclip(projected[0].Screen, projected[1].Screen, projected[2].Screen) <= 0)
            {
                continue;
            }
            Emit(vertices, face.Surface.Material, faceIndex, false, main);
            Emit(vertices, face.Surface.Material, faceIndex, true, alternate);
        }
        return new(attempts.ToImmutable(), allocated);

        short Word(int offset) => BinaryPrimitives.ReadInt16LittleEndian(temporary.Read(planeOffset + offset, 2));

        void Emit(SlicedBodyVertex[] vertices, INativeBattleForeignMaterial material, int face, bool positive, NativeBattleActionMatrix placement)
        {
            List<SlicedBodyVertex> clipped = [];
            for (int corner = 0; corner < 3; corner++)
            {
                SlicedBodyVertex first = vertices[corner];
                SlicedBodyVertex second = vertices[(corner + 1) % 3];
                bool firstInside = (NativeBattleShivaPlaneClipping.Distance460860(first.Position, plane) > 0) == positive;
                bool secondInside = (NativeBattleShivaPlaneClipping.Distance460860(second.Position, plane) > 0) == positive;
                if (firstInside)
                {
                    clipped.Add(first);
                }
                if (firstInside != secondInside)
                {
                    NativeBattleShivaClipVertex point = NativeBattleShivaPlaneClipping.Intersect5C35F0(new(first.Position, 0), new(second.Position, 0), plane, out int ratio);
                    clipped.Add(new(point.Position, Vector2.Lerp(first.Uv, second.Uv, ratio / 4096f), Vector4.Lerp(first.Color, second.Color, ratio / 4096f)));
                }
            }
            if (clipped.Count < 3)
            {
                return;
            }
            SlicedBodyVertex[] output = clipped.Select(item => item with { Position = NativeBattleGfMatrices.Transform460840(placement, item.Position) }).ToArray();
            if (output.Length == 4)
            {
                (output[2], output[3]) = (output[3], output[2]);
            }
            NativeBattleGfGeometryAttempt attempt = NativeBattleShivaPlaneClipping.Emit5C3410([.. output.Select(item => new NativeBattleShivaClipVertex(item.Position, 0))], view, projection, color, 0, 0, zsf3, zsf4, registers.Dqa, registers.Dqb, allocated);
            if (attempt.Primitive is { } primitive)
            {
                NativeBattlePilotVisualIdentity selected = identity with { Primitive = unchecked((identity.Primitive * 65537 + face) * 2 + (positive ? 1 : 0)) };
                NativeBattleForeignSurface surface = new(material, [.. output.Select(item => item.Uv)], [.. output.Select(item => item.Color)]);
                Vector3 Point(int index) => new(output[index].Position.X, output[index].Position.Y, output[index].Position.Z);
                attempt = attempt with { Primitive = primitive with { PilotGeometry = new(selected, Point(0), Point(1), Point(2), output.Length == 4 ? Point(3) : default, checked((byte)output.Length)) { ForeignSurface = surface } } };
            }
            attempts.Add(attempt);
            allocated = checked(allocated + attempt.PacketLength);
        }
    }
}
