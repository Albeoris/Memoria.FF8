using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Battle-local original stage geometry and the last stationary packet sample for each group.</summary>
internal sealed class NativeBattleStageModelPackets(int stageId, ImmutableArray<NativeBattleRawMesh> geometry)
{
    private readonly ImmutableArray<NativeBattleRawMesh>[] groups = new ImmutableArray<NativeBattleRawMesh>[4];
    private readonly GroupSample[] samples = new GroupSample[4];

    internal bool Owns(int candidateStageId, ImmutableArray<NativeBattleRawMesh> candidateGeometry) => stageId == candidateStageId && geometry == candidateGeometry;

    internal ImmutableArray<NativeBattleRawMesh> Meshes(int group)
    {
        if (groups[group].IsDefault)
        {
            groups[group] = geometry.Where(mesh => mesh.StageGroup == group).ToImmutableArray();
        }
        return groups[group];
    }

    internal void ClearSample(int group)
    {
        samples[group] = default;
    }

    internal SampledPackets Sample(int group, in Inputs inputs)
    {
        if (NativeBattleSceneCapture.Current is not null)
        {
            ClearSample(group);
            return Emit(Meshes(group), inputs);
        }

        BattleSceneVisibleArea area = BattleSceneVisibleArea.Current;
        ref GroupSample sample = ref samples[group];
        bool repeated = sample.Inputs is { } previous && sample.Area == area && previous.Matches(inputs);
        if (repeated && sample.Packets is { } retained)
        {
            return retained;
        }

        SampledPackets packets = Emit(Meshes(group), inputs);
        // A continuously changing camera or pose keeps only the last inputs, with no extra packet pages.
        sample = new(inputs, area, repeated ? packets : null);
        return packets;
    }

    internal static SampledPackets Emit(ImmutableArray<NativeBattleRawMesh> meshes, in Inputs inputs)
    {
        NativeBattlePilotModelPose? pose = inputs.CapturePose && inputs.PilotIdentity is { } visual
            ? NativeBattlePilotModelPose.Capture(meshes, inputs.Matrices, inputs.Projection, visual, 257, true, true)
            : null;
        NativeBattleModelPrimitiveBatch packets = NativeBattleRawGeometryPackets.EmitModel5099D0(meshes, inputs.Matrices, inputs.Projection, inputs.Color, uint.MaxValue, inputs.ColorDepth, inputs.TableBase, inputs.DepthShift, null, inputs.Colors, viewport: inputs.Viewport, pilotIdentity: inputs.PilotIdentity, capturedPose: pose);
        return new(packets, pose);
    }

    internal readonly record struct SampledPackets(NativeBattleModelPrimitiveBatch Packets, NativeBattlePilotModelPose? Pose);

    private readonly record struct GroupSample(Inputs? Inputs, BattleSceneVisibleArea Area, SampledPackets? Packets);

    internal readonly record struct Inputs(ImmutableArray<NativeBattleActionMatrix> Matrices, NativeBattleCameraProjection Projection, uint Color, short ColorDepth, int TableBase, byte DepthShift, NativeBattleSummonColors? Colors, NativeBattleGeometryViewport Viewport, NativeBattlePilotVisualIdentity? PilotIdentity, bool CapturePose)
    {
        internal bool Matches(in Inputs other)
        {
            return Color == other.Color && ColorDepth == other.ColorDepth && TableBase == other.TableBase && DepthShift == other.DepthShift && ReferenceEquals(Colors, other.Colors) && Viewport == other.Viewport && PilotIdentity == other.PilotIdentity && CapturePose == other.CapturePose
                && Projection.FocalLength == other.Projection.FocalLength && Projection.OffsetX == other.Projection.OffsetX && Projection.OffsetY == other.Projection.OffsetY && SameMatrix(Projection.View, other.Projection.View)
                && SameMatrices(Matrices, other.Matrices);
        }

        private static bool SameMatrices(ImmutableArray<NativeBattleActionMatrix> left, ImmutableArray<NativeBattleActionMatrix> right)
        {
            if (left == right)
            {
                return true;
            }
            if (left.IsDefault || right.IsDefault || left.Length != right.Length)
            {
                return false;
            }
            for (int index = 0; index < left.Length; index++)
            {
                if (!SameMatrix(left[index], right[index]))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool SameMatrix(NativeBattleActionMatrix? left, NativeBattleActionMatrix? right)
        {
            return ReferenceEquals(left, right) || left is not null && right is not null && left.X == right.X && left.Y == right.Y && left.Z == right.Z && left.Scale == right.Scale
                && left.Rotation.IsDefault == right.Rotation.IsDefault && left.Rotation.AsSpan().SequenceEqual(right.Rotation.AsSpan());
        }
    }
}
