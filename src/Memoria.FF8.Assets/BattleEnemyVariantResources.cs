using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed record BattleEnemyVariantResources([property: JsonRequired] BattleEnemyVariantRules Rules, [property: JsonRequired] ImmutableArray<BattleEnemyVariantPalette> Palettes, [property: JsonRequired] string PaletteSourceSha256)
{
    public const string Contract = "native-battle-enemy-variants-v1";
    public static ResourceKey Key { get; } = new("gameplay/battle-enemy-variants");

    public void Validate()
    {
        if (Rules is null || PaletteSourceSha256 is not { Length: 64 } || !PaletteSourceSha256.All(Uri.IsHexDigit) || Palettes.IsDefault || Palettes.Length > 4096 ||
            Palettes.Any(row => row is null || row.Model is < 0 or > 239 || row.Colors.IsDefaultOrEmpty || row.Colors.Length > 4096) ||
            Palettes.Select(row => (row.Model, row.SourcePaletteDigest)).Distinct().Count() != Palettes.Length)
        {
            throw new InvalidDataException("Enemy variants require distinct, bounded replacements and their encounter rules.");
        }
        Rules.Validate();
    }

    public static BattleEnemyVariantResources? Read(ResourceService resources)
    {
        if (resources.ReadOptionalEncoded(Key) is not { } bytes)
        {
            return null;
        }
        BattleEnemyVariantResources value = JsonSerializer.Deserialize<BattleEnemyVariantResources>(bytes) ?? throw new InvalidDataException("The selected enemy variant resource is empty.");
        value.Validate();
        return value;
    }
}
