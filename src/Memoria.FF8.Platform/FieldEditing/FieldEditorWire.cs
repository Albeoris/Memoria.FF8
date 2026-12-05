using System.Text.Json;

namespace Memoria.FF8.Platform.FieldEditing;

internal sealed record FieldEditorRequest(long Id, string Command, JsonElement Argument);

internal sealed record FieldEditorResponse(long Id, JsonElement Result, string? Error = null);

internal readonly record struct FieldEditorPixel(int X, int Y);

internal static class FieldEditorWire
{
    internal const string PlaySwitch = "--field-editor-play-host";
    internal const string PreviewSwitch = "--field-editor-preview-host";
    internal const string SaveCatalogSwitch = "--field-editor-save-catalog";
    internal const string StartStateName = "test-state.json";
    internal const string BaselineDirectoryName = "baseline";
    private const string LoadStagePrefix = "memoria-field-editor-stage:";
    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    internal static JsonElement Encode<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    internal static T? Decode<T>(JsonElement value) => value.Deserialize<T>(Json);

    internal static string EncodeLoadStage(FieldEditorLoadStage stage) => LoadStagePrefix + stage;

    internal static bool TryDecodeLoadStage(string? line, out FieldEditorLoadStage stage)
    {
        stage = default;
        return line is not null && line.StartsWith(LoadStagePrefix, StringComparison.Ordinal)
            && Enum.TryParse(line.AsSpan(LoadStagePrefix.Length), out stage) && Enum.IsDefined(stage);
    }
}
