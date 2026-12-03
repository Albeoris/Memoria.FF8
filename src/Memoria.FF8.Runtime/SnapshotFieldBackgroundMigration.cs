using System.Text.Json.Nodes;

namespace Memoria.FF8.Runtime;

internal static class SnapshotFieldBackgroundMigration
{
    internal static void Apply(JsonObject scene)
    {
        if (scene["BackgroundShadeLoops"] is not JsonObject loops)
        {
            return;
        }

        foreach ((_, JsonNode? candidate) in loops)
        {
            if (candidate is not JsonObject shade || shade["FirstToSecond"] is not JsonValue direction || !direction.TryGetValue(out bool forward) ||
                shade[forward ? "FadeFirst" : "FadeSecond"] is not JsonValue fade || !fade.TryGetValue(out int duration) || duration is <= 0 or > ushort.MaxValue ||
                shade["Elapsed"] is not JsonValue elapsedValue || !elapsedValue.TryGetValue(out int elapsed) || elapsed < 0 || elapsed > duration ||
                shade["Remaining"] is not JsonValue remainingValue || !remainingValue.TryGetValue(out int remaining) || remaining != duration - elapsed)
            {
                continue;
            }

            // The old renderer retained its last sample. Native 475480 retains the next WORD,
            // or clears it at the inclusive endpoint. The published color and hold remain valid.
            shade["Elapsed"] = remaining > 0 ? elapsed + 1 : 0;
        }
    }
}
