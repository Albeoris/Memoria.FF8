using System.Numerics;

namespace Memoria.FF9.Formats;

public sealed partial record FieldWalkmesh
{
    // Event positions are absolute in the field. The mesh stores vertices relative to both origins.
    public (Vector3 A, Vector3 B, Vector3 C) GetTriangle(int triangleIndex)
    {
        FieldTriangle triangle = Triangles[triangleIndex];
        Vector3 offset = Position + Floors[triangle.FloorIndex].Position;
        return (offset + Vertices[triangle.Vertices.A], offset + Vertices[triangle.Vertices.B], offset + Vertices[triangle.Vertices.C]);
    }

    public FieldLocation Transfer(Vector3 position, int source, int destination)
    {
        var (a, b, c) = GetTriangle(source);
        Weights weights = Weights.At(a, b, c, position.X, position.Z);
        if (weights.Area == 0)
        {
            throw new InvalidDataException($"Cannot transfer a position from degenerate walkmesh triangle {source}.");
        }

        var (first, second, third) = GetTriangle(destination);
        Vector3 point = first + (second - first) * (float)(weights.B / weights.Area) + (third - first) * (float)(weights.C / weights.Area);
        return new FieldLocation(destination, Triangles[destination].FloorIndex, point);
    }

    public bool TryLocate(float x, float z, out FieldLocation location, float preferredY = 0, byte attributeMask = 255, bool player = true)
    {
        return Locate(x, z, out location, out _, preferredY, attributeMask, player, false);
    }

    public bool TryLocate(float x, float z, out FieldLocation location, out int candidates, float preferredY = 0, byte attributeMask = 255, bool player = true)
    {
        return Locate(x, z, out location, out candidates, preferredY, attributeMask, player, false);
    }

    // POS and DPOS project from above the field. The initial selection uses
    // the height of the triangle center before interpolating the feet.
    public bool TryPlace(float x, float z, out FieldLocation location, byte attributeMask = 255, bool player = true)
    {
        return Locate(x, z, out location, out _, -32768, attributeMask, player, true);
    }

    private bool Locate(float x, float z, out FieldLocation location, out int candidates, float preferredY, byte attributeMask, bool player, bool placing)
    {
        location = default;
        candidates = 0;
        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(preferredY))
        {
            return false;
        }

        double closest = double.PositiveInfinity;
        for (int i = 0; i < Triangles.Count; i++)
        {
            FieldTriangle triangle = Triangles[i];
            if (!triangle.IsWalkable(attributeMask, player))
            {
                continue;
            }

            var (a, b, c) = GetTriangle(i);
            Weights weights = Weights.At(a, b, c, x, z);
            if (!weights.ContainsPoint)
            {
                continue;
            }

            candidates++;
            float y = weights.Height(a, b, c);
            float reference = placing ? (a.Y + b.Y + c.Y) / 3 : y;
            double distance = Math.Abs((double)preferredY - reference);
            if (distance < closest)
            {
                closest = distance;
                location = new FieldLocation(i, triangle.FloorIndex, new Vector3(x, y, z));
            }
        }

        return double.IsFinite(closest);
    }

    // Follow the entire XZ segment across its crossed edges. Looking up the destination alone
    // would allow jumping through walls and between overlapping, disconnected floors.
    public bool TryMove(FieldLocation from, float x, float z, out FieldLocation location, byte attributeMask = 255, bool player = true)
    {
        location = from;
        if ((uint)from.TriangleIndex >= Triangles.Count || from.FloorIndex != Triangles[from.TriangleIndex].FloorIndex)
        {
            return false;
        }

        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(from.Position.X) || !float.IsFinite(from.Position.Z))
        {
            return false;
        }

        Queue<(int Index, double Entry)> pending = new();
        HashSet<int> visited = [];
        pending.Enqueue((from.TriangleIndex, 0));
        while (pending.TryDequeue(out var visit))
        {
            int index = visit.Index;
            FieldTriangle triangle = Triangles[index];
            if (!visited.Add(index) || !triangle.IsWalkable(attributeMask, player))
            {
                continue;
            }

            var (a, b, c) = GetTriangle(index);
            Weights start = Weights.At(a, b, c, from.Position.X, from.Position.Z);
            Weights end = Weights.At(a, b, c, x, z);
            if (start.Area == 0)
            {
                continue;
            }

            double enter = 0;
            double exit = 1;
            if (!Clip(start.A, end.A, ref enter, ref exit) || !Clip(start.B, end.B, ref enter, ref exit) || !Clip(start.C, end.C, ref enter, ref exit))
            {
                continue;
            }

            if (visit.Entry < enter || visit.Entry > exit)
            {
                continue;
            }

            if (end.ContainsPoint)
            {
                location = new FieldLocation(index, triangle.FloorIndex, new Vector3(x, end.Height(a, b, c), z));
                return true;
            }

            // Neighbor slots are CA, AB, BC. An exact vertex hit can have two valid exits.
            EnqueueExit(triangle.Neighbors.A, start.B, end.B);
            EnqueueExit(triangle.Neighbors.B, start.C, end.C);
            EnqueueExit(triangle.Neighbors.C, start.A, end.A);

            void EnqueueExit(int neighbor, double first, double last)
            {
                if (neighbor >= 0 && last < 0 && first / (first - last) == exit)
                {
                    pending.Enqueue((neighbor, exit));
                }
            }
        }

        return false;
    }

    private static bool Clip(double first, double last, ref double enter, ref double exit)
    {
        if (first < 0 && last < 0)
        {
            return false;
        }

        if (first < 0)
        {
            enter = Math.Max(enter, first / (first - last));
        }
        else if (last < 0)
        {
            exit = Math.Min(exit, first / (first - last));
        }

        return enter <= exit;
    }

    private readonly record struct Weights(double A, double B, double C, double Area)
    {
        public bool ContainsPoint => Area != 0 && A >= 0 && B >= 0 && C >= 0;

        public static Weights At(Vector3 a, Vector3 b, Vector3 c, float x, float z)
        {
            double area = Cross(a, b, c.X, c.Z);
            int sign = Math.Sign(area);
            return new Weights(sign * Cross(b, c, x, z), sign * Cross(c, a, x, z), sign * Cross(a, b, x, z), Math.Abs(area));
        }

        private static double Cross(Vector3 a, Vector3 b, double x, double z)
        {
            return (b.X - a.X) * (z - a.Z) - (b.Z - a.Z) * (x - a.X);
        }

        public float Height(Vector3 a, Vector3 b, Vector3 c)
        {
            return (float)((A * a.Y + B * b.Y + C * c.Y) / Area);
        }
    }
}
