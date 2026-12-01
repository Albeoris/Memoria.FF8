using System.Text.Json;
using System.Collections;
using System.Reflection;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFieldResourceReuseTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP native field source reuse: select original FFVII resources.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.FieldArchive).Path);
        IReadOnlyList<string> maps = PcFieldMapList.Read(archive.ReadEntry(archive.Find("maplist").Single()));
        using Ff7Session gatewayFirst = Ff7Session.NewGame(installation);
        using Ff7Session topologyFirst = Ff7Session.NewGame(installation);
        string before = JsonSerializer.Serialize(gatewayFirst.Capture());
        foreach (string fieldName in new[] { "elm", "ealin_1", "md1stin", "blackbgj" })
        {
            ushort field = checked((ushort)Array.IndexOf(maps.ToArray(), fieldName));
            PcFieldFile packed = PcFieldFile.ReadCompressed(archive.ReadEntry(archive.Find(fieldName).Single()));
            string identity = FieldProgram.FromPcScripts(PcFieldScripts.Read(packed.GetSection(PcFieldSectionKind.ScriptAndText).Span)).Identity;
            var gateways = PcFieldTriggers.Read(packed.GetSection(PcFieldSectionKind.TriggersAndGateways).Span).Gateways;
            const int gatewayIndex = 0;
            int destination = gateways[gatewayIndex].DestinationField;
            string visit = $"ff7:{field}:{identity}";
            const string entry = "gateway:0";
            string condition = $"{identity}:gateway:0:{destination}:{gateways[gatewayIndex].DestinationTriangle}";
            Check(gatewayFirst.MatchesAutoPlayGateway(field, visit, entry, condition, destination), "The original direct gateway witness is missing.");
            var topology = topologyFirst.ReadAutoPlayFieldTopology(field);
            Check(topologyFirst.MatchesAutoPlayGateway(field, visit, entry, condition + ":native-transfer:1", destination), "Topology-first inspection changed the gateway witness.");
            Check(!topologyFirst.MatchesAutoPlayGateway(field, visit + "modified", entry, condition, destination), "A stale script identity authenticated a gateway.");
            Check(!gatewayFirst.MatchesAutoPlayGateway(field, visit, entry, condition + "modified", destination), "A stale condition authenticated a gateway.");
            int[] first = gatewayFirst.ReadAutoPlayFieldConnections(field);
            int[] second = topologyFirst.ReadAutoPlayFieldConnections(field);
            Check(first.SequenceEqual(second), "Field connections depend on which original section was requested first.");
            Check(JsonSerializer.Serialize(gatewayFirst.ReadAutoPlayFieldTopology(field)) == JsonSerializer.Serialize(topology), "Gateway-first and topology-first inspection disagree.");
            Check(ReferenceEquals(first, gatewayFirst.ReadAutoPlayFieldConnections(field)) && ReferenceEquals(topology, topologyFirst.ReadAutoPlayFieldTopology(field)), "A retained field advisory result was rebuilt.");
        }
        ushort missing = checked((ushort)Enumerable.Range(65, maps.Count - 65).First(field => archive.Find(maps[field]).Count == 0));
        Check(gatewayFirst.ReadAutoPlayFieldConnections(missing).Length == 0 && gatewayFirst.ReadAutoPlayFieldConnections(0).Length == 0, "A missing or invalid field fabricated connections.");
        Reject<InvalidOperationException>(() => gatewayFirst.ReadAutoPlayFieldTopology(missing));
        Reject<ArgumentOutOfRangeException>(() => gatewayFirst.ReadAutoPlayFieldTopology(0));
        CheckIndependentSectionFailures();
        Check(before == JsonSerializer.Serialize(gatewayFirst.Capture()), "Read-only field source acquisition changed native state.");
        Console.WriteLine("PASS original field source orders, hidden map, gateway identity and missing field boundary");

        void CheckIndependentSectionFailures()
        {
            const string fieldName = "ealin_1";
            ushort field = checked((ushort)Array.IndexOf(maps.ToArray(), fieldName));
            PcFieldFile read = PcFieldFile.ReadCompressed(archive.ReadEntry(archive.Find(fieldName).Single()));
            using Ff7Session detached = Ff7Session.NewGame(installation);
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            var sources = (IDictionary)typeof(Ff7Session).GetField("autoPlayFieldSources", privateInstance)!.GetValue(detached)!;
            Type sourceType = typeof(Ff7Session).GetNestedType("AutoPlayFieldSource", BindingFlags.NonPublic)!;
            object corruptedWalkmesh = Activator.CreateInstance(sourceType, read.GetSection(PcFieldSectionKind.ScriptAndText).ToArray(), read.GetSection(PcFieldSectionKind.TriggersAndGateways).ToArray(), new byte[1])!;
            sources.Add(field, corruptedWalkmesh);
            Reject<InvalidDataException>(() => detached.ReadAutoPlayFieldTopology(field));
            Check(detached.ReadAutoPlayFieldConnections(field).SequenceEqual(gatewayFirst.ReadAutoPlayFieldConnections(field)), "A malformed walkmesh must fail topology without poisoning independent script and gateway connections.");
        }
    }

    private static void Reject<T>(Action check) where T : Exception
    {
        try
        {
            check();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
