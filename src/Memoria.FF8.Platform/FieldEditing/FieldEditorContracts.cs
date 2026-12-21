namespace Memoria.FF8.Platform.FieldEditing;

public class FieldEditorSaveException : InvalidOperationException
{
    internal FieldEditorSaveException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}

/// <summary>The selected save was read successfully, but this profile requires a fresh field entry.</summary>
public sealed class FieldEditorContinuationException : FieldEditorSaveException
{
    internal FieldEditorContinuationException(string message) : base(message)
    {
    }
}

public enum FieldEditorSaveMode
{
    ExactContinuation,
    FreshFieldEntry
}

public enum FieldEditorLoadStage
{
    StartingHost,
    PreparingSession,
    OpeningResources,
    PreparingGraphics,
    LoadingField,
    InitializingField,
    RenderingFrame,
    OpeningLayout
}

public sealed record FieldEditorPlayStart(string EnginePath, string GameDirectory, int? FieldId = null, string? SourceStatePath = null, string? ResourceLanguage = null, string? ModelSourceDirectory = null, GraphicsBackend? GraphicsBackend = null, string? MediaToolsDirectory = null, string? ModsDirectory = null, string? WorkingDirectory = null, FieldEditorTestState? TestState = null, FieldEditorSaveMode SaveMode = FieldEditorSaveMode.ExactContinuation, string? ContentLanguage = null)
{
    public bool IsAuthoringPreview { get; init; }
}

public sealed record FieldEditorTestState(int? Story = null, int[]? Party = null, IReadOnlyDictionary<int, int>? Bytes = null, IReadOnlyDictionary<int, int>? Words = null, FieldEditorSpawn? Spawn = null, IReadOnlyDictionary<int, int>? Dwords = null, FieldEditorNamedVariable[]? NamedVariables = null);

public sealed record FieldEditorNamedVariable(string Package, string Name, int Value, bool FieldLocal = false);

public sealed record FieldEditorSpawn(int Triangle, FieldEditorPoint Position, int Direction = 0);

public readonly record struct FieldEditorPoint(float X, float Y, float Z);

public readonly record struct FieldEditorScreenPoint(float X, float Y);

public sealed record FieldEditorInput(bool Focused, string[] Keys, int MouseX = 0, int MouseY = 0, int Wheel = 0, bool LeftButton = false, bool RightButton = false, bool MiddleButton = false, string? Text = null)
{
    public static FieldEditorInput Unfocused { get; } = new(false, []);
}

public sealed record FieldEditorFrame(long Sequence, int Width, int Height, byte[] Rgba);

public sealed record FieldEditorPlayStatus(string Scene, int? FieldId, string? FieldName, long Frame, bool IsPaused, bool CanInspect, string? Error, string Backend)
{
    public bool ReadyForInitialPreview { get; init; }
    public string? SourceLayoutReason { get; init; }
}

public sealed record FieldEditorScene(int FieldId, string FieldName, long Frame, FieldEditorActor[] Actors, FieldEditorModel[] Models, FieldEditorTriangle[] Triangles, FieldEditorNamedVariable[]? NamedVariables = null)
{
    public int? LeaderObjectId { get; init; }
    public FieldEditorDecoration[] Decorations { get; init; } = [];
}

public sealed record FieldEditorDecoration(int Layer, int ModuleId, int State, int Depth, int TileCount, bool Visible);

public sealed record FieldEditorDecorationPreview(int ModuleId, int State, bool Isolate);

public sealed record FieldEditorActor(int ObjectId, int ModelId, int AnimationId, float AnimationFrame, FieldEditorPoint Position, int Direction, int Triangle, bool Active, bool Visible)
{
    public string? Package { get; init; }
    public string? Name { get; init; }
    public string? DisplayName { get; init; }
    public int? IdleAnimation { get; init; }
    public int? WalkAnimation { get; init; }
    public int? RunAnimation { get; init; }
}

public sealed record FieldEditorModel(int Id, string Name, int[] AnimationFrames);

public sealed record FieldEditorTriangle(int Id, FieldEditorPoint A, FieldEditorPoint B, FieldEditorPoint C, bool Locked)
{
    public int[] Neighbors { get; init; } = [];
}

public sealed record FieldEditorPick(int? ActorId, int? TriangleId, FieldEditorPoint? Position)
{
    public int[] Actors { get; init; } = [];
    public FieldEditorGroundHit[] Ground { get; init; } = [];
}

public readonly record struct FieldEditorGroundHit(int Triangle, FieldEditorPoint Position);

public sealed record FieldEditorActorPreview(int ObjectId, float? X = null, float? Y = null, float? Z = null, float? Direction = null, int? ModelId = null, int? AnimationId = null, float? Frame = null, bool? Visible = null, bool? Playing = null);

internal readonly record struct FieldEditorViewport(int Width, int Height)
{
    internal const int MaximumWidth = 1920;
    internal const int MaximumHeight = 1080;

    internal static FieldEditorViewport Fit(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        double scale = Math.Min(1, Math.Min((double)MaximumWidth / width, (double)MaximumHeight / height));
        return new(Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
