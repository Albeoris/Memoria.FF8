using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattleSession
{
    /// <summary>Prepares the hosted stage packet pipeline on the detached entry worker before native callbacks start.</summary>
    public void PrepareInitialStagePackets()
    {
        if (Frame == 0 && NativeHostCallbacks == 0)
        {
            Presentation?.PrepareInitialStagePackets();
        }
    }
}

public sealed partial class BattlePresentationProcess
{
    private const int MaximumStagePreparationPolygons = 8192;
    private static int stagePacketPreparationStarted;

    internal void PrepareInitialStagePackets()
    {
        if (Volatile.Read(ref stagePacketPreparationStarted) != 0 || !HasBattleEntry || NativeGraphics is not { Callback: 0 } || NativeStage is not { } initialStage ||
            resources.NativeGraphics is not { PrimitiveCapabilities.HardwareEnabled: true, PrimitiveTables: { } tables } installed ||
            resources.NativeStageSource is not { ResourceStageId: int stageId, Callback: not null, Geometry: { IsDefaultOrEmpty: false } geometry } source ||
            source.Groups.IsDefaultOrEmpty || source.Groups.Any(group => group is null) || geometry.Sum(mesh => mesh.Polygons.Length) > MaximumStagePreparationPolygons ||
            NativeEffectMemory?.PrimitiveProcess is not { PacketBank: not null } primitive)
        {
            return;
        }
        if (Interlocked.CompareExchange(ref stagePacketPreparationStarted, 1, 0) != 0)
        {
            return;
        }

        bool prepared = false;
        try
        {
            // The first hosted stage uses the same packet machinery in every encounter. Run it once
            // with original geometry and the initialized camera, using disposable working storage.
            // Native entry still owns the actual camera, texture state, packet writes and publication.
            NativeBattleCameraProjection projection = NativeBattleCameraState.FromColdProcess().Initialize500520().PublishProjection(4).Projection!;
            NativeBattleStageState stage = initialStage.Initialize500EA0(source).Step500FD0(projection.View!, StageMotion);
            NativeBattleStageModelPackets stagePackets = new(stageId, geometry);
            NativeBattleHostedModelPackets hosted = new();
            using NativeBattleLogicalOrderingTransaction ordering = new(NativeBattleLogicalOrdering.Clear(primitive.PacketBuffer));
            for (int group = 0; group < stage.Groups.Length; group++)
            {
                NativeBattleStageGroup row = stage.Groups[group];
                ImmutableArray<NativeBattleRawMesh> meshes = stagePackets.Meshes(group);
                if ((row.Flags & 3) != 3 || meshes.IsEmpty)
                {
                    continue;
                }

                NativeBattlePilotVisualIdentity identity = new(0, NativeBattlePilotStageGroup.StageRenderer, group, 0, 0);
                NativeBattleStageModelPackets.Inputs inputs = new(row.Matrices, projection, row.ColorFlags, row.ColorDepth, StageTableBases[group], StageDepthShifts[group], installed.Rules.SummonColors, SceneGeometryViewport, identity, true);
                NativeBattleStageModelPackets.SampledPackets batch = stagePackets.Sample(group, inputs);
                _ = hosted.Append(primitive, ordering.View, batch.Packets);
                prepared |= !batch.Packets.IsEmpty;
            }

            if (prepared)
            {
                NativeBattleLogicalOrdering pending = ordering.Freeze();
                _ = NativeBattleLogicalPasses.ExecuteAdmitted(pending, tables, new(primitive.TexturePage), 0, null, null, hosted.Read);
            }
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidDataException)
        {
            // A stage may need its live entry state to emit packets from a given camera.
            // The real callback remains responsible for validating and publishing that state.
            prepared = false;
        }
        finally
        {
            if (!prepared)
            {
                Volatile.Write(ref stagePacketPreparationStarted, 0);
            }
        }
    }
}
