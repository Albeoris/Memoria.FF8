using System.Buffers.Binary;
using System.Globalization;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private Ff7CharacterSheet? ReadCharacterSheet(MenuCharacter character, Ff7EquipmentSlot? previewSlot = null, int? previewItemId = null)
    {
        int story = NativeMenuCharacterId(character.Id);
        if (IsGuestStoryCharacter(story))
        {
            return previewSlot.HasValue ? null : ReadGuestCharacterSheet(character, story);
        }
        Ff7Session session = Session!;
        Ff7EquipmentPreview? preview = previewSlot is { } slot ? session.PreviewMenuEquipment(story, slot, previewItemId) : null;
        Ff7CharacterSheetStats? stats = previewSlot.HasValue ? preview?.Stats : session.ReadMenuCharacterStats(story);
        if (stats is null || Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, story) is not { } native)
        {
            return null;
        }

        List<Ff7CharacterSheetRow> combat =
        [
            SheetStat("attack", "Attack", stats.Attack), SheetStat("attack-percent", "Attack %", stats.AttackPercent),
            SheetStat("defense", "Defense", stats.Defense), SheetStat("defense-percent", "Defense %", stats.DefensePercent),
            SheetStat("magic-attack", "Magic attack", stats.MagicAttack), SheetStat("magic-defense", "Magic defense", stats.MagicDefense),
            SheetStat("magic-defense-percent", "Magic defense %", stats.MagicDefensePercent)
        ];
        string[] elements = Enumerable.Range(0, 9).Where(index => (stats.WeaponAttackElements & (1 << index)) != 0).Select(index => Ff7ScanElement(index, 100, playerMenu!.SystemText).Name).ToArray();
        if (elements.Length != 0)
        {
            combat.Add(SheetValue("attack-elements", "Attack elements", string.Join(", ", elements)));
        }
        List<Ff7CharacterSheetSection> sections =
        [
            SheetSection("attributes", "Attributes", [SheetStat("str", "Strength", stats.Strength), SheetStat("vit", "Vitality", stats.Vitality), SheetStat("mag", "Magic", stats.Magic), SheetStat("spr", "Spirit", stats.Spirit), SheetStat("dex", "Dexterity", stats.Dexterity), SheetStat("luck", "Luck", stats.Luck)]),
            SheetSection("combat", "Combat", combat),
            SheetSection("equipment", "Equipment", [GearName("weapon", "Weapon", stats.Weapon), GearName("armor", "Armor", stats.Armor), GearName("accessory", "Accessory", stats.Accessory)])
        ];
        List<Ff7CharacterSheetRow> materia = [];
        AddMateria("weapon", stats.Weapon, materia);
        AddMateria("armor", stats.Armor, materia);
        if (materia.Count != 0)
        {
            sections.Add(SheetSection("materia", "Materia", materia));
        }

        List<Ff7CharacterSheetRow> grants = [];
        if (stats.GrantedSpells.Count != 0)
        {
            grants.Add(SheetValue("granted-spells", "Spells", string.Join(", ", stats.GrantedSpells.Select(id => installation.KernelText.SpellNames[id]))));
        }
        if (stats.GrantedSummons.Count != 0)
        {
            grants.Add(SheetValue("granted-summons", "Summons", string.Join(", ", stats.GrantedSummons.Select(id => installation.KernelText.SpellNames[id]))));
        }
        if (stats.GrantedCommands.Count != 0)
        {
            Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
            grants.Add(SheetValue("commands", "Commands", string.Join(", ", stats.GrantedCommands.Select(commands.Name))));
        }
        if (grants.Count != 0)
        {
            sections.Add(SheetSection("materia-grants", "Materia grants", grants));
        }

        byte[] record = native.NativeRecord;
        List<Ff7CharacterSheetRow> status =
        [
            SheetStat("current-hp", "Current HP", stats.HitPoints),
            SheetStat("max-hp", "Max HP", stats.MaximumHitPoints),
            SheetStat("current-mp", "Current MP", stats.MagicPoints),
            SheetStat("max-mp", "Max MP", stats.MaximumMagicPoints),
            SheetValue("row", "Battle row", (record[32] & 1) != 0 ? SheetText("front", "Front") : SheetText("back", "Back"))
        ];
        if (!Ff7NativeCharacterIdentity.IsFlashbackAlias(story))
        {
            status.Add(SheetStat("limit-level", "Limit level", record[14]));
            status.Add(SheetValue("limit-gauge", "Limit gauge", $"{record[15] * 100 / 255}%"));
            if (stats.LimitTechniques.Count != 0)
            {
                status.Add(SheetValue("limit-techniques", "Limit techniques", string.Join(", ", stats.LimitTechniques.Select(id => installation.KernelText.LimitAbilityNames[id]))));
            }
        }
        uint remaining = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(128));
        if (remaining is > 0 and < uint.MaxValue)
        {
            status.Add(SheetValue("exp-to-next", "Next level in", remaining.ToString(CultureInfo.CurrentCulture)));
        }
        var conditions = Ff7StatusBadges((uint)(record[31] & 0x30));
        List<string> conditionNames = conditions.Select(condition => SheetText(condition.Name.ToLowerInvariant(), condition.Name)).ToList();
        if (stats.HitPoints == 0)
        {
            conditionNames.Insert(0, SheetText("ko", "KO"));
        }
        status.Add(SheetConditions(conditionNames));
        sections.Add(SheetSection("status", "Status", status));
        List<string> notes = preview?.ReturnedMateria.Select(materia => playerMenu!.FormatSystemText("ff7.equip.preview.returned-materia", "Returns {0} to stock ({1} AP).", MateriaName(materia.MateriaId), materia.AbilityPoints)).ToList() ?? [];
        List<string> unsupportedItems = stats.UnsupportedBattleMateria.Select(MateriaName).ToList();
        if (stats.UnsupportedBattleAccessory is int accessory)
        {
            unsupportedItems.Insert(0, menuText!.ItemNames[accessory]);
        }
        if (unsupportedItems.Count != 0)
        {
            notes.Add(playerMenu!.FormatSystemText("ff7.sheet.unsupported-effects", "Special battle effects are not reflected for {0}.", string.Join(", ", unsupportedItems)));
        }
        return new(character, sections) { MaximumHp = stats.MaximumHitPoints, Notes = notes };
    }

    private Ff7CharacterSheet? ReadGuestCharacterSheet(MenuCharacter character, int story)
    {
        LiveMenuCatalog catalog = EnsureGuestMenuCatalog();
        if (mixedFieldVitals?.ReadStatus(story, guestMenuAssets!, catalog, playerMenu!.SystemText, systemTextLanguage?.Invoke()) is not { } guest)
        {
            return null;
        }
        IReadOnlyDictionary<string, int> stats = guest.Statistics;
        List<Ff7CharacterSheetSection> sections =
        [
            SheetSection("attributes", "Attributes", [SheetStat("str", "Strength", stats["Str"]), SheetStat("vit", "Vitality", stats["Vit"]), SheetStat("mag", "Magic", stats["Mag"]), SheetStat("spr", "Spirit", stats["Spr"]), SheetStat("speed", "Speed", stats["Spd"]), SheetStat("luck", "Luck", stats["Luck"])]),
            SheetSection("combat", "Combat", [SheetStat("evasion", "Evasion %", stats["Eva"]), SheetStat("hit", "Hit %", stats["Hit"])]),
            SheetSection("equipment", "Equipment", [SheetValue("weapon", "Weapon", guest.Weapon)])
        ];
        if (guest.Commands.Count != 0)
        {
            sections.Add(SheetSection("commands", "Commands", [SheetValue("equipped-commands", "Battle commands", string.Join(", ", guest.Commands))]));
        }
        List<Ff7CharacterSheetRow> status = [SheetStat("max-hp", "Max HP", stats["HP"]), SheetConditions(guest.Conditions)];
        if (guest.RemainingExperience is int remaining)
        {
            status.Add(SheetStat("exp-to-next", "Next level in", remaining));
        }
        sections.Add(SheetSection("status", "Status", status));
        return new(character, sections) { MaximumHp = stats["HP"] };
    }

    private void AddMateria(string slot, Ff7CharacterSheetEquipment? equipment, List<Ff7CharacterSheetRow> rows)
    {
        if (equipment is null)
        {
            return;
        }
        bool weapon = slot == "weapon";
        var slots = equipment.MateriaSlots;
        rows.Add(SheetStat(slot + "-slots", weapon ? "Weapon slots" : "Armor slots", slots.Count));
        rows.Add(SheetStat(slot + "-links", weapon ? "Linked pairs (weapon)" : "Linked pairs (armor)", slots.Count(materia => materia.Linked) / 2));
        if (equipment.MateriaGrowthMultiplier is int growth)
        {
            rows.Add(new(slot + "-growth", SheetText(slot + "-growth", weapon ? "Weapon AP growth" : "Armor AP growth"), $"{growth}×", growth));
        }
        foreach (Ff7EquippedMateriaSlot materia in slots.Where(value => value.MateriaId != byte.MaxValue))
        {
            string label = playerMenu!.FormatSystemText(weapon ? "ff7.sheet.weapon-slot" : "ff7.sheet.armor-slot", weapon ? "Weapon slot {0}" : "Armor slot {0}", materia.Slot % 8 + 1);
            rows.Add(new(slot + "-slot-" + materia.Slot, label, MateriaName(materia.MateriaId)));
        }
    }

    private Ff7CharacterSheetRow GearName(string id, string label, Ff7CharacterSheetEquipment? equipment)
    {
        string value = equipment is null ? SheetText("none", "None") : menuText!.ItemNames[equipment.ItemId];
        return SheetValue(id, label, value);
    }

    private Ff7CharacterSheetRow SheetConditions(IReadOnlyList<string> conditions) => SheetValue("condition", "Condition", conditions.Count == 0 ? SheetText("normal", "Normal") : string.Join(", ", conditions));
    private string SheetText(string id, string fallback) => playerMenu!.SystemText("ff7.sheet." + id, fallback);
    private Ff7CharacterSheetSection SheetSection(string id, string label, IReadOnlyList<Ff7CharacterSheetRow> rows) => new(id, SheetText(id, label), rows);
    private Ff7CharacterSheetRow SheetValue(string id, string label, string value) => new(id, SheetText(id, label), value);
    private Ff7CharacterSheetRow SheetStat(string id, string label, int value) => new(id, SheetText(id, label), value.ToString(CultureInfo.CurrentCulture), value);
}
