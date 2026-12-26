using System.Numerics;
using Memoria.FF9.Formats;

namespace Memoria.FF9.Runtime;

/// <summary>Applies field scripts to a session-local walkmesh and records the changed links.</summary>
public sealed class FieldWalkmeshController
{
    private readonly FieldState state;
    private readonly FieldTriangle[] triangles;
    private readonly FieldEdge[] edges;
    private readonly IReadOnlyList<FieldFloor> origins;
    private readonly FieldFloor[] floors;

    public FieldWalkmeshController(FieldWalkmesh source, FieldState state)
    {
        this.state = state;
        triangles = [.. source.Triangles];
        edges = [.. source.Edges];
        origins = source.Floors;
        floors = [.. origins];
        Mesh = source with { Triangles = triangles, Edges = edges, Floors = floors };
        if (state.FloorSimulation is { } simulation)
        {
            foreach ((int floor, Vector3 position) in simulation.Positions)
            {
                if ((uint)floor >= floors.Length)
                {
                    throw new InvalidDataException($"Invalid simulated floor {floor}.");
                }
                floors[floor] = floors[floor] with { Position = position };
            }
        }
        foreach ((int index, bool enabled) in state.ActiveTriangles)
        {
            ApplyTriangle(index, enabled);
        }
        foreach ((int index, FieldIndices neighbors) in state.TriangleNeighbors)
        {
            if ((uint)index >= triangles.Length || !ValidNeighbor(neighbors.A) || !ValidNeighbor(neighbors.B) || !ValidNeighbor(neighbors.C))
            {
                throw new InvalidDataException($"Invalid walkmesh neighbors on triangle {index}.");
            }
            triangles[index] = triangles[index] with { Neighbors = neighbors };
        }
        foreach ((int index, int clone) in state.EdgeClones)
        {
            if ((uint)index >= edges.Length || (uint)clone >= 3)
            {
                throw new InvalidDataException($"Invalid walkmesh edge link {index}.");
            }
            edges[index] = edges[index] with { CloneIndex = clone };
        }
    }

    public FieldWalkmesh Mesh { get; }

    private bool ValidNeighbor(int index) => index == -1 || (uint)index < triangles.Length;

    private void ApplyTriangle(int index, bool enabled)
    {
        if ((uint)index >= triangles.Length)
        {
            throw new InvalidDataException($"Invalid walkmesh triangle {index}.");
        }
        FieldTriangle triangle = triangles[index];
        triangles[index] = triangle with { Flags = enabled ? triangle.Flags | 1 : triangle.Flags & ~1 };
    }

    public void SetTriangle(int index, bool enabled)
    {
        ApplyTriangle(index, enabled);
        state.ActiveTriangles[index] = enabled;
    }

    public void SetFloor(int index, bool enabled)
    {
        if ((uint)index >= Mesh.Floors.Count)
        {
            throw new InvalidDataException($"Invalid walkmesh floor {index}.");
        }
        foreach (int triangle in Mesh.Floors[index].Triangles)
        {
            SetTriangle(triangle, enabled);
        }
    }

    public FieldFloorMotion Motion(int index)
    {
        if ((uint)index >= FieldFloorMotion.Capacity)
        {
            throw new InvalidDataException($"Invalid floor simulation {index}.");
        }
        FloorSimulation simulation = state.FloorSimulation ??= new FloorSimulation();
        if (!simulation.Tracks.TryGetValue(index, out FieldFloorMotion? track))
        {
            track = new FieldFloorMotion();
            simulation.Tracks.Add(index, track);
        }
        return track;
    }

    public void AdvanceFloors()
    {
        if (state.FloorSimulation is not { } simulation)
        {
            return;
        }

        foreach ((int index, FieldFloorMotion track) in simulation.Tracks)
        {
            if (!track.IsMoving)
            {
                continue;
            }
            int floor = track.Floor;
            int axis = track.Axis;
            if ((uint)index >= FieldFloorMotion.Capacity || (uint)floor >= floors.Length || (uint)axis >= 3)
            {
                throw new InvalidDataException($"Invalid floor simulation {index} for floor {floor}, axis {axis}.");
            }

            // Floor placement is absolute relative to the original geometry.
            // Occupants move by the difference between the two samples.
            Vector3 position = floors[floor].Position;
            position[axis] = (short)(origins[floor].Position[axis] - track.Current);
            simulation.Positions[floor] = position;
            floors[floor] = floors[floor] with { Position = position };
            foreach (FieldActor actor in state.Actors.Values)
            {
                if (actor.Pathing && actor.Floor == floor && actor.Triangle >= 0)
                {
                    Vector3 point = actor.Position;
                    point[axis] -= track.Current - track.Previous;
                    actor.Position = point;
                }
            }
            track.Evaluate();
        }
    }

    public void SetFrame(int animation, int frame)
    {
        if ((uint)animation >= Mesh.Animations.Count || (uint)frame >= Mesh.Animations[animation].Frames.Count)
        {
            return;
        }

        IReadOnlyList<FieldFloorFrame> frames = Mesh.Animations[animation].Frames;
        FieldFloorFrame? previous = null;
        foreach (FieldFloorFrame candidate in frames)
        {
            foreach (int index in candidate.Triangles)
            {
                if ((triangles[index].Flags & 1) != 0)
                {
                    previous = candidate;
                }
                SetTriangle(index, false);
            }
        }

        FieldFloorFrame selected = frames[frame];
        foreach (int index in selected.Triangles)
        {
            SetTriangle(index, true);
        }
        if (ReferenceEquals(previous, selected))
        {
            return;
        }
        if (previous != null)
        {
            TransferOccupants(previous, selected);
        }
        foreach (int index in selected.Triangles)
        {
            FieldTriangle triangle = triangles[index];
            Link(index, 0, triangle.Neighbors.A, triangle.Edges.A);
            Link(index, 1, triangle.Neighbors.B, triangle.Edges.B);
            Link(index, 2, triangle.Neighbors.C, triangle.Edges.C);
        }
    }

    private void TransferOccupants(FieldFloorFrame previous, FieldFloorFrame selected)
    {
        foreach (FieldActor actor in state.Actors.Values)
        {
            if (!actor.Pathing || actor.Triangle < 0)
            {
                continue;
            }

            // Corresponding triangles have the same ordinal in each animation frame.
            for (int i = 0; i < previous.Triangles.Count; i++)
            {
                if (previous.Triangles[i] != actor.Triangle)
                {
                    continue;
                }
                if (i >= selected.Triangles.Count)
                {
                    throw new InvalidDataException("The selected walkmesh frame has no corresponding triangle for an actor.");
                }
                FieldLocation destination = Mesh.Transfer(actor.Position, actor.Triangle, selected.Triangles[i]);
                actor.Place(destination.Position, destination);
                break;
            }
        }
    }

    private void Link(int from, int side, int to, int edge)
    {
        if (to < 0 || edge < 0 || triangles[from].FloorIndex == triangles[to].FloorIndex)
        {
            return;
        }

        int other = edges[edge].CloneIndex;
        if (other < 0)
        {
            return;
        }

        // A fixed platform can meet a different triangle on each pose of a moving one.
        FieldTriangle adjacent = triangles[to];
        (FieldIndices neighbors, int reverse) = other switch
        {
            0 => (adjacent.Neighbors with { A = from }, adjacent.Edges.A),
            1 => (adjacent.Neighbors with { B = from }, adjacent.Edges.B),
            2 => (adjacent.Neighbors with { C = from }, adjacent.Edges.C),
            _ => throw new InvalidDataException($"Invalid walkmesh edge side {other}.")
        };
        triangles[to] = adjacent with { Neighbors = neighbors };
        state.TriangleNeighbors[to] = neighbors;
        if (reverse >= 0)
        {
            edges[reverse] = edges[reverse] with { CloneIndex = side };
            state.EdgeClones[reverse] = side;
        }
    }
}
