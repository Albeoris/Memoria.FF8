using System.Text.Json;
using System.Text.Json.Serialization;

namespace Memoria.FF8;

internal enum ChocoboPalettePreset
{
    Realistic,
    Meadow,
    Seaside
}

[JsonConverter(typeof(ChocoboPaletteSettings.Converter))]
internal sealed record ChocoboPaletteSettings
{
    private const uint MaximumRgb = 0xFFFFFF;
    private static readonly Colors Realistic = new(Background: 0xEFE5CC, Sky: 0x98CBE0, Ground: 0xC5C59A, Chocobo: 0xE5B34F, Interface: 0x263036, Enemy: 0x9C7291, Moomba: 0xCA7959, Cactuar: 0x729E78, Sun: 0xF8D783);
    private static readonly Colors Meadow = new(Background: 0xECF0DE, Sky: 0xBBDCCE, Ground: 0xC3D69A, Chocobo: 0xE1B74D, Interface: 0x233B32, Enemy: 0xA483AA, Moomba: 0xC77F57, Cactuar: 0x749D63, Sun: 0xF0CC7F);
    private static readonly Colors Seaside = new(Background: 0xEBF0EE, Sky: 0xB9DCEB, Ground: 0xD8C8A4, Chocobo: 0xE8BF64, Interface: 0x263A50, Enemy: 0x9685A7, Moomba: 0xCB8173, Cactuar: 0x71A29D, Sun: 0xF5D79C);

    private Colors Overrides { get; init; }
    public bool Custom { get; init; }
    public bool DayNight { get; init; } = true;
    public ChocoboPalettePreset Preset { get; private init; } = ChocoboPalettePreset.Realistic;
    internal bool HasColorOverrides => Overrides != default;

    private Colors PresetColors => Preset switch
    {
        ChocoboPalettePreset.Realistic => Realistic,
        ChocoboPalettePreset.Meadow => Meadow,
        ChocoboPalettePreset.Seaside => Seaside,
        _ => throw new InvalidOperationException("Unknown Chocobo World palette preset.")
    };

    public uint GetColor(ChocoboPixelRole role)
    {
        return Overrides.Get(role) ?? PresetColors.Get(role) ?? throw new InvalidOperationException("The Chocobo World palette preset has no color for this role.");
    }

    public ChocoboPaletteSettings WithColor(ChocoboPixelRole role, uint rgb)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rgb, MaximumRgb);
        return this with { Overrides = Overrides.With(role, rgb == PresetColors.Get(role) ? null : rgb) };
    }

    public ChocoboPaletteSettings WithPreset(ChocoboPalettePreset preset)
    {
        if (!Enum.IsDefined(preset))
        {
            throw new ArgumentOutOfRangeException(nameof(preset));
        }
        return this with { Preset = preset, Overrides = default };
    }

    private readonly record struct Colors(uint? Background, uint? Sky, uint? Ground, uint? Chocobo, uint? Interface, uint? Enemy, uint? Moomba, uint? Cactuar, uint? Sun)
    {
        public uint? Get(ChocoboPixelRole role)
        {
            return role switch
            {
                ChocoboPixelRole.Background => Background,
                ChocoboPixelRole.Sky => Sky,
                ChocoboPixelRole.Ground => Ground,
                ChocoboPixelRole.Chocobo => Chocobo,
                ChocoboPixelRole.Interface => Interface,
                ChocoboPixelRole.Enemy => Enemy,
                ChocoboPixelRole.Moomba => Moomba,
                ChocoboPixelRole.Cactuar => Cactuar,
                ChocoboPixelRole.Sun => Sun,
                _ => throw new ArgumentOutOfRangeException(nameof(role))
            };
        }

        public Colors With(ChocoboPixelRole role, uint? rgb)
        {
            return role switch
            {
                ChocoboPixelRole.Background => this with { Background = rgb },
                ChocoboPixelRole.Sky => this with { Sky = rgb },
                ChocoboPixelRole.Ground => this with { Ground = rgb },
                ChocoboPixelRole.Chocobo => this with { Chocobo = rgb },
                ChocoboPixelRole.Interface => this with { Interface = rgb },
                ChocoboPixelRole.Enemy => this with { Enemy = rgb },
                ChocoboPixelRole.Moomba => this with { Moomba = rgb },
                ChocoboPixelRole.Cactuar => this with { Cactuar = rgb },
                ChocoboPixelRole.Sun => this with { Sun = rgb },
                _ => throw new ArgumentOutOfRangeException(nameof(role))
            };
        }
    }

    internal sealed class Converter : JsonConverter<ChocoboPaletteSettings>
    {
        public override bool HandleNull => true;

        public override ChocoboPaletteSettings Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using JsonDocument document = JsonDocument.ParseValue(ref reader);
            JsonElement value = document.RootElement;
            if (value.ValueKind != JsonValueKind.Object)
            {
                return new ChocoboPaletteSettings();
            }

            ChocoboPaletteSettings settings = new()
            {
                Custom = value.TryGetProperty(nameof(Custom), out JsonElement custom) && custom.ValueKind == JsonValueKind.True,
                DayNight = !value.TryGetProperty(nameof(DayNight), out JsonElement dayNight) || dayNight.ValueKind != JsonValueKind.False,
                Preset = ReadPreset(value)
            };
            if (value.TryGetProperty("Colors", out JsonElement colors) && colors.ValueKind == JsonValueKind.Object)
            {
                foreach (ChocoboPixelRole role in Enum.GetValues<ChocoboPixelRole>())
                {
                    if (colors.TryGetProperty(role.ToString(), out JsonElement color) && color.ValueKind == JsonValueKind.Number && color.TryGetUInt32(out uint rgb) && rgb <= MaximumRgb)
                    {
                        settings = settings.WithColor(role, rgb);
                    }
                }
            }
            return settings;
        }

        private static ChocoboPalettePreset ReadPreset(JsonElement value)
        {
            if (value.TryGetProperty(nameof(Preset), out JsonElement preset) && preset.ValueKind == JsonValueKind.String &&
                Enum.TryParse(preset.GetString(), out ChocoboPalettePreset result) && Enum.IsDefined(result))
            {
                return result;
            }
            return ChocoboPalettePreset.Realistic;
        }

        public override void Write(Utf8JsonWriter writer, ChocoboPaletteSettings value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteBoolean(nameof(Custom), value.Custom);
            writer.WriteBoolean(nameof(DayNight), value.DayNight);
            writer.WriteString(nameof(Preset), value.Preset.ToString());
            if (value.Overrides != default)
            {
                writer.WriteStartObject("Colors");
                foreach (ChocoboPixelRole role in Enum.GetValues<ChocoboPixelRole>())
                {
                    if (value.Overrides.Get(role) is uint rgb)
                    {
                        writer.WriteNumber(role.ToString(), rgb);
                    }
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
    }
}
