using System.Text.Json;

namespace Memoria.FF8.Platform.FieldEditing;

internal sealed record FieldEditorRequest(long Id, string Command, JsonElement Argument);

internal sealed record FieldEditorResponse(long Id, JsonElement Result, string? Error = null);

internal readonly record struct FieldEditorPixel(int X, int Y);

internal static class FieldEditorWire
{
    internal const string PlaySwitch = "--field-editor-play-host";
    internal const string PreviewSwitch = "--field-editor-preview-host";
    internal const string StartStateName = "test-state.json";
    internal const string BaselineDirectoryName = "baseline";
    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    internal static JsonElement Encode<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    internal static T? Decode<T>(JsonElement value) => value.Deserialize<T>(Json);
}
