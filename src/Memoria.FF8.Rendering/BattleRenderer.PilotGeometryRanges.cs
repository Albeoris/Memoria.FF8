using Memoria.FF8.Runtime;

namespace Memoria.FF8.Rendering;

public sealed partial class BattleRenderer
{
    private sealed class NativeBattlePilotGeometryRanges
    {
        private readonly Dictionary<NativeBattlePilotVisualIdentity, NativeBattlePilotPoseSurface> surfaces = [];
        private readonly HashSet<NativeBattlePilotVisualIdentity> surfaceDomains = [];
        private readonly HashSet<NativeBattlePilotVisualIdentity> explicitDomains = [];
        private readonly HashSet<NativeBattlePilotModelPose> poses = new(ReferenceEqualityComparer.Instance);

        internal bool TryPrepare(NativeBattleResolvedCommandList commands, Dictionary<NativeBattlePilotVisualIdentity, NativeBattlePilotGeometryReference> explicitGeometry)
        {
            NativeBattlePilotModelPose? previousPose = null;
            foreach (ref readonly NativeBattleLogicalResolvedCommand resolved in commands)
            {
                NativeBattlePilotGeometryReference pilot = resolved.Command.Pilot;
                if (pilot.IsEmpty)
                {
                    continue;
                }
                if (pilot.TryGetPosedPolygonOwner(out NativeBattlePilotModelPose? pose))
                {
                    if (!ReferenceEquals(pose, previousPose) && poses.Add(pose) && !TryAddPose(pose))
                    {
                        return false;
                    }
                    previousPose = pose;
                    continue;
                }
                NativeBattlePilotVisualIdentity identity = pilot.Identity;
                NativeBattlePilotVisualIdentity domain = identity with { Primitive = 0 };
                if (pilot.ModelPose is not null || surfaceDomains.Contains(domain))
                {
                    return false;
                }
                explicitDomains.Add(domain);
                explicitGeometry[identity] = pilot;
            }
            return true;
        }

        private bool TryAddPose(NativeBattlePilotModelPose pose)
        {
            foreach (NativeBattlePilotPoseSurface surface in pose.GeometrySurfaces())
            {
                int count = surface.PolygonCount;
                if (count == 0)
                {
                    continue;
                }
                NativeBattlePilotVisualIdentity identity = surface.Identity;
                ulong end = (ulong)(uint)identity.Primitive * NativeBattlePilotPoseSurface.PolygonSlots + (uint)count - 1;
                NativeBattlePilotVisualIdentity domain = identity with { Primitive = 0 };
                // Disjoint domains preserve last-writer order. The ordinary ordered index handles overlapping poses and overrides.
                if (end > uint.MaxValue || count > NativeBattlePilotPoseSurface.PolygonSlots || explicitDomains.Contains(domain) || !surfaces.TryAdd(identity, surface))
                {
                    return false;
                }
                surfaceDomains.Add(domain);
            }
            return true;
        }

        internal bool TryGet(NativeBattlePilotVisualIdentity identity, out NativeBattlePilotGeometryReference pilot)
        {
            if (surfaces.Count != 0)
            {
                uint encoded = unchecked((uint)identity.Primitive);
                int mesh = (int)(encoded / NativeBattlePilotPoseSurface.PolygonSlots);
                int polygon = (int)(encoded % NativeBattlePilotPoseSurface.PolygonSlots);
                if (surfaces.TryGetValue(identity with { Primitive = mesh }, out NativeBattlePilotPoseSurface surface) && polygon < surface.PolygonCount)
                {
                    pilot = surface.ReadPolygon(polygon);
                    return true;
                }
            }
            pilot = default;
            return false;
        }

        internal void Clear()
        {
            poses.Clear();
            surfaceDomains.Clear();
            explicitDomains.Clear();
            surfaces.Clear();
        }
    }
}
