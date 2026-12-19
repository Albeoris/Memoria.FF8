using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>Retains admitted model payloads for the currently selected pose cycle of a live actor.</summary>
internal sealed class NativeBattleBodyPacketCycles
{
    private const int OriginalRetainedBytes = 16 * 1024 * 1024;
    private const int ExpandedRetainedBytes = 96 * 1024 * 1024;
    private readonly Dictionary<(BattleModelOwner Actor, DrawSlot Slot), Cycle> actors = [];
    private readonly int maximumRetainedBytes;
    private readonly int maximumTranslationBytes;
    private long retainedBytes;
    private long translationBytes;

    internal NativeBattleBodyPacketCycles(int modelCount = NativeBattleSlots.Count) : this(modelCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)
    {
    }

    internal NativeBattleBodyPacketCycles(int modelCount, long availableMemoryBytes)
    {
        const int extraModels = ExpandedBattleFormation.MaximumAllies + ExpandedBattleFormation.MaximumEnemies - NativeBattleSlots.Count;
        int extra = Math.Clamp(modelCount - NativeBattleSlots.Count, 0, extraModels);
        long rosterBudget = OriginalRetainedBytes + (long)(ExpandedRetainedBytes - OriginalRetainedBytes) * extra / extraModels;
        // Reserve the entire roster allowance for primary frames. Repeated rigid motion can only use
        // the remainder of the same host ceiling, never taking space from another actor's first pose.
        int hostLimit = (int)Math.Clamp(availableMemoryBytes / 64, OriginalRetainedBytes, ExpandedRetainedBytes);
        maximumRetainedBytes = (int)Math.Min(hostLimit, rosterBudget);
        maximumTranslationBytes = hostLimit - maximumRetainedBytes;
    }

    internal enum DrawKind
    {
        Body,
        SharedMesh,
        ActorSurface,
        LinkedWeapon
    }

    internal readonly record struct DrawSlot(DrawKind Kind, int Index = 0);

    internal readonly record struct BodySource(ImmutableArray<NativeBattleRawMesh> Geometry, ImmutableArray<NativeBattleRawMesh> Linked, NativeBattleModelTextureBinding? Binding, NativeBattleModelTextureBinding? LinkedBinding, int WeaponObject, uint Color, uint Mask, NativeBattlePilotVisualIdentity? Pilot, NativeBattleModelTextureOwner? Material, string ActorId)
    {
        internal DrawSlot Slot { get; init; }

        internal (byte? Pose, byte? Frame, byte? Limit) Clock(NativeBattleSequenceState sequence)
        {
            if (Slot.Kind == DrawKind.LinkedWeapon && sequence.LinkedPose is { } linked)
            {
                return (linked.Pose, linked.Frame, linked.Limit);
            }
            return (sequence.Pose, sequence.PoseFrame114, sequence.PoseLimit115);
        }

        internal bool HasSelectedMesh(int except = -1)
        {
            for (int index = 0; index < Geometry.Length; index++)
            {
                if (index != except && (Mask & (1u << (index & 31))) != 0)
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal sealed record Frame(ImmutableArray<NativeBattleActionMatrix> Matrices, NativeBattleModelPrimitiveBatch Packets, ImmutableArray<ImmutableArray<NativeBattleProjectedVertex>> Scratch, long Bytes);

    private struct FrameSet
    {
        internal Frame? Primary;
        internal Dictionary<(int X, int Y, int Z), Frame>? Translations;
        internal long TranslationBytes;
    }

    private sealed class Cycle(BodySource source, NativeBattleCameraProjection projection, BattleSceneVisibleArea visibleArea, byte pose, byte lastFrame)
    {
        internal readonly FrameSet[] Frames = new FrameSet[lastFrame + 1];
        internal long LastCallback;
        internal long Bytes;
        internal long TranslationBytes;
        internal long LastFrameBytes;

        internal bool Matches(BodySource other, NativeBattleCameraProjection camera, BattleSceneVisibleArea area, byte currentPose, byte last)
        {
            return source == other && visibleArea == area && pose == currentPose && Frames.Length == last + 1 &&
                projection.FocalLength == camera.FocalLength && projection.OffsetX == camera.OffsetX && projection.OffsetY == camera.OffsetY &&
                NativeBattlePoseMatrices.SameMatrix(projection.View, camera.View);
        }
    }

    internal Frame? Find(BattleModelOwner actor, in BodySource source, NativeBattleCameraProjection projection, NativeBattleSequenceState sequence, ImmutableArray<NativeBattleActionMatrix> matrices, long callback, out bool mayRetain)
    {
        var clock = source.Clock(sequence);
        byte pose = clock.Pose!.Value;
        byte last = clock.Limit!.Value;
        byte frame = clock.Frame!.Value;
        BattleSceneVisibleArea area = BattleSceneVisibleArea.Current;
        var key = (actor, source.Slot);
        if (!actors.TryGetValue(key, out Cycle? cycle) || !cycle.Matches(source, projection, area, pose, last))
        {
            retainedBytes -= cycle?.Bytes ?? 0;
            translationBytes -= cycle?.TranslationBytes ?? 0;
            cycle = new(source, projection, area, pose, last) { LastCallback = callback };
            actors[key] = cycle;
            mayRetain = false;
            return null;
        }
        cycle.LastCallback = callback;
        ref FrameSet slot = ref cycle.Frames[frame];
        Frame? entry = slot.Primary;
        mayRetain = cycle.LastFrameBytes <= maximumRetainedBytes - retainedBytes + (entry?.Bytes ?? 0);
        if (entry is null)
        {
            return null;
        }
        if (SameMatrices(entry.Matrices, matrices))
        {
            return entry;
        }
        // A model's vertical or positional motion can have a different period from its skeletal pose.
        // Use the origin only to locate a candidate. Every matrix must match before replaying packets.
        if (IsTranslation(entry.Matrices, matrices))
        {
            mayRetain = entry.Bytes <= maximumTranslationBytes - translationBytes;
            if (slot.Translations is not null && slot.Translations.TryGetValue(Origin(matrices), out Frame? translated) && SameMatrices(translated.Matrices, matrices))
            {
                return translated;
            }
        }
        return null;
    }

    private static (int X, int Y, int Z) Origin(ImmutableArray<NativeBattleActionMatrix> matrices)
    {
        NativeBattleActionMatrix root = matrices[0];
        return (root.X, root.Y, root.Z);
    }

    private static bool SameMatrices(ImmutableArray<NativeBattleActionMatrix> previous, ImmutableArray<NativeBattleActionMatrix> matrices)
    {
        if (previous == matrices)
        {
            return true;
        }
        if (previous.Length != matrices.Length)
        {
            return false;
        }
        for (int index = 0; index < matrices.Length; index++)
        {
            if (!NativeBattlePoseMatrices.SameMatrix(previous[index], matrices[index]))
            {
                return false;
            }
        }
        return true;
    }

    private static bool IsTranslation(ImmutableArray<NativeBattleActionMatrix> previous, ImmutableArray<NativeBattleActionMatrix> matrices)
    {
        if (previous.Length != matrices.Length || matrices.IsEmpty)
        {
            return false;
        }
        long dx = (long)matrices[0].X - previous[0].X;
        long dy = (long)matrices[0].Y - previous[0].Y;
        long dz = (long)matrices[0].Z - previous[0].Z;
        if ((dx | dy | dz) == 0)
        {
            return false;
        }
        for (int index = 0; index < matrices.Length; index++)
        {
            NativeBattleActionMatrix a = previous[index];
            NativeBattleActionMatrix b = matrices[index];
            if (a.X + dx != b.X || a.Y + dy != b.Y || a.Z + dz != b.Z || a.Scale != b.Scale || !a.Rotation.AsSpan().SequenceEqual(b.Rotation.AsSpan()))
            {
                return false;
            }
        }
        return true;
    }

    internal void Remember(BattleModelOwner actor, byte frame, Frame entry, DrawSlot slot = default)
    {
        Cycle cycle = actors[(actor, slot)];
        ref FrameSet frames = ref cycle.Frames[frame];
        if (frames.Primary is { } primary && IsTranslation(primary.Matrices, entry.Matrices))
        {
            if (entry.Bytes > maximumTranslationBytes - translationBytes)
            {
                return;
            }
            frames.Translations ??= [];
            if (frames.Translations.TryAdd(Origin(entry.Matrices), entry))
            {
                frames.TranslationBytes += entry.Bytes;
                cycle.TranslationBytes += entry.Bytes;
                translationBytes += entry.Bytes;
            }
            return;
        }
        cycle.LastFrameBytes = entry.Bytes;
        long oldBytes = frames.Primary?.Bytes ?? 0;
        if (entry.Bytes > maximumRetainedBytes - retainedBytes + oldBytes)
        {
            return;
        }
        translationBytes -= frames.TranslationBytes;
        cycle.TranslationBytes -= frames.TranslationBytes;
        frames = new() { Primary = entry };
        cycle.Bytes += entry.Bytes - oldBytes;
        retainedBytes += entry.Bytes - oldBytes;
    }

    internal void RetireUndrawnActors(long callback)
    {
        foreach (var (key, cycle) in actors)
        {
            if (cycle.LastCallback != callback)
            {
                retainedBytes -= cycle.Bytes;
                translationBytes -= cycle.TranslationBytes;
                actors.Remove(key);
            }
        }
    }
}
