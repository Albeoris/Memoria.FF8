using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

/// <summary>A completed display draw retained for deterministic lazy scene-copy rendering.</summary>
public sealed record NativeBattleSceneReplaySource(NativeBattlePreparedPrimitiveFrame Frame, NativeBattleEffectTextureState Textures, BattleSceneVisibleArea VisibleArea)
{
    public const int WordWidth = 320;
    public const int WordHeight = 216;

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<ushort>? CapturedWords { get; init; }
    public NativeBattlePcUiFrame? UiFrame { get; init; }
    public long Callback { get; init; }
    public byte Buffer { get; init; }
    public ImmutableArray<byte> DrawingEnvironment { get; init; } = [];
}

/// <summary>Exposes a host draw only to the native process and DRAWENV that actually own it.</summary>
internal static class NativeBattleHostSceneDraw
{
    [ThreadStatic]
    private static Scope? current;

    internal static IDisposable Begin(object owner, long callback, byte buffer, ImmutableArray<byte> environment, Func<ImmutableArray<ushort>> complete)
    {
        ArgumentNullException.ThrowIfNull(complete);
        var scope = new Scope(current, owner, callback, buffer, environment, new(complete));
        current = scope;
        return scope;
    }

    internal static bool IsBoundTo(object owner) => current is { } scope && ReferenceEquals(scope.Owner, owner);

    internal static ImmutableArray<ushort>? Capture(object owner, long callback, byte buffer, ImmutableArray<byte> environment)
    {
        return current is { } scope && ReferenceEquals(scope.Owner, owner) && scope.Callback == callback && scope.Buffer == buffer &&
            scope.Environment.AsSpan().SequenceEqual(environment.AsSpan()) ? scope.Complete.Value : null;
    }

    private sealed record Scope(Scope? Previous, object Owner, long Callback, byte Buffer, ImmutableArray<byte> Environment, Lazy<ImmutableArray<ushort>> Complete) : IDisposable
    {
        public void Dispose()
        {
            if (ReferenceEquals(current, this))
            {
                current = Previous;
            }
        }
    }
}
