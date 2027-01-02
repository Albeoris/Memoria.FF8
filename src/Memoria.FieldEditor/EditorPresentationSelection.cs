namespace Memoria.FieldEditor;

/// <summary>Remembers explicit choices even while a filter hides their rows.</summary>
internal sealed class EditorPresentationSelection
{
    private readonly Dictionary<int, int> modelSlots = [];
    private readonly Dictionary<(int? Field, int Model), int> animations = [];

    public EditorPresentationSelection(int fieldId, int? modelId, int? enemyId, int? animationId)
    {
        FieldId = fieldId;
        if (modelId is int model)
        {
            SelectModel(model);
        }
        EnemyId = enemyId;
        UseEnemy = enemyId.HasValue;
        if (animationId is int animation)
        {
            SelectClip(animation);
        }
    }

    public int FieldId { get; set; }
    public int? ModelId => modelSlots.TryGetValue(FieldId, out int id) ? id : null;
    public int? EnemyId { get; set; }
    public bool UseEnemy { get; set; }
    public int? ClipId => AnimationSource is { } source && animations.TryGetValue(source, out int id) ? id : null;

    private (int? Field, int Model)? AnimationSource
    {
        get
        {
            if (UseEnemy)
            {
                return EnemyId is int enemy ? (null, enemy) : null;
            }
            return ModelId is int model ? (FieldId, model) : null;
        }
    }

    public void SelectModel(int id)
    {
        modelSlots[FieldId] = id;
    }

    public void SelectClip(int id)
    {
        if (AnimationSource is { } source)
        {
            animations[source] = id;
        }
    }
}
