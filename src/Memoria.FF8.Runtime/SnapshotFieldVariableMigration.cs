using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Memoria.FF8.Runtime;

internal static class SnapshotFieldVariableMigration
{
    private static readonly JsonSerializerOptions EventOptions = new() { IncludeFields = true, Converters = { new JsonStringEnumConverter() } };

    internal static bool Matches(JsonObject saved) => !saved.ContainsKey("EventMemory") && saved["Variables"] is JsonObject;

    internal static void Prepare(JsonObject saved, JsonSerializerOptions options)
    {
        SnapshotFieldPresentationMigration.PrepareRoot(saved, options);
        JsonObject variables = saved["Variables"]!.AsObject();
        if (!saved.ContainsKey("InputConfiguration") || !saved.ContainsKey("FieldButtonInput") && saved["EventState"]?["Scene"]?["ButtonInput"] is JsonObject)
        {
            saved[nameof(GameState.RequiresLegacyInputConfiguration)] = true;
        }
        if (!saved.ContainsKey("Playtime") && saved["ExamTimer"]?["ClockCalls"] is JsonValue calls)
        {
            saved["Playtime"] = JsonSerializer.SerializeToNode(NativePlaytimeState.FromColdProcess().AdvanceTo(calls.GetValue<long>()), options);
        }
        foreach (JsonObject owner in new[] { saved, saved["EventState"] as JsonObject, saved["DepartingFieldState"] as JsonObject }.OfType<JsonObject>())
        {
            if (owner["WorldControls"] is JsonObject controls)
            {
                controls.TryAdd("EventFlags103", owner["Variables"]?["103"]?.DeepClone() ?? 0);
            }
            if (owner["CardInventory"] is JsonObject cards && cards["Rule"]?.GetValue<string>() == "ff8-en-newgame-56d9f0-card-zero-v1")
            {
                var initial = NativeCardInventory.CreateNewGame();
                cards["Rule"] = NativeCardInventory.InitializationRule;
                cards.TryAdd("TripleTriadRandomState", initial.TripleTriadRandomState);
                cards.TryAdd("TripleTriadStatistics", JsonSerializer.SerializeToNode(initial.TripleTriadStatistics, options));
                cards.TryAdd("CollectionFlags", initial.CollectionFlags);
            }
        }
        if (!saved.ContainsKey("WorldEntryMemory"))
        {
            NativeWorldEntryMemory entry = NativeWorldEntryMemory.CreateNewGame();
            foreach ((int address, byte value) in ReadBytes(variables))
            {
                if (NativeWorldEntryMemory.Overlaps(address, 1))
                {
                    entry = entry.WriteBytes(address, 1, value);
                }
            }
            saved["WorldEntryMemory"] = JsonSerializer.SerializeToNode(entry, options);
        }
        if (!saved.ContainsKey("EventRandom") && saved["EventState"]?["RandomState"] is JsonValue random)
        {
            var state = NativeEventRandomState.FromColdProcess().ClearSavedStateForNewGame() with { State = random.GetValue<uint>() };
            foreach ((int address, byte value) in ReadBytes(variables))
            {
                if (address is >= 116 and <= 181)
                {
                    state = state with { DrawPoints = state.DrawPoints!.Write(address, 1, value) };
                }
            }
            saved["EventRandom"] = JsonSerializer.SerializeToNode(state, options);
        }
        if (!saved.ContainsKey("DiscProcess"))
        {
            NativeDiscProcessState disc = NativeDiscProcessState.CreateNewGame();
            saved["DiscProcess"] = JsonSerializer.SerializeToNode(variables["204"] is JsonValue number ? disc.Assign(number.GetValue<byte>()) : disc, options);
        }
        if (!saved.ContainsKey("FieldButtonInput") && saved["EventState"] is JsonObject vm && vm["Scene"]?["ButtonInput"] is JsonObject)
        {
            var configuration = saved["InputConfiguration"]?.Deserialize<NativeInputConfiguration>(options);
            var input = NativeFieldButtonInput.FromGameplayContinuation(vm["FieldId"]!.GetValue<int>(), vm["Frame"]!.GetValue<long>(), configuration);
            saved["FieldButtonInput"] = JsonSerializer.SerializeToNode(input, options);
        }
    }

    internal static GameState Complete(GameState state, JsonObject saved, JsonSerializerOptions options)
    {
        var rootRegions = NativeEventMemoryOwnership.RootRegions(state);
        JsonObject? vm = saved["EventState"] as JsonObject;
        JsonObject? departed = saved["DepartingFieldState"] as JsonObject;
        JsonObject shared = JsonSerializer.SerializeToNode(new { state.InputConfiguration, state.FieldButtonInput, state.ShotAvailability, state.EventRandom, state.NativeFieldLocation, state.VibrationProcess, state.FieldFade, state.ShopHistory, state.MenuRandom, state.WeaponRecipes, state.WorldEntryMemory, state.DiscProcess, state.MovieSource, state.FieldBars }, EventOptions)!.AsObject();
        NativeEventMemory Read(JsonObject source, JsonObject? scene)
        {
            IReadOnlyList<NativeEventMemoryRegion> regions = rootRegions;
            if (scene is not null)
            {
                regions = [.. rootRegions, .. NativeEventMemoryOwnership.SceneRegions(NativeEventMemoryOwnership.SceneOwners(JsonSerializer.SerializeToElement(scene, options)))];
            }
            var cells = new Dictionary<int, NativeMemoryValue>();
            foreach ((int address, byte value) in ReadBytes(source["Variables"]!.AsObject()))
            {
                if (!regions.Any(region => region.Contains(address, 1)))
                {
                    cells.Add(address, new(1, NativeScalarValue.Exact(value)));
                }
            }
            if (source["NativeVariableValues"] is JsonObject native)
            {
                foreach ((string key, JsonNode? node) in native)
                {
                    int address = int.Parse(key, System.Globalization.CultureInfo.InvariantCulture);
                    NativeMemoryValue value = node!.Deserialize<NativeMemoryValue>(options)!;
                    if (regions.Any(region => region.Contains(address, value.Width)))
                    {
                        continue;
                    }
                    for (int offset = 0; offset < value.Width; offset++)
                    {
                        cells.Remove(address + offset);
                    }
                    cells.Add(address, value);
                }
            }
            return new NativeEventMemory(NativeEventMemory.CurrentVersion, cells);
        }
        JsonElement? RestoreVm(JsonObject? source, JsonElement? original)
        {
            if (source is null || !Matches(source) || source["Scene"] is not JsonObject scene)
            {
                return original;
            }
            SnapshotFieldPresentationMigration.Apply(source, scene);
            SnapshotFieldBackgroundMigration.Apply(scene);
            source["EventMemory"] = JsonSerializer.SerializeToNode(Read(source, scene), options);
            if (source["Fibers"] is JsonArray fibers && fibers.OfType<JsonObject>().Any(fiber => !fiber.ContainsKey("NativeResultFrameEntered") || !fiber.ContainsKey("NativeDoorDefaultFrame")))
            {
                source.TryAdd("LegacyFieldScheduler", true);
            }
            foreach ((string key, JsonNode? value) in shared)
            {
                source.TryAdd(key, value?.DeepClone());
            }
            source.TryAdd("PartyMenu", null);
            source.TryAdd("UserControlSequenceDisabled", false);
            return JsonSerializer.SerializeToElement(source, options);
        }
        return state with { EventMemory = Read(saved, (vm ?? departed)?["Scene"] as JsonObject), EventState = RestoreVm(vm, state.EventState), DepartingFieldState = RestoreVm(departed, state.DepartingFieldState) };
    }

    // The old dictionary stored whole scalars without widths. A separately saved byte at the
    // next address takes precedence over sign extension from an earlier scalar.
    private static SortedDictionary<int, byte> ReadBytes(JsonObject variables)
    {
        var bytes = new SortedDictionary<int, byte>();
        foreach ((int address, int value) in variables.Select(pair => (int.Parse(pair.Key, System.Globalization.CultureInfo.InvariantCulture), pair.Value!.GetValue<int>())).OrderBy(pair => pair.Item1))
        {
            int width = value is >= 0 and <= byte.MaxValue ? 1 : value is >= 0 and <= ushort.MaxValue ? 2 : 4;
            for (int offset = 0; offset < width; offset++)
            {
                bytes[checked(address + offset)] = unchecked((byte)(value >> (offset * 8)));
            }
        }
        return bytes;
    }
}
