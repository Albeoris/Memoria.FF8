using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Memoria.FF8.Runtime;

public static partial class NativeBattleEffect167BodyDrawing
{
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
        private readonly NativeBattleVector[] vectors = new NativeBattleVector[3];
        private readonly byte[] normal = new byte[8];
        private readonly bool[] normalKnown = new bool[8];
        private readonly byte?[] v1 = new byte?[8];
        private readonly byte?[] v2 = new byte?[8];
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

        internal void LoadProjectionMatrix(NativeBattleEffectArena temporary, int offset, bool loadRotation)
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
            BinaryPrimitives.WriteInt16LittleEndian(normal, last.X);
            BinaryPrimitives.WriteInt16LittleEndian(normal.AsSpan(2), last.Y);
            BinaryPrimitives.WriteInt16LittleEndian(normal.AsSpan(4), last.Z);
            normal.AsSpan(6).Clear();
            normalKnown.AsSpan().Fill(true);
            loadedNormal = true;
            WriteMac(result.X, result.Y, result.Z, result.Flags);
        }

        internal void ProjectTriple(NativeBattleEffectArena temporary, int first, int second, int third, Vector3[]? pilot)
        {
            ProjectionCache prepared = Projection();
            NativeBattleModuleProjectionObservation a = ProjectPoint(temporary, first, 0, prepared, pilot);
            NativeBattleModuleProjectionObservation b = ProjectPoint(temporary, second, 1, prepared, pilot);
            NativeBattleModuleProjectionObservation c = ProjectPoint(temporary, third, 2, prepared, pilot);
            sxy[0] = a.Projected.Screen;
            sxy[1] = b.Projected.Screen;
            sxy[2] = c.Projected.Screen;
            sz[0] = sz[3];
            sz[1] = a.Projected.Depth;
            sz[2] = b.Projected.Depth;
            sz[3] = c.Projected.Depth;
            loadedTriple = true;
            SetProjection(c, a.Projected.Flags | b.Projected.Flags | c.Projected.Flags);
        }

        internal void ProjectFourth(NativeBattleEffectArena temporary, int row, Vector3[]? pilot)
        {
            NativeBattleModuleProjectionObservation d = ProjectPoint(temporary, row, 0, Projection(), pilot, pilotCorner: 3);
            sxy[0] = sxy[1];
            sxy[1] = sxy[2];
            sxy[2] = d.Projected.Screen;
            sz[0] = sz[1];
            sz[1] = sz[2];
            sz[2] = sz[3];
            sz[3] = d.Projected.Depth;
            SetProjection(d, d.Projected.Flags);
        }

        private void SetProjection(NativeBattleModuleProjectionObservation result, uint flags)
        {
            NativeBattleGeometry.ProjectionControls projected = NativeBattleGeometry.CalculateProjectionControls(result, flags, controls.Dqa, controls.Dqb);
            mac0 = projected.Mac0;
            ir0 = projected.Ir0;
            WriteMac(result.X, result.Y, result.Z, projected.Flags);
        }

        private NativeBattleModuleProjectionObservation ProjectPoint(NativeBattleEffectArena temporary, int offset, int slot, ProjectionCache prepared, Vector3[]? pilot, int? pilotCorner = null)
        {
            Span<byte> bytes = stackalloc byte[8];
            Span<bool> known = stackalloc bool[8];
            temporary.ReadWithKnownness(offset, bytes, known);
            if (known[..6].Contains(false))
            {
                throw new NotSupportedException("Body drawing requires its current transformed point.");
            }
            if (slot == 0)
            {
                bytes.CopyTo(normal);
                known.CopyTo(normalKnown);
                loadedNormal = true;
            }
            else
            {
                byte?[] destination = slot == 1 ? v1 : v2;
                for (int index = 0; index < destination.Length; index++)
                {
                    destination[index] = known[index] ? bytes[index] : null;
                }
            }
            NativeBattleVector point = new(BinaryPrimitives.ReadInt16LittleEndian(bytes), BinaryPrimitives.ReadInt16LittleEndian(bytes[2..]), BinaryPrimitives.ReadInt16LittleEndian(bytes[4..]));
            vectors[slot] = point;
            ProjectedPoint result = prepared.Get(point);
            if (pilot is not null)
            {
                pilot[pilotCorner ?? slot] = result.World;
            }
            return result.Observation;
        }

        private ProjectionCache Projection()
        {
            NativeBattleActionMatrix current = CurrentMatrix();
            ref ProjectionCache? cached = ref (alternateMatrix ? ref alternate : ref main);
            if (cached is null || !ReferenceEquals(cached.Matrix, current))
            {
                cached = new(current, projection, capturePilot);
            }
            return cached;
        }

        internal NativeBattleVector Vector(int slot) => vectors[slot];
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
                V1 = loadedTriple ? ImmutableCollectionsMarshal.AsImmutableArray(v1) : geometry.V1,
                V2 = loadedTriple ? ImmutableCollectionsMarshal.AsImmutableArray(v2) : geometry.V2,
                Sxy = ImmutableCollectionsMarshal.AsImmutableArray(sxy),
                Sz = ImmutableCollectionsMarshal.AsImmutableArray(sz),
                Mac0 = mac0,
                Otz = otz
            };
            NativeBattleScriptedColorRegisters outputColors = colors with
            {
                NormalInput = loadedNormal ? ImmutableCollectionsMarshal.AsImmutableArray(normal) : colors.NormalInput,
                NormalInputKnown = loadedNormal ? ImmutableCollectionsMarshal.AsImmutableArray(normalKnown) : colors.NormalInputKnown,
                Mac = wroteMac ? [macX, macY, macZ] : colors.Mac,
                Ir = wroteMac ? [Saturate(macX), Saturate(macY), Saturate(macZ)] : colors.Ir,
                Flags = Flags,
                Ir0 = ir0
            };
            return memory with { GeometryRegisters = outputGeometry, ScriptedColorRegisters = outputColors };
        }

        private readonly record struct ProjectedPoint(NativeBattleModuleProjectionObservation Observation, Vector3 World);

        private sealed class ProjectionCache(NativeBattleActionMatrix matrix, NativeBattleCameraProjection projection, bool capturePilot)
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
                Vector3 world = capturePilot ? NativeBattlePilotVisualGeometry.CameraToWorld(NativeBattlePilotVisualGeometry.Transform(Matrix, point), projection) : default;
                result = new(value, world);
                if (points.Count < 4096)
                {
                    points.Add(point, result);
                }
                return result;
            }
        }
    }
}
