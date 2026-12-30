using System.Buffers.Binary;
using System.Numerics;
using Memoria.AutoPlay;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Observes the same event objects, input edges and field geometry as an interactive player.</summary>
public sealed class Ff9AutoPlayController
{
    private const float PromptDistance = 280;

    internal sealed class VisitTracker
    {
        private FieldState? previous;
        private int entry;

        internal string Key(FieldState field, int scenario, int mapIndex, int actor, int phase, string? objective)
        {
            if (previous != field)
            {
                previous = field;
                entry++;
            }
            // The same scripted exit must work on every trip. Keep exploration
            // coverage for visits without a specific route objective.
            int trip = objective == null ? 0 : entry;
            return $"{field.Map}/{scenario}/{mapIndex}/{actor}/{field.AttributeMask}/{phase}/{objective}/{trip}";
        }
    }

    private readonly Ff9Session session;
    private readonly VisitTracker visits = new();
    private readonly AutoPlayPlanner<IAutoPlayParticipantPolicyDeferral> planner = new();
    private readonly Queue<FieldInput> path = [];
    private readonly Ff9AutoPlayRoute.Footpath worldPath = new();
    private string? visitKey;
    private string? pending;
    private FieldActor? contactActor;
    private int contactTag;
    private FieldActor? contactRegion;
    private int confirmations;
    private int facingSteps;
    private int telescopeBand = -1;
    private Vector3? lastPosition;
    private DialogState? answeredPrompt;
    private (int Map, int Scenario, Vector3 From, Vector3 Target, int AtFrame)? failedRoute;
    private readonly Dictionary<(int Field, int Scenario, int Owner, int Message), int> answers = [];

    public Ff9AutoPlayController(Ff9Session session)
    {
        this.session = session;
    }

    public int Advance(int steps)
    {
        return AutoPlayScheduler.Advance(steps, () => !session.Finished, () => session.Tick(NextInput()));
    }

    public FieldInput NextInput()
    {
        if (session.GameOver || session.State.Ending != null)
        {
            return default;
        }
        if (session.Battle != null)
        {
            return Ff9AutoPlayRoute.BattleInput(session, session.Battle);
        }
        FieldState field = session.State;
        if (field.QuadMist is { } cards)
        {
            int button = cards.NextButton(session.Progress);
            return (field.LastButtons & button) == 0 ? new FieldInput(button) : default;
        }
        if (field.Selection is { } selection)
        {
            int button = Ff9AutoPlayRoute.SelectParty(session, selection);
            return (field.LastButtons & button) == 0 ? new FieldInput(button) : default;
        }
        if (field.SavePrompt)
        {
            return (field.LastButtons & Ff9Session.CancelButton) == 0 ? new FieldInput(Ff9Session.CancelButton) : default;
        }
        int scenario = BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
        if (field.Shop is { } menu)
        {
            return Ff9AutoPlayRoute.ShopInput(session, menu, scenario);
        }
        bool canConfirm = (field.LastButtons & Ff9Session.ConfirmButton) == 0;
        FieldInput confirm = canConfirm ? new FieldInput(Ff9Session.ConfirmButton) : default;
        if (field.Dialogs.Values.FirstOrDefault(dialog => dialog.PromptButton != 0 && dialog.Timer < 0 && (dialog.Flags & 32) != 0) is { } prompt)
        {
            if (ReferenceEquals(answeredPrompt, prompt) || (field.LastButtons & prompt.PromptButton) != 0)
            {
                return default;
            }
            answeredPrompt = prompt;
            return new FieldInput(prompt.PromptButton);
        }
        if (field.Dialogs.Values.FirstOrDefault(dialog => dialog.ChoiceCount > 0) is { } choice)
        {
            var key = (field.Map, scenario, choice.Owner, choice.TextId);
            int desired = Ff9AutoPlayRoute.Choice(session, scenario, choice, answers.ContainsKey(key)) ?? answers.GetValueOrDefault(key, choice.Selection);
            if (!choice.Available(desired))
            {
                desired = choice.NextChoice(desired, 1);
            }
            if (choice.Selection != desired)
            {
                return (field.LastButtons & 0x40) == 0 ? new FieldInput(0x40) : default;
            }
            if (canConfirm)
            {
                answers[key] = choice.NextChoice(desired, 1);
            }
            return confirm;
        }
        if (session.DialogBlocksInput || field.Naming.HasValue)
        {
            return confirm;
        }

        if (field.Map == 606 && scenario == 3140 && field.Dialogs.Values.Any(dialog => dialog.TextId == 401))
        {
            return Ff9AutoPlayRoute.TelescopeInput(session, ref telescopeBand, confirm);
        }
        if (Ff9AutoPlayRoute.PartyInput(session, scenario) is { } partyInput)
        {
            return partyInput;
        }
        if (!field.UserControl || field.MovementMasked)
        {
            if (path.Count > 0)
            {
                // A cutscene interrupted the walk before we reached the planned interaction.
                pending = null;
            }
            path.Clear();
            lastPosition = null;
            DialogState? hint = field.Dialogs.Values.FirstOrDefault(dialog => dialog.Timer < 0 && (dialog.Flags & 128) != 0);
            if (hint is { PromptButton: not 0 })
            {
                return new FieldInput(hint.PromptButton);
            }
            bool prompted = field.Bubble.HasValue || hint != null || field.Dialogs.Values.Any(dialog => dialog.Timer < 0 && (dialog.Flags is 0 or 16 || dialog.RaiseOffset != 0 && dialog.WaitTicks == 0));
            return Ff9AutoPlayRoute.ScriptInput(session, scenario) ?? (prompted ? confirm : default);
        }

        if (Ff9AutoPlayRoute.WatchEvent(field, scenario))
        {
            return (field.LastButtons & Ff9Session.SelectButton) == 0 ? new FieldInput(Ff9Session.SelectButton) : default;
        }

        if (session.Progress.World is WorldState world)
        {
            return Ff9AutoPlayRoute.WorldInput(session, world, scenario, confirm, worldPath);
        }

        FieldActor player = field.Actors[session.Machine.ControlId];
        if (field.Map == 2709 && session.Progress.TimerVisible && player.Position.Z is > 650 and < 820 &&
            field.OverlayVisibility.GetValueOrDefault(10) && field.OverlayColors.GetValueOrDefault(10)?[0] >= 128)
        {
            // Let the first row of lights fade before crossing the timed bridge room.
            return default;
        }
        if (field.Map == 1866 && scenario == 7200 && field.Bubble.HasValue && player.Position.Z > -1450)
        {
            // The ferry polls the action button directly at the end of the pier.
            return confirm;
        }
        if (field.Map == 1423 && scenario == 5900)
        {
            return Ff9AutoPlayRoute.TrapCorridorInput(session, player.Position);
        }
        Vector3? promptTarget = Ff9AutoPlayRoute.PromptTarget(session, scenario);
        if (promptTarget is Vector3 target && field.Bubble.HasValue && Vector3.Distance(target, player.Position) < PromptDistance)
        {
            path.Clear();
            return confirm;
        }
        string? objective = Ff9AutoPlayRoute.Objective(session, scenario, player.Position);
        // The script's map index distinguishes different entrances, including lift floors.
        int mapIndex = BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals.AsSpan(2));
        string current = visits.Key(field, scenario, mapIndex, session.Machine.ControlId, Ff9AutoPlayRoute.RoutePhase(session), objective);
        if (visitKey != current || lastPosition == player.Position && path.Count > 0 && field.Contact.Timer == 0)
        {
            if (visitKey != null && pending != null)
            {
                if (visitKey != current)
                {
                    planner.Completed(visitKey, pending, current, observedStoryChanged: true);
                }
                else
                {
                    planner.Block(current, pending, "Movement stopped before reaching the interaction.", AutoPlayBlockKind.Walking);
                }
            }
            pending = null;
            path.Clear();
            lastPosition = null;
            visitKey = current;
        }

        if (path.Count == 0 && pending != null)
        {
            // A character may have moved or blocked the planned approach. Check the
            // actual contact before pressing confirm at the end of the walk.
            if (pending == objective && confirmations == 0 && !Ff9AutoPlayRoute.WaitForTarget(field, scenario, pending) && ResumeApproach(player) && path.TryDequeue(out FieldInput approachStep))
            {
                lastPosition = player.Position;
                return approachStep;
            }
            if (facingSteps == 0 && !field.Bubble.HasValue && contactRegion != null && ApproachCenter(player, contactRegion) is { } approach)
            {
                return approach;
            }
            if (confirmations == 0 && facingSteps < 4 && field.Bubble == null && Ff9AutoPlayRoute.FaceInteraction(field, scenario, pending) is { } facing)
            {
                facingSteps++;
                return facing;
            }
            if (!Ff9AutoPlayRoute.CanConfirm(session, scenario, pending))
            {
                return default;
            }
            if (confirmations < 2 || Ff9AutoPlayRoute.WaitForTarget(field, scenario, pending))
            {
                if (canConfirm)
                {
                    confirmations++;
                }
                return confirm;
            }
            planner.Completed(current, pending);
            pending = null;
        }

        if (path.Count == 0)
        {
            if ((promptTarget ?? Ff9AutoPlayRoute.Destination(session, scenario)) is Vector3 destination)
            {
                if (failedRoute is { } retry && retry.Map == field.Map && retry.Scenario == scenario && retry.From == player.Position && retry.Target == destination && field.Frame - retry.AtFrame < Ff9Session.FieldTicksPerSecond)
                {
                    return default;
                }
                if (!FindRoute(player, destination, player.Size * 8, [], approachPrompt: promptTarget.HasValue))
                {
                    failedRoute = (field.Map, scenario, player.Position, destination, field.Frame);
                    return default;
                }
                failedRoute = null;
                if (path.Count == 0)
                {
                    return default;
                }
            }
            else
            {
                if (!TryPlan(current, player, objective, scenario))
                {
                    return default;
                }
            }
        }
        lastPosition = player.Position;
        return path.TryDequeue(out FieldInput step) ? step : confirm;
    }

    private bool ResumeApproach(FieldActor player)
    {
        if (contactRegion != null)
        {
            return !Ff9Session.InRegion(contactRegion.Region, MovementGeometry.Horizontal(player.Position)) && FindRoute(player, contactRegion, 2, allowPartialRegion: true);
        }
        return contactActor != null && session.FindContact(player, player.Position, contactTag, out _) != contactActor && FindRoute(player, contactActor, contactTag);
    }

    private bool TryPlan(string key, FieldActor player, string? objective, int scenario)
    {
        Dictionary<string, (FieldActor Actor, int Tag)> targets = [];
        List<AutoPlayEvent> candidates = [];
        foreach (EventObject item in session.Machine.Objects)
        {
            if (item.Kind is not (EventObjectKind.Region or EventObjectKind.Actor) || item.Id == session.Machine.ControlId)
            {
                continue;
            }

            FieldActor target = session.State.Actors[item.Id];
            for (int tag = 2; tag <= 3; tag++)
            {
                if (!item.HasTag(tag) || item.Kind == EventObjectKind.Actor && (target.Flags & (tag == 3 ? 8 : 2)) != 0)
                {
                    continue;
                }

                string id = $"{item.Id}/{tag}";
                // Region scripts may install the polygon on the first tick
                // after movement is enabled. Do not mark an absent path blocked.
                if (id == objective && item.Kind == EventObjectKind.Region && item.Tag == 0 && target.Region.Length == 0)
                {
                    return false;
                }
                Vector2 center = Center(target);
                int distance = (int)Vector2.Distance(center, new Vector2(player.Position.X, player.Position.Z));
                candidates.Add(new AutoPlayEvent(id, AutoPlayEventKind.Interaction, Order: distance));
                targets.Add(id, (target, tag));
            }
        }

        // A script can enable movement before its intended speaker starts accepting interactions.
        if (objective != null && !targets.ContainsKey(objective) && Ff9AutoPlayRoute.WaitForTarget(session.State, scenario, objective))
        {
            return false;
        }
        planner.Observe(new AutoPlayVisit(key, session.MapName), candidates);
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            AutoPlayPlanStep? step = planner.Plan(key, frontierPriority: (visit, item) => visit.Key == key && item.Id == objective ? -1 : 0);
            if (step == null || !targets.TryGetValue(step.Event.Id, out var target))
            {
                break;
            }
            if (FindRoute(player, target.Actor, target.Tag, allowPartialRegion: step.Event.Id == objective))
            {
                pending = step.Event.Id;
                contactTag = target.Tag;
                contactActor = target.Actor.Region.Length == 0 ? target.Actor : null;
                contactRegion = target.Tag == 2 && target.Actor.Region.Length > 0 ? target.Actor : null;
                confirmations = 0;
                facingSteps = 0;
                planner.BeginEvent(key, pending);
                return true;
            }
            planner.Block(key, step.Event.Id, "Interaction is unreachable on the active walkmesh.", AutoPlayBlockKind.Walking);
        }
        return true;
    }

    // Some region scripts test height or distance inside the polygon on each contact.
    // Continue inward while control is available and the next step makes progress.
    private FieldInput? ApproachCenter(FieldActor player, FieldActor region)
    {
        if (!session.TryPlayerLocation(player, out FieldLocation from))
        {
            return null;
        }
        Vector2 center = Center(region);
        Vector2 position = MovementGeometry.Horizontal(from.Position);
        float distance = Vector2.DistanceSquared(center, position);
        FieldInput? best = null;
        foreach (FieldInput step in Directions)
        {
            Vector3 next = from.Position + 30 * Vector3.Normalize(new Vector3(step.X, 0, step.Z));
            if (!session.TryPlayerStep(player, from, next, out FieldLocation location))
            {
                continue;
            }
            float remaining = Vector2.DistanceSquared(center, MovementGeometry.Horizontal(location.Position));
            if (remaining < distance)
            {
                best = step;
                distance = remaining;
            }
        }
        return best;
    }

    private static Vector2 Center(FieldActor target)
    {
        if (target.Region.Length == 0)
        {
            return new Vector2(target.Position.X, target.Position.Z);
        }
        Vector2 sum = Vector2.Zero;
        foreach (Vector2 point in target.Region)
        {
            sum += point;
        }
        return sum / target.Region.Length;
    }

    private static readonly FieldInput[] Directions = [new(0, 0, 1), new(0, 1, 0), new(0, 0, -1), new(0, -1, 0), new(0, 1, 1), new(0, -1, 1), new(0, 1, -1), new(0, -1, -1)];
    private sealed record Step(FieldLocation Position, PlayerContact Contact, FieldInput Input, Step? Previous, int Count);

    private bool FindRoute(FieldActor player, FieldActor target, int tag, bool allowPartialRegion = false)
    {
        Vector2 center = Center(target);
        return FindRoute(player, new Vector3(center.X, target.Position.Y, center.Y), 0, target.Region, target.Region.Length == 0 ? target : null, tag, allowPartialRegion: allowPartialRegion && tag == 2 && target.Region.Length > 0);
    }

    // Straight-line distance is misleading on stairways and bridges. Work back
    // through the walkable links once to guide the input search around floors
    // above or below the destination. Every actual step still uses player collision.
    private sealed class RouteDistances
    {
        private readonly Vector3[] centers;
        private readonly float[] costs;
        private readonly int[] successors;

        public RouteDistances(FieldWalkmesh mesh, FieldLocation destination, byte mask)
        {
            int count = mesh.Triangles.Count;
            centers = new Vector3[count];
            costs = new float[count];
            successors = new int[count];
            Array.Fill(costs, float.PositiveInfinity);
            Array.Fill(successors, -1);

            List<int>?[] incoming = new List<int>?[count];
            for (int i = 0; i < count; i++)
            {
                FieldTriangle triangle = mesh.Triangles[i];
                if (!triangle.IsWalkable(mask))
                {
                    continue;
                }

                var (a, b, c) = mesh.GetTriangle(i);
                centers[i] = (a + b + c) / 3;
                Connect(triangle.Neighbors.A);
                Connect(triangle.Neighbors.B);
                Connect(triangle.Neighbors.C);

                void Connect(int next)
                {
                    if (next >= 0)
                    {
                        (incoming[next] ??= []).Add(i);
                    }
                }
            }

            PriorityQueue<int, float> queue = new();
            int goal = destination.TriangleIndex;
            centers[goal] = destination.Position;
            costs[goal] = 0;
            queue.Enqueue(goal, 0);
            while (queue.TryDequeue(out int next, out float distance))
            {
                if (distance > costs[next] || incoming[next] is not { } previous)
                {
                    continue;
                }

                foreach (int index in previous)
                {
                    float candidate = distance + Vector3.Distance(centers[index], centers[next]);
                    if (costs[index] > candidate)
                    {
                        costs[index] = candidate;
                        successors[index] = next;
                        queue.Enqueue(index, candidate);
                    }
                }
            }
        }

        public float Remaining(FieldLocation location, Vector3 destination)
        {
            int next = successors[location.TriangleIndex];
            return next < 0 ? Vector3.Distance(location.Position, destination) : Vector3.Distance(location.Position, centers[next]) + costs[next];
        }
    }

    private bool FindRoute(FieldActor player, Vector3 destination, int radius, Vector2[] region, FieldActor? contactTarget = null, int tag = 0, bool approachPrompt = false, bool allowPartialRegion = false)
    {
        if (!session.TryPlayerLocation(player, out FieldLocation from))
        {
            if (!player.Pathing || session.Walkmesh == null)
            {
                return false;
            }
            // A script may leave the actor just outside the active mesh.
            // Start the search there and require the first step to enter it.
            from = new FieldLocation(-1, -1, player.Position);
        }
        Vector2 center = MovementGeometry.Horizontal(destination);
        RouteDistances? distances = null;
        if (region.Length == 0 && session.Walkmesh is { } mesh && mesh.TryLocate(destination.X, destination.Z, out FieldLocation goal, destination.Y, session.State.AttributeMask))
        {
            distances = new RouteDistances(mesh, goal, session.State.AttributeMask);
        }
        PriorityQueue<Step, float> queue = new();
        HashSet<(int Triangle, int X, int Z)> seen = [];
        const float stride = 30;
        float cell = stride / MathF.Sqrt(2);
        queue.Enqueue(new Step(from, session.State.Contact, default, null, 0), 0);
        Step? approach = null;
        Step? regionApproach = null;
        float regionDistance = Vector2.DistanceSquared(MovementGeometry.Horizontal(from.Position), center);
        float nearest = PromptDistance * PromptDistance;
        while (seen.Count < 16384 && queue.TryDequeue(out Step? node, out _))
        {
            Vector2 point = new(node.Position.Position.X, node.Position.Position.Z);
            if (!seen.Add((node.Position.TriangleIndex, (int)MathF.Round(point.X / cell), (int)MathF.Round(point.Y / cell))))
            {
                continue;
            }

            // Some scripted prompts sit beyond the walkable edge. Keep the
            // nearest reachable step in range, even for a small party leader.
            // Only a live prompt can confirm the interaction.
            float distanceSquared = Vector3.DistanceSquared(destination, node.Position.Position);
            if (approachPrompt && distanceSquared < nearest)
            {
                nearest = distanceSquared;
                approach = node;
            }
            bool reached = contactTarget != null
                ? session.FindContact(player, node.Position.Position, tag, out _) == contactTarget
                : region.Length > 0 ? Ff9Session.InRegion(region, point) : distanceSquared < radius * radius;
            if (reached)
            {
                approach = node;
                break;
            }
            if (allowPartialRegion)
            {
                float distance = Vector2.DistanceSquared(point, center);
                if (distance < regionDistance)
                {
                    regionDistance = distance;
                    regionApproach = node;
                }
            }

            foreach (FieldInput input in Directions)
            {
                Vector2 next = point + stride * Vector2.Normalize(new Vector2(input.X, input.Z));
                Vector3 target = new(next.X, node.Position.Position.Y, next.Y);
                PlayerContact contact = node.Contact;
                int cost = node.Count;
                bool moved;
                FieldLocation location;
                do
                {
                    cost++;
                    moved = session.TryPlayerStep(player, node.Position, target, ref contact, out location);
                }
                while (!moved && contact.Timer != 0 && contact.Recent);

                if (moved)
                {
                    float distance = region.Length == 0
                        ? distances?.Remaining(location, destination) ?? Vector3.Distance(location.Position, destination)
                        : Vector2.Distance(MovementGeometry.Horizontal(location.Position), center);
                    queue.Enqueue(new Step(location, contact, input, node, cost), cost + distance / stride);
                }
            }
        }
        // A live frontier at the search limit leaves the exit unresolved. Walk the
        // closer segment and let ResumeApproach search again from the actual position.
        if (approach == null && queue.Count > 0)
        {
            approach = regionApproach;
        }
        if (approach == null || approachPrompt && approach.Previous == null)
        {
            return false;
        }
        Stack<FieldInput> reversed = [];
        while (approach.Previous != null)
        {
            for (int tick = approach.Previous.Count; tick < approach.Count; tick++)
            {
                reversed.Push(approach.Input);
            }
            approach = approach.Previous;
        }
        foreach (FieldInput input in reversed)
        {
            path.Enqueue(input);
        }
        return true;
    }
}
