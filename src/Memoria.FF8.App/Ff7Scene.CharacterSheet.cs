using System.Buffers.Binary;
using System.Globalization;
using Memoria.FF7.Formats;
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
            Ff7GuestArmorPreview? armor = previewSlot == Ff7EquipmentSlot.Armor && previewItemId is int item ? Session!.PreviewGuestArmor(story, item) : null;
            return previewSlot.HasValue && armor is null ? null : ReadGuestCharacterSheet(character, story, armor);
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
        Ff7EquipmentEffects effects = stats.Equipment;
        string[] elements = Enumerable.Range(0, 16).Where(index => (effects.AttackElements & (1 << index)) != 0).Select(EquipmentElementName).ToArray();
        if (elements.Length != 0)
        {
            combat.Add(SheetValue("attack-elements", "Attack elements", string.Join(", ", elements)) with { AbsentValue = SheetText("none", "None") });
        }
        AddEquipmentStatusRow(combat, "attack-statuses", "Attack statuses", effects.AttackStatuses);
        if (stats.LongRangeAttack)
        {
            combat.Add(SheetValue("attack-range", "Attack range", SheetText("long-range", "Long range")) with { AbsentValue = SheetText("normal-range", "Normal range") });
        }
        if (stats.AttackReplacement is { } replacement)
        {
            Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
            combat.Add(SheetValue("attack-replacement", "Attack replacement", commands.Name((byte)replacement)) with { AbsentValue = commands.Name((byte)Ff7BattleCommand.Attack) });
        }
        List<Ff7CharacterSheetSection> sections =
        [
            SheetSection("attributes", "Attributes", [SheetStat("str", "Strength", stats.Strength), SheetStat("vit", "Vitality", stats.Vitality), SheetStat("mag", "Magic", stats.Magic), SheetStat("spr", "Spirit", stats.Spirit), SheetStat("dex", "Dexterity", stats.Dexterity), SheetStat("luck", "Luck", stats.Luck)]),
            SheetSection("combat", "Combat", combat),
            SheetSection("equipment", "Equipment", [GearName("weapon", "Weapon", stats.Weapon), GearName("armor", "Armor", stats.Armor), GearName("accessory", "Accessory", stats.Accessory)])
        ];
        IReadOnlyList<Ff7CharacterSheetRow> equipmentEffects = ReadEquipmentEffectRows(effects);
        if (equipmentEffects.Count != 0)
        {
            sections.Add(SheetSection("equipment-effects", "Equipment effects", equipmentEffects));
        }
        if (stats.Reactions.Count != 0)
        {
            sections.Add(SheetSection("equipment-reactions", "Equipment reactions", ReadEquipmentReactionRows(stats.Reactions)));
        }
        if (stats.LinkedCommandEffects.Count != 0)
        {
            sections.Add(SheetSection("linked-command-effects", "Linked command effects", ReadLinkedCommandEffectRows(stats.LinkedCommandEffects)));
        }
        if (stats.GroupTargeting.Any(entry => entry.Uses.HasValue))
        {
            sections.Add(SheetSection("group-targeting", "Group targeting", ReadGroupTargetingRows(stats.GroupTargeting)));
        }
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
            string[] ordinary = stats.GrantedCommands.Where(command => command != (byte)Ff7BattleCommand.EnemySkill).Select(commands.Name).ToArray();
            if (ordinary.Length != 0)
            {
                grants.Add(SheetValue("commands", "Commands", string.Join(", ", ordinary)));
            }
            if (stats.GrantedEnemySkills.Count != 0)
            {
                grants.Add(new("enemy-skills", commands.Name((byte)Ff7BattleCommand.EnemySkill), string.Join(", ", stats.GrantedEnemySkills.Select(id => installation.KernelText.SpellNames[0x48 + id]))));
            }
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
        var conditions = Ff7StatusBadges((uint)(record[31] & 0x30), installation.Localizer);
        List<string> conditionNames = conditions.Select(condition => SheetText(condition.Name.ToLowerInvariant(), condition.Name)).ToList();
        if (stats.HitPoints == 0)
        {
            conditionNames.Insert(0, StatusName(Ff7NativeBattleActionResolver.Death, SheetText("ko", "KO"), installation.Localizer));
        }
        status.Add(SheetConditions(conditionNames));
        sections.Add(SheetSection("status", "Status", status));
        List<string> notes = ReturnedMateriaNotes(preview?.ReturnedMateria);
        List<string> unsupportedItems = stats.UnsupportedBattleMateria.Select(MateriaName).ToList();
        if (stats.UnsupportedBattleAccessory is int accessory)
        {
            unsupportedItems.Insert(0, menuText!.ItemNames[accessory]);
        }
        if (unsupportedItems.Count != 0)
        {
            notes.Add(playerMenu!.FormatSystemText("ff7.sheet.unsupported-effects", "Special battle effects are not reflected for {0}.", string.Join(", ", unsupportedItems)));
        }
        return new(character, sections)
        {
            MaximumHp = stats.MaximumHitPoints,
            Notes = notes,
            MateriaSlots = [.. stats.Weapon?.MateriaSlots ?? [], .. stats.Armor?.MateriaSlots ?? []]
        };
    }

    private List<string> ReturnedMateriaNotes(IReadOnlyList<Ff7MateriaState>? returned)
    {
        return returned?.Select(materia => Session!.EnemySkillCount(materia.MateriaId, materia.AbilityPoints) is int learned
            ? playerMenu!.FormatSystemText("ff7.equip.preview.returned-skills", "Returns {0} to stock ({1}/24).", MateriaName(materia.MateriaId), learned)
            : playerMenu!.FormatSystemText("ff7.equip.preview.returned-materia", "Returns {0} to stock ({1} AP).", MateriaName(materia.MateriaId), materia.AbilityPoints)).ToList() ?? [];
    }

    private IReadOnlyList<Ff7CharacterSheetRow> ReadEquipmentEffectRows(Ff7EquipmentEffects effects)
    {
        List<Ff7CharacterSheetRow> rows = [];
        for (int index = 0; index < 16; index++)
        {
            string? response = effects.DefenseAgainst((ushort)(1 << index)) switch
            {
                Ff7BattleDamageAffinity.Nullify => SheetText("affinity-null", "Nullifies damage"),
                Ff7BattleDamageAffinity.Absorb => SheetText("affinity-absorb", "Absorbs damage"),
                Ff7BattleDamageAffinity.Double => SheetText("affinity-weak", "Weak to damage"),
                Ff7BattleDamageAffinity.Half => SheetText("affinity-half", "Halves damage"),
                _ => null
            };
            if (response is not null)
            {
                rows.Add(new($"element-defense-{index}", EquipmentElementName(index), response) { AbsentValue = SheetText("affinity-normal", "Normal damage") });
            }
        }
        AddEquipmentStatusRow(rows, "protected-statuses", "Protects against", effects.ImmuneStatuses);
        AddEquipmentStatusRow(rows, "initial-statuses", "Starts battle with", effects.InitialStatuses & ~effects.PermanentStatuses);
        AddEquipmentStatusRow(rows, "permanent-statuses", "Active while equipped", effects.PermanentStatuses);
        AddPercentage("cover-chance", "Cover chance", effects.CoverChancePercent, bonus: false);
        AddPercentage("experience-bonus", "EXP bonus", effects.ExperienceBonusPercent, bonus: true);
        AddPercentage("gil-bonus", "Party gil bonus", effects.GilBonusPercent, bonus: true);
        if (effects.ImprovesSteal || effects.ImprovesManipulate)
        {
            string benefit = effects.ImprovesSteal ? SheetText("better-steal", "Improves stealing") : SheetText("better-manipulate", "Improves control of susceptible enemies");
            rows.Add(SheetValue("command-bonus", "Command effect", benefit) with { AbsentValue = SheetText("none", "None") });
        }
        if (effects.RestoresHitPointsWhileWalking)
        {
            rows.Add(SheetValue("walking-hp", "Walking recovery", SheetText("walking-hp-value", "Restores HP while walking")) with { AbsentValue = SheetText("none", "None") });
        }
        return rows;

        void AddPercentage(string id, string label, int percent, bool bonus)
        {
            if (percent > 0)
            {
                string number = percent.ToString(CultureInfo.CurrentCulture);
                rows.Add(new(id, SheetText(id, label), bonus ? $"+{number}%" : $"{number}%", percent) { AbsentValue = "0%" });
            }
        }
    }

    private string EquipmentElementName(int index)
    {
        return index < 9 ? new Ff7ScanPresentation(playerMenu!.SystemText, installation.Localizer).Element(index, 0).Name : playerMenu!.FormatSystemText("ff7.sheet.element-id", "Element {0}", index);
    }

    private IReadOnlyList<Ff7CharacterSheetRow> ReadEquipmentReactionRows(IReadOnlyList<Ff7EquipmentReaction> reactions)
    {
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        List<Ff7CharacterSheetRow> rows = [];
        foreach (IGrouping<int, Ff7EquipmentReaction> socket in reactions.GroupBy(entry => entry.Slot))
        {
            int occurrence = 0;
            foreach (Ff7EquipmentReaction entry in socket)
            {
                string action = entry.RandomPool switch
                {
                    Ff7EquipmentReactionPool.Command => SheetText("random-command", "Random command"),
                    Ff7EquipmentReactionPool.Magic => SheetText("random-spell", "Random spell"),
                    Ff7EquipmentReactionPool.Summon => SheetText("random-summon", "Random summon"),
                    _ => EquipmentActionName(commands, entry.Command, entry.Argument)
                };
                string value = entry.Trigger switch
                {
                    Ff7EquipmentReactionTrigger.BattleStart => playerMenu!.FormatSystemText("ff7.sheet.reaction-start", "{0} at battle start ({1}%)", action, entry.RateOrUses),
                    Ff7EquipmentReactionTrigger.OnDeath => playerMenu!.FormatSystemText("ff7.sheet.reaction-death", "{0} on KO (uses: {1})", action, entry.RateOrUses),
                    _ => playerMenu!.FormatSystemText("ff7.sheet.reaction-hit", "{0} when hit ({1}%)", action, entry.RateOrUses)
                };
                value = entry.Availability switch
                {
                    Ff7EquipmentReactionAvailability.Unavailable => playerMenu!.FormatSystemText("ff7.sheet.reaction-unavailable", "{0} · Unavailable in battle", value),
                    Ff7EquipmentReactionAvailability.PartiallyAvailable => playerMenu!.FormatSystemText("ff7.sheet.reaction-partial", "{0} · Some outcomes unavailable", value),
                    _ => value
                };
                rows.Add(new($"reaction-{socket.Key}-{occurrence}", MateriaName(entry.MateriaId), value) { AbsentValue = SheetText("none", "None") });
                occurrence++;
            }
        }
        return rows;
    }

    private IReadOnlyList<Ff7CharacterSheetRow> ReadLinkedCommandEffectRows(IReadOnlyList<Ff7LinkedCommandEffect> entries)
    {
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        List<Ff7CharacterSheetRow> rows = [];
        Add(Ff7MateriaCommandEffect.AbsorbHp, "hp-absorb", 0x1C);
        Add(Ff7MateriaCommandEffect.AbsorbMp, "mp-absorb", 0x1B);
        Add(Ff7MateriaCommandEffect.Steal, "steal-as-well", 0x22);
        Add(Ff7MateriaCommandEffect.AddedCut, "added-cut", 0x21);
        string[] quadra = entries.Where(entry => entry.QuadraMagicUses > 0).Select(entry => playerMenu!.FormatSystemText("ff7.sheet.quadra-command", "{0} ({1} casts, uses {2})", EquipmentActionName(commands, entry.Command, entry.Argument), entry.QuadraMagicCasts, entry.QuadraMagicUses)).ToArray();
        if (quadra.Length != 0)
        {
            rows.Add(new Ff7CharacterSheetRow("quadra-magic", MateriaName(0x23), string.Join(", ", quadra)) with { AbsentValue = SheetText("none", "None") });
        }
        return rows;

        void Add(Ff7MateriaCommandEffect effect, string id, int materia)
        {
            string[] actions = entries.Where(entry => (entry.Effects & effect) != 0).Select(entry => EquipmentActionName(commands, entry.Command, entry.Argument)).Distinct().ToArray();
            if (actions.Length != 0)
            {
                rows.Add(new Ff7CharacterSheetRow(id, MateriaName(materia), string.Join(", ", actions)) with { AbsentValue = SheetText("none", "None") });
            }
        }
    }

    private string EquipmentActionName(Ff7BattleCommandResources commands, byte command, byte argument)
    {
        return command is (byte)Ff7BattleCommand.Magic or (byte)Ff7BattleCommand.Summon ? BattleSpellName(argument) : commands.Name(command);
    }

    private IReadOnlyList<Ff7CharacterSheetRow> ReadGroupTargetingRows(IReadOnlyList<Ff7GroupTargeting> entries)
    {
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        List<Ff7CharacterSheetRow> rows = [];
        foreach (Ff7GroupTargeting entry in entries)
        {
            if (entry.Uses is not int uses)
            {
                continue;
            }
            string action = EquipmentActionName(commands, (byte)entry.Command, entry.Ability);
            string value = playerMenu!.FormatSystemText("ff7.sheet.group-uses", "Group uses: {0}", uses);
            rows.Add(new($"group-use-{(byte)entry.Command}-{entry.Ability}", action, value, uses) { AbsentValue = SheetText("single-target", "Single target") });
        }
        return rows;
    }

    private void AddEquipmentStatusRow(List<Ff7CharacterSheetRow> rows, string id, string label, uint statuses)
    {
        string[] names = Ff7StatusBadges(statuses, installation.Localizer).Select(badge =>
        {
            string key = badge.Name.ToLowerInvariant().Replace(' ', '-');
            return key is "ko" or "fury" or "sadness" ? SheetText(key, badge.Name) : SheetText("status-" + key, playerMenu!.SystemText("battle.status." + key, badge.Name));
        }).ToArray();
        if (names.Length != 0)
        {
            rows.Add(SheetValue(id, label, string.Join(", ", names)) with { AbsentValue = SheetText("none", "None") });
        }
    }

    private Ff7CharacterSheet? ReadGuestCharacterSheet(MenuCharacter character, int story, Ff7GuestArmorPreview? preview)
    {
        if (Session?.GuestFieldVitals is CrossoverFieldVisitors visitors && visitors.Profile(story) is { } profile)
        {
            List<Ff7CharacterSheetSection> details =
            [
                SheetSection("attributes", "Attributes", [SheetStat("str", "Strength", profile.Strength), SheetStat("mag", "Magic", profile.Magic), SheetStat("spr", "Spirit", profile.Luck), SheetStat("speed", "Speed", profile.Speed)]),
                SheetSection("combat", "Combat", [SheetStat("attack", "Attack", profile.Attack), SheetStat("defense", "Defense", profile.Defense), SheetStat("defense-percent", "Defense %", profile.Evade), SheetStat("magic-defense", "Magic defense", profile.MagicDefense), SheetStat("magic-defense-percent", "Magic defense %", profile.MagicEvade)]),
                SheetSection("status", "Status", [SheetStat("current-hp", "Current HP", profile.Hp), SheetStat("max-hp", "Max HP", profile.MaxHp), SheetStat("current-mp", "Current MP", profile.Mp), SheetStat("max-mp", "Max MP", profile.MaxMp)])
            ];
            return new(character, details) { MaximumHp = profile.MaxHp };
        }
        LiveMenuCatalog catalog = EnsureGuestMenuCatalog();
        if (mixedFieldVitals?.ReadStatus(story, guestMenuAssets!, catalog, playerMenu!.SystemText, systemTextLanguage?.Invoke(), preview?.Progress) is not { } guest)
        {
            return null;
        }
        IReadOnlyDictionary<string, int> stats = guest.Statistics;
        List<Ff7CharacterSheetRow> equipment = [SheetValue("weapon", "Weapon", guest.Weapon)];
        if (guest.BraceletRank is int rank)
        {
            Ff7CharacterState native = Ff7NativeCharacterIdentity.ActiveRecord(preview?.Progress ?? Session!.Progress, story)!;
            int? bracelet = Session!.EquippedMenuItem(native, Ff7EquipmentSlot.Armor);
            equipment.Add(SheetValue("bracelet", "Bracelet", bracelet is int item ? menuText!.ItemNames[item] : SheetText("none", "None")));
            equipment.Add(SheetStat("bracelet-rank", "Bracelet rank", rank));
            equipment.Add(SheetStat("element-defense-slots", "Elemental defense slots", guest.ElementDefenseSlots));
            equipment.Add(SheetStat("status-defense-slots", "Status defense slots", guest.StatusDefenseSlots));
        }
        List<Ff7CharacterSheetSection> sections =
        [
            SheetSection("attributes", "Attributes", [SheetStat("str", "Strength", stats["Str"]), SheetStat("vit", "Vitality", stats["Vit"]), SheetStat("mag", "Magic", stats["Mag"]), SheetStat("spr", "Spirit", stats["Spr"]), SheetStat("speed", "Speed", stats["Spd"]), SheetStat("luck", "Luck", stats["Luck"])]),
            SheetSection("combat", "Combat", [SheetStat("effective-level", "Effective level", guest.EffectiveLevel), SheetStat("evasion", "Evasion %", stats["Eva"]), SheetStat("hit", "Hit %", stats["Hit"])]),
            SheetSection("equipment", "Equipment", equipment)
        ];
        AddGuestJunctionRows(sections, guest.JunctionEffects);
        if (guest.Commands.Count != 0)
        {
            sections.Add(SheetSection("commands", "Commands", [SheetValue("equipped-commands", "Battle commands", string.Join(", ", guest.Commands))]));
        }
        List<Ff7CharacterSheetRow> status = [];
        if (character.CurrentHp is int hp)
        {
            status.Add(SheetStat("current-hp", "Current HP", Math.Min(hp, guest.MaximumHp)));
        }
        status.Add(SheetStat("max-hp", "Max HP", guest.MaximumHp));
        status.Add(SheetConditions(guest.Conditions));
        if (guest.RemainingExperience is int remaining)
        {
            status.Add(SheetStat("exp-to-next", "Next level in", remaining));
        }
        sections.Add(SheetSection("status", "Status", status));
        return new(character, sections) { MaximumHp = guest.MaximumHp, Notes = ReturnedMateriaNotes(preview?.ReturnedMateria) };
    }

    private void AddGuestJunctionRows(List<Ff7CharacterSheetSection> sections, MenuJunctionEffects junctions)
    {
        AddSection(junctions.Elements, true, "junction-elements", "Elemental junctions");
        AddSection(junctions.Statuses, false, "junction-statuses", "Status junctions");

        void AddSection(IReadOnlyList<MenuJunctionPercentage> effects, bool elemental, string id, string title)
        {
            List<Ff7CharacterSheetRow> rows = [];
            for (int index = 0; index < effects.Count; index++)
            {
                MenuJunctionPercentage effect = effects[index];
                if (effect is { Attack: 0, Defense: 0 })
                {
                    continue;
                }
                List<string> values = [];
                if (effect.Attack != 0)
                {
                    values.Add(playerMenu!.FormatSystemText("ff7.sheet.junction-attack", "Attack {0}%", effect.Attack));
                }
                if (effect.Defense != 0)
                {
                    values.Add(playerMenu!.FormatSystemText("ff7.sheet.junction-defense", "Defense {0}%", effect.Defense));
                }
                string label = elemental ? TargetScanScreen.Element(index, 0, playerMenu!.SystemText).Name
                    : TargetScanScreen.Status(index, 0, playerMenu!.SystemText).Name;
                rows.Add(new($"{id}-{index}", label, string.Join("   ·   ", values)));
            }
            if (rows.Count != 0)
            {
                sections.Add(SheetSection(id, title, rows));
            }
        }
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
            string name = MateriaName(materia.MateriaId);
            string value = Session!.EnemySkillCount(materia.MateriaId, materia.AbilityPoints) is int learned ? $"{name}   {learned}/24" : name;
            rows.Add(new(slot + "-slot-" + materia.Slot, label, value));
        }
    }

    private Ff7CharacterSheetRow GearName(string id, string label, Ff7CharacterSheetEquipment? equipment)
    {
        string value = equipment is null ? SheetText("none", "None") : menuText!.ItemNames[equipment.ItemId];
        return SheetValue(id, label, value);
    }

    private Ff7CharacterSheetRow SheetConditions(IReadOnlyList<string> conditions) => SheetValue("condition", "Condition", conditions.Count == 0 ? SheetText("normal", "Normal") : string.Join(", ", conditions));
    private string SheetText(string id, string fallback)
    {
        int index = id switch
        {
            "str" => 10,
            "dex" => 11,
            "vit" => 12,
            "mag" => 13,
            "spr" => 14,
            "luck" => 15,
            "attack" => 16,
            "attack-percent" => 17,
            "defense" => 18,
            "defense-percent" => 19,
            "magic-attack" => 20,
            "magic-defense" => 21,
            "magic-defense-percent" => 22,
            "weapon" => 23,
            "armor" => 24,
            "accessory" => 25,
            "limit-level" => 26,
            _ => -1
        };
        if (index >= 0 && installation.Localizer?.Find(Ff7TextKeys.Executable("stat", index)) is { } translated)
        {
            return translated;
        }
        return playerMenu!.SystemText("ff7.sheet." + id, fallback);
    }
    private Ff7CharacterSheetSection SheetSection(string id, string label, IReadOnlyList<Ff7CharacterSheetRow> rows) => new(id, SheetText(id, label), rows);
    private Ff7CharacterSheetRow SheetValue(string id, string label, string value) => new(id, SheetText(id, label), value);
    private Ff7CharacterSheetRow SheetStat(string id, string label, int value) => new(id, SheetText(id, label), value.ToString(CultureInfo.CurrentCulture), value);
}
