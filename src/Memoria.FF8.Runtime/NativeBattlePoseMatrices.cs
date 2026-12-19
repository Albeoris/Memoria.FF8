using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;

namespace Memoria.FF8.Runtime;

public sealed record NativeBattleModelTransform(NativeBattleVector Initial20, NativeBattleVector Position28, short Vertical34, short Angle36, short Scale38)
{
    public NativeBattleVector Scale148 { get; init; } = new(4096, 4096, 4096);
    public short Scale154 { get; init; } = 4096;
}

public readonly record struct NativeBattleModelScaleVector(int X, int Y, int Z);

public sealed record NativeBattleBoneAnchorProducer(NativeBattleActionMatrix? Matrix, short Distance, NativeBattleVector DisabledPosition)
{
    public bool Enabled => Matrix is not null;
}

/// <summary>508C90 bone matrices and502170/571400 model anchors, with native WORD stores and biased-double matrix conversion.</summary>
public static partial class NativeBattlePoseMatrices
{
    private sealed record Rig(short Scale, ImmutableArray<NativeBattleRigBone> Bones)
    {
        internal readonly ConditionalWeakTable<NativeBattleDecodedPose, LocalPose> Poses = new();
    }

    private static readonly ConditionalWeakTable<NativeBattlePoseSource, Rig> Rigs = new();

    private readonly record struct Matrix(short[] Rotation, int X = 0, int Y = 0, int Z = 0);

    [InlineArray(9)]
    private struct RotationBuffer
    {
        private short element;
    }

    public static ImmutableArray<short> RotationWords(NativeBattleVector rotation)
    {
        RotationBuffer words = default;
        WriteRotation(rotation, words);
        return ImmutableArray.Create<short>(words[..]);
    }

    public static NativeBattleVector RotateVector(NativeBattleVector rotation, NativeBattleVector vector)
    {
        (int x, int y, int z) = ApplyRounded(Rotation(rotation), vector.X, vector.Y, vector.Z);
        return new(unchecked((short)x), unchecked((short)y), unchecked((short)z));
    }

    public static NativeBattleVector TransformCameraPoint(NativeBattleActionMatrix source, NativeBattleVector local, bool mirror)
    {
        source.Validate();
        if (source.Scale == 0)
        {
            return local with { Z = mirror ? unchecked((short)-local.Z) : local.Z };
        }
        return TransformScaledPoint(source, source.Scale, source.X, source.Y, source.Z, local, mirror);
    }

    private static NativeBattleVector TransformScaledPoint(NativeBattleActionMatrix matrix, int scale, int originX, int originY, int originZ, NativeBattleVector local, bool mirror)
    {
        Span<short> rotation = stackalloc short[9];
        ScaleRotation(matrix.Rotation.AsSpan(), [scale, scale, scale], rotation);
        short x = mirror ? unchecked((short)-local.X) : local.X;
        (int dx, int dy, int dz) = ApplyRoundedRotation(rotation, x, local.Y, local.Z);
        return new(unchecked((short)(originX + dx)), unchecked((short)(originY + dy)), unchecked((short)(originZ + dz)));
    }

    public static NativeBattleModuleAnchor ReadAnchor(NativeBattleGraphicsModel model, NativeBattlePoseSource source)
    {
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Native571400 requires the model's original position/scale WORD owners.");
        NativeBattleVector first = ReadBone(model, source, 240, 0);
        NativeBattleVector second = ReadBone(model, source, 241, 0);
        //571400 averages signed WORDs with IDIV-style truncation;570CC0 then replaces W with WORD38's scale.
        return new(unchecked((short)((first.X + second.X) / 2)), unchecked((short)((first.Y + second.Y) / 2)), unchecked((short)((first.Z + second.Z) / 2)), unchecked((short)(transform.Scale38 * 2000 >> 12)));
    }

    public static NativeBattleVector ReadBone(NativeBattleGraphicsModel model, NativeBattlePoseSource source, byte selector, short fraction)
    {
        return ReadBone(model, source, selector, fraction, false);
    }

    public static NativeBattleVector ReadBone(NativeBattleGraphicsModel model, NativeBattlePoseSource source, byte selector, short fraction, bool actionBinding)
    {
        Span<short> rotation = stackalloc short[9];
        BoneAnchor anchor = ResolveBoneAnchor502170(model, source, selector, fraction, actionBinding, rotation);
        if (!anchor.Enabled)
        {
            return anchor.DisabledPosition;
        }
        // 460840 followed by the low WORD stores. This consumer does not publish the MAC flags.
        (int dx, int dy, int dz) = ApplyRoundedRotation(rotation, 0, 0, anchor.Distance);
        return new(unchecked((short)(anchor.X + dx)), unchecked((short)(anchor.Y + dy)), unchecked((short)(anchor.Z + dz)));
    }

    private readonly record struct BoneAnchor(bool Enabled, NativeBattleVector DisabledPosition, short Distance = 0, int X = 0, int Y = 0, int Z = 0)
    {
        internal NativeBattleBoneAnchorProducer Publish(ReadOnlySpan<short> rotation)
        {
            NativeBattleActionMatrix? matrix = Enabled ? new(ImmutableArray.Create(rotation), X, Y, Z, 4096) : null;
            return new(matrix, Distance, DisabledPosition);
        }
    }

    public static NativeBattleBoneAnchorProducer ResolveBoneAnchor502170(NativeBattleGraphicsModel model, NativeBattlePoseSource source, byte selector, short fraction, bool actionBinding = false)
    {
        Span<short> rotation = stackalloc short[9];
        return ResolveBoneAnchor502170(model, source, selector, fraction, actionBinding, rotation).Publish(rotation);
    }

    private static BoneAnchor ResolveBoneAnchor502170(NativeBattleGraphicsModel model, NativeBattlePoseSource source, byte selector, short fraction, bool actionBinding, Span<short> rotation)
    {
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Native502170 requires its model transform owner.");
        if ((model.Flags0 & 2) == 0)
        {
            return new(false, transform.Position28);
        }
        NativeBattleSequenceState state = model.SequenceState ?? throw new NotSupportedException("Native502170 requires a decoded model pose.");
        ImmutableArray<NativeBattleActionMatrix> bones = NativeBattleBodyBoneMatrices.Require(model, source);
        int bone = selector;
        bool actionBone = actionBinding && selector < 240;
        if (selector >= 240)
        {
            if (model.ModelId4 == 0x8F)
            {
                if (source.Model8FBoneAliases.IsDefaultOrEmpty)
                {
                    throw new NotSupportedException("Native model8F bone selectors require its B8B6EC source table.");
                }
                bone = source.Model8FBoneAliases[selector - 240];
            }
            else
            {
                int offset = selector - 236;
                if (offset >= 16)
                {
                    throw new NotSupportedException("Native selector exceeds its skeleton header aliases.");
                }
                bone = offset == 4 ? state.Geometry4 ?? source.Skeleton[offset] : offset == 5 ? state.Geometry5 ?? source.Skeleton[offset] : source.Skeleton[offset];
                actionBone = offset == 4 && state.Geometry4 is not null || offset == 5 && state.Geometry5 is not null;
            }
            if ((bone & 0x80) != 0)
            {
                fraction = 4096;
                bone &= 0x7F;
            }
        }
        if (actionBone && !source.ActionBoneAliases.IsDefaultOrEmpty)
        {
            if ((uint)bone >= source.ActionBoneAliases.Length || source.ActionBoneAliases[bone] == byte.MaxValue)
            {
                throw new NotSupportedException($"The transferred action reaches unmapped source bone {bone}.");
            }
            bone = source.ActionBoneAliases[bone];
        }
        if (bone >= bones.Length)
        {
            throw new InvalidDataException("Native502170 bone alias exceeds its original skeleton.");
        }
        NativeBattleActionMatrix retained = bones[bone];
        short parent = ReadWord(source.Skeleton, 16 + bone * 48);
        short length = parent < 0 ? (short)0 : ReadWord(source.Skeleton, 18 + bone * 48);
        return ComposeBoneAnchor502170(model, transform, retained, length, fraction, rotation);
    }

    internal static NativeBattleBoneAnchorProducer ResolveRetainedBoneAnchor502170(NativeBattleGraphicsModel model, ReadOnlySpan<byte> record, short fraction)
    {
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Native502170 requires its model transform owner.");
        if (record.Length != 48 || (model.Flags0 & 2) == 0)
        {
            throw new InvalidDataException("Native502170 requires an active model and a full retained record.");
        }
        Span<bool> known = stackalloc bool[32];
        known.Fill(true);
        NativeBattleActionMatrix retained = NativeBattlePackedMatrix32.ReadMatrix(record[16..], known);
        short length = BinaryPrimitives.ReadInt16LittleEndian(record) < 0 ? (short)0 : BinaryPrimitives.ReadInt16LittleEndian(record[2..]);
        Span<short> rotation = stackalloc short[9];
        return ComposeBoneAnchor502170(model, transform, retained, length, fraction, rotation).Publish(rotation);
    }

    private static BoneAnchor ComposeBoneAnchor502170(NativeBattleGraphicsModel model, NativeBattleModelTransform transform, NativeBattleActionMatrix retained, short length, short fraction, Span<short> rotation)
    {
        NativeBattleActionMatrix cached = model.GeometryWorldMatrix ?? throw new NotSupportedException("Native502170 requires its retained502AB0 model matrix.");
        (int dx, int dy, int dz) = ApplyRoundedRotation(cached.Rotation.AsSpan(), retained.X, retained.Y, retained.Z);
        MultiplyRotation(cached.Rotation.AsSpan(), retained.Rotation.AsSpan(), rotation);
        int distance = fraction * length >> 12;
        return new(true, transform.Position28, unchecked((short)distance), unchecked(dx + cached.X), unchecked(dy + cached.Y), unchecked(dz + cached.Z));
    }

    public static NativeBattleVector TransformCameraPoint(NativeBattleGraphicsModel model, NativeBattlePoseSource? source, byte lowNibble, NativeBattleVector local, bool mirror)
    {
        if (lowNibble > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(lowNibble));
        }
        NativeBattleModelTransform transform = model.Transform ?? throw new NotSupportedException("Native actor-relative camera requires its position/scale WORD owners.");
        NativeBattleActionMatrix cached = model.GeometryWorldMatrix ?? throw new NotSupportedException("Native actor-relative camera requires its retained502AB0 model matrix.");
        int scale = unchecked(2 * transform.Scale38 * transform.Scale154) >> 12;
        if (lowNibble != 15)
        {
            NativeBattleVector bone = (model.Flags0 & 2) == 0 ? transform.Position28 : ReadBone(model, source ?? throw new NotSupportedException("Native active actor-relative bone camera requires its skeleton owner."), (byte)(0xF0 | lowNibble), 2048);
            return TransformScaledPoint(cached, scale, bone.X, bone.Y, bone.Z, local, mirror);
        }
        return TransformScaledPoint(cached, scale, cached.X, cached.Y, cached.Z, local, mirror);
    }

    private static Rig ReadRig(NativeBattlePoseSource source)
    {
        return Rigs.GetValue(source, static current =>
        {
            ImmutableArray<NativeBattleRigBone>.Builder bones = ImmutableArray.CreateBuilder<NativeBattleRigBone>(current.BoneCount);
            for (int index = 0; index < current.BoneCount; index++)
            {
                short parent = ReadWord(current.Skeleton, 16 + index * 48);
                short length = ReadWord(current.Skeleton, 18 + index * 48);
                if (parent < -1 || parent >= index)
                {
                    throw new InvalidDataException("Native508C90 requires its actual earlier-parent rig records and decoded pose.");
                }
                bones.Add(new(parent, length));
            }
            return new(ReadWord(current.Skeleton, 2), bones.MoveToImmutable());
        });
    }

    private static Matrix[] BoneMatrices(NativeBattlePoseSource source, NativeBattleDecodedPose pose)
    {
        Rig rig = ReadRig(source);
        return BoneMatrices(rig.Scale, rig.Bones, pose, validateParents: false);
    }

    private static Matrix[] BoneMatrices(short skeletonScale, ImmutableArray<NativeBattleRigBone> bones, NativeBattleDecodedPose pose, bool validateParents = true)
    {
        if (bones.IsDefaultOrEmpty || bones.Length != pose.Bones.Length || validateParents && bones.Where((bone, index) => bone.Parent < -1 || bone.Parent >= index).Any())
        {
            throw new InvalidDataException("Native508C90 requires its actual earlier-parent rig records and decoded pose.");
        }
        Matrix[] result = new Matrix[bones.Length];
        // Only scaled rigs need the parent rotation from before its axis scales were applied.
        const int nativeBoneLimit = 128;
        int scaledCount = pose.HasScale ? result.Length : 0;
        Span<RotationBuffer> unscaled = scaledCount <= nativeBoneLimit ? stackalloc RotationBuffer[scaledCount] : new RotationBuffer[scaledCount];
        Span<NativeBattleModelScaleVector> scales = scaledCount <= nativeBoneLimit ? stackalloc NativeBattleModelScaleVector[scaledCount] : new NativeBattleModelScaleVector[scaledCount];
        Span<short> local = stackalloc short[9];
        for (int bone = 0; bone < result.Length; bone++)
        {
            WriteRotation(pose.Bones[bone].Rotation, local);
            int parent = bones[bone].Parent;
            short[] rotation = new short[9];
            Span<short> composed = pose.HasScale ? unscaled[bone] : rotation;
            if (parent < 0)
            {
                ScaleRotation(local, [skeletonScale, skeletonScale, skeletonScale], composed);
                result[bone] = new(rotation, skeletonScale * pose.Translation.X >> 8, skeletonScale * pose.Translation.Y >> 8, skeletonScale * pose.Translation.Z >> 8);
            }
            else
            {
                Matrix previous = result[parent];
                MultiplyRotation(pose.HasScale ? unscaled[parent] : previous.Rotation, local, composed);
                (int x, int y, int z) = ApplyRounded(previous, 0, 0, bones[parent].Length);
                result[bone] = new(rotation, unchecked(x + previous.X), unchecked(y + previous.Y), unchecked(z + previous.Z));
            }
            if (pose.HasScale)
            {
                NativeBattleVector scale = pose.Bones[bone].Scale;
                NativeBattleModelScaleVector current = parent < 0
                    ? new(4 * scale.X, 4 * scale.Y, 4 * scale.Z)
                    : new(scales[parent].X * scale.X >> 10, scales[parent].Y * scale.Y >> 10, scales[parent].Z * scale.Z >> 10);
                scales[bone] = current;
                ScaleRotation(composed, [current.X, current.Y, current.Z], rotation);
            }
        }
        return result;
    }

    private static NativeBattleActionMatrix ModelMatrix(NativeBattleGraphicsModel model, NativeBattleModelTransform transform, NativeBattleActionMatrix root, NativeBattleModelScaleVector? pointedScale)
    {
        Span<short> rotation = stackalloc short[9];
        WriteRotation(new(model.Rotation12 ?? throw new NotSupportedException("Native model lacks rotationWORD12."), model.Rotation14 ?? throw new NotSupportedException("Native model lacks rotationWORD14."), model.Rotation16 ?? throw new NotSupportedException("Native model lacks rotationWORD16.")), rotation);
        NativeBattleSequenceState sequence = model.SequenceState ?? throw new NotSupportedException("Native502AB0 requires its resource-header displacement WORDs.");
        //502AB0 rotates the resource-local displacement before model scaling and root-pivot correction.
        var (offsetX, offsetY, offsetZ) = ApplyRoundedRotation(rotation, sequence.Header36, sequence.Header38, sequence.Header40);
        ReadOnlySpan<int> scale = [transform.Scale154 * transform.Scale148.X >> 12, transform.Scale154 * transform.Scale148.Y >> 12, transform.Scale154 * transform.Scale148.Z >> 12];
        var (beforeX, _, beforeZ) = ApplyRoundedRotation(rotation, root.X, root.Y, root.Z);
        if (pointedScale is { } vector)
        {
            ScaleRotation(rotation, [vector.X, vector.Y, vector.Z], rotation);
        }
        ScaleRotation(rotation, scale, rotation);
        var (afterX, _, afterZ) = ApplyRoundedRotation(rotation, root.X, root.Y, root.Z);
        int x = unchecked(transform.Position28.X + offsetX + beforeX - afterX);
        int y = unchecked(transform.Position28.Y + transform.Vertical34 + offsetY);
        int z = unchecked(transform.Position28.Z + offsetZ + beforeZ - afterZ);
        if (model.GeometryWorldMatrix is { Scale: 4096 } previous && previous.X == x && previous.Y == y && previous.Z == z && previous.Rotation.AsSpan().SequenceEqual(rotation))
        {
            return previous;
        }
        return new(ImmutableArray.Create<short>(rotation), x, y, z, 4096);
    }

    private static Matrix Rotation(NativeBattleVector rotation)
    {
        short[] result = new short[9];
        WriteRotation(rotation, result);
        return new(result);
    }

    private static void WriteRotation(NativeBattleVector rotation, Span<short> result)
    {
        short cx = unchecked((short)NativeBattleCameraMath.Cosine(rotation.X));
        short sx = unchecked((short)NativeBattleCameraMath.Sine(rotation.X));
        short cy = unchecked((short)NativeBattleCameraMath.Cosine(rotation.Y));
        short sy = unchecked((short)NativeBattleCameraMath.Sine(rotation.Y));
        short cz = unchecked((short)NativeBattleCameraMath.Cosine(rotation.Z));
        short sz = unchecked((short)NativeBattleCameraMath.Sine(rotation.Z));
        ReadOnlySpan<short> z = [cz, unchecked((short)-sz), 0, sz, cz, 0, 0, 0, 4096];
        ReadOnlySpan<short> x = [4096, 0, 0, 0, cx, unchecked((short)-sx), 0, sx, cx];
        ReadOnlySpan<short> y = [cy, 0, sy, 0, 4096, 0, unchecked((short)-sy), 0, cy];
        Span<short> xz = stackalloc short[9];
        // Round the first product to native WORDs before applying Y.
        MultiplyRotation(x, z, xz);
        MultiplyRotation(y, xz, result);
    }

    private static Matrix Scale(Matrix matrix, ReadOnlySpan<int> scale)
    {
        short[] result = new short[matrix.Rotation.Length];
        ScaleRotation(matrix.Rotation, scale, result);
        return matrix with { Rotation = result };
    }

    private static void ScaleRotation(ReadOnlySpan<short> rotation, ReadOnlySpan<int> scale, Span<short> result)
    {
        for (int index = 0; index < result.Length; index++)
        {
            result[index] = unchecked((short)(scale[index % 3] * rotation[index] >> 12));
        }
    }

    private static Matrix Multiply(Matrix left, Matrix right)
    {
        short[] result = new short[9];
        MultiplyRotation(left.Rotation, right.Rotation, result);
        return new(result);
    }

    private static void MultiplyRotation(ReadOnlySpan<short> left, ReadOnlySpan<short> right, Span<short> result)
    {
        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                double value = 0;
                for (int inner = 0; inner < 3; inner++)
                {
                    value += left[row * 3 + inner] / 4096d * right[inner * 3 + column];
                }
                result[row * 3 + column] = unchecked((short)ConvertRounded(value));
            }
        }
    }

    private static Matrix Compose(Matrix left, Matrix right)
    {
        (int x, int y, int z) = ApplyRounded(left, right.X, right.Y, right.Z);
        return Multiply(left, right) with { X = unchecked(x + left.X), Y = unchecked(y + left.Y), Z = unchecked(z + left.Z) };
    }

    private static (int X, int Y, int Z) ApplyRounded(Matrix matrix, int x, int y, int z)
    {
        return ApplyRoundedRotation(matrix.Rotation, x, y, z);
    }

    private static (int X, int Y, int Z) ApplyRoundedRotation(ReadOnlySpan<short> rotation, int x, int y, int z)
    {
        return (Row(rotation, 0, x, y, z), Row(rotation, 3, x, y, z), Row(rotation, 6, x, y, z));

        static int Row(ReadOnlySpan<short> coefficients, int offset, int x, int y, int z)
        {
            return ConvertRounded(coefficients[offset + 2] * (z / 4096d) + coefficients[offset + 1] * (y / 4096d) + coefficients[offset] * (x / 4096d));
        }
    }

    private static int ConvertRounded(double value) => unchecked((int)((uint)BitConverter.DoubleToInt64Bits(value + 4503601774854144d) + 0x80000000u));
    private static short ReadWord(ImmutableArray<byte> data, int offset) => BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan().Slice(offset));
}
