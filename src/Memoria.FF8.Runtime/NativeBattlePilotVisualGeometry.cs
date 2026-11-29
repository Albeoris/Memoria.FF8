using System.Numerics;
using System.Runtime.CompilerServices;
using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

/// <summary>Presentation identity comes from an allocated task and its authored primitive, never its output packet address.</summary>
public readonly record struct NativeBattlePilotVisualIdentity(ushort Effect, uint Bank, int Slot, long Generation, int Primitive)
{
    public long ResourceGeneration { get; init; }

    [JsonIgnore]
    public BattleModelOwner? ModelOwner { get; init; }

    public static NativeBattlePilotVisualIdentity ForModel(ushort effect, uint bank, BattleModelOwner owner, int primitive = 0)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new(effect, bank, 0, 0, primitive) { ModelOwner = owner };
    }
}

/// <summary>The authored rectangle stays discrete while its particle transform moves continuously.</summary>
public sealed record NativeBattlePilotSpriteGeometry(Vector3 LocalA, Vector3 LocalB, Vector3 LocalC, Vector3 LocalD, Vector3 Origin, Vector3 AxisX, Vector3 AxisY, Vector3 AxisZ)
{
    public Vector3 LocalCorner(int corner) => corner switch
    {
        0 => LocalA,
        1 => LocalB,
        2 => LocalC,
        3 => LocalD,
        _ => throw new ArgumentOutOfRangeException(nameof(corner))
    };

    public static NativeBattlePilotSpriteGeometry Capture(NativeBattleActionMatrix main, ReadOnlySpan<byte> quad, int width, int height, NativeBattleCameraProjection projection)
    {
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(quad[14..]);
        float xx = 1;
        float xy = 0;
        float yx = 0;
        float yy = 1;
        if ((flags & 0xC00) != 0)
        {
            short angle = BinaryPrimitives.ReadInt16LittleEndian(quad[12..]);
            int cosine = NativeBattleCameraMath.Cosine(angle);
            int sine = NativeBattleCameraMath.Sine(angle);
            short scaleX = BinaryPrimitives.ReadInt16LittleEndian(quad[16..]);
            short scaleY = BinaryPrimitives.ReadInt16LittleEndian(quad[18..]);
            xx = unchecked((short)(scaleX * cosine >> 12)) / 4096f;
            xy = unchecked((short)(-scaleY * sine >> 12)) / 4096f;
            yx = unchecked((short)(scaleX * sine >> 12)) / 4096f;
            yy = unchecked((short)(scaleY * cosine >> 12)) / 4096f;
        }
        short dx = unchecked((short)(8 * quad[0] + 16 * BinaryPrimitives.ReadInt16LittleEndian(quad[8..])));
        short dy = unchecked((short)(8 * quad[2] + 16 * BinaryPrimitives.ReadInt16LittleEndian(quad[10..])));
        Vector3 Local(int x, int y) => new(dx + xx * x + xy * y, dy + yx * x + yy * y, 0);
        Vector3 origin = NativeBattlePilotVisualGeometry.CameraToWorld(new(main.X, main.Y, main.Z), projection);
        Vector3 Axis(int column) => NativeBattlePilotVisualGeometry.CameraToWorldDirection(new(main.Rotation[column] / 4096f, main.Rotation[3 + column] / 4096f, main.Rotation[6 + column] / 4096f), projection);
        return new(Local(-width, -height), Local(width, -height), Local(-width, height), Local(width, height), origin, Axis(0), Axis(1), Axis(2));
    }
}

/// <summary>Four bounded world-space corners retained independently of mutable native task storage.</summary>
public sealed record NativeBattlePilotVisualGeometry(NativeBattlePilotVisualIdentity Identity, Vector3 A, Vector3 B, Vector3 C, Vector3 D, byte CornerCount, bool Continuous = true)
{
    [JsonIgnore]
    public NativeBattlePilotModelPose? ModelPose { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public NativeBattleForeignSurface? ForeignSurface { get; init; }
    public NativeBattlePilotSpriteGeometry? Sprite { get; init; }
    public int DepthOffset { get; init; }
    public int DepthQuantum { get; init; } = 1;
    public int DepthDivisor { get; init; } = 1;
    public float DepthScale { get; init; } = 1;
    public Vector4? SourceDepths { get; init; }
    public bool UseSourceDepths { get; init; }
    public ImmutableArray<Vector2> ScreenOffsets { get; init; } = [];
    public float ScreenScale { get; init; } = 1;
    /// <summary>Raw projected XY limits, applied before producer scaling and authored screen offsets.</summary>
    public Vector4? ProjectionScreenBounds { get; init; }
    public ushort? FocalLengthOverride { get; init; }
    public bool ScreenSpace { get; init; }

    public float SampleDepth(float cameraDepth)
    {
        if (DepthQuantum == 1)
        {
            return (cameraDepth + DepthOffset) / DepthDivisor * DepthScale;
        }
        int sourceDepth = Math.Clamp(NativeBattlePoseMatrices.RoundNative(cameraDepth), 0, ushort.MaxValue);
        return (sourceDepth / DepthQuantum * DepthQuantum + DepthOffset) / (float)DepthDivisor * DepthScale;
    }
    public Vector3 Corner(int index) => index switch
    {
        0 => A,
        1 => B,
        2 => C,
        3 when CornerCount == 4 => D,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    public static NativeBattlePilotVisualGeometry Sample(NativeBattlePilotVisualGeometry earlier, NativeBattlePilotVisualGeometry later, float alpha)
    {
        NativeBattlePilotCornerSampler sampler = PrepareCornerSampling(earlier, later, Math.Clamp(alpha, 0, 1));
        if (sampler.KeepsEarlierGeometry)
        {
            return earlier;
        }
        if (sampler.KeepsLaterGeometry)
        {
            return later;
        }
        return earlier with { A = sampler.SampleCorner(0), B = sampler.SampleCorner(1), C = sampler.SampleCorner(2), D = earlier.CornerCount == 4 ? sampler.SampleCorner(3) : default };
    }

    public static Vector3 SampleCorner(NativeBattlePilotVisualGeometry earlier, NativeBattlePilotVisualGeometry later, int corner, float alpha)
    {
        return PrepareCornerSampling(earlier, later, alpha).SampleCorner(corner);
    }

    public static Vector3 SampleCorner(NativeBattlePilotGeometryReference earlier, NativeBattlePilotGeometryReference later, int corner, float alpha)
    {
        return PrepareCornerSampling(earlier, later, alpha).SampleCorner(corner);
    }

    public static NativeBattlePilotCornerSampler PrepareCornerSampling(NativeBattlePilotGeometryReference earlier, NativeBattlePilotGeometryReference later, float alpha)
    {
        if (alpha >= 1)
        {
            return new(earlier, later, alpha, NativeBattlePilotCornerSampler.Selection.Later);
        }
        if (alpha <= 0 || earlier.Identity != later.Identity || earlier.CornerCount != later.CornerCount || !earlier.Continuous || !later.Continuous)
        {
            return new(earlier, later, alpha, NativeBattlePilotCornerSampler.Selection.Earlier);
        }
        if (earlier.ScreenSpace != later.ScreenSpace)
        {
            // Whole-geometry sampling still applies the original corner copy, including the default D on triangles.
            return new(earlier, later, alpha, NativeBattlePilotCornerSampler.Selection.EarlierCorners);
        }
        if (earlier.Sprite is { } earlierSprite && later.Sprite is { } laterSprite)
        {
            return new(earlier, later, alpha, NativeBattlePilotCornerSampler.Selection.Sprite, earlierSprite, laterSprite);
        }
        return new(earlier, later, alpha, NativeBattlePilotCornerSampler.Selection.Interpolate);
    }

    private sealed record InverseView(Matrix4x4? Matrix);
    private static readonly ConditionalWeakTable<NativeBattleCameraProjection, InverseView> inverseViews = new();

    /// <summary>Whether the emitted view can recover world coordinates for optional presentation geometry.</summary>
    public static bool CanCaptureWorld(NativeBattleCameraProjection projection)
    {
        return GetInverseView(projection).Matrix.HasValue;
    }

    public static Vector3 CameraToWorld(Vector3 point, NativeBattleCameraProjection projection)
    {
        return Vector3.Transform(point, InverseProjection(projection));
    }

    public static Vector3 CameraToWorldDirection(Vector3 direction, NativeBattleCameraProjection projection)
    {
        return Vector3.TransformNormal(direction, InverseProjection(projection));
    }

    private static Matrix4x4 InverseProjection(NativeBattleCameraProjection projection)
    {
        return GetInverseView(projection).Matrix ?? throw new InvalidOperationException("Pilot geometry requires an invertible native view.");
    }

    private static InverseView GetInverseView(NativeBattleCameraProjection projection)
    {
        return inverseViews.GetValue(projection, static value =>
        {
            NativeBattleActionMatrix view = value.View ?? throw new InvalidOperationException("Pilot geometry requires the emitted native view.");
            view.Validate();
            return new(HasFullRankRotation(view) && Matrix4x4.Invert(ViewMatrix(view), out Matrix4x4 matrix) ? matrix : null);
        });
    }

    public static Vector3 Transform(NativeBattleActionMatrix matrix, NativeBattleVector point)
    {
        return Vector3.Transform(new(point.X, point.Y, point.Z), ViewMatrix(matrix));
    }

    /// <summary>Returns eighth-pixel XY and unclamped camera depth; material and native admission remain discrete.</summary>
    public static Vector3 Project(Vector3 world, NativeBattleCameraProjection projection)
    {
        return PrepareProjector(projection).Project(world);
    }

    public static NativeBattlePilotProjector PrepareProjector(NativeBattleCameraProjection projection)
    {
        Matrix4x4 view = ViewMatrix(projection.View ?? throw new InvalidOperationException("Pilot projection requires a native view."));
        return new(view, projection.FocalLength, projection.OffsetX ?? 160, projection.OffsetY ?? 108);
    }

    public static NativeBattleCameraPose SampleCamera(NativeBattleCameraPose earlier, NativeBattleCameraPose later, float alpha)
    {
        if (alpha <= 0)
        {
            return earlier;
        }
        if (alpha >= 1)
        {
            return later;
        }
        short Lerp(short a, short b) => checked((short)MathF.Round(a + (b - a) * alpha));
        NativeBattleCameraPoint Point(NativeBattleCameraPoint a, NativeBattleCameraPoint b) => new(Lerp(a.X, b.X), Lerp(a.Y, b.Y), Lerp(a.Z, b.Z));
        int rollDelta = ((later.Roll - earlier.Roll + 2048) & 4095) - 2048;
        return new(Point(earlier.Eye, later.Eye), Point(earlier.Target, later.Target), earlier.FocalLength is short a && later.FocalLength is short b ? Lerp(a, b) : earlier.FocalLength, unchecked((short)(earlier.Roll + MathF.Round(rollDelta * alpha))));
    }

    public static bool CanSampleProjection(NativeBattleCameraPose earlierPose, NativeBattleCameraPose laterPose)
    {
        return CanInvertPose(earlierPose) && CanInvertPose(laterPose);

        static bool CanInvertPose(NativeBattleCameraPose pose)
        {
            NativeBattleActionMatrix view = NativeBattlePoseMatrices.CameraView(pose);
            return HasFullRankRotation(view) && Matrix4x4.Invert(ViewMatrix(view), out _);
        }
    }

    public static NativeBattleCameraProjection SampleProjection(NativeBattleCameraProjection earlier, NativeBattleCameraProjection later, NativeBattleCameraPose earlierPose, NativeBattleCameraPose laterPose, float alpha)
    {
        if (alpha <= 0)
        {
            return earlier;
        }
        if (alpha >= 1)
        {
            return later;
        }
        short Lerp(short a, short b) => checked((short)MathF.Round(a + (b - a) * alpha));
        NativeBattleCameraPose pose = SampleCamera(earlierPose, laterPose, alpha);
        NativeBattleActionMatrix view = NativeBattlePoseMatrices.CameraView(pose);
        NativeBattleActionMatrix baseA = NativeBattlePoseMatrices.CameraView(earlierPose);
        NativeBattleActionMatrix baseB = NativeBattlePoseMatrices.CameraView(laterPose);
        NativeBattleActionMatrix actualA = earlier.View!;
        NativeBattleActionMatrix actualB = later.View!;
        int Offset(int a, int b) => (int)MathF.Round(a + (b - a) * alpha);
        Matrix4x4 basis = RotationOnly(view) * Matrix4x4.Lerp(Residual(baseA, actualA), Residual(baseB, actualB), alpha);
        short Word(float value) => unchecked((short)NativeBattlePoseMatrices.RoundNative(value * 4096));
        view = view with { Rotation = [Word(basis.M11), Word(basis.M21), Word(basis.M31), Word(basis.M12), Word(basis.M22), Word(basis.M32), Word(basis.M13), Word(basis.M23), Word(basis.M33)], X = view.X + Offset(actualA.X - baseA.X, actualB.X - baseB.X), Y = view.Y + Offset(actualA.Y - baseA.Y, actualB.Y - baseB.Y), Z = view.Z + Offset(actualA.Z - baseA.Z, actualB.Z - baseB.Z) };
        return new(view, (ushort)Offset(earlier.FocalLength!.Value, later.FocalLength!.Value), Lerp(earlier.OffsetX!.Value, later.OffsetX!.Value), Lerp(earlier.OffsetY!.Value, later.OffsetY!.Value));

        static Matrix4x4 RotationOnly(NativeBattleActionMatrix matrix)
        {
            Matrix4x4 result = ViewMatrix(matrix);
            result.Translation = Vector3.Zero;
            return result;
        }

        static Matrix4x4 Residual(NativeBattleActionMatrix baseline, NativeBattleActionMatrix actual)
        {
            if (!HasFullRankRotation(baseline) || !Matrix4x4.Invert(RotationOnly(baseline), out Matrix4x4 inverse))
            {
                throw new InvalidOperationException("Compatible camera motion requires an invertible pose basis.");
            }
            return inverse * RotationOnly(actual);
        }
    }

    private static bool HasFullRankRotation(NativeBattleActionMatrix view)
    {
        // Floating-point cancellation can hide a linear dependence between the native Q12 rows.
        // Widen before multiplying: even the sum of six signed WORD triple products fits in a long.
        ImmutableArray<short> r = view.Rotation;
        long minor0 = (long)r[4] * r[8] - (long)r[5] * r[7];
        long minor1 = (long)r[3] * r[8] - (long)r[5] * r[6];
        long minor2 = (long)r[3] * r[7] - (long)r[4] * r[6];
        return r[0] * minor0 - r[1] * minor1 + r[2] * minor2 != 0;
    }

    private static Matrix4x4 ViewMatrix(NativeBattleActionMatrix matrix)
    {
        var r = matrix.Rotation;
        return new(r[0] / 4096f, r[3] / 4096f, r[6] / 4096f, 0, r[1] / 4096f, r[4] / 4096f, r[7] / 4096f, 0, r[2] / 4096f, r[5] / 4096f, r[8] / 4096f, 0, matrix.X, matrix.Y, matrix.Z, 1);
    }
}

public static class NativeBattlePilotVisualLifetimes
{
    private static readonly ConditionalWeakTable<NativeBattleTaskBankOwner, long[]> generations = new();
    private static readonly ConditionalWeakTable<object, Dictionary<(uint Bank, int Slot), long>> arenaGenerations = new();
    private static readonly ConditionalWeakTable<object, Epoch> epochs = new();
    private sealed record Epoch(long Value);

    internal static long EpochFor(object owner) => epochs.GetValue(owner, _ => new(Interlocked.Increment(ref nextGeneration))).Value;
    private static long nextGeneration;

    public static NativeBattlePilotVisualIdentity Identity(ushort effect, NativeBattleModulePoolTask task, int primitive = 0)
    {
        return new(effect, task.RequireOwner().Descriptor, task.PilotSlot, Generation(task, task.PilotSlot), primitive);
    }

    public static void Allocated(NativeBattleEffectArena arena, uint bank, int slot)
    {
        Dictionary<(uint Bank, int Slot), long> slots = arenaGenerations.GetValue(arena.PresentationStorageIdentity, _ => []);
        slots[(bank, slot)] = Interlocked.Increment(ref nextGeneration);
    }

    public static NativeBattlePilotVisualIdentity Identity(ushort effect, NativeBattleEffectArena arena, uint bank, int slot, int primitive = 0)
    {
        Dictionary<(uint Bank, int Slot), long> slots = arenaGenerations.GetValue(arena.PresentationStorageIdentity, _ => []);
        if (!slots.TryGetValue((bank, slot), out long generation))
        {
            generation = Interlocked.Increment(ref nextGeneration);
            slots.Add((bank, slot), generation);
        }
        return new(effect, bank, slot, generation, primitive);
    }

    internal static void Allocated(NativeBattleEffectTaskPool pool, int slot)
    {
        long[] slots = generations.GetValue(pool.RequireOwner(), current => new long[current.Tasks.Length]);
        slots[slot] = Interlocked.Increment(ref nextGeneration);
    }

    internal static long Generation(NativeBattleModulePoolTask task, int slot)
    {
        NativeBattleTaskBankOwner owner = task.RequireOwner();
        long[] slots = generations.GetValue(owner, current => new long[current.Tasks.Length]);
        if (slots[slot] == 0)
        {
            slots[slot] = Interlocked.Increment(ref nextGeneration);
        }
        return slots[slot];
    }
}

public partial record NativeBattleEffectArena
{
    internal object PresentationStorageIdentity => Working.BackingIdentity;
}
