using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect167BodyDrawing
{
    // Projection needs the first six bytes. The two padding lanes can still be
    // unknown and must survive the final GTE input publication as such.
    private readonly record struct BodyPoint(ulong Packed, bool LowPaddingKnown, bool HighPaddingKnown)
    {
        internal NativeBattleVector Vector => new(unchecked((short)Packed), unchecked((short)(Packed >> 16)), unchecked((short)(Packed >> 32)));
        internal ImmutableArray<bool> Known => [true, true, true, true, true, true, LowPaddingKnown, HighPaddingKnown];

        internal static BodyPoint Read(ReadOnlySpan<byte> data, ReadOnlySpan<bool> known)
        {
            if (known[..6].Contains(false))
            {
                throw new NotSupportedException("Body drawing requires its current transformed point.");
            }
            return new(BinaryPrimitives.ReadUInt64LittleEndian(data), known[6], known[7]);
        }

        internal static BodyPoint FromBone(NativeBattleVector value)
        {
            ulong packed = (ulong)unchecked((ushort)value.X) | ((ulong)unchecked((ushort)value.Y) << 16) | ((ulong)unchecked((ushort)value.Z) << 32);
            return new(packed, true, true);
        }

        internal ImmutableArray<byte> CaptureNormal()
        {
            byte[] data = new byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(data, Packed);
            return ImmutableCollectionsMarshal.AsImmutableArray(data);
        }

        internal ImmutableArray<byte?> CaptureVector()
        {
            byte?[] data = new byte?[8];
            for (int index = 0; index < 6; index++)
            {
                data[index] = unchecked((byte)(Packed >> (index * 8)));
            }
            data[6] = LowPaddingKnown ? unchecked((byte)(Packed >> 48)) : null;
            data[7] = HighPaddingKnown ? unchecked((byte)(Packed >> 56)) : null;
            return ImmutableCollectionsMarshal.AsImmutableArray(data);
        }
    }

    // At this call boundary the three vertex slots and GTE results are local to the
    // draw. Keep the FIFO and argument bytes live, then publish the final register image.
    private sealed class BodyRegisters
    {
        private readonly NativeBattleGeometryRegisters geometry;
        private readonly NativeBattleScriptedColorRegisters colors;
        private readonly NativeBattleCameraProjection projection;
        private readonly NativeBattleScriptedGraphicsMemory controls;
        private readonly bool capturePilot;
        private readonly uint?[] sxy;
        private readonly uint?[] sz;
        private BodyPoint v0;
        private BodyPoint v1;
        private BodyPoint v2;
        private byte?[]? rotation20;
        private ImmutableArray<short> rotation;
        private (int X, int Y, int Z)? translation;
        private ProjectionCache? main;
        private ProjectionCache? alternate;
        private NativeBattleActionMatrix? matrix;
        private bool alternateMatrix;
        private bool loadedNormal;
        private bool loadedTriple;
        private bool wroteMac;
        private int? macX;
        private int? macY;
        private int? macZ;
        private uint? mac0;
        private uint? otz;
        private uint? ir0;
        internal uint? Flags { get; private set; }

        internal BodyRegisters(NativeBattleGeometryRegisters geometry, NativeBattleScriptedColorRegisters colors, NativeBattleCameraProjection projection, NativeBattleScriptedGraphicsMemory controls, bool capturePilot)
        {
            geometry.Validate();
            colors.Validate();
            this.geometry = geometry;
            this.colors = colors;
            this.projection = projection;
            this.controls = controls;
            this.capturePilot = capturePilot;
            sxy = geometry.Sxy.ToArray();
            sz = geometry.Sz.ToArray();
            mac0 = geometry.Mac0;
            otz = geometry.Otz;
            ir0 = colors.Ir0;
            Flags = colors.Flags;
        }

        internal void LoadBoneMatrix(NativeBattlePackedMatrix32 packed) => LoadMatrix(packed.Bytes.AsSpan(), packed.Known.AsSpan(), loadRotation: true);

        internal void LoadProjectionMatrix(in BodyTemporary temporary, int offset, bool loadRotation)
        {
            Span<byte> bytes = stackalloc byte[32];
            Span<bool> known = stackalloc bool[32];
            if (loadRotation)
            {
                temporary.ReadWithKnownness(offset, bytes, known);
            }
            else
            {
                temporary.ReadWithKnownness(offset + 20, bytes[20..], known[20..]);
            }
            LoadMatrix(bytes, known, loadRotation);
            alternateMatrix = offset == 0x1B0;
        }

        private void LoadMatrix(ReadOnlySpan<byte> bytes, ReadOnlySpan<bool> known, bool loadRotation)
        {
            (int, int, int) position = (ReadTranslation(bytes, known, 20), ReadTranslation(bytes, known, 24), ReadTranslation(bytes, known, 28));
            if (loadRotation)
            {
                rotation20 ??= new byte?[20];
                for (int index = 0; index < rotation20.Length; index++)
                {
                    rotation20[index] = known[index] ? bytes[index] : null;
                }
                rotation = default;
                main = null;
                alternate = null;
            }
            if (loadRotation || translation != position)
            {
                matrix = null;
                translation = position;
            }

            static int ReadTranslation(ReadOnlySpan<byte> bytes, ReadOnlySpan<bool> known, int offset)
            {
                if (known.Slice(offset, 4).Contains(false))
                {
                    throw new NotSupportedException("Body drawing requires its current matrix translation.");
                }
                return BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);
            }
        }

        internal NativeBattleActionMatrix CurrentMatrix()
        {
            if (matrix is not null)
            {
                return matrix;
            }
            if (rotation.IsDefault)
            {
                short[] values = new short[9];
                for (int index = 0; index < values.Length; index++)
                {
                    byte low = rotation20![index * 2] ?? throw new NotSupportedException("Body drawing requires its current rotation.");
                    byte high = rotation20[index * 2 + 1] ?? throw new NotSupportedException("Body drawing requires its current rotation.");
                    values[index] = unchecked((short)(low | (high << 8)));
                }
                rotation = ImmutableCollectionsMarshal.AsImmutableArray(values);
            }
            (int x, int y, int z) = translation!.Value;
            ProjectionCache? cached = alternateMatrix ? alternate : main;
            matrix = cached is not null && cached.Matches(x, y, z) ? cached.Matrix : new(rotation, x, y, z, 4096);
            return matrix;
        }

        internal void SetBoneResult(NativeBattleVector last, NativeBattleFullMacVertex result)
        {
            v0 = BodyPoint.FromBone(last);
            loadedNormal = true;
            WriteMac(result.X, result.Y, result.Z, result.Flags);
        }

        internal void ProjectTriple(in BodyTemporary temporary, int first, int second, int third, Vector3[]? pilot)
        {
            ProjectionCache prepared = Projection();
            ProjectedPoint a = ProjectPoint(temporary, first, ref v0, prepared, pilot, 0);
            ProjectedPoint b = ProjectPoint(temporary, second, ref v1, prepared, pilot, 1);
            ProjectedPoint c = ProjectPoint(temporary, third, ref v2, prepared, pilot, 2);
            sxy[0] = a.Projected.Screen;
            sxy[1] = b.Projected.Screen;
            sxy[2] = c.Projected.Screen;
            sz[0] = sz[3];
            sz[1] = a.Projected.Depth;
            sz[2] = b.Projected.Depth;
            sz[3] = c.Projected.Depth;
            loadedNormal = true;
            loadedTriple = true;
            SetProjection(c, a.Projected.Flags | b.Projected.Flags);
        }

        internal void ProjectFourth(in BodyTemporary temporary, int row, Vector3[]? pilot)
        {
            ProjectedPoint d = ProjectPoint(temporary, row, ref v0, Projection(), pilot, 3);
            sxy[0] = sxy[1];
            sxy[1] = sxy[2];
            sxy[2] = d.Projected.Screen;
            sz[0] = sz[1];
            sz[1] = sz[2];
            sz[2] = sz[3];
            sz[3] = d.Projected.Depth;
            loadedNormal = true;
            SetProjection(d, 0);
        }

        private void SetProjection(ProjectedPoint result, uint earlierFlags)
        {
            mac0 = result.Controls.Mac0;
            ir0 = result.Controls.Ir0;
            WriteMac(result.X, result.Y, result.Z, result.Controls.Flags | earlierFlags);
        }

        private static ProjectedPoint ProjectPoint(in BodyTemporary temporary, int offset, ref BodyPoint vertex, ProjectionCache prepared, Vector3[]? pilot, int corner)
        {
            vertex = temporary.ReadPoint(offset);
            ProjectedPoint result = prepared.Get(vertex.Vector);
            if (pilot is not null)
            {
                pilot[corner] = result.World;
            }
            return result;
        }

        private ProjectionCache Projection()
        {
            NativeBattleActionMatrix current = CurrentMatrix();
            ref ProjectionCache? cached = ref (alternateMatrix ? ref alternate : ref main);
            if (cached is null || !ReferenceEquals(cached.Matrix, current))
            {
                cached = new(current, projection, controls.Dqa, controls.Dqb, capturePilot);
            }
            return cached;
        }

        internal NativeBattleVector Vector(int slot) => slot switch
        {
            0 => v0.Vector,
            1 => v1.Vector,
            2 => v2.Vector,
            _ => throw new ArgumentOutOfRangeException(nameof(slot))
        };
        internal uint Screen(int slot) => Required(sxy[slot]);
        internal uint Depth(int slot) => Required(sz[slot]);

        internal uint Clip()
        {
            uint result = NativeBattleGeometry.ClipArea45EE10(Screen(0), Screen(1), Screen(2));
            mac0 = result;
            Flags = 0;
            return result;
        }

        internal uint Average(bool quad, short scale)
        {
            ushort a = unchecked((ushort)Depth(1));
            ushort b = unchecked((ushort)Depth(2));
            ushort c = unchecked((ushort)Depth(3));
            uint result = quad ? unchecked((uint)((unchecked((ushort)Depth(0)) + a + b + c) * scale)) >> 12 : NativeBattleGeometry.AverageDepth3(a, b, c, scale);
            mac0 = result;
            otz = result;
            Flags = 0;
            return result;
        }

        internal void SetPlaneResult(NativeBattleLightBackTransform.Result result) => WriteMac(result.X, result.Y, result.Z, result.Flags);

        private void WriteMac(int? x, int? y, int? z, uint? flags)
        {
            wroteMac = true;
            macX = x;
            macY = y;
            macZ = z;
            Flags = flags;
        }

        private static int? Saturate(int? value) => value is int actual ? Math.Clamp(actual, short.MinValue, short.MaxValue) : null;

        internal NativeBattleEffectMemory Publish(NativeBattleEffectMemory memory)
        {
            NativeBattleGeometryRegisters outputGeometry = geometry with
            {
                Rotation20 = rotation20 is null ? geometry.Rotation20 : ImmutableCollectionsMarshal.AsImmutableArray(rotation20),
                Translation = translation is { } position ? [position.X, position.Y, position.Z] : geometry.Translation,
                V1 = loadedTriple ? v1.CaptureVector() : geometry.V1,
                V2 = loadedTriple ? v2.CaptureVector() : geometry.V2,
                Sxy = ImmutableCollectionsMarshal.AsImmutableArray(sxy),
                Sz = ImmutableCollectionsMarshal.AsImmutableArray(sz),
                Mac0 = mac0,
                Otz = otz
            };
            NativeBattleScriptedColorRegisters outputColors = colors with
            {
                NormalInput = loadedNormal ? v0.CaptureNormal() : colors.NormalInput,
                NormalInputKnown = loadedNormal ? v0.Known : colors.NormalInputKnown,
                Mac = wroteMac ? [macX, macY, macZ] : colors.Mac,
                Ir = wroteMac ? [Saturate(macX), Saturate(macY), Saturate(macZ)] : colors.Ir,
                Flags = Flags,
                Ir0 = ir0
            };
            return memory with { GeometryRegisters = outputGeometry, ScriptedColorRegisters = outputColors };
        }

        private readonly record struct ProjectedPoint(NativeBattleModuleProjectedVertex Projected, int X, int Y, int Z, NativeBattleGeometry.ProjectionControls Controls, Vector3 World);

        private sealed class ProjectionCache(NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, short dqa, int dqb, bool capturePilot)
        {
            private readonly Dictionary<NativeBattleVector, ProjectedPoint> points = [];
            internal NativeBattleActionMatrix Matrix { get; } = matrix;

            internal bool Matches(int x, int y, int z) => Matrix.X == x && Matrix.Y == y && Matrix.Z == z;

            internal ProjectedPoint Get(NativeBattleVector point)
            {
                // Matrix, viewport and point determine projection only. The caller still
                // advances every GTE input slot and FIFO for original and clipped vertices.
                if (points.TryGetValue(point, out ProjectedPoint result))
                {
                    return result;
                }
                NativeBattleModuleProjectionObservation value = NativeBattleModuleProjection.Observe45FE10(Matrix, point, projection);
                NativeBattleGeometry.ProjectionControls projected = NativeBattleGeometry.CalculateProjectionControls(value, value.Projected.Flags, dqa, dqb);
                Vector3 world = capturePilot ? NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(Matrix, point), projection) : default;
                result = new(value.Projected, value.X, value.Y, value.Z, projected, world);
                if (points.Count < 4096)
                {
                    points.Add(point, result);
                }
                return result;
            }
        }
    }
}
