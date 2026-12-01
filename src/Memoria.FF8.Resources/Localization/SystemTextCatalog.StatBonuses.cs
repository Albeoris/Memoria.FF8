namespace Memoria.FF8.Resources.Localization;

public static partial class SystemTextCatalog
{
    public const string LevelBasedStatBonusesDescription = "While equipped, HP Bonus gives +30 × (level − 1), up to +2970 HP; Str/Vit/Mag/Spr Bonus give +(level − 1), up to +99 each. Removing the ability removes its benefit. Historical permanent Bonus growth is suppressed while this mod is on; item and Devour gains remain. No Speed or Luck Bonus abilities are added. Off by default; required in Hardcore.";

    /// <summary>Bundled translations remain overridable through the ordinary interface localization key.</summary>
    public static string LevelBasedStatBonusesDescriptionForLanguage(string? language)
    {
        string code = (language ?? "en").Split('-', '_')[0].ToLowerInvariant();
        return MenuTranslations.Resolve("mods.level-based-stat-bonuses.description", LevelBasedStatBonusesDescription, code) ?? LevelBasedStatBonusesDescription;
    }

    public static string? LevelBasedBonusAbilityDescription(int ability, string? language, bool showCurrentBonus)
    {
        string? stat = ability switch
        {
            65 => "HP",
            66 => "Str",
            67 => "Vit",
            68 => "Mag",
            69 => "Spr",
            _ => null
        };
        if (stat is null)
        {
            return null;
        }
        string code = (language ?? "en").Split('-', '_')[0].ToLowerInvariant();
        return code switch
        {
            "ru" => showCurrentBonus ? $"Повышает {stat} на {{0}} (+{{1}} за уровень)." : $"Повышает {stat} на {{0}} за уровень.",
            "ja" or "jp" => showCurrentBonus ? $"{stat}が{{0}}上がる（レベルごとに+{{1}}）。" : $"レベルごとに{stat}が{{0}}上がる。",
            "de" => showCurrentBonus ? $"Erhöht {stat} um {{0}} (+{{1}} pro Stufe)." : $"Erhöht {stat} um {{0}} pro Stufe.",
            "fr" => showCurrentBonus ? $"Augmente {stat} de {{0}} (+{{1}} par niveau)." : $"Augmente {stat} de {{0}} par niveau.",
            "it" => showCurrentBonus ? $"Aumenta {stat} di {{0}} (+{{1}} per livello)." : $"Aumenta {stat} di {{0}} per livello.",
            "es" => showCurrentBonus ? $"Aumenta {stat} en {{0}} (+{{1}} por nivel)." : $"Aumenta {stat} en {{0}} por nivel.",
            _ => showCurrentBonus ? $"Increases {stat} by {{0}} (+{{1}} per level)." : $"Increases {stat} by {{0}} per level."
        };
    }
}
