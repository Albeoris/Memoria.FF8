using System.Numerics;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    internal int? ReadAutoPlayGatewayLanding()
    {
        if (session.State is not { FieldLoadContext.Origin: NativeFieldLoadOrigin.FieldRequest, FieldArrival: { Triangle: >= 0 } arrival } ||
            arrival.FieldId != Events.FieldId || Events.Scene.PreviousFieldWord84 is not ushort source || source is < 72 or >= 0x7FFF)
        {
            return null;
        }
        try
        {
            return assets.ReadFieldInformation(source).Gateways.Any(gateway => gateway.Defined && gateway.DestinationField == arrival.FieldId &&
                gateway.DestinationTriangle == arrival.Triangle && gateway.DestinationX == arrival.X && gateway.DestinationY == arrival.Y)
                ? arrival.Triangle : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    internal string? FindAutoPlayGatewayToward(int destination, int firstField, int lastField, Func<string, bool> available, Func<FieldGateway, string, bool> previouslyDiverted, IReadOnlyList<(int From, int To)> scriptPassages, Func<int, FieldGateway, bool> routeAllows)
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
        return SelectAutoPlayGatewayToward(Events.FieldId, destination, topology, available, previouslyDiverted, scriptPassages, routeAllows);
    }

    internal static string? SelectAutoPlayGatewayToward(int source, int destination, IReadOnlyDictionary<int, IReadOnlyList<FieldGateway>> topology, Func<string, bool> available, Func<FieldGateway, string, bool>? previouslyDiverted = null, IReadOnlyList<(int From, int To)>? scriptPassages = null, Func<int, FieldGateway, bool>? routeAllows = null)
    {
        if (source == destination || !topology.TryGetValue(source, out IReadOnlyList<FieldGateway>? current))
        {
            return null;
        }
        Dictionary<int, int> distances = new() { [destination] = 0 };
        Queue<int> frontier = new([destination]);
        while (frontier.TryDequeue(out int reached))
        {
            foreach ((int from, int to) in scriptPassages ?? [])
            {
                if (to == reached)
                {
                    AddPredecessor(from, reached);
                }
            }
            foreach ((int field, IReadOnlyList<FieldGateway> exits) in topology)
            {
                if (field != source && !distances.ContainsKey(field) && exits.Any(exit => RouteAllows(field, exit) && exit.DestinationField == reached))
                {
                    AddPredecessor(field, reached);
                }
            }
        }
        return current.Select((gateway, index) => (Gateway: gateway, Id: $"{source}:gateway:{index}"))
            .Where(item => RouteAllows(source, item.Gateway) && distances.ContainsKey(item.Gateway.DestinationField) && available(item.Id))
            .OrderBy(item => distances[item.Gateway.DestinationField])
            .ThenBy(item => DestinationExitWasDiverted(item.Gateway))
            .ThenBy(item => DistanceToFollowingGateway(item.Gateway))
            .Select(item => item.Id)
            .FirstOrDefault();

        void AddPredecessor(int field, int reached)
        {
            if (field != source && distances.TryAdd(field, distances[reached] + 1))
            {
                frontier.Enqueue(field);
            }
        }

        bool RouteAllows(int field, FieldGateway gateway)
        {
            return gateway.Defined && (routeAllows?.Invoke(field, gateway) ?? true);
        }

        float DistanceToFollowingGateway(FieldGateway arrival)
        {
            if (!topology.TryGetValue(arrival.DestinationField, out IReadOnlyList<FieldGateway>? exits))
            {
                return 0;
            }
            int currentDistance = distances[arrival.DestinationField];
            Vector2 point = new(arrival.DestinationX, arrival.DestinationY);
            return exits.Where(exit => RouteAllows(arrival.DestinationField, exit) && distances.TryGetValue(exit.DestinationField, out int next) && next < currentDistance)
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
            string[] candidates = exits.Select((exit, index) => (exit, index))
                .Where(item => RouteAllows(arrival.DestinationField, item.exit) && distances.TryGetValue(item.exit.DestinationField, out int steps) && steps < currentDistance)
                .Select(item => $"{arrival.DestinationField}:gateway:{item.index}").ToArray();
            return candidates.Length != 0 && candidates.All(exit => previouslyDiverted(arrival, exit));
        }
    }
}
