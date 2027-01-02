using System.Text.Json;

namespace Memoria.FF8.Platform.FieldEditing;

internal sealed record FieldEditorRequest(long Id, string Command, JsonElement Argument);

internal sealed record FieldEditorResponse(long Id, JsonElement Result, string? Error = null);

internal readonly record struct FieldEditorPixel(int X, int Y);

internal static class FieldEditorWire
{
    internal const string PauseAndInspect = "pause-and-inspect";
    internal const string Resume = "resume";
    internal const string PlaySwitch = "--field-editor-play-host";
    internal const string PreviewSwitch = "--field-editor-preview-host";
    internal const string SaveCatalogSwitch = "--field-editor-save-catalog";
    internal const string StartStateName = "test-state.json";
    internal const string BaselineDirectoryName = "baseline";
    private const string LoadStagePrefix = "memoria-field-editor-stage:";
    private const string SaveFailurePrefix = "memoria-field-editor-save-failure:";
    private sealed record SaveFailure(string Message, bool IncompatibleContinuation);
    internal static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web);

    internal static JsonElement Encode<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    internal static T? Decode<T>(JsonElement value) => value.Deserialize<T>(Json);

    internal static string EncodeLoadStage(FieldEditorLoadStage stage) => LoadStagePrefix + stage;

    internal static string EncodeSaveFailure(string pipeName, FieldEditorSaveException failure)
    {
        return SaveFailurePrefix + pipeName + ":" + JsonSerializer.Serialize(new SaveFailure(failure.Message, failure is FieldEditorContinuationException), Json);
    }

    internal static FieldEditorSaveException? DecodeSaveFailure(string pipeName, string? line)
    {
        if (line is null || !line.StartsWith(SaveFailurePrefix, StringComparison.Ordinal))
        {
            return null;
        }
        string prefix = SaveFailurePrefix + pipeName + ":";
        if (!line.StartsWith(prefix, StringComparison.Ordinal))
        {
            return null;
        }
        try
        {
            if (JsonSerializer.Deserialize<SaveFailure>(line.AsSpan(prefix.Length), Json) is { Message.Length: > 0 } failure)
            {
                return failure.IncompatibleContinuation ? new FieldEditorContinuationException(failure.Message) : new FieldEditorSaveException(failure.Message);
            }
        }
        catch (JsonException)
        {
            // Unrecognized output leaves the ordinary process diagnostic intact.
        }
        return null;
    }

    internal static bool TryDecodeLoadStage(string? line, out FieldEditorLoadStage stage)
    {
        stage = default;
        return line is not null && line.StartsWith(LoadStagePrefix, StringComparison.Ordinal)
            && Enum.TryParse(line.AsSpan(LoadStagePrefix.Length), out stage) && Enum.IsDefined(stage);
    }
}
