using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Mods;

internal sealed record EnemyStatusProtectionSource([property: JsonRequired] uint BattleStatusMask, [property: JsonRequired] string ExceptModelsPath, [property: JsonRequired] string ExceptModelsSha256)
{
    internal void Validate()
    {
        if (BattleStatusMask == 0)
        {
            throw new InvalidDataException("Enemy status protection requires a nonzero mask.");
        }
        VerifiedModTable.ValidateCsvReference(ExceptModelsPath, ExceptModelsSha256);
    }

    internal BattleEnemyStatusProtectionRule Read(ModCatalogSnapshot catalog, ModFile owner)
    {
        byte[] source = VerifiedModTable.ReadCsv(catalog, owner, ExceptModelsPath, ExceptModelsSha256, 32 * 1024);
        HashSet<int> models = [];
        using StringReader reader = new(new UTF8Encoding(false, true).GetString(source).TrimStart('\uFEFF'));
        while (reader.ReadLine() is { } line)
        {
            string value = line.Split('#', 2)[0].Trim();
            if (value.Length == 0)
            {
                continue;
            }
            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int model) || !models.Add(model))
            {
                throw new InvalidDataException("Enemy model exclusions require a unique nonnegative decimal model ID on each line.");
            }
        }
        BattleEnemyStatusProtectionRule rule = new(BattleStatusMask, [.. models.Order()]);
        rule.Validate();
        return rule;
    }
}
