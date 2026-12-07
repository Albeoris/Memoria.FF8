using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Retains admitted model payloads for the currently selected pose cycle of a live actor.</summary>
internal sealed class NativeBattleBodyPacketCycles
{
    private const int OriginalRetainedBytes = 16 * 1024 * 1024;
    private const int ExpandedRetainedBytes = 96 * 1024 * 1024;
    private readonly Dictionary<BattleModelOwner, Cycle> actors = [];
    private readonly int maximumRetainedBytes;
    private long retainedBytes;

    internal NativeBattleBodyPacketCycles(int modelCount = NativeBattleSlots.Count)
    {
        const int extraModels = ExpandedBattleFormation.MaximumAllies + ExpandedBattleFormation.MaximumEnemies - NativeBattleSlots.Count;
        int extra = Math.Clamp(modelCount - NativeBattleSlots.Count, 0, extraModels);
        long rosterBudget = OriginalRetainedBytes + (long)(ExpandedRetainedBytes - OriginalRetainedBytes) * extra / extraModels;
        // Keep the original cap for native-size rosters. Scale the expansion within a fraction of the managed memory budget.
        maximumRetainedBytes = (int)Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 64, OriginalRetainedBytes, rosterBudget);
    }

    internal readonly record struct BodySource(ImmutableArray<NativeBattleRawMesh> Geometry, ImmutableArray<NativeBattleRawMesh> Linked, NativeBattleModelTextureBinding? Binding, NativeBattleModelTextureBinding? LinkedBinding, int WeaponObject, uint Color, uint Mask, NativeBattlePilotVisualIdentity? Pilot, NativeBattleModelTextureOwner? Material, string ActorId);

    internal sealed record Frame(ImmutableArray<NativeBattleActionMatrix> Matrices, NativeBattleModelPrimitiveBatch Packets, ImmutableArray<ImmutableArray<NativeBattleProjectedVertex>> Scratch, long Bytes);

    private sealed class Cycle(BodySource source, NativeBattleCameraProjection projection, BattleSceneVisibleArea visibleArea, byte pose, byte lastFrame)
    {
        internal readonly Frame?[] Frames = new Frame[lastFrame + 1];
        internal long LastCallback;
        internal long Bytes;
        internal long LastFrameBytes;

        internal bool Matches(BodySource other, NativeBattleCameraProjection camera, BattleSceneVisibleArea area, byte currentPose, byte last)
        {
            return source == other && visibleArea == area && pose == currentPose && Frames.Length == last + 1 &&
                projection.FocalLength == camera.FocalLength && projection.OffsetX == camera.OffsetX && projection.OffsetY == camera.OffsetY &&
                SameMatrix(projection.View, camera.View);
        }
    }

    internal Frame? Find(BattleModelOwner actor, in BodySource source, NativeBattleCameraProjection projection, NativeBattleSequenceState sequence, ImmutableArray<NativeBattleActionMatrix> matrices, long callback, out bool mayRetain)
    {
        byte pose = sequence.Pose!.Value;
        byte last = sequence.PoseLimit115!.Value;
        BattleSceneVisibleArea area = BattleSceneVisibleArea.Current;
        if (!actors.TryGetValue(actor, out Cycle? cycle) || !cycle.Matches(source, projection, area, pose, last))
        {
            retainedBytes -= cycle?.Bytes ?? 0;
            cycle = new(source, projection, area, pose, last) { LastCallback = callback };
            actors[actor] = cycle;
            mayRetain = false;
            return null;
        }
        cycle.LastCallback = callback;
        Frame? entry = cycle.Frames[sequence.PoseFrame114!.Value];
        mayRetain = cycle.LastFrameBytes <= maximumRetainedBytes - retainedBytes + (entry?.Bytes ?? 0);
        if (entry is null || entry.Matrices.Length != matrices.Length)
        {
            return null;
        }
        for (int index = 0; index < matrices.Length; index++)
        {
            if (!SameMatrix(entry.Matrices[index], matrices[index]))
            {
                return null;
            }
        }
        return entry;
    }

    internal void Remember(BattleModelOwner actor, byte frame, Frame entry)
    {
        Cycle cycle = actors[actor];
        long oldBytes = cycle.Frames[frame]?.Bytes ?? 0;
        cycle.LastFrameBytes = entry.Bytes;
        if (entry.Bytes > maximumRetainedBytes - retainedBytes + oldBytes)
        {
            return;
        }
        cycle.Frames[frame] = entry;
        cycle.Bytes += entry.Bytes - oldBytes;
        retainedBytes += entry.Bytes - oldBytes;
    }

    internal void RetireUndrawnActors(long callback)
    {
        foreach ((BattleModelOwner actor, Cycle cycle) in actors)
        {
            if (cycle.LastCallback != callback)
            {
                retainedBytes -= cycle.Bytes;
                actors.Remove(actor);
            }
        }
    }

    private static bool SameMatrix(NativeBattleActionMatrix? cache, NativeBattleActionMatrix? current)
    {
        return ReferenceEquals(cache, current) || cache is not null && current is not null &&
            cache.X == current.X && cache.Y == current.Y && cache.Z == current.Z && cache.Scale == current.Scale &&
            cache.Rotation.AsSpan().SequenceEqual(current.Rotation.AsSpan());
    }
}
