using System.Text.Json;
using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

/// <summary>Retains a completed legacy rail endpoint until the selected original rail is available.</summary>
internal sealed class PendingScriptedWorldEndpoint(JsonElement runtime, JsonElement? savedReturn, JsonSerializerOptions options)
{
    private const string Departing = nameof(GameState.DepartingWorldState);
    private const string Runtime = nameof(WorldState.NativeScriptedRuntime);
    private const string Path = nameof(NativeScriptedWorldRuntimeState.Path);
    private const string Load = nameof(NativeScriptedWorldRuntimeState.Load);
    private const string Return = nameof(NativeScriptedWorldRuntimeState.Return);
    private const string SavedWorld = nameof(GameState.SavedWorld);
    private const string SavedReturn = nameof(NativeSavedWorldState.ScriptedReturn);
    private const string PriorBody = nameof(NativeWorldScriptedPathState.EndpointPriorEntityPosition);
    private const string CameraVelocity = nameof(NativeScriptedWorldLoadReceipt.RetainedCameraVelocity);
    private const string Pose = nameof(NativeSavedWorldScriptedReturn.Pose0);

    public static PendingScriptedWorldEndpoint? Detach(JsonObject saved, JsonSerializerOptions options)
    {
        if (saved[nameof(GameState.World)] is not null || saved[Departing] is not JsonObject previous || previous[Runtime] is not JsonObject owner || owner[Path] is not JsonObject path || path[nameof(NativeWorldScriptedPathState.Fade)]?.GetValue<int>() != 256 || path[nameof(NativeWorldScriptedPathState.EndpointRequested)]?.GetValue<bool>() != true || owner[Return] is not JsonObject receipt)
        {
            return null;
        }
        JsonObject? rootWorld = saved[SavedWorld] as JsonObject;
        JsonObject? rootReceipt = rootWorld?[SavedReturn] as JsonObject;
        bool missingWorldCamera = !previous.ContainsKey(nameof(WorldState.CameraVelocity));
        if (!missingWorldCamera && path.ContainsKey(PriorBody) && !NeedsReceipt(receipt) && (rootReceipt is null || !NeedsReceipt(rootReceipt)) && !NeedsCamera(owner))
        {
            return null;
        }
        if (missingWorldCamera)
        {
            JsonNode? retainedVelocity = owner[Load]?[CameraVelocity] ?? receipt[Load]?[CameraVelocity] ?? rootReceipt?[Load]?[CameraVelocity];
            previous[nameof(WorldState.CameraVelocity)] = retainedVelocity?.DeepClone() ?? JsonValue.Create(0);
        }
        previous.Remove(Runtime);
        if (rootReceipt is not null)
        {
            rootWorld!.Remove(SavedReturn);
        }
        // The snapshot's source JsonDocument is disposed when the resource-free load returns.
        JsonElement retainedRuntime = JsonSerializer.SerializeToElement(owner);
        JsonElement? retainedReturn = rootReceipt is null ? null : JsonSerializer.SerializeToElement(rootReceipt);
        return new(retainedRuntime, retainedReturn, options);
    }

    private static bool NeedsReceipt(JsonObject receipt) => !receipt.ContainsKey(Pose) || NeedsCamera(receipt);

    private static bool NeedsCamera(JsonObject owner) => owner[Load] is JsonObject allocation && !allocation.ContainsKey(CameraVelocity);

    public void Attach(JsonObject saved)
    {
        saved[Departing]!.AsObject()[Runtime] = JsonObject.Create(runtime);
        if (savedReturn is { } receipt)
        {
            saved[SavedWorld]!.AsObject()[SavedReturn] = JsonObject.Create(receipt);
        }
    }

    public GameState Hydrate(GameState state, Func<WorldTransition, NativeWorldScriptedPathDefinition> readPath)
    {
        WorldState previous = state.DepartingWorldState ?? throw new InvalidDataException("Legacy rail endpoint has no departing world state.");
        JsonObject owner = JsonObject.Create(runtime)!;
        JsonObject pathJson = owner[Path]!.AsObject();
        bool missingPriorBody = !pathJson.ContainsKey(PriorBody);
        if (missingPriorBody)
        {
            pathJson[PriorBody] = null;
        }
        NativeWorldScriptedPathState path = pathJson.Deserialize<NativeWorldScriptedPathState>(options) ?? throw new InvalidDataException("Legacy rail endpoint has no path.");
        NativeWorldScriptedPathDefinition definition = readPath(path.Packet);
        if (missingPriorBody)
        {
            pathJson[PriorBody] = JsonSerializer.SerializeToNode(path.ReadEndpointPriorBody(definition), options);
        }
        CompleteCamera(owner, previous.CameraVelocity);
        NativeScriptedWorldLoadReceipt allocation = owner[Load]!.Deserialize<NativeScriptedWorldLoadReceipt>(options) ?? throw new InvalidDataException("Legacy rail endpoint has no retained allocation.");
        NativeWorldScriptedPathState completed = pathJson.Deserialize<NativeWorldScriptedPathState>(options)!;
        completed.Validate(definition);
        NativeSavedWorldPose pose = NativeSavedWorldScriptedReturn.ExpectedPose0(completed, allocation);
        CompleteReceipt(owner[Return]!.AsObject(), pose, previous.CameraVelocity);
        NativeScriptedWorldRuntimeState restored = owner.Deserialize<NativeScriptedWorldRuntimeState>(options) ?? throw new InvalidDataException("Legacy rail endpoint is empty.");
        restored.Validate();
        NativeSavedWorldState? world = state.SavedWorld;
        if (savedReturn is { } retained)
        {
            JsonObject receipt = JsonObject.Create(retained)!;
            CompleteReceipt(receipt, pose, previous.CameraVelocity);
            NativeSavedWorldScriptedReturn saved = receipt.Deserialize<NativeSavedWorldScriptedReturn>(options) ?? throw new InvalidDataException("Legacy saved rail receipt is empty.");
            if (world is null || restored.Return != saved)
            {
                throw new InvalidDataException("Legacy rail endpoint disagrees with the saved-world return receipt.");
            }
            world = world with { ScriptedReturn = saved };
        }
        WorldState resumed = previous with { NativeScriptedRuntime = restored };
        if (resumed != restored.ToWorldState(resumed))
        {
            throw new InvalidDataException("Legacy rail endpoint disagrees with the retained world globals.");
        }
        return state with { SavedWorld = world, DepartingWorldState = resumed, PendingScriptedWorldEndpoint = null };
    }

    private void CompleteReceipt(JsonObject receipt, NativeSavedWorldPose pose, int velocity)
    {
        CompleteCamera(receipt, velocity);
        if (!receipt.ContainsKey(Pose))
        {
            receipt[Pose] = JsonSerializer.SerializeToNode(pose, options);
        }
    }

    private static void CompleteCamera(JsonObject owner, int velocity)
    {
        if (owner[Load] is JsonObject allocation && !allocation.ContainsKey(CameraVelocity))
        {
            allocation[CameraVelocity] = velocity;
        }
    }
}
