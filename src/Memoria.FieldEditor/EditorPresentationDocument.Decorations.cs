using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal sealed partial class EditorPresentationDocument
{
    public IReadOnlyList<FieldBackgroundPatch> Backgrounds => ReadBackgrounds(draft).Select(ReadBackground).ToArray();

    public FieldBackgroundPatch? Background(FieldBackgroundPatch selector)
    {
        return Backgrounds.FirstOrDefault(background => SameSelector(background, selector));
    }

    public bool SetBackground(FieldBackgroundPatch selector, bool? visible)
    {
        ValidateBackground(selector);
        FieldBackgroundPatch? previous = Background(selector);
        if (previous?.Visible == visible)
        {
            return false;
        }
        JsonObject next = Snapshot() ?? new() { ["schemaVersion"] = 1, ["fieldId"] = fieldId, ["fieldName"] = fieldName };
        JsonArray rows = next["backgrounds"] as JsonArray ?? new();
        int index = ReadBackgrounds(next).ToList().FindIndex(row => SameSelector(ReadBackground(row), selector));
        if (visible is bool enabled)
        {
            if (index >= 0)
            {
                rows[index]!.AsObject()["visible"] = enabled;
            }
            else
            {
                rows.Add(JsonSerializer.SerializeToNode(selector with { Visible = enabled }, JsonOptions));
            }
            if (rows.Parent is null)
            {
                next["backgrounds"] = rows;
            }
        }
        else
        {
            rows.RemoveAt(index);
            if (rows.Count == 0)
            {
                next.Remove("backgrounds");
            }
        }
        draft = HasChanges(next) ? next : null;
        return true;
    }

    private static bool SameSelector(FieldBackgroundPatch first, FieldBackgroundPatch second)
    {
        return first with { Visible = second.Visible } == second;
    }

    private static IEnumerable<JsonObject> ReadBackgrounds(JsonObject? body)
    {
        if (body?["backgrounds"] is not { } value)
        {
            return [];
        }
        if (value is not JsonArray backgrounds)
        {
            throw new InvalidDataException("Field presentation backgrounds must be an array.");
        }
        return backgrounds.Select(row => row as JsonObject ?? throw new InvalidDataException("A background selector must be a JSON object."));
    }

    private static FieldBackgroundPatch ReadBackground(JsonObject row)
    {
        return row.Deserialize<FieldBackgroundPatch>(JsonOptions) ?? throw new InvalidDataException("A background selector requires layer, module, state and visibility.");
    }

    private static void ValidateBackground(FieldBackgroundPatch patch)
    {
        if (patch.Layer is < 0 or > 3 || patch.ModuleId is < 0 or > 255 || patch.State is < 0 or > 255 || patch.Depth is < 0 or > ushort.MaxValue
            || patch.Region is { } region && (region.X is < short.MinValue or > short.MaxValue || region.Y is < short.MinValue or > short.MaxValue || region.Width is < 1 or > 65536 || region.Height is < 1 or > 65536))
        {
            throw new InvalidDataException("Choose a valid background layer, module, state and optional depth or tile region.");
        }
    }
}
