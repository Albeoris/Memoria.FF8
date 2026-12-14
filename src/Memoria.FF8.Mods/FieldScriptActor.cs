namespace Memoria.FF8.Mods;

public sealed record FieldScriptActor
{
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public bool ScriptOnly { get; init; }
    public FieldScriptActorModel? Model { get; init; }
    public FieldScriptActorPlacement? Placement { get; init; }
    public FieldScriptActorVisibility? Visibility { get; init; }
    public IReadOnlyList<FieldScriptActorHandler> Handlers { get; init; } = [];
}

public sealed record FieldScriptActorModel
{
    public int? FieldId { get; init; }
    public string? VisualAsset { get; init; }
    public required int ModelId { get; init; }
    public int IdleAnimation { get; init; }
    public int WalkAnimation { get; init; }
    public int RunAnimation { get; init; }
}

public sealed record FieldScriptActorPlacement
{
    public required int Triangle { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    public required int Z { get; init; }
    public int Direction { get; init; }
}

public sealed record FieldScriptActorVisibility
{
    public string? Variable { get; init; }
    public int EqualsValue { get; init; } = 1;
    public int? StoryMinimum { get; init; }
    public int? StoryMaximum { get; init; }
    public int? PartyMember { get; init; }
}

public enum FieldScriptActorEvent
{
    Initialize,
    Update,
    Talk,
    Contact
}

public sealed record FieldScriptActorHandler
{
    public required string Name { get; init; }
    public FieldScriptActorEvent? Event { get; init; }
    public bool Subroutine { get; init; }
    public string? AuthoringSource { get; init; }
    public IReadOnlyList<FieldScriptAction> Actions { get; init; } = [];
}

public sealed record FieldScriptCall
{
    public string? Actor { get; init; }
    public string? Handler { get; init; }
    public int? ObjectId { get; init; }
    public int? Slot { get; init; }
    public int Priority { get; init; } = 4;
}
