using Memoria.FF8.Resources.Localization;
using Memoria.FF8.Runtime;
using Memoria.FF8.Ui;

namespace Memoria.FF8.GameUi;

/// <summary>Explicit synthetic fixtures. These never project or seed game-owned state.</summary>
public static class MenuDemoData
{
    public static MenuData Create()
    {
        var data = new MenuData
        {
            Location = "Balamb Garden",
            Currency = 24580,
            PlayTime = TimeSpan.FromHours(12) + TimeSpan.FromMinutes(34),
            SeeDRank = 7,
            SaveAvailable = true,
            SourceDescription = "Synthetic mutable menu fixtures; no native rules or saved game state"
        };
        string[] names = ["Squall", "Rinoa", "Zell", "Selphie", "Quistis", "Irvine", "Laguna", "Kiros", "Ward"];
        int[] characterIdentities = [0, 4, 1, 5, 3, 2, 8, 9, 10];
        string[] weapons = ["Revolver", "Pinwheel", "Metal Knuckle", "Flail", "Chain Whip", "Valiant", "Machine Gun", "Katal", "Harpoon"];
        string[] limits = ["Renzokuken", "Combine", "Duel", "Slot", "Blue Magic", "Shot", "Desperado", "Blood Pain", "Massive Anchor"];
        for (var i = 0; i < names.Length; i++)
        {
            var character = new MenuCharacter { Id = i.ToString(), NativeId = characterIdentities[i], Name = names[i], InParty = i < 3, Level = 18 + i, CurrentHp = 720 + i * 93, MaximumHp = 1300 + i * 111, Experience = 18000 + i * 500, NextLevelExperience = 500, Weapon = weapons[i], LimitBreak = limits[i] };
            character.Commands.AddRange(["Attack", "Magic", "GF", "Draw"]);
            character.CommandIds.AddRange(["Magic", "GF", "Draw"]);
            character.Abilities.AddRange(["Str+20%", "HP+20%", "Mug"]);
            character.AbilityIds.AddRange(["Str+20%", "HP+20%", "Mug", "0"]);
            character.AbilitySlots = 3;
            // Synthetic fixture capacities are explicit, rather than inferred from displayed ability names.
            character.AvailableJunctionSlots.UnionWith(Enumerable.Range(0, 19).Select(LiveMenuData.JunctionSlotName));
            foreach (string command in new[] { "Magic", "GF", "Draw", "Item", "Card", "Doom", "Darkside", "Recover", "Treatment", "Revive", "Death", "Mad Rush", "Defend", "Kamikaze", "Absorb", "LV Down", "LV Up" })
            {
                character.AvailableCommands.Add(new MenuAbilityChoice(command, command) { Icon = NativeAbilityMenuMetadata.Icon(20), Description = "Choose a fixture command." });
            }
            string[] passiveAbilities = new[] { "Empty", "HP+20%", "HP+40%", "HP+80%", "Str+20%", "Str+40%", "Str+60%", "Vit+20%", "Mag+20%", "Spr+20%", "Spd+20%", "Luck+50%", "Mug", "Auto-Protect", "Auto-Shell", "Auto-Haste", "Auto-Reflect", "Auto-Potion", "Move-HP Up", "Cover", "Counter", "Return Damage" };
            for (int ability = 0; ability < passiveAbilities.Length; ability++)
            {
                string name = passiveAbilities[ability];
                character.AvailableAbilities.Add(new MenuAbilityChoice(name, name) { Icon = ability == 0 ? null : NativeAbilityMenuMetadata.Icon(ability < 12 ? 39 : 58), Description = "Choose a fixture ability." });
            }
            foreach (var stat in new[] { "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck" })
            {
                character.Stats[stat] = 20 + i * 3;
            }
            character.Stats["HP"] = character.MaximumHp.Value;
            character.AtbProgress = i < 3 ? 0.3f + i * 0.3f : null;
            character.Junctions["HP"] = "Cure";
            character.Junctions["Str"] = "Fire";
            character.JunctionIds["HP"] = "3";
            character.JunctionIds["Str"] = "0";
            character.GuardianForceIds.Add(i.ToString());
            if (i == 2)
            {
                character.SavedStatuses = 2;
                character.Conditions.Add("Poison");
            }
            data.Characters.Add(character);
        }
        string[] guardianForces = ["Quezacotl", "Shiva", "Ifrit", "Siren", "Brothers", "Diablos", "Carbuncle", "Leviathan", "Pandemona", "Cerberus", "Alexander", "Doomtrain", "Bahamut", "Cactuar", "Tonberry", "Eden"];
        for (var i = 0; i < guardianForces.Length; i++)
        {
            var gf = new MenuGuardianForce { Id = i.ToString(), NativeId = i, Name = guardianForces[i], Level = 12 + i, CurrentHp = 800 + i * 100, MaximumHp = 900 + i * 100, Experience = 5000 + i * 100, AbilityPoints = 35, Learning = "HP-J", Element = i % 3 == 0 ? "Thunder" : i % 3 == 1 ? "Ice" : "Fire" };
            if (data.Characters.FirstOrDefault(character => character.GuardianForceIds.Contains(gf.Id)) is { } owner)
            {
                gf.Owner = new MenuGuardianForceOwner(owner.Id, owner.NativeId, owner.Name);
            }
            gf.Abilities.AddRange(["HP-J", "Str-J", "Vit-J", "Mag-J", "Spr-J", "Elem-Atk-J", "Elem-Def-J", "ST-Atk-J", "ST-Def-J", "Ability x3", "Boost", "GFHP+10%"]);
            int[] abilityIds = [1, 2, 3, 4, 5, 10, 12, 11, 13, 18, 91, 87];
            gf.LearningAbilityId = abilityIds[0].ToString(System.Globalization.CultureInfo.InvariantCulture);
            string[] abilityDescriptions = ["Junction magic to HP.", "Junction magic to Strength.", "Junction magic to Vitality.", "Junction magic to Magic.", "Junction magic to Spirit.", "Junction magic to elemental attack.", "Junction magic to elemental defense.", "Junction magic to status attack.", "Junction magic to status defense.", "Equip three character abilities.", "Boost GF damage during summoning.", "Increase GF maximum HP."];
            for (int ability = 0; ability < abilityIds.Length; ability++)
            {
                gf.LearningChoices.Add(new MenuAbilityChoice(abilityIds[ability].ToString(System.Globalization.CultureInfo.InvariantCulture), gf.Abilities[ability], Learned: ability is > 0 and < 5, Progress: ability == 0 ? 35 : 0, RequiredPoints: ability == 0 ? 50 : 100) { Icon = NativeAbilityMenuMetadata.Icon(abilityIds[ability]), Description = "Fixture: " + abilityDescriptions[ability] });
            }
            data.GuardianForces.Add(gf);
        }
        string[] itemNames = ["Potion", "Hi-Potion", "X-Potion", "Mega-Potion", "Phoenix Down", "Mega Phoenix", "Antidote", "Soft", "Eye Drops", "Echo Screen", "Remedy", "Tent", "Fuel", "M-Stone Piece", "Magic Stone", "Wizard Stone", "Screw", "Steel Pipe", "Fish Fin", "Healing Ring"];
        for (var i = 0; i < itemNames.Length; i++)
        {
            data.Items.Add(new MenuItem { Id = i.ToString(), Name = itemNames[i], Quantity = 12 + i, DemoHealing = i < 4 ? (i + 1) * 200 : 0, Price = 100 + i * 50, Description = i < 4 ? "Fixture: restores HP to one character." : "Fixture item; native item effects are not implemented here." });
        }
        string[] magicNames = ["Fire", "Blizzard", "Thunder", "Cure", "Cura", "Curaga", "Life", "Full-life", "Esuna", "Scan", "Protect", "Shell", "Haste", "Slow", "Stop", "Sleep", "Blind", "Silence", "Bio", "Death", "Regen", "Double", "Triple", "Flare", "Holy", "Ultima"];
        foreach (var character in data.Characters)
        {
            for (var i = 0; i < magicNames.Length; i++)
            {
                data.Magic.Add(new MenuMagic { Id = i.ToString(), Icon = character.Junctions.ContainsValue(magicNames[i]) ? new UiImageSource(UiImageKind.Icon, 192) : null, Name = magicNames[i], CharacterId = character.Id, Quantity = 40 + i * 2, DemoHealing = i is >= 3 and <= 5 ? 350 + i * 75 : 0, Description = "Synthetic stock. Junction strength and battle effects require native contracts." });
            }
        }
        string[] cardNames = ["Geezard", "Funguar", "Bite Bug", "Red Bat", "Blobra", "Gayla", "Gesper", "Fastitocalon-F", "Blood Soul", "Caterchipillar", "Cockatrice", "Grat", "Buel", "Mesmerize", "Glacial Eye", "Belhelmel", "Thrustaevis", "Anacondaur", "Creeps", "Grendel", "Jelleye", "Grand Mantis", "Ifrit", "Shiva", "Quezacotl", "Diablos", "Laguna", "Rinoa", "Squall"];
        int[] cardIdentities = [.. Enumerable.Range(0, 22), 84, 83, 82, 89, 101, 106, 109];
        for (var i = 0; i < cardNames.Length; i++)
        {
            data.Cards.Add(new MenuCard { Id = i.ToString(), NativeId = cardIdentities[i], Name = cardNames[i], Quantity = i < 22 ? 3 : 1, Level = 1 + i / 4, Ranks = $"{2 + i % 7} / {3 + i % 6} / {1 + i % 8} / {4 + i % 5}", Element = i % 4 == 0 ? "Thunder" : "None", Description = "Fixture card. Triple Triad rules are outside this menu demonstration.", RefinementItemId = i % 2 == 0 ? "13" : "14", RefinementQuantity = 1 + i % 3 });
        }
        data.Recipes.Add(new MenuRecipe("fire", "F Mag-RF", "13", 1, "0", "Fire", 5));
        data.Recipes.Add(new MenuRecipe("blizzard", "I Mag-RF", "14", 1, "1", "Blizzard", 5));
        data.Recipes.Add(new MenuRecipe("cure", "L Mag-RF", "19", 1, "3", "Cure", 10));
        for (var i = 0; i < 30; i++)
        {
            data.SaveSlots.Add(new MenuSaveSlot { Id = i.ToString(), Name = $"Slot {i + 1:00}", Summary = i == 0 ? "DEMO Squall Lv18 · Balamb Garden" : "Empty demo slot" });
        }
        foreach (var setting in MenuSettings.Definitions)
        {
            data.Settings[setting.Id] = setting.Values[0];
        }
        data.Settings["Scan hints"] = nameof(BattleScanHintMode.Targets);
        data.Settings["Turn order"] = nameof(BattleTurnOrderMode.Off);
        data.Settings["Turn order position"] = nameof(BattleTurnOrderPosition.TopLeft);
        data.Settings["Bestiary list"] = nameof(BestiaryListMode.All);
        data.Settings["ATB gauges"] = nameof(BattleAtbGaugeMode.On);
        data.Settings["Achievement progress"] = nameof(AchievementNotificationMode.Unlocks);
        data.Settings["Triple Triad width"] = "3";
        data.Settings["Triple Triad height"] = "3";
        data.Settings["Triple Triad hand size"] = "5";
        data.Settings["Triple Triad blocked cells"] = "0";
        data.Settings["Triple Triad Random redraws"] = "0";
        data.Settings["Triple Triad assistance"] = "Off";
        data.Settings["Triple Triad modified Same/Plus"] = "Off";
        data.Settings["Quick saves"] = "9";
        data.Settings["Autosaves to keep"] = UiPreferences.DefaultAutoSaveCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["Autosave interval"] = UiPreferences.DefaultAutoSaveIntervalMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        data.Settings["World movement speed"] = "100%";
        data.Settings["Field movement speed"] = "100%";
        data.Settings["Battle speed"] = "100%";
        data.Settings["Fast-forward multiplier"] = "3";
        data.Settings["Anti-aliasing"] = "MSAA 8x";
        data.Settings["Texture filtering"] = "Off";
        AddLimits(data);
        AddBattle(data);
        return data;
    }

    private static void AddBattle(MenuData data)
    {
        string[] names = ["Grat A", "Grat B", "T-Rexaur"];
        for (var i = 0; i < names.Length; i++)
        {
            var target = new MenuBattleTarget { Id = $"enemy-{i}", Name = names[i], CurrentHp = 320 + i * 900, MaximumHp = 500 + i * 1000 };
            foreach (var magic in data.Magic.Where(m => m.CharacterId == "0").Take(4))
            {
                target.DrawSpells.Add(new MenuMagic { Id = magic.Id, Name = magic.Name, Description = "Explicit fixture draw list; native enemy spell tables are not projected." });
            }
            data.BattleTargets.Add(target);
        }
        var rewards = new MenuBattleRewards { AbilityPoints = 8, Currency = 240 };
        foreach (var character in data.Characters.Where(c => c.InParty))
        {
            rewards.CharacterExperience[character.Id] = 120 + int.Parse(character.Id) * 20;
        }
        rewards.Items.Add(new MenuItem { Id = "0", Name = "Potion", Quantity = 2 });
        rewards.Items.Add(new MenuItem { Id = "13", Name = "M-Stone Piece", Quantity = 1 });
        data.BattleRewards = rewards;
    }

    private static void AddLimits(MenuData data)
    {
        var squall = data.Characters[0];
        squall.LimitSettings["Auto"] = "Off";
        squall.LimitToggles["Auto"] = false;
        squall.LimitSettings["Indicator"] = "On";
        squall.LimitToggles["Indicator"] = true;
        AddMoves(squall, ["Rough Divide", "Fated Circle", "Blasting Zone", "Lion Heart"]);
        var rinoa = data.Characters[1];
        rinoa.LimitToggles["Angel Wing"] = false;
        AddMoves(rinoa, ["Angelo Cannon", "Angelo Strike", "Angelo Rush", "Angelo Recover", "Angelo Reverse", "Angelo Search", "Invincible Moon", "Wishing Star"]);
        for (var i = 0; i < rinoa.LimitMoves.Count; i++)
        {
            rinoa.LimitMoves[i].LearningProgress = i < 3 ? 100 : 20 + i * 7;
            rinoa.LimitMoves[i].Learned = i < 3;
        }
        var zell = data.Characters[2];
        AddMoves(zell, ["Punch Rush", "Booya", "Heel Drop", "Mach Kick", "Dolphin Blow", "Meteor Strike", "Burning Rave", "Meteor Barret", "Different Beat", "My Final Heaven"]);
        string[] sequences = ["Circle → Cross", "Right → Left", "Up → Down", "Left → Left → Circle", "L1 → R1 → L1 → R1", "Down → Circle → Up → Circle"];
        for (var i = 0; i < zell.LimitMoves.Count; i++)
        {
            zell.LimitMoves[i].InputSequence = sequences[i % sequences.Length];
            zell.LimitMoves[i].Description = "Synthetic input sequence fixture; original sequence parity has not been validated.";
        }
        var selphie = data.Characters[3];
        selphie.SlotPreview.AddRange(["Cure × 3", "Wall × 1", "Rapture × 1", "The End × 1"]);
        selphie.LimitSettings["Preview index"] = "0";
        AddMoves(data.Characters[4], ["Laser Eye", "Ultra Waves", "Electrocute", "LV?Death", "Degenerator", "Aqua Breath", "Micro Missiles", "Acid", "Gatling Gun", "Fire Breath", "Bad Breath", "White Wind", "Homing Laser", "Mighty Guard", "Ray Bomb", "Shockwave Pulsar"]);
        var irvine = data.Characters[5];
        AddMoves(irvine, ["Normal Shot", "Shotgun Shot", "Dark Shot", "Fire Shot", "Canister Shot", "Quick Shot", "Armor Shot", "Hyper Shot"]);
        for (var i = 0; i < irvine.LimitMoves.Count; i++)
        {
            irvine.LimitMoves[i].Stock = 12 + i * 3;
            irvine.LimitMoves[i].InputSequence = "R1 / RB: fixture shoot input";
        }
    }

    private static void AddMoves(MenuCharacter character, string[] names)
    {
        for (var i = 0; i < names.Length; i++)
        {
            character.LimitMoves.Add(new MenuLimitMove { Id = i.ToString(), Name = names[i], Learned = i % 4 != 3, Description = "Synthetic learned-state fixture; no original unlock or combat effect is inferred." });
        }
    }
}

public sealed record MenuSetting(string Id, string Description, string[] Values);

public static class MenuSettings
{
    public static IReadOnlyList<MenuSetting> Definitions { get; } =
    [
        new("Show FPS", "Show presentation FPS and visual Changes/s. A static scene can present frames while Changes/s is zero.", ["Off", "On"]),
        new("Enemy spell names", "Show brief names of spells and abilities used by enemies. Off by default; shared by all saves.", ["Off", "On"]),
        new("Battle HP gauges", SystemTextCatalog.Defaults["setting.battle-hp-gauges.help"], ["Off", "On"]),
        new("ATB gauges", SystemTextCatalog.Defaults["setting.atb-gauges.help"], ["On", "HiddenInTurnBased", "Off"]),
        new("Highlight HP changes", SystemTextCatalog.Defaults["setting.battle-hp-changes.help"], ["Off", "On"]),
        new("Scan hints", SystemTextCatalog.Defaults["setting.scan-hints.help"], ["Off", "Targets", "Full"]),
        new("Turn order", SystemTextCatalog.Defaults["setting.turn-order.help"], ["Off", "Names", "Portraits"]),
        new("Turn order position", SystemTextCatalog.Defaults["setting.turn-order-position.help"], ["TopLeft", "TopRight", "BottomLeft", "BottomRight"]),
        new("Bestiary list", SystemTextCatalog.Defaults["setting.bestiary-list.help"], ["All", "Found"]),
        new("Achievement progress", "Choose which achievement notifications appear during play. Achievements are tracked in all modes.", Enum.GetNames<AchievementNotificationMode>()),
        new("Window mode", "Choose a resizable window or borderless full-screen display. Alt+Enter toggles the mode. Shared across saves and retained across launches.", ["Windowed", "Borderless"]),
        new("On focus loss", SystemTextCatalog.Defaults["setting.focus-loss.help"], ["Pause", "Keep running"]),
        new("Native field shadows", "Show original circular character shadows in FFVIII fields, including when used as the lighting fallback.", ["On", "Off"]),
        new("Field side bars", SystemTextCatalog.Defaults["setting.field-side-bars.help"], ["Black", "Blur"]),
        new("V-Sync", "Synchronize presentation with display refresh; frame limits may cap it further. Shared across saves for this user.", ["On", "Off"]),
        new("Graphics backend", "Requires restart. Auto tries Direct3D12 first on compatible Windows systems and falls back to Vulkan if graphics initialization fails. Other systems use Vulkan. Restart now to preserve and resume the current game, or choose Later.", Memoria.FF8.Platform.GraphicsBackendSelection.Available(Memoria.FF8.Platform.HostPlatforms.Current).Select(backend => backend.ToString()).ToArray()),
        new("Texture filtering", "Smooth eligible battle textures. Applies immediately and is shared by every save.", ["Off", "On"]),
        new("Anti-aliasing", "Smooth rendered edges with multisample anti-aliasing. Applies immediately and is shared by every save on this installation. Unsupported sample counts use the highest supported count up to the selected value.", ["Off", "MSAA 2x", "MSAA 4x", "MSAA 8x"]),
        new("Field FPS", "Field and movie presentation at 30, 60 or 120 FPS. At higher rates, field movement and animation interpolate between original simulation frames. Gameplay timing is unchanged. V-Sync may limit output further.", ["30", "60", "120"]),
        new("World FPS", "World travel presentation limit. Simulation remains at its original rate; 60 and 120 FPS interpolate movement and camera between updates. V-Sync may limit output further.", ["30", "60", "120"]),
        new("Battle FPS", "Battle presentation at 15, 60 or 120 FPS. Higher rates smooth compatible motion. Gameplay and effect timing stay the same. Defaults to 60. Shared across saves.", ["15", "60", "120"]),
        new("Menu FPS", "Title and menu presentation limit. Applies to this installation. V-Sync may limit output further.", UiPreferences.MenuFrameLimits.Select(fps => fps == 0 ? "Unlimited" : fps.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Sound", "Original stereo / mono output setting.", ["Stereo", "Mono"]),
        new("Controller", "Original normal / custom control mapping.", ["Normal", "Customize"]),
        new("Quick saves", "Number of rotating quick saves to retain. Shared by every save on this installation.", Enumerable.Range(1, 999).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Autosaves", "Save automatically at supported gameplay boundaries. This preference is shared across saves.", ["On", "Off"]),
        new("Autosaves to keep", "Number of autosaves to keep per category. The next autosave in that category applies the limit.", Enumerable.Range(1, UiPreferences.MaximumAutoSaveCount).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Autosave on location entry", "Save after arriving at a different location when gameplay allows saving.", ["On", "Off"]),
        new("Autosave interval", "Minutes of play between timed autosaves. Set to 0 to turn timed autosaves off.", Enumerable.Range(0, UiPreferences.MaximumAutoSaveIntervalMinutes + 1).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Cursor", "Battle only: Initial resets battle cursors. Memory remembers each character's accepted command, action, target and Draw Stock/Cast choice during the current battle.", ["Initial", "Memory"]),
        new("ATB", "Choose whether battle clocks continue during command selection.", ["Active", "Wait"]),
        new("Selphie card Slots", "Choose one of a finite set of native Slot results shown as cards. Some cards begin hidden. Saved with this game; change outside battles only. Required on Hardcore. Title sets the new-game default.", ["Off", "On"]),
        new("Invincibility once per battle", "Each party member can gain Invincible once per battle, from any source. Saved with this game. Title sets the new-game default.", ["Off", "On"]),
        new("Limit once per turn", "Check Limit Break availability once per ATB cycle. Cycling party members keeps the same result until the character takes an action. Saved with this game; Title sets the new-game default.", ["Off", "On"]),
        new("Difficulty", "Normal keeps reduced enemy magic damage and hidden random idle turns. Hard and Hardcore remove both aids; explicit do-not-attack actions remain. Hardcore enables and locks its required gameplay rules. You can change difficulty before Begin; afterwards Hardcore cannot be disabled. GF Transformations, ATB mode and rare card markers remain editable. Saved with this game; Title sets the new-game default.", ["Normal", "Hard", "Hardcore"]),
        new("Chocobo World", "Choose the source of Chocobo World rewards. Saved with this game; changing modes preserves acquisition history.", ["Native Import", "Angelo Search", "Memoria"]),
        new("Battle ATB mode", "Classic uses continuous ATB. Turn Based advances idle gauges when a turn is requested. Saved with the game; Title sets the new-game default.", ["Classic", "Turn Based"]),
        new("Weapon magazine required", "Remodel weapons only after their recipe has been unlocked by a Weapons Monthly magazine.", ["Off", "On"]),
        new("Weapon upgrade order", "Remodel weapons only after obtaining the preceding weapon in that character's upgrade sequence.", ["Off", "On"]),
        new("Card Mod once", "Refine each card ID once per game without consuming cards. The recipe still requires its normal card quantity. Conversion history is saved even while Off; switching modes or obtaining more copies does not reset it.", ["Off", "On"]),
        new("Battle roster size", "Sets your party capacity. Use Switch to choose eligible members. Authored squads keep their required size. Changes apply after the current encounter.", Enumerable.Range(3, NativeCharacterVitals.ExtendedRecordCount - 2).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Additional enemies", "Adds enemies where the encounter and area allow it.", Enumerable.Range(0, GameplayPreferences.MaximumAdditionalEnemies + 1).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Draw once per spell", MagicUiText.Get("DrawOnceDescription"), ["Off", "On"]),
        new("Shared magic stock", MagicUiText.Get("SharedDescription"), ["Off", "On"]),
        new("Infinite magic", MagicUiText.Get("InfiniteDescription"), ["Off", "On"]),
        new("GF Transformations", "Allow supported Guardian Forces to transform their user. Saved with the game; Title sets the new-game default. Changes are available between battles.", ["Off", "On"]),
        new("Gunblade trigger", "Automatic assists Squall/Seifer gunblade hits. Manual uses the Gunblade / Rotate right binding at contact (default G / RB).", ["Automatic", "Manual"]),
        new("Battle Assist", "Choose assistance for the next FFVIII battle.", ["Off", "ImmortalPhoenix", "Remastered"]),
        new("Battle policy", "Apply immediately: instant victory wins encounters automatically; full combat enables playable battles.", ["Instant victory", "Full combat"]),
        new("Triple Triad width", "Board columns, from 2 to 5. Hardcore requires at least 4.", ["2", "3", "4", "5"]),
        new("Triple Triad height", "Board rows, from 2 to 5. Hardcore requires at least 4.", ["2", "3", "4", "5"]),
        new("Triple Triad blocked cells", "Unplayable board cells, from zero to one third of the board rounded down. Hardcore requires at least two. Each match chooses their positions.", Enumerable.Range(0, 9).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Triple Triad hand size", "Cards dealt to each player. The round ends when the board is full or both players run out of cards.", Enumerable.Range(TripleTriadSettings.MinimumHandSize, TripleTriadSettings.MaximumHandSize - TripleTriadSettings.MinimumHandSize + 1).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Triple Triad Random redraws", "Times you may replace your whole hand under the Random rule. Hardcore allows at most 1.", ["0", "1", "2", "3"]),
        new("Triple Triad assistance", "Off: no hints. Direct: ordinary captures. Rules: Same and Plus. Combo: chained captures. Hand: best move across your hand. Hardcore allows Off or Direct.", ["Off", "Direct", "Rules", "Combo", "Hand"]),
        new("Triple Triad modified Same/Plus", "On: Same and Plus compare effective ranks after elemental bonuses and penalties. Off: Same and Plus compare original ranks. Saved with this game; Title sets the new-game default.", ["Off", "On"]),
        new("Rare card markers", "Show a rotating card above opponents who can currently offer a rare Triple Triad card. Off by default; shared by all saves.", ["Off", "On"]),
        new("Random encounters", "Enable or disable random encounters immediately in the running game.", ["On", "Off"]),
        new("World movement speed", "Player-controlled world-map movement, 50–300%. Automatic scene movement uses 100%. F1 applies the fast-forward multiplier. Shared across saves.", Enumerable.Range(5, 26).Select(value => (value * 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%").ToArray()),
        new("Field movement speed", "Player-controlled field movement, 50–300%. Automatic scene movement uses 100%. F1 applies the fast-forward multiplier. Shared across saves.", Enumerable.Range(5, 26).Select(value => (value * 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%").ToArray()),
        new("Battle speed", "Battle simulation speed, 50–300%. Battle sound effects stay synchronized with the battle. F1 multiplies this speed by the fast-forward multiplier. Shared across saves.", Enumerable.Range(5, 26).Select(value => (value * 10).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%").ToArray()),
        new("Fast-forward multiplier", "F1 toggles fast-forward at 2–10 times normal speed. Multiplies the configured movement and battle speeds. Shared across saves.", Enumerable.Range(2, 9).Select(value => value.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray()),
        new("Battle message", "Original battle message speed slider.", ["1", "2", "3", "4", "5"]),
        new("Field message", "Field dialogue text reveal speed. Confirm reveals the complete text before advancing.", ["1", "2", "3", "4", "5"]),
        new("Scan", "Original Scan display behavior.", ["Always", "Once"]),
        new("Experience gains", "Allow character experience and shared Guardian Force experience. Personal Guardian Force kill credit remains available.", ["On", "Off"]),
        new("Camera movement", "Original battle camera movement.", ["On", "Off"]),
        new("Battle control", "Original battle control prompts.", ["On", "Off"]),
        new("Vibration", "Enable or disable controller vibration globally.", ["On", "Off"]),
        new("Music volume", "Music output volume, 0–100%. Shared across saves for this user.", ["100%", "75%", "50%", "25%", "0%"]),
        new("Voice volume", "Dialogue voice output volume, 0–100%. Shared across saves for this user.", ["100%", "75%", "50%", "25%", "0%"]),
        new("Effect volume", "Sound effects output volume, 0–100%. Shared across saves for this user.", ["100%", "75%", "50%", "25%", "0%"]),
        new("UI presentation", "Choose Vector or open Custom to edit your interface. F7 switches styles during play.", ["Vector", "Custom"]),
        new("Text fonts", "System fonts or the selected native bitmap font profile. Workbench controls retain their readable system font.", ["System", "Native"]),
        new("Text layout", "Native fonts support original line and page breaks or automatic layout.", ["Adaptive", "Original-compatible"]),
        new("Native font profile", "Auto uses the active translation's explicit Target assignment, otherwise the installed font. Profiles can map characters to several atlases.", ["Auto"]),
        new("Text scale", "Menu text scale, multiplied by the menu font size. Shared across saves for this user.", ["100%", "125%", "150%"]),
        new("UI font", "Installed OS font for menus and interface text in the current presentation. Each presentation remembers its own choice.", SystemFontCatalog.Families.ToArray()),
        new("UI font size", "Interface font size in design pixels; Text scale applies on top.", ["18", "20", "24", "28", "32"]),
        new("Dialogue font", "Installed OS font for field dialogue; missing scripts use OS fallback.", SystemFontCatalog.Families.ToArray()),
        new("Dialogue font size", "Field dialogue font size in field pixels.", ["6", "7", "8", "9", "10", "12", "14", "16"])
    ];
}
