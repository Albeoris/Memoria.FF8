namespace Memoria.FF8.Platform;

public sealed record FieldScriptActorBinding(string Package, string Name, string? DisplayName, int ObjectId, IReadOnlyList<FieldScriptHandlerBinding> Handlers)
{
    public int? ModelFieldId { get; init; }
    public int? ModelId { get; init; }
    public int? VisualSourceSlot { get; init; }
    public string? VisualAsset { get; init; }
}

public sealed record FieldScriptHandlerBinding(string Name, int Slot, int ScriptPointer);
