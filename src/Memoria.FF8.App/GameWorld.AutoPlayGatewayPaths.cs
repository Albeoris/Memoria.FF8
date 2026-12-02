using System.Numerics;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal string? FindAutoPlayGatewayToward(int destination, int firstField, int lastField, Func<string, bool> available, Func<FieldGateway, string, bool> previouslyDiverted)
    {
        Dictionary<int, IReadOnlyList<FieldGateway>> topology = [];
        for (int field = firstField; field <= lastField; field++)
        {
            try
            {
                topology.Add(field, assets.ReadFieldInformation(field).Gateways);
            }
            catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or ArgumentOutOfRangeException)
            {
                // This search only ranks intact gateway evidence. Actual field entry still validates its resources.
            }
        }
        return SelectAutoPlayGatewayToward(Events.FieldId, destination, topology, available, previouslyDiverted);
    }

    internal static string? SelectAutoPlayGatewayToward(int source, int destination, IReadOnlyDictionary<int, IReadOnlyList<FieldGateway>> topology, Func<string, bool> available, Func<FieldGateway, string, bool>? previouslyDiverted = null)
    {
        if (source == destination || !topology.TryGetValue(source, out IReadOnlyList<FieldGateway>? current))
        {
            return null;
        }
        Dictionary<int, int> distances = new() { [destination] = 0 };
        Queue<int> frontier = new([destination]);
        while (frontier.TryDequeue(out int reached))
        {
            foreach ((int field, IReadOnlyList<FieldGateway> exits) in topology)
            {
                if (!distances.ContainsKey(field) && exits.Any(exit => exit.Defined && exit.DestinationField == reached))
                {
                    distances.Add(field, distances[reached] + 1);
                    frontier.Enqueue(field);
                }
            }
        }
        return current.Select((gateway, index) => (Gateway: gateway, Id: $"{source}:gateway:{index}"))
            .Where(item => item.Gateway.Defined && distances.TryGetValue(item.Gateway.DestinationField, out int steps) &&
                (!distances.TryGetValue(source, out int fromSource) || steps < fromSource) && available(item.Id))
            .OrderBy(item => distances[item.Gateway.DestinationField])
            .ThenBy(item => DestinationExitWasDiverted(item.Gateway))
            .ThenBy(item => DistanceToFollowingGateway(item.Gateway))
            .Select(item => item.Id)
            .FirstOrDefault();

        float DistanceToFollowingGateway(FieldGateway arrival)
        {
            if (!topology.TryGetValue(arrival.DestinationField, out IReadOnlyList<FieldGateway>? exits))
            {
                return 0;
            }
            int currentDistance = distances[arrival.DestinationField];
            Vector2 point = new(arrival.DestinationX, arrival.DestinationY);
            return exits.Where(exit => exit.Defined && distances.TryGetValue(exit.DestinationField, out int next) && next < currentDistance)
                .Select(exit => Vector2.DistanceSquared(point, new((exit.Start.X + exit.End.X) / 2, (exit.Start.Y + exit.End.Y) / 2)))
                .DefaultIfEmpty(0)
                .Min();
        }

        bool DestinationExitWasDiverted(FieldGateway arrival)
        {
            if (previouslyDiverted is null || arrival.DestinationField == destination ||
                !topology.TryGetValue(arrival.DestinationField, out IReadOnlyList<FieldGateway>? exits))
            {
                return false;
            }
            int currentDistance = distances[arrival.DestinationField];
            return exits.Select((exit, index) => (exit, index))
                .Where(item => item.exit.Defined && distances.TryGetValue(item.exit.DestinationField, out int steps) && steps < currentDistance)
                .All(item => previouslyDiverted(arrival, $"{arrival.DestinationField}:gateway:{item.index}"));
        }
    }
}
