using Memoria.FF8.Assets.Localization;
using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

public sealed partial class LiveMenuCatalog
{
    public Func<string?>? InterfaceLanguage { get; set; }
    internal Func<int, string?, string?>? FindAbilityDescriptionOverride { get; set; }

    private string? AbilityDescriptionOverride(int ability)
    {
        return FindAbilityDescriptionOverride?.Invoke(ability, InterfaceLanguage?.Invoke() ?? resources?.ResourceLanguage);
    }

    public string? ReadBonusAbilityDescription(int ability, bool levelBasedStatBonuses, int? characterLevel, NativeCharacterStatPolicy? policy = null)
    {
        if (AbilityDescriptionOverride(ability) is string authored)
        {
            return authored;
        }
        if (levelBasedStatBonuses && SystemTextCatalog.LevelBasedBonusAbilityDescription(ability, InterfaceLanguage?.Invoke() ?? resources?.ResourceLanguage, characterLevel.HasValue) is string description)
        {
            decimal perLevel = BattleNativeCharacterGrowth.LevelBonusPerLevel(ability, policy);
            return characterLevel is int level
                ? FormatSystemText($"mods.level-based-stat-bonuses.ability.{ability}.current", description, BattleNativeCharacterGrowth.LevelBonus(ability, level, policy), perLevel)
                : FormatSystemText($"mods.level-based-stat-bonuses.ability.{ability}.per-level", description, perLevel);
        }
        return NativeAbilityDescription(ability);
    }

    internal string SystemText(string id, string original) => resources is null ? original : SystemTextCatalog.Translate(resources.Localize, id, original, InterfaceLanguage?.Invoke() ?? resources.ResourceLanguage);

    internal string FormatSystemText(string id, string original, params object?[] arguments) => SystemTextCatalog.Format(SystemText(id, original), original, arguments);

    internal string KernelText(string collection, string role, int ordinal, string original) => LocalizedKernel(collection, role, ordinal, original) ?? original;

    private string? LocalizedTable(string table, int ordinal, string? original)
    {
        if (original is null || resources is null)
        {
            return original;
        }
        string key = LocalizationSourceExporter.IndexedKey(resources.Source.Language, table, ordinal);
        if (!LocalizationTextTrace.Enabled)
        {
            return resources.Localize(key, original);
        }
        BoundLocalizationText resolved = resources.ResolveText(key, original);
        return LocalizationTextTrace.Attach(resolved.Text, resolved.Binding with { Category = resolved.Binding.Category ?? "Menus", File = resolved.Binding.File ?? table });
    }

    private string? LocalizedKernel(string collection, string role, int ordinal, string? original) => LocalizedTable(LocalizationSourceExporter.KernelTable(collection, role), ordinal, original);

    private (string Collection, int Ordinal)? AbilityIdentity(int id)
    {
        if (id < 0)
        {
            return null;
        }
        foreach ((string collection, int count) in new[]
        {
            (nameof(kernel.JunctionAbilities), kernel.JunctionAbilities.Count),
            (nameof(kernel.CommandAbilities), kernel.CommandAbilities.Count),
            (nameof(kernel.CharacterStatAbilities), kernel.CharacterStatAbilities.Count),
            (nameof(kernel.CharacterAbilities), kernel.CharacterAbilities.Count),
            (nameof(kernel.PartyAbilities), kernel.PartyAbilities.Count),
            (nameof(kernel.GuardianAbilities), kernel.GuardianAbilities.Count),
            (nameof(kernel.MenuAbilities), kernel.MenuAbilities.Count)
        })
        {
            if (id < count)
            {
                return (collection, id);
            }
            id -= count;
        }
        return null;
    }

}
