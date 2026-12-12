namespace Memoria.FF8.Assets;

/// <summary>Editable destination for a single-model GLB replacement.</summary>
public sealed record ModelImportTarget(int Version, string ModelId, string Mode, string Bank = "embedded", int? ClipSlot = null)
{
    public const string LocalRotationDelta = "local-delta";
    public const string RequireReplacementClips = "replacement-clips";

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? FieldRestRotation { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ModelVisualMapping? VisualMapping { get; init; }

    public void Validate()
    {
        if (Version is not (1 or 2 or 3 or 4))
        {
            throw new InvalidDataException($"Unsupported model import metadata version {Version}.");
        }
        if (!IsModelId(ModelId) || !IsBank(Bank))
        {
            throw new InvalidDataException("Model import metadata contains an unsupported model address or clip bank.");
        }
        if ((Version == 4) != (VisualMapping is not null) || Version == 4 && (Mode != "geometry" || FieldRestRotation is not null))
        {
            throw new InvalidDataException("A visual model binding requires a version 4 geometry destination.");
        }
        if (VisualMapping is { } visual && (visual.Joints is null || visual.Slots is null || visual.Slots.Any(slot => slot is null || !IsBank(slot.Bank) || !slot.Bank.Equals("embedded", StringComparison.OrdinalIgnoreCase) && !ModelId.StartsWith("battle/", StringComparison.OrdinalIgnoreCase))))
        {
            throw new InvalidDataException("A visual model binding requires joint and slot lists. External action banks belong to battle models.");
        }
        if (Version is 2 or 3 && (Mode != "geometry" || !ModelId.StartsWith("field/", StringComparison.Ordinal)) ||
            Version == 2 && FieldRestRotation is null ||
            FieldRestRotation is not null && (Version == 1 || FieldRestRotation is not (LocalRotationDelta or RequireReplacementClips)))
        {
            throw new InvalidDataException("Extended rigs and edited rest policies require a field geometry destination. Version 2 requires a stock clip policy.");
        }
        if (Mode == "clip")
        {
            if (ClipSlot is null or < 0 or > 65535)
            {
                throw new InvalidDataException("Clip import metadata requires a slot between 0 and 65535.");
            }
        }
        else if (Mode is not ("model" or "geometry") || ClipSlot is not null || Bank != "embedded")
        {
            throw new InvalidDataException("Model import metadata contains an unsupported mode, bank or clip slot.");
        }
    }

    public static bool IsBank(string? bank) => bank is { Length: > 0 and < 128 } && bank.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    public static bool IsModelId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            return false;
        }
        string[] parts = id.Split('/');
        if (parts.Any(part => part.Length == 0 || part is "." or ".." || part.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '_' and not '-' and not '.')))
        {
            return false;
        }
        return parts.Length == 3 && parts[0] == "field" && int.TryParse(parts[2], out int fieldIndex) && fieldIndex >= 0
            || parts.Length == 2 && parts[0] == "battle" && (parts[1].EndsWith(".dat", StringComparison.OrdinalIgnoreCase) || parts[1].EndsWith(".x", StringComparison.OrdinalIgnoreCase))
            || parts.Length == 2 && parts[0] == "world" && int.TryParse(parts[1], out int shape) && shape is >= 0 and < 64
            || parts.Length == 3 && parts[0] == "world" && parts[1] == "static" && int.TryParse(parts[2], out int staticShape) && staticShape is >= 64 and <= 255;
    }
}
