using System.Buffers.Binary;
using System.Numerics;
using Memoria.AutoPlay;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Observes the same event objects, input edges and field geometry as an interactive player.</summary>
public sealed class Ff9AutoPlayController
{
    private readonly Ff9Session session;
    private readonly AutoPlayPlanner<IAutoPlayParticipantPolicyDeferral> planner = new();
    private readonly Queue<FieldInput> path = [];
    private string? visitKey;
    private string? pending;
    private int confirmations;
    private Vector3? lastPosition;
    private readonly Dictionary<(int Field, int Scenario, int Owner, int Message), int> answers = [];

    public Ff9AutoPlayController(Ff9Session session)
    {
        this.session = session;
    }

    public int Advance(int steps)
    {
        return AutoPlayScheduler.Advance(steps, static () => true, () => session.Tick(NextInput()));
    }

    public FieldInput NextInput()
    {
        if (session.Battle != null)
        {
            return session.Battle.AutoPlayInput();
        }
        FieldState field = session.State;
        bool canConfirm = (field.LastButtons & Ff9Session.ConfirmButton) == 0;
        FieldInput confirm = canConfirm ? new FieldInput(Ff9Session.ConfirmButton) : default;
        int scenario = BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals);
        if (field.Dialogs.Values.FirstOrDefault(dialog => dialog.ChoiceCount > 0) is { } choice)
        {
            var key = (field.Map, scenario, choice.Owner, choice.TextId);
            int desired = answers.GetValueOrDefault(key, choice.Selection);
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
        if (field.DialogWaits.Count > 0 || field.Naming.HasValue)
        {
            return confirm;
        }

        if (!field.UserControl)
        {
            if (path.Count > 0)
            {
                // A cutscene interrupted the walk before we reached the planned interaction.
                pending = null;
            }
            path.Clear();
            lastPosition = null;
            return Ff9AutoPlayRoute.ScriptInput(session, scenario) ?? (field.Bubble != 0 ? confirm : default);
        }

        string current = $"{field.Map}/{scenario}";
        FieldActor player = field.Actors[session.Machine.ControlId];
        if (visitKey != current || lastPosition == player.Position && path.Count > 0)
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
            if (confirmations < 2)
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
            if (Ff9AutoPlayRoute.Leader(field.Map, scenario) is int leader && field.Actors.TryGetValue(leader, out FieldActor? guide))
            {
                FindRoute(player, guide, 2);
                if (path.Count == 0)
                {
                    return default;
                }
            }
            else
            {
                Plan(current, player, Ff9AutoPlayRoute.Objective(field.Map, scenario));
            }
        }
        lastPosition = player.Position;
        return path.TryDequeue(out FieldInput step) ? step : confirm;
    }

    private void Plan(string key, FieldActor player, string? objective)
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
                Vector2 center = Center(target);
                int distance = (int)Vector2.Distance(center, new Vector2(player.Position.X, player.Position.Z));
                candidates.Add(new AutoPlayEvent(id, AutoPlayEventKind.Interaction, Order: distance));
                targets.Add(id, (target, tag));
            }
        }

        planner.Observe(new AutoPlayVisit(key, session.Field.Name), candidates);
        for (int attempt = 0; attempt < candidates.Count; attempt++)
        {
            AutoPlayPlanStep? step = planner.Plan(key, frontierPriority: (visit, item) => visit.Key == key && item.Id == objective ? -1 : 0);
            if (step == null || !targets.TryGetValue(step.Event.Id, out var target))
            {
                break;
            }
            if (FindRoute(player, target.Actor, target.Tag))
            {
                pending = step.Event.Id;
                confirmations = 0;
                planner.BeginEvent(key, pending);
                return;
            }
            planner.Block(key, step.Event.Id, "Interaction is unreachable on the active walkmesh.", AutoPlayBlockKind.Walking);
        }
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
    private sealed record Step(FieldLocation Position, FieldInput Input, Step? Previous, int Count);

    private bool FindRoute(FieldActor player, FieldActor target, int tag)
    {
        if (!session.TryPlayerLocation(player, out FieldLocation from))
        {
            return false;
        }
        Vector2 center = Center(target);
        int radius = 4 * (tag == 3 ? player.TalkRadius + target.TalkRadius : player.CollisionRadius + target.CollisionRadius);
        PriorityQueue<Step, float> queue = new();
        HashSet<(int Triangle, int X, int Z)> seen = [];
        const float stride = 30;
        float cell = stride / MathF.Sqrt(2);
        queue.Enqueue(new Step(from, default, null, 0), 0);
        while (queue.TryDequeue(out Step? node, out _) && seen.Count < 16384)
        {
            Vector2 point = new(node.Position.Position.X, node.Position.Position.Z);
            if (!seen.Add((node.Position.TriangleIndex, (int)MathF.Round(point.X / cell), (int)MathF.Round(point.Y / cell))))
            {
                continue;
            }

            bool reached = target.Region.Length > 0 ? Ff9Session.InRegion(target.Region, point) : Vector3.Distance(target.Position, node.Position.Position) < radius;
            if (reached)
            {
                Stack<FieldInput> reversed = [];
                while (node.Previous != null)
                {
                    reversed.Push(node.Input);
                    node = node.Previous;
                }
                foreach (FieldInput input in reversed)
                {
                    path.Enqueue(input);
                }
                return true;
            }

            foreach (FieldInput input in Directions)
            {
                Vector2 next = point + stride * Vector2.Normalize(new Vector2(input.X, input.Z));
                if (session.TryPlayerStep(player, node.Position, new Vector3(next.X, node.Position.Position.Y, next.Y), out FieldLocation location))
                {
                    int cost = node.Count + 1;
                    float distance = Vector2.Distance(MovementGeometry.Horizontal(location.Position), center);
                    queue.Enqueue(new Step(location, input, node, cost), cost + distance / stride);
                }
            }
        }
        return false;
    }
}
