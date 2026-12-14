using System.Numerics;
using Albeoris.Games.FF8.Jsm;
using Memoria.FF8.Assets;
using Memoria.FF8.Events;

namespace Memoria.FF8;

internal enum AutoPlayTargetKind
{
    Talk,
    Contact,
    Gateway
}

internal sealed record AutoPlayTarget(string Id, AutoPlayTargetKind Kind, float X, float Y, float Z, int Triangle, int ObjectId = -1, int? DestinationField = null, bool ChangesStory = false, int Order = 0, float? ApproachX = null, float? ApproachY = null, float? ApproachZ = null, int? ApproachTriangle = null, int Direction = 0, bool RequiresConfirm = false)
{
    public string CoverageId => string.Join(':', Id.Split(':').Take(3));
}

internal sealed partial class GameWorld
{
    public string AutoPlayRegion => Field?.Name is string name && name.Length >= 2 ? name[..2] : "field";

    public IReadOnlyList<AutoPlayTarget> DiscoverAutoPlayTargets()
    {
        if (Field is null || !HasCurrentFieldAllocation || !Events.CanAcceptMovementInput || Events.PlayerActor is not ActorState player || player.NativeScriptMovement is { Active: true, Suspended: false } || player.NativeJump is { Active: true } || player.NativeLadder is { Active: true } || player.NativeLadderMode3 is { Active: true })
        {
            return [];
        }
        IReadOnlyList<AutoPlayTarget> targets = DiscoverAutoPlayTargets(Field, Events, player);
        if (!NeedsAutoPlayWorldGatewayOwnerLookup(Field.Id, targets, Events.InfGateways))
        {
            return targets;
        }
        ushort story = session.State.WorldEntryMemory?.StoryWord ?? throw new NotSupportedException("World gateway discovery requires its typed native story memory.");
        NativeWorldAllocationClause clause = assets.ReadNativeWorldAllocationClause(story);
        return FilterAutoPlayWorldGatewayTargets(Field.Id, targets, Events.InfGateways, clause);
    }

    internal static bool NeedsAutoPlayWorldGatewayOwnerLookup(int fieldId, IReadOnlyList<AutoPlayTarget> targets, IReadOnlyList<InfGateway> gateways)
    {
        HashSet<string> available = targets.Where(target => target.Kind == AutoPlayTargetKind.Gateway).Select(target => target.CoverageId).ToHashSet(StringComparer.Ordinal);
        return gateways.Select((gateway, index) => (Gateway: gateway, Index: index))
            .Any(item => item.Gateway.Destination.FieldId is >= 0 and < 72 && unchecked((byte)item.Gateway.Destination.Triangle) <= 9 && available.Contains($"{fieldId}:gateway:{item.Index}"));
    }

    internal static IReadOnlyList<AutoPlayTarget> FilterAutoPlayWorldGatewayTargets(int fieldId, IReadOnlyList<AutoPlayTarget> targets, IReadOnlyList<InfGateway> gateways, NativeWorldAllocationClause clause)
    {
        HashSet<string> unavailable = gateways.Select((gateway, index) => (Gateway: gateway, Index: index))
            .Where(item => item.Gateway.Destination.FieldId is >= 0 and < 72 && clause.HasRequestedFootObject(unchecked((byte)item.Gateway.Destination.Triangle)) == false)
            .Select(item => $"{fieldId}:gateway:{item.Index}").ToHashSet(StringComparer.Ordinal);
        return targets.Where(target => target.Kind != AutoPlayTargetKind.Gateway || !unavailable.Contains(target.CoverageId)).ToArray();
    }

    internal static IReadOnlyList<AutoPlayTarget> DiscoverAutoPlayTargets(FieldAssets field, EventEngine events, ActorState player)
    {
        JsmProgram program = JsmProgram.Read(field.Jsm, field.ScriptActors.Count);
        HashSet<int> reachable = AutoPlayReachableTriangles(field.Walkmesh, player.WalkmeshTriangle, events.Scene.LockedTriangles);
        HashSet<int> excluded = Enumerable.Range(0, field.Walkmesh.Triangles.Count).Where(index => !reachable.Contains(index)).ToHashSet();
        excluded.UnionWith(events.Scene.LockedTriangles);
        List<AutoPlayTarget> targets = [];
        bool Resolve(float x, float y, float z, out Vector3 position, out int triangle)
        {
            return field.Walkmesh.TryPosition(x, y, z, 256, out position, out triangle, excluded);
        }
        foreach (int objectId in events.Scene.NativeActorObjectIds)
        {
            ActorState actor = events.Actors[objectId];
            if (objectId == player.ObjectId || !actor.Active || actor.ModelId is < 0 or ushort.MaxValue)
            {
                continue;
            }
            EventObject obj = program.Objects[objectId];
            if (actor.TalkEnabled && obj.Scripts.Count > 2 && AutoPlayHasBody(program, obj.Scripts[2]))
            {
                int before = targets.Count;
                AddActorTarget(actor, obj.Scripts[2], AutoPlayTargetKind.Talk, "talk", Math.Max(1, ((ushort)player.PushRadius + (ushort)actor.TalkRadius) * 0.75f));
                if (targets.Count == before)
                {
                    // The actor can stand beyond a locked edge while remaining
                    // within ordinary talk range of the reachable walkmesh.
                    AddActorTarget(actor, obj.Scripts[2], AutoPlayTargetKind.Talk, "talk", Math.Max(1, (ushort)player.PushRadius + (ushort)actor.TalkRadius - 1), ":outer");
                }
            }
            if (actor.PushEnabled && obj.Scripts.Count > 3 && AutoPlayHasBody(program, obj.Scripts[3]))
            {
                int before = targets.Count;
                AddActorTarget(actor, obj.Scripts[3], AutoPlayTargetKind.Contact, "push", Math.Max(1, ((ushort)player.PushRadius + (ushort)actor.PushRadius) * 0.25f));
                if (targets.Count == before)
                {
                    // The collision envelope can reach this component even when the actor and its inner samples do not.
                    AddActorTarget(actor, obj.Scripts[3], AutoPlayTargetKind.Contact, "push", Math.Max(1, ((ushort)player.PushRadius + (ushort)actor.PushRadius) * 0.5f), ":outer");
                }
            }
        }
        foreach (EventObject obj in program.Objects.Where(obj => obj.IsDoor))
        {
            ActorState actor = events.Actors[obj.Index];
            if (actor.Active && actor.LineEnabled && actor.LineStart is Vector3 start && actor.LineEnd is Vector3 end)
            {
                EventScript[] contacts = obj.Scripts.Skip(3).Take(5).Where(script => AutoPlayHasBody(program, script)).ToArray();
                if (contacts.Length > 0)
                {
                    AddSegment($"line:{obj.Index}", AutoPlayTargetKind.Contact, start, end, obj.Index, contacts, null, allowSameSideFacing: obj.Scripts.Count > 3 && AutoPlayHasBody(program, obj.Scripts[3]) || obj.Scripts.Count > 5 && AutoPlayHasBody(program, obj.Scripts[5]));
                }
                if (obj.Scripts.Count > 2 && AutoPlayHasBody(program, obj.Scripts[2]))
                {
                    AddSegment($"line-action:{obj.Index}", AutoPlayTargetKind.Contact, start, end, obj.Index, [obj.Scripts[2]], null, true, true);
                }
            }
        }
        EventObject[] areas = program.NativeObjects.Select(index => program.Objects[index]).Where(obj => obj.IsArea).ToArray();
        for (int index = 0; index < events.InfAreaTriggers.Count; index++)
        {
            InfAreaTrigger area = events.InfAreaTriggers[index];
            if ((uint)area.AreaIndex < areas.Length && events.Actors[areas[area.AreaIndex].Index] is { Active: true, DoorLineEnabled: true } actor && areas[area.AreaIndex].Scripts.Count > 2 && AutoPlayHasBody(program, areas[area.AreaIndex].Scripts[2]))
            {
                AddSegment($"area:{index}", AutoPlayTargetKind.Contact, area.Start, area.End, actor.ObjectId, [areas[area.AreaIndex].Scripts[2]], null);
            }
        }
        if (!events.Scene.MapJumpDisabled)
        {
            for (int index = 0; index < events.InfGateways.Count; index++)
            {
                InfGateway gateway = events.InfGateways[index];
                if (gateway.Destination.FieldId != 0x7FFF && (gateway.Destination.FieldId < 72 || gateway.Destination.Triangle is >= 0 and < 0x7FFF) && AutoPlayTraversalPolicy.CanEnterField(field.Id, gateway.Destination.FieldId, events.Variables.GetValueOrDefault(256), events.ExamTimer))
                {
                    AddSegment($"gateway:{index}", AutoPlayTargetKind.Gateway, gateway.Start, gateway.End, -1, [], gateway.Destination.FieldId);
                }
            }
        }
        return targets.OrderBy(target => target.Order).ThenBy(target => target.Id, StringComparer.Ordinal).ToArray();

        void AddActorTarget(ActorState actor, EventScript script, AutoPlayTargetKind kind, string label, float radius, string suffix = "")
        {
            (int? Destination, bool ChangesStory)? facts = null;
            // Multiple approaches allow the ordinary action query to resolve occlusion and competing actors.
            for (int side = 0; side < 8; side++)
            {
                float angle = side * MathF.PI / 4;
                float x = MathF.Round(actor.X + MathF.Sin(angle) * radius);
                float y = MathF.Round(actor.Y - MathF.Cos(angle) * radius);
                if (!Resolve(x, y, actor.Z, out Vector3 position, out int triangle))
                {
                    continue;
                }
                Vector3? approach = null;
                int? approachTriangle = null;
                if (kind == AutoPlayTargetKind.Contact)
                {
                    float distance = (ushort)player.PushRadius + (ushort)actor.PushRadius + 2;
                    if (suffix == ":outer")
                    {
                        distance = ((ushort)player.PushRadius + (ushort)actor.PushRadius) / 2f + (ushort)player.PushRadius + 2;
                    }
                    if (!Resolve(actor.X + MathF.Sin(angle) * distance, actor.Y - MathF.Cos(angle) * distance, actor.Z, out Vector3 resolved, out int resolvedTriangle))
                    {
                        continue;
                    }
                    approach = resolved;
                    approachTriangle = resolvedTriangle;
                }
                facts ??= AnalyzeAutoPlayScript(program, script);
                targets.Add(new AutoPlayTarget($"{field.Id}:{label}:{actor.ObjectId}:{side}{suffix}", kind, position.X, position.Y, position.Z, triangle, actor.ObjectId, facts.Value.Destination, facts.Value.ChangesStory, side, approach?.X, approach?.Y, approach?.Z, approachTriangle, AutoPlayDirection(position, new Vector3(actor.X, actor.Y, actor.Z))));
            }
        }

        void AddSegment(string id, AutoPlayTargetKind kind, Vector3 start, Vector3 end, int objectId, IReadOnlyList<EventScript> scripts, int? destination, bool requiresConfirm = false, bool allowSameSideFacing = false)
        {
            Vector2 segment = new(end.X - start.X, end.Y - start.Y);
            if (segment.LengthSquared() == 0)
            {
                return;
            }
            Vector2 normal = Vector2.Normalize(new Vector2(-segment.Y, segment.X));
            float distance = Math.Max(1, Math.Min(8, (ushort)player.PushRadius / 2f));
            int before = targets.Count;
            bool? changesStory = null;
            AddSamples(distance, useActionReach: false);
            if (requiresConfirm && targets.Count == before)
            {
                // Wall-mounted actions can be reachable from the floor even
                // when neither side of the line has a surface at eight units.
                for (float fraction = 0.25f; fraction < 1 && targets.Count == before; fraction += 0.125f)
                {
                    float reach = (ushort)player.PushRadius * fraction;
                    if (reach > distance)
                    {
                        AddSamples(reach, useActionReach: true);
                    }
                }
            }

            void AddSamples(float offsetDistance, bool useActionReach)
            {
                float radius = (ushort)player.PushRadius;
                for (int sample = 0; sample < 3; sample++)
                {
                    Vector3 midpoint = Vector3.Lerp(start, end, (sample + 1) / 4f);
                    for (int side = 0; side < 2; side++)
                    {
                        Vector2 offset = normal * offsetDistance * (side == 0 ? 1 : -1);
                        if (!Resolve(MathF.Round(midpoint.X + offset.X), MathF.Round(midpoint.Y + offset.Y), midpoint.Z, out Vector3 position, out int triangle) ||
                            useActionReach && Vector3.DistanceSquared(position, midpoint) >= radius * radius)
                        {
                            continue;
                        }
                        string suffix = string.Empty;
                        if (useActionReach || !Resolve(MathF.Round(midpoint.X - offset.X), MathF.Round(midpoint.Y - offset.Y), midpoint.Z, out Vector3 approach, out int approachTriangle))
                        {
                            if (!allowSameSideFacing)
                            {
                                continue;
                            }
                            if (useActionReach)
                            {
                                approach = position;
                                approachTriangle = triangle;
                            }
                            else if (!Resolve(MathF.Round(midpoint.X + offset.X * 2), MathF.Round(midpoint.Y + offset.Y * 2), midpoint.Z, out approach, out approachTriangle))
                            {
                                continue;
                            }
                            suffix = ":facing";
                        }
                        int direction = useActionReach ? AutoPlayDirection(position, midpoint) : AutoPlayDirection(approach, position);
                        if (changesStory is null)
                        {
                            changesStory = false;
                            foreach (EventScript script in scripts)
                            {
                                var facts = AnalyzeAutoPlayScript(program, script);
                                destination ??= facts.Destination;
                                changesStory |= facts.ChangesStory;
                                if (destination.HasValue && changesStory.Value)
                                {
                                    break;
                                }
                            }
                        }
                        targets.Add(new AutoPlayTarget($"{field.Id}:{id}:{sample}:{side}{suffix}", kind, position.X, position.Y, position.Z, triangle, objectId, destination, changesStory.Value, sample * 2 + side, approach.X, approach.Y, approach.Z, approachTriangle, direction, requiresConfirm));
                    }
                }
            }
        }
    }

    internal static HashSet<int> AutoPlayReachableTriangles(FieldWalkmesh walkmesh, int start, IReadOnlySet<int> locked)
    {
        HashSet<int> reached = [];
        Queue<int> pending = new();
        pending.Enqueue(start);
        while (pending.TryDequeue(out int index))
        {
            if ((uint)index >= walkmesh.Triangles.Count || !reached.Add(index))
            {
                continue;
            }
            WalkmeshTriangle triangle = walkmesh.Triangles[index];
            EnqueueNeighbor(triangle.NeighborA);
            EnqueueNeighbor(triangle.NeighborB);
            EnqueueNeighbor(triangle.NeighborC);
        }
        return reached;

        void EnqueueNeighbor(int neighbor)
        {
            if (!locked.Contains(neighbor))
            {
                pending.Enqueue(neighbor);
            }
        }
    }

    private static int AutoPlayDirection(Vector3 from, Vector3 to) => (int)MathF.Round(MathF.Atan2(to.X - from.X, from.Y - to.Y) * 128 / MathF.PI) & 255;

    private static bool AutoPlayHasBody(JsmProgram program, EventScript script) => script.ReachableOperations.Any(index => program.Operations[index].Opcode is not (Jsm.Opcode.LBL or Jsm.Opcode.RET));

    internal static bool AutoPlayScriptChangesStory(JsmProgram program, EventScript script)
    {
        return AnalyzeAutoPlayScript(program, script).ChangesStory;
    }

    internal static int? AutoPlayScriptDestination(JsmProgram program, EventScript script)
    {
        return AnalyzeAutoPlayScript(program, script).Destination;
    }

    private static (int? Destination, bool ChangesStory) AnalyzeAutoPlayScript(JsmProgram program, EventScript script)
    {
        int? destination = null;
        bool ambiguous = false;
        bool changesStory = false;
        foreach (int index in AutoPlayScriptClosure(program, script))
        {
            JsmOperation operation = program.Operations[index];
            int width = operation.Opcode switch { Jsm.Opcode.POPM_B => 1, Jsm.Opcode.POPM_W => 2, Jsm.Opcode.POPM_L => 4, _ => 0 };
            // The canonical global story progress occupies the two bytes at 256.
            changesStory |= operation.Opcode == Jsm.Opcode.CLEAR || width > 0 && operation.Parameter < 258 && operation.Parameter + width > 256;
            int count = operation.Opcode switch { Jsm.Opcode.MAPJUMP => 4, Jsm.Opcode.MAPJUMP3 => 5, Jsm.Opcode.MAPJUMPO => 2, _ => 0 };
            if (count == 0 || index < count)
            {
                continue;
            }
            int operand = index - count;
            while (operand < index && program.Operations[operand].Opcode == Jsm.Opcode.PSHN_L)
            {
                operand++;
            }
            if (operand == index)
            {
                int field = unchecked((ushort)program.Operations[index - count].Parameter);
                destination ??= field;
                ambiguous |= destination != field;
            }
        }
        return (ambiguous ? null : destination, changesStory);
    }

    private static HashSet<int> AutoPlayScriptClosure(JsmProgram program, EventScript script)
    {
        HashSet<int> operations = [];
        Queue<EventScript> pending = new();
        pending.Enqueue(script);
        while (pending.TryDequeue(out EventScript? current))
        {
            foreach (int index in current.ReachableOperations)
            {
                if (!operations.Add(index))
                {
                    continue;
                }
                JsmOperation operation = program.Operations[index];
                bool partyRequest = operation.Opcode is Jsm.Opcode.PREQ or Jsm.Opcode.PREQSW or Jsm.Opcode.PREQEW;
                bool objectRequest = operation.Opcode is Jsm.Opcode.REQ or Jsm.Opcode.REQSW or Jsm.Opcode.REQEW;
                if (!partyRequest && !objectRequest || partyRequest && (uint)operation.Parameter >= 3 || objectRequest && (uint)operation.Parameter >= program.NativeObjects.Count)
                {
                    continue;
                }
                int? selector = index > current.Start && current.ContainsOperation(index - 1) && program.Operations[index - 1].Opcode == Jsm.Opcode.PSHN_L && !AutoPlaySourceHasInteriorEntry(program, current, index - 1, index) ? program.Operations[index - 1].Parameter : null;
                if (partyRequest)
                {
                    foreach (EventScript requested in AutoPlayPartyRequestScripts(program, selector))
                    {
                        pending.Enqueue(requested);
                    }
                    continue;
                }
                EventObject target = program.Objects[program.NativeObjects[operation.Parameter]];
                foreach (EventScript requested in target.Scripts)
                {
                    if (selector is null || requested.Id == unchecked((ushort)selector.Value))
                    {
                        pending.Enqueue(requested);
                    }
                }
            }
        }
        return operations;
    }

    private static IReadOnlyList<EventScript> AutoPlayPartyRequestScripts(JsmProgram program, int? selector)
    {
        if (selector is null)
        {
            return program.NativeScriptPointers.Select(pointer => pointer.Script).ToArray();
        }
        int[] possibleActors = program.NativeActorObjects.ToArray();
        List<EventScript> requested = [];
        foreach (int objectId in possibleActors)
        {
            try
            {
                requested.Add(program.ResolveNativeRequestPointer(objectId, selector.Value, possibleActors).Script);
            }
            catch (NotSupportedException)
            {
                // Unknown execution admission must not omit possible story writes or predicate reads.
                return program.NativeScriptPointers.Select(pointer => pointer.Script).ToArray();
            }
        }
        return requested;
    }
}
