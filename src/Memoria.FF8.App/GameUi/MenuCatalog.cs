using Memoria.FF8.Runtime;

namespace Memoria.FF8.GameUi;

/// <summary>Menu information architecture. Native effects remain owned by the live provider.</summary>
public static partial class MenuCatalog
{
    private static IEnumerable<MenuEntry> MainCommands(MenuController controller)
    {
        foreach (MenuScreenDefinition screen in controller.Definitions.Where(screen => screen.MainCommand))
        {
            // The Bestiary is a built-in mod; while it is off the main menu keeps its original commands and order.
            if (screen.Id == "bestiary" && !controller.BestiaryEnabled)
            {
                continue;
            }
            yield return MainCommand(controller, screen);
            if (screen.Id == "save" && controller.CanRequestExit)
            {
                yield return new MenuEntry("exit", controller.SystemText("game.exit.title", "Exit game"), controller.SystemText("ui.register.entry.help.quit.game", "Exit the game."), Action: new MenuAction("quit-game"));
            }
        }
    }

    private static MenuEntry MainCommand(MenuController controller, MenuScreenDefinition screen)
    {
        NativeCommandSeal seal = screen.Id switch
        {
            "item" => NativeCommandSeal.Item,
            "ability" => NativeCommandSeal.GuardianForce,
            "save" => NativeCommandSeal.Save,
            _ => NativeCommandSeal.None
        };
        string label = screen.Id == "mods" ? controller.SystemText("ui.register.entry.label.mods", "Mods") : screen.Title;
        if (screen.Id == "save" && !controller.IsDemo)
        {
            var save = new MenuEntry(screen.Id, label, screen.Help, Action: new MenuAction("save"), Enabled: controller.Data.SaveAvailable)
            {
                DisabledReason = controller.SystemText("ui.register.entry.help.saving.is.not.currently.available", "Saving is not currently available.")
            };
            return ApplySeal(controller, save, seal);
        }
        return ApplySeal(controller, new MenuEntry(screen.Id, label, screen.Help, screen.Id), seal);
    }

    private static MenuEntry ApplySeal(MenuController controller, MenuEntry entry, NativeCommandSeal seal)
    {
        return controller.IsDemo || (controller.Data.CommandSeals & seal) == 0
            ? entry
            : entry with { Enabled = false, DisabledReason = controller.SystemText("projection.action.sealed", "This menu command is sealed.") };
    }

    public static void Register(MenuController controller)
    {
        void Add(string id, string title, string help, bool galleryEligible, Func<MenuController, IReadOnlyList<MenuEntry>> entries, Func<MenuController, IReadOnlyList<string>>? details = null, MenuLayout layout = MenuLayout.List, bool main = false, int columns = 1)
        {
            controller.Register(new MenuScreenDefinition { Id = id, Title = title, Help = help, Entries = entries, Details = details ?? (c => Boundary(c)), Layout = id.StartsWith("battle-", StringComparison.Ordinal) ? MenuLayout.BattleHud : layout, MainCommand = main, GalleryEligible = galleryEligible, Columns = columns });
        }

        Add("main", "Menu", "Select a command.", true, c => [.. MainCommands(c), .. c.MainChocoboJourneyEntries()], layout: MenuLayout.Main);
        Add("junction", "Junction", "Junction Guardian Forces, magic, commands and abilities.", true, JunctionMainEntries, Stats, MenuLayout.Junction, true);
        Add("junction-options", "Junction", "Choose GF or Magic.", true, JunctionOptions, Stats, MenuLayout.Junction);
        Add("junction-gf", "Junction · GF", "Choose a GF to junction or remove. Transferring another character's GF requires confirmation.", true, JunctionGuardianForces, c => [c.FormatSystemText("ui.register.details.character.template", "Character: {0}", (c.Character?.Name ?? c.SystemText("ui.register.details.unavailable", "Unavailable"))), c.SystemText("ui.register.details.junctioned.gf", "Junctioned GF:"), .. c.Data.GuardianForces.Where(g => c.Character?.GuardianForceIds.Contains(g.Id) == true).Select(g => g.Name).Take(10), .. Boundary(c)], MenuLayout.Junction);
        Add("junction-magic", "Junction · Magic", "Choose the stat, then the stocked spell.", true, c => Slots(c, ["HP", "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck"]), Stats, MenuLayout.Junction);
        Add("junction-element", "Junction · Elemental", "Junction stocked magic to unlocked elemental attack and defense slots.", true, c => Slots(c, ["Elem-Atk", "Elem-Def 1", "Elem-Def 2", "Elem-Def 3", "Elem-Def 4"]), Stats, MenuLayout.Junction);
        Add("junction-status", "Junction · Status", "Junction stocked magic to unlocked status attack and defense slots.", true, c => Slots(c, ["ST-Atk", "ST-Def 1", "ST-Def 2", "ST-Def 3", "ST-Def 4"]), Stats, MenuLayout.Junction);
        Add("junction-stock", "Junction · Select magic", "Choose stocked magic. A spell can be junctioned to one slot at a time.", true, c => JunctionStock(c), c => [c.FormatSystemText("ui.register.details.slot", "Slot: {0}", c.JunctionSlot), c.FormatSystemText("ui.register.details.current.template", "Current: {0}", (c.Character?.Junctions.GetValueOrDefault(c.JunctionSlot) ?? "--"))], MenuLayout.Junction);
        Add("junction-off", "Junction · Off", "Remove a junction category.", true, JunctionOffEntries, Stats, MenuLayout.Junction);
        Add("junction-off-confirm", "Junction · Off", "Remove the selected junctions?", false, c => c.ClassicJunctionOffConfirmation(), Stats, MenuLayout.Junction);
        Add("junction-hp-confirm", "Junction", "Changes current HP. OK?", false, c => c.ClassicJunctionHitPointsEntries(), Stats, MenuLayout.Junction);
        Add("junction-auto", "Junction · Auto", "Choose an optimization priority.", true, c => c.AutoJunctionEntries(), Stats, MenuLayout.Junction);
        Add("junction-command", "Junction · Command", "Choose a configurable command slot.", true, c => c.CommandSlotEntries(), c => [c.MagicText("AttackSlotHelp"), .. CharacterDetails(c)], MenuLayout.Junction);
        Add("junction-command-choice", "Junction · Select Command", "Choose a learned command from the junctioned GFs.", true, c => CommandChoices(c), c => [c.FormatSystemText("ui.register.details.selected.command.slot", "Selected command slot: {0}", c.CommandSlot + 1), .. CharacterDetails(c)], MenuLayout.Junction);
        Add("junction-ability", "Junction · Ability", "Choose a passive ability slot.", true, PassiveSlots, c => [c.SystemText("ui.register.details.assigned.abilities", "Assigned abilities:"), .. (c.Character?.Abilities ?? []).Take(4)], MenuLayout.Junction);
        Add("junction-ability-choice", "Junction · Select Ability", "Choose a learned passive ability from the junctioned GFs.", true, c => PassiveChoices(c), c => [c.FormatSystemText("ui.register.details.selected.ability.slot", "Selected ability slot: {0}", c.AbilitySlot + 1)], MenuLayout.Junction);

        Add("item", "Item", "Use and arrange inventory.", true, c => [Link(c, "item-use", c.SystemText("ui.register.entry.help.use", "Use"), c.SystemText("ui.register.entry.help.choose.an.item.and.character.target", "Choose an item and character target.")), Link(c, "item-rearrange", c.SystemText("ui.register.entry.help.rearrange", "Rearrange"), c.SystemText("ui.register.entry.help.exchange.two.inventory.positions", "Exchange two inventory positions.")), Action(c, "sort", c.SystemText("ui.register.entry.help.sort", "Sort"), c.SystemText("ui.register.entry.help.sort.inventory.in.the.original.item.order", "Sort inventory in the original item order."), "item-sort"), .. BattleItemOrderLink(c)], InventoryDetails, main: true);
        Add("item-battle-order", "Item · Battle order", "Choose a battle item to move.", false, c => BattleItemOrderEntries(c, false));
        Add("item-battle-position", "Item · Battle order", "Choose the destination of the battle item.", false, c => BattleItemOrderEntries(c, true));
        Add("item-use", "Item · Use", "Select an item.", true, ItemUseEntries, InventoryDetails);
        Add("item-target", "Item · Target", "Select the target character.", true, c => Targets(c, "item-use"), c => [c.FormatSystemText("ui.register.details.item", "Item: {0}", c.Item?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.FormatSystemText("ui.register.details.quantity", "Quantity: {0}", c.Item?.Quantity.ToString() ?? "?"), c.Item?.Description ?? c.SystemText("ui.register.details.no.item.projection", "No item projection."), .. CharacterDetails(c)]);
        Add("item-forget", "Item · Forget Ability", "Choose the selected GF's ability to forget.", true, c => c.GuardianForce?.LearningChoices.Where(choice => !int.TryParse(choice.Id, out int ability) || ability < 256).Select(choice => Action(c, choice.Id, choice.Name, c.SystemText("ui.register.entry.help.use.one.amnesia.greens.to.forget.this.ability", "Use one Amnesia Greens to forget this ability."), "item-use", target: $"item-target-{c.GuardianForce.NativeId + 16}", value: choice.Id)).ToArray() ?? [], c => [c.FormatSystemText("ui.register.details.item", "Item: {0}", c.Item?.Name), c.FormatSystemText("ui.register.details.gf", "GF: {0}", c.GuardianForce?.Name)]);
        Add("item-rearrange", "Item · Rearrange", "Choose the item to move.", true, c => c.Data.Items.Select(i => new MenuEntry(i.Id, $"{i.Name}   {i.Quantity}", c.SystemText("ui.register.entry.help.choose.its.destination.position.next", "Choose its destination position next."), "item-position", new MenuAction("select-item", i.Id))).ToArray(), InventoryDetails);
        Add("item-position", "Item · Destination", "Choose the inventory position to exchange.", true, c => c.Data.Items.Select(i => Action(c, i.Id, i.Name, c.SystemText("ui.register.entry.help.exchange.the.fixture.item.positions", "Exchange the fixture item positions."), "item-move", target: i.Id)).ToArray(), c => [c.FormatSystemText("ui.register.details.moving", "Moving: {0}", c.Item?.Name), .. Boundary(c)]);

        Add("magic", "Magic", "Use, rearrange and exchange stocked magic.", true, c => [ApplySeal(c, Link(c, "magic-use", c.SystemText("ui.register.entry.help.use", "Use"), c.SystemText("ui.register.entry.help.choose.field.magic.and.a.target", "Choose field magic and a target.")), NativeCommandSeal.Magic), Link(c, "magic-stock", c.SystemText("ui.register.entry.help.stock", "Stock"), c.SystemText("ui.register.entry.help.browse.the.selected.character.s.magic.stock", "Browse the selected character's magic stock.")), new MenuEntry("magic-exchange", c.SystemText("ui.register.entry.label.exchange", "Exchange"), c.SystemText("ui.register.entry.help.transfer.stock.to.another.character", "Transfer stock to another character."), "magic-exchange", Enabled: !c.Data.SharedMagicStock), MagicSortEntry(c)], MagicDetails, MenuLayout.Character, true);
        Add("magic-native-sort", "Magic Rearrangement", "Choose the order of the selected character's spells.", true, c => c.Data.MagicSortChoices, MagicDetails, MenuLayout.Character);
        Add("magic-use", "Magic · Use", "Select a field spell.", true, c => MagicEntries(c, "magic-target"), MagicDetails, MenuLayout.Character);
        Add("magic-stock", "Magic · Stock", "Stock list and descriptions.", true, c => MagicEntries(c, "magic-detail"), MagicDetails, MenuLayout.Character);
        Add("magic-detail", "Magic · Details", "Inspect selected magic stock.", true, c => [], c => [c.FormatSystemText("ui.register.details.spell", "Spell: {0}", c.Magic?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.FormatSystemText("ui.register.details.stock", "Stock: {0}", c.Magic?.Quantity.ToString() ?? "?"), c.Magic?.Description ?? c.SystemText("ui.register.details.no.stock.owner.projection", "No stock owner projection."), .. Boundary(c)], MenuLayout.Character);
        Add("magic-target", "Magic · Target", "Choose a character to receive the spell.", true, c => Targets(c, "magic-use"), c => [c.FormatSystemText("ui.register.details.spell", "Spell: {0}", c.Magic?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), .. CharacterDetails(c)], MenuLayout.Character);
        Add("magic-exchange", "Magic · Exchange", "Choose the stock to transfer.", true, c => MagicEntries(c, "magic-exchange-target"), MagicDetails, MenuLayout.Character);
        Add("magic-exchange-target", "Magic · Transfer Target", "Choose the recipient, then transfer quantity.", true, c => c.Data.Characters.Select(ch => new MenuEntry(ch.Id, c.FormatSystemText("ui.register.entry.label.hp", "{0}   HP {1}", ch.Name, MenuController.Hp(ch)), ch.Id == c.Character?.Id ? c.SystemText("ui.register.entry.help.choose.another.character", "Choose another character.") : c.SystemText("ui.register.entry.help.choose.the.recipient.s.transfer.quantity.next", "Choose the recipient's transfer quantity next."), "magic-exchange-quantity", new MenuAction("select-exchange", ch.Id), ch.Id != c.Character?.Id)).ToArray(), MagicDetails, MenuLayout.Character);
        Add("magic-exchange-quantity", "Magic · Transfer Quantity", "Choose quantity; stock is conserved and capped at 100.", true, c => new[] { "1", "10", "100", "All" }.Select(amount => Action(c, amount, amount == "All" ? c.SystemText("ui.register.entry.help.all.available", "All available") : c.FormatSystemText("ui.register.entry.help.transfer.template", "Transfer {0}", amount), c.SystemText("ui.register.entry.help.transfer.up.to.the.available.source.stock.and", "Transfer up to the available source stock and recipient capacity."), "magic-transfer", value: amount)).ToArray(), c => [c.FormatSystemText("ui.register.details.spell", "Spell: {0}", c.Magic?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.FormatSystemText("ui.register.details.source.stock", "Source stock: {0}", c.Magic?.Quantity.ToString() ?? "?"), c.SystemText("ui.register.details.quantity.choices.1.10.100.all", "Quantity choices: 1 / 10 / 100 / All"), c.SystemText("ui.register.details.a.character.can.hold.32.different.spells.up", "A character can hold 32 different spells, up to 100 of each."), .. Boundary(c)], MenuLayout.Character);

        Add("status", "Status", "Character status pages and Limit Breaks.", true, c => [Link(c, "status-stats", c.SystemText("ui.register.entry.help.stats", "Stats"), c.SystemText("ui.register.entry.help.view.stats.and.equipped.junctions", "View stats and equipped junctions.")), Link(c, "status-info", c.SystemText("ui.register.entry.help.information", "Information"), c.SystemText("ui.register.entry.help.weapon.experience.and.conditions", "Weapon, experience and conditions.")), Link(c, "status-limit", c.SystemText("ui.register.entry.help.limit.break", "Limit Break"), c.SystemText("status.limit.overview.help", "View Limit Break information."))], Stats, MenuLayout.Character, true);
        Add("status-stats", "Status · Stats", "Browse current projected character stats.", true, c => [], Stats, MenuLayout.Character);
        Add("status-info", "Status · Information", "Character experience and equipment.", true, c => [], CharacterDetails, MenuLayout.Character);
        Add("status-limit", "Status · Limit Break", "Browse character Limit Break information.", true, LimitOverviewEntries, LimitOverview, MenuLayout.Character);
        Add("status-renzokuken", "Limit · Renzokuken", "Auto / Indicator setup and finishing moves.", true, RenzokukenEntries, c => LimitDetails(c, BattleLimitFamily.Renzokuken), MenuLayout.Character);
        Add("status-angelo", "Limit · Angelo", "Choose an ability for Angelo to learn.", true, AngeloEntries, c => LimitDetails(c, BattleLimitFamily.Combine), MenuLayout.Character);
        Add("status-angelo-warning", "Limit · Angelo", "This ability is already learned. Stop the current training?", false, c => [Action(c, "yes", c.SystemText("ui.register.entry.help.yes", "Yes"), c.SystemText("ui.register.entry.help.stop.the.current.training.by.selecting.the.learned", "Stop the current training by selecting the learned ability."), "angelo-learn", c.PendingAngeloMove, c.Character?.Id ?? ""), Action(c, "no", c.SystemText("ui.register.entry.help.no", "No"), c.SystemText("ui.register.entry.help.keep.the.current.training", "Keep the current training."), "angelo-cancel")], c => [c.SystemText("ui.register.details.this.ability.is.already.learned.stop.the.current", "This ability is already learned. Stop the current training?")]);
        Add("status-angel-wing", "Limit · Angel Wing", "Inspect Angel Wing's separate state.", true, c => c.IsDemo ? [Action(c, "wing", c.SystemText("ui.register.entry.help.angel.wing.preview", "Angel Wing preview"), c.SystemText("ui.register.entry.help.toggle.the.explicit.fixture.mode.no.battle.state", "Toggle the explicit fixture mode; no battle state changes."), "limit-setting", "Angel Wing", LimitCharacter(c, BattleLimitFamily.Combine)?.Id ?? "", LimitCharacter(c, BattleLimitFamily.Combine)?.LimitSettings.GetValueOrDefault("Angel Wing") == "On" ? "Off" : "On")] : [], c => !c.IsDemo ? AngelWingDetails(c) : [c.FormatSystemText("ui.register.details.fixture.mode", "Fixture mode: {0}", c.LimitToggleText(LimitCharacter(c, BattleLimitFamily.Combine), "Angel Wing")), c.SystemText("ui.register.details.native.story.availability.and.battle.behavior.unsupported", "Native story availability and battle behavior unsupported."), .. Boundary(c)], MenuLayout.Character);
        Add("status-duel", "Limit · Duel", "Inspect learned Duel moves.", true, c => LimitEntries(c, BattleLimitFamily.Duel), c => LimitDetails(c, BattleLimitFamily.Duel), MenuLayout.Character);
        Add("status-slot", "Limit · Slot", "Inspect Slot magic.", true, c => !c.IsDemo ? LimitEntries(c, BattleLimitFamily.Slot) : [Action(c, "select", c.SystemText("ui.register.entry.help.select", "Select"), c.SystemText("ui.register.entry.help.select.only.the.fixture.preview.no.spell.is", "Select only the fixture preview; no spell is cast."), "slot-select"), Action(c, "do-over", c.SystemText("ui.register.entry.help.do.over", "Do Over"), c.SystemText("ui.register.entry.help.advance.the.deterministic.fixture.preview", "Advance the deterministic fixture preview."), "slot-do-over", target: LimitCharacter(c, BattleLimitFamily.Slot)?.Id ?? "")], c => c.IsDemo ? SlotDetails(c) : LimitDetails(c, BattleLimitFamily.Slot), MenuLayout.Character);
        Add("status-blue-magic", "Limit · Blue Magic", "Inspect the explicit learned-skill list.", true, c => LimitEntries(c, BattleLimitFamily.BlueMagic), c => LimitDetails(c, BattleLimitFamily.BlueMagic), MenuLayout.Character);
        Add("status-shot", "Limit · Shot", "Inspect ammo stocks and shot controls.", true, c => LimitEntries(c, BattleLimitFamily.Shot), c => LimitDetails(c, BattleLimitFamily.Shot), MenuLayout.Character);
        foreach (BattleLimitFamily family in MenuLimitFamilies.All.Where(family => MenuLimitFamilies.IsInnate(family)))
        {
            string key = MenuLimitFamilies.Key(family);
            Add(MenuLimitFamilies.Screen(family), "Limit · " + key, "", true, c => LimitEntries(c, family), c => LimitDetails(c, family), MenuLayout.Character);
        }

        Add("gf", "GF", "Choose a Guardian Force.", true, c => c.Data.GuardianForces.Select(g => new MenuEntry(g.Id, g.Name, c.FormatSystemText("ui.register.entry.help.choose.an.ability.for.to.learn", "Choose an ability for {0} to learn.", g.Name), "gf-learn", new MenuAction("select-gf", g.Id))).ToArray(), SelectedGfDetails, MenuLayout.GuardianForceGrid, true, 8);
        Add("gf-learn", "GF · Learn", "Choose an ability to learn or toggle a learned GF passive. AP progress is retained.", true, c => (c.GuardianForce?.LearningChoices ?? []).Select(a => new MenuEntry(a.Id, a.Name, a.IsPassive && a.Learned ? c.FormatSystemText("ui.register.entry.help.passive.preference.template", "{0} Passive preference: {1}{2}", a.Description, (a.PassiveEnabled ? c.SystemText("ui.register.entry.help.on", "On") : c.SystemText("ui.register.entry.help.off", "Off")), (a.PassiveAvailable ? c.SystemText("ui.register.entry.help.gf.available", ". GF available.") : c.SystemText("ui.register.entry.help.unavailable.while.gf.is.ko", ". Unavailable while GF is KO."))) : a.Description, Action: new MenuAction(a.IsPassive && a.Learned ? "gf-passive-toggle" : "gf-learn", a.Id, Value: c.IsDemo ? a.Name : ""), Enabled: !a.Learned || a.IsPassive && !c.IsBattleLearningReview)).ToArray(), GfDetails);
        Add("gf-abilities", "GF · Abilities", "Learned and available abilities.", true, c => (c.GuardianForce?.LearningChoices ?? []).Where(a => !c.IsClassicJunctionGuardianInspection || a.Learned).Select(a => new MenuEntry(a.Id, a.Name, a.Description, Action: !c.IsClassicJunctionGuardianInspection && a.IsPassive && a.Learned ? new MenuAction("gf-passive-toggle", a.Id) : null)).ToArray(), GfDetails);

        Add("ability", "Ability", "Manage party abilities, call shops, remodel weapons and refine items, magic and cards.", true, c => [.. c.GuardianForcePassiveEntries(), .. c.Data.ShopAbilities, .. c.RefinementAbilities(), .. (c.IsDemo ? new[] { Link(c, "ability-card-mod", c.SystemText("ui.register.entry.help.card.mod", "Card Mod"), c.SystemText("ui.register.entry.help.select.a.card.and.inspect.its.refinement.result", "Select a card and inspect its refinement result.")) } : [])], c => [c.SystemText("ui.register.details.choose.an.ability", "Choose an ability.")], main: true);
        Add("ability-call-shop", "Call Shop", "Choose a shop to call.", false, c => c.Data.CallableShops);
        Add("ability-recipes", "Ability · Recipes", "Select an item to refine.", true, c => c.RefinementRecipes(), RecipeDetails);
        Add("ability-refine-target", "Ability · Refine Recipient", "Choose who receives the refined magic.", true, c => c.RefinementRecipients(), RecipeDetails);
        Add("ability-refine", "Ability · Refine Quantity", "Choose recipe batches for the selected character stock.", true, c => c.IsDemo ? new[] { "1", "5", "10", "All" }.Select(amount => Action(c, amount, amount == "All" ? c.SystemText("ui.register.entry.help.all.possible", "All possible") : c.FormatSystemText("ui.register.entry.help.refine.template", "Refine \u00D7{0}", amount), c.SystemText("ui.register.entry.help.the.fixture.clamps.batches.to.ingredient.stock.and", "The fixture clamps batches to ingredient stock and output capacity."), "refine", value: amount)).ToArray() : NativeRefinementMenuProjection.Quantities(c), RecipeDetails, MenuLayout.Character);
        Add("ability-card-mod", "Ability · Card Mod", "Select a card to inspect its refinement result.", true, c => c.Data.Cards.Select(card => new MenuEntry(card.Id, $"{card.Name} ×{card.Quantity}", c.SystemText("ui.register.entry.help.inspect.the.card.s.explicitly.supplied.recipe", "Inspect the card's explicitly supplied recipe."), "ability-card-result", new MenuAction("select-card", card.Id))).ToArray(), c => CardDetails(c, c.Card));
        Add("ability-card-result", "Ability · Card Mod Result", "Confirm the card conversion.", true, c => [Action(c, "refine", c.SystemText("ui.register.entry.help.refine.alternate", "Refine"), c.SystemText("ui.register.entry.help.convert.one.recipe.batch.into.items", "Convert one recipe batch into items."), "card-mod", c.Card?.Id ?? "")], c => [c.FormatSystemText("ui.register.details.card", "Card: {0} \u00D7{1}", c.Card?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable"), c.Card?.Quantity.ToString() ?? "?"), c.FormatSystemText("ui.register.details.required", "Required: {0}", c.Card?.RefinementRequiredCards?.ToString() ?? "1"), c.FormatSystemText("ui.register.details.result", "Result: {0} \u00D7 {1}", c.Card?.RefinementQuantity.ToString() ?? "?", c.Card?.RefinementItemName ?? c.Data.Items.FirstOrDefault(i => i.Id == c.Card?.RefinementItemId)?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.IsDemo ? c.SystemText("ui.register.details.synthetic.demonstration.recipe", "Synthetic demonstration recipe.") : c.SystemText("ui.register.details.original.card.mod.recipe", "Original Card Mod recipe.")]);

        Add("switch", "Switch", "Change party members or exchange junction packages.", true, c => [new MenuEntry("switch-party", c.SystemText("ui.register.entry.label.party", "Party"), c.IsDemo || c.Data.SupportedActions.Contains("party-switch") ? c.SystemText("ui.register.entry.help.choose.source.and.target.party.members", "Choose source and target party members.") : c.SystemText("ui.register.entry.help.party.changes.are.unavailable.in.this.menu", "Party changes are unavailable in this menu."), "switch-party", Enabled: c.IsDemo || c.Data.SupportedActions.Contains("party-switch")), Link(c, "switch-junction", c.SystemText("ui.register.entry.help.junction.exchange", "Junction Exchange"), c.SystemText("ui.register.entry.help.exchange.gf.magic.commands.and.abilities", "Exchange GF, magic, commands and abilities."))], CharacterDetails, main: true);
        Add("switch-party", "Switch · Party", "Select the source character.", true, SwitchSources, CharacterDetails);
        Add("switch-party-target", "Switch · Target", "Choose the other party / reserve member.", true, c => Targets(c, "party-switch"), CharacterDetails);
        Add("switch-junction", "Switch · Junction Exchange", "Choose the source junction package.", true, c => c.Data.Characters.Select(ch => new MenuEntry(ch.Id, ch.Name, c.SystemText("ui.register.entry.help.choose.the.destination.character.next", "Choose the destination character next."), "switch-junction-target", new MenuAction("select-exchange", ch.Id))).ToArray(), CharacterDetails);
        Add("switch-junction-target", "Switch · Junction Target", "Choose the destination for the exchange.", true, c => Targets(c, "junction-exchange"), CharacterDetails);

        Add("bestiary", "Bestiary", "Enemies you have met and what you have learned about them.", true, c => c.BestiaryRegionEntries(), c => c.BestiaryRegionDetails(), main: true);
        Add("bestiary-list", "Bestiary · Enemies", "Choose an enemy to see what you have learned about it.", true, c => c.BestiaryEntries(), c => c.BestiaryDetails());
        Add("card", "Card", "Browse Triple Triad collection.", true, c => c.Data.Cards.Select(card => new MenuEntry(card.Id, c.FormatSystemText("ui.register.entry.label.x", "{0} x{1}", card.Name, card.Quantity), c.SystemText("ui.register.entry.help.inspect.card.values.and.ownership", "Inspect card values and ownership."), "card-detail", new MenuAction("select-card", card.Id))).ToArray(), SelectedCardDetails, MenuLayout.CardGrid, true, 1);
        Add("card-detail", "Card · Details", "Card rank, element and collection metadata.", true, c => [], c => CardDetails(c, c.Card));

        Add("config", "Config", "Choose a settings category.", true, c => c.ConfigEntries(), main: true);
        foreach ((string id, SettingsPage page) in SettingsPlacement.Pages)
        {
            Add(id, "Config / " + page.Label, page.Help, id != MenuController.TitleMusicScreen, c => c.ConfigEntries());
        }
        _ = SettingsPlacement.All;
        Add("new-game-options", "New Game", "Choose difficulty, ATB mode and gameplay assistance. More settings are available in Config.", true, c => c.ConfigEntries());
        controller.RegisterControlsScreens();

        Add("tutorial", "Tutorial", "Reference topics and SeeD test entry.", true, c =>
        [
            Link(c, "tutorial-junction", c.SystemText("ui.register.entry.help.junction", "Junction"), c.SystemText("ui.register.entry.help.gf.magic.and.ability.junction.concepts", "GF, magic and ability junction concepts.")),
            Link(c, "tutorial-battle", c.SystemText("ui.register.entry.help.battle", "Battle"), c.SystemText("ui.register.entry.help.battle.command.concepts", "Battle command concepts.")),
            Link(c, "tutorial-gf", c.SystemText("ui.register.entry.help.gf", "GF"), c.SystemText("ui.register.entry.help.gf.learning.and.junction.concepts", "GF learning and junction concepts.")),
            Link(c, "tutorial-card", c.SystemText("ui.register.entry.help.card", "Card"), c.SystemText("ui.register.entry.help.triple.triad.concepts", "Triple Triad concepts.")),
            Link(c, "tutorial-menu", c.SystemText("ui.register.entry.help.menu", "Menu"), c.SystemText("ui.register.entry.help.menu.control.reference", "Menu control reference.")),
            new("tutorial-seed", c.SystemText("ui.register.entry.help.seed.test", "SeeD test"), c.SystemText("ui.register.entry.help.original.test.bank.is.unsupported.isolated.demo.questions", "Original test bank is unsupported; isolated demo questions available."), "tutorial-seed", Enabled: c.Data.SeeDTestUnavailableReason is null)
            {
                DisabledReason = c.Data.SeeDTestUnavailableReason
            }
        ], c => [c.SystemText("ui.register.details.concept.reference.pages.are.rewritten.summaries", "Concept reference pages are rewritten summaries."), c.SystemText("ui.register.details.these.pages.do.not.reproduce.original.tutorial.scripts", "These pages do not reproduce original tutorial scripts.")], main: true);
        Add("tutorial-junction", "Tutorial · Junction", "Junction concept reference.", true, c => [], c => [c.SystemText("ui.register.details.junction.a.gf.to.unlock.supported.junction.slots", "Junction a GF to unlock supported junction slots."), c.SystemText("ui.register.details.stocked.magic.can.be.assigned.to.enabled.stats", "Stocked magic can be assigned to enabled stats."), c.SystemText("ui.register.details.the.spell.and.stock.affect.the.original.stat", "The spell and stock affect the original stat bonus."), c.SystemText("ui.register.details.commands.and.passive.abilities.use.separate.slots", "Commands and passive abilities use separate slots."), c.SystemText("ui.register.details.this.ui.does.not.guess.native.stat.formulas", "This UI does not guess native stat formulas.")]);
        Add("tutorial-battle", "Tutorial · Battle", "Battle concept reference.", true, c => [], c => [c.SystemText("ui.register.details.attack.uses.the.equipped.weapon", "Attack uses the equipped weapon."), c.SystemText("ui.register.details.magic.casts.stocked.spells", "Magic casts stocked spells."), c.SystemText("ui.register.details.draw.obtains.available.spells.from.a.target", "Draw obtains available spells from a target."), c.SystemText("ui.register.details.gf.summons.the.junctioned.guardian.force", "GF summons the junctioned Guardian Force."), c.SystemText("ui.register.details.item.uses.an.available.battle.item", "Item uses an available battle item."), c.SystemText("ui.register.details.limit.break.availability.depends.on.battle.state", "Limit Break availability depends on battle state.")]);
        Add("tutorial-gf", "Tutorial · GF", "Guardian Force concept reference.", true, c => [], c => [c.SystemText("ui.register.details.guardian.forces.earn.exp.and.ap", "Guardian Forces earn EXP and AP."), c.SystemText("ui.register.details.choose.an.ability.learning.target.in.learn", "Choose an ability learning target in Learn."), c.SystemText("ui.register.details.learned.abilities.enable.commands.and.junctions", "Learned abilities enable commands and junctions."), c.SystemText("ui.register.details.learn.shows.available.abilities.and.their.saved.ap", "Learn shows available abilities and their saved AP progress.")]);
        Add("tutorial-card", "Tutorial · Card", "Triple Triad concept reference.", true, c => [], c => [c.SystemText("ui.register.details.cards.carry.values.on.four.sides.a.means", "Cards carry values on four sides; A means 10."), c.SystemText("ui.register.details.place.a.card.next.to.a.lower.opposing", "Place a card next to a lower opposing side to capture it."), c.SystemText("ui.register.details.same.and.plus.can.trigger.chain.captures", "Same and Plus can trigger chain captures."), c.SystemText("ui.register.details.elemental.changes.normal.side.comparisons.by.1.or", "Elemental changes normal side comparisons by +1 or -1."), c.SystemText("ui.register.details.random.chooses.your.hand.sudden.death.replays.a", "Random chooses your hand. Sudden Death replays a draw with the captured cards."), c.SystemText("ui.register.details.one.diff.direct.and.all.determine.the.cards", "One, Diff, Direct and All determine the cards exchanged.")]);
        Add("tutorial-menu", "Tutorial · Menu", "Menu reference.", true, c => [], c => [c.SystemText("ui.register.details.the.menu.contains.character.status.junctions.items.and", "The menu contains character status, junctions, items and magic."), c.SystemText("ui.register.details.character.pages.show.the.selected.party.member", "Character pages show the selected party member."), c.SystemText("ui.register.details.status.includes.limit.break.information", "Status includes Limit Break information.")]);
        Add("tutorial-seed", "Tutorial · SeeD Test", "Start the isolated test fixture.", true, c => [new MenuEntry("test", c.SystemText("ui.register.entry.label.start.fixture.test", "Start fixture test"), c.SystemText("ui.register.entry.help.ten.synthetic.questions.no.native.rank.mutation", "Ten synthetic questions; no native rank mutation."), "seed-test", new MenuAction("test-reset"))], c => [c.FormatSystemText("ui.register.details.projected.seed.rank", "Projected SeeD rank: {0}", MenuController.Number(c.Data.SeeDRank)), c.SystemText("ui.register.details.original.numbered.tests.and.eligibility.are.unsupported", "Original numbered tests and eligibility are unsupported."), c.SystemText("ui.register.details.the.debug.fixture.tests.navigation.and.answer.recording", "The debug fixture tests navigation and answer recording.")]);
        Add("seed-test", "SeeD Test · Fixture", "Synthetic navigation exercise; not the original question bank.", true, c => [Action(c, "yes", c.SystemText("ui.register.entry.help.yes", "Yes"), c.SystemText("ui.register.entry.help.record.a.fixture.yes.answer", "Record a fixture Yes answer."), "test-answer", value: "Yes"), Action(c, "no", c.SystemText("ui.register.entry.help.no", "No"), c.SystemText("ui.register.entry.help.record.a.fixture.no.answer", "Record a fixture No answer."), "test-answer", value: "No"), Action(c, "restart", c.SystemText("ui.register.entry.help.restart", "Restart"), c.SystemText("ui.register.entry.help.reset.this.synthetic.test", "Reset this synthetic test."), "test-reset")], c => [c.TestQuestion >= 10 ? c.SystemText("ui.register.details.fixture.completed", "Fixture completed") : c.FormatSystemText("ui.register.details.question.10", "Question {0} / 10", c.TestQuestion + 1), c.TestQuestion >= 10 ? c.FormatSystemText("ui.register.details.score.10", "Score: {0}/10", c.TestCorrect) : c.TestQuestion % 2 == 0 ? c.SystemText("ui.register.details.fixture.question.does.confirm.select.an.entry", "Fixture question: does Confirm select an entry?") : c.SystemText("ui.register.details.fixture.question.does.cancel.increase.your.gil", "Fixture question: does Cancel increase your gil?"), c.SystemText("ui.register.details.this.is.not.an.original.ff8.seed.test", "This is not an original FF8 SeeD test."), c.SystemText("ui.register.details.no.game.rank.or.salary.changes", "No game rank or salary changes.")]);

        Add("save", "Save", "Select a slot, then confirm.", true, c => c.IsDemo ? c.Data.SaveSlots.Select(s => new MenuEntry(s.Id, $"{s.Name}   {s.Summary}", c.SystemText("ui.register.entry.help.review.this.slot.before.saving", "Review this slot before saving."), "save-confirm", new MenuAction("select-save-slot", s.Id))).ToArray() : [], c => [c.FormatSystemText("ui.register.details.slot", "Slot: {0}", c.SaveSlot?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.SaveSlot?.Summary ?? c.SystemText("ui.register.details.select.a.slot", "Select a slot.")], main: true);
        Add("save-confirm", "Save · Confirm", "Save to the selected slot?", true, c => [Action(c, "yes", c.SystemText("ui.register.entry.help.yes", "Yes"), c.SystemText("ui.register.entry.help.confirm.the.selected.save.slot", "Confirm the selected save slot."), "save", c.SaveSlot?.Id ?? ""), Action(c, "no", c.SystemText("ui.register.entry.help.no", "No"), c.SystemText("ui.register.entry.help.return.to.slot.selection", "Return to slot selection."), "menu-back")], c => [c.FormatSystemText("ui.register.details.slot", "Slot: {0}", c.SaveSlot?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.SaveSlot?.Summary ?? c.SystemText("ui.register.details.unavailable", "Unavailable"), c.SystemText("ui.register.details.confirm.yes.to.save.or.no.to.return", "Confirm Yes to save, or No to return.")]);
        Add("load", "Load", "Select a slot, then confirm.", true, c => c.Data.SaveSlots.Select(s => new MenuEntry(s.Id, $"{s.Name}   {s.Summary}", c.SystemText("ui.register.entry.help.review.the.selected.slot", "Review the selected slot."), "load-confirm", new MenuAction("select-save-slot", s.Id))).ToArray(), c => [c.FormatSystemText("ui.register.details.slot", "Slot: {0}", c.SaveSlot?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.SaveSlot?.Summary ?? c.SystemText("ui.register.details.slot.metadata.unavailable", "Slot metadata unavailable.")]);
        Add("load-confirm", "Load · Confirm", "Load the selected slot?", true, c => [Action(c, "yes", c.SystemText("ui.register.entry.help.yes", "Yes"), c.SystemText("ui.register.entry.help.confirm.the.selected.load.slot", "Confirm the selected load slot."), "load", c.SaveSlot?.Id ?? ""), Action(c, "no", c.SystemText("ui.register.entry.help.no", "No"), c.SystemText("ui.register.entry.help.return.to.slot.selection", "Return to slot selection."), "menu-back")], c => [c.FormatSystemText("ui.register.details.slot", "Slot: {0}", c.SaveSlot?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.SaveSlot?.Summary ?? c.SystemText("ui.register.details.unavailable", "Unavailable"), c.IsDemo ? c.SystemText("ui.register.details.fixture.confirmation.only.no.game.save.is.loaded", "Fixture confirmation only; no game save is loaded.") : c.SystemText("ui.register.details.loading.requires.the.authentic.host.save.owner", "Loading requires the authentic host save owner.")]);
        Add("shop", "Shop", "Reusable buy / sell menu; shop inventory must be supplied by its owner.", true, c => c.IsDemo ? [Link(c, "shop-buy", c.SystemText("ui.register.entry.help.buy", "Buy"), c.SystemText("ui.register.entry.help.inspect.items.and.prices", "Inspect items and prices.")), Link(c, "shop-sell", c.SystemText("ui.register.entry.help.sell", "Sell"), c.SystemText("ui.register.entry.help.sell.an.inventory.item", "Sell an inventory item.")), Link(c, "shop-junk", c.SystemText("ui.register.entry.help.junk.shop", "Junk shop"), c.SystemText("ui.register.entry.help.weapon.remodeling.boundary", "Weapon remodeling boundary."))] : [Link(c, "shop-buy", c.SystemText("ui.register.entry.help.buy", "Buy"), c.SystemText("ui.register.entry.help.inspect.items.and.prices", "Inspect items and prices.")), Link(c, "shop-sell", c.SystemText("ui.register.entry.help.sell", "Sell"), c.SystemText("ui.register.entry.help.sell.an.inventory.item", "Sell an inventory item."))], InventoryDetails);
        Add("shop-buy", "Shop · Buy", "Choose an item to purchase.", true, c => c.Data.Items.Where(i => i.Price.HasValue).Select(i => new MenuEntry(i.Id, c.FormatSystemText("ui.register.entry.label.gil", "{0}   {1} gil", i.Name, i.Price), c.FormatSystemText("shop.purchase.choose-quantity", "Choose how many {0} to buy.", i.Name), Action: new MenuAction("shop-purchase-open", i.Id), Enabled: c.ShopPurchaseMaximum(i) > 0)).ToArray(), InventoryDetails);
        Add("shop-sell", "Shop · Sell", "Select an item to sell.", true, c => c.Data.Items.Where(i => i.CanSell && (i.SalePrice ?? i.Price / 2).HasValue && i.Quantity > 0).Select(i => new MenuEntry(i.Id, c.FormatSystemText("ui.register.entry.label.x.gil", "{0} x{1}   {2} gil", i.Name, i.Quantity, i.SalePrice ?? i.Price / 2), c.FormatSystemText("ui.register.entry.help.sell.one", "Sell one {0}.", i.Name), Action: new MenuAction("shop-sell", i.Id, Value: "1"))).ToArray(), InventoryDetails);
        Add("shop-junk", "Shop · Junk Shop", "Select a character or remodel a weapon.", true, c => c.Data.Characters.Select(character => new MenuEntry(character.Id, c.FormatSystemText("ui.register.entry.label.selected.template", "{0}{1}", character.Name, (character.InParty ? c.SystemText("ui.register.entry.label.selected", " · Selected") : "")), c.SystemText("ui.register.entry.help.inspect.this.character.s.recipes", "Inspect this character's recipes."), Action: new MenuAction("weapon-character", character.Id))).Concat(c.Data.Items.Select(item => new MenuEntry(item.Id, c.FormatSystemText("ui.register.entry.label.gil", "{0}   {1} gil", item.Name, item.Price), item.Description, Action: new MenuAction("weapon-remodel", item.Id), Enabled: c.Data.SupportedActions.Contains($"weapon-remodel:{item.Id}")))).ToArray(), c => [c.SystemText("ui.register.details.select.a.character.to.inspect.recipes.or.a", "Select a character to inspect recipes, or a weapon to remodel.")]);
        Add("battle-command", "Battle · Commands", "Choose a battle command.", true, c => (c.Character?.Commands ?? []).Select(command => new MenuEntry(command, command, c.SystemText("ui.register.entry.help.choose.the.command.s.spell.item.gf.or", "Choose the command's spell, item, GF or target."), command switch { "Magic" => "battle-magic", "Item" => "battle-item", "GF" => "battle-gf", _ => "battle-target" }, new MenuAction("select-battle-command", command))).ToArray(), CharacterDetails);
        Add("battle-magic", "Battle · Magic", "Reusable magic stock list; battle resolution unsupported.", true, c => MagicEntries(c, "battle-target"), MagicDetails, MenuLayout.Character);
        Add("battle-item", "Battle · Item", "Reusable item stock list; battle resolution unsupported.", true, c => c.Data.Items.Select(i => new MenuEntry(i.Id, c.FormatSystemText("ui.register.entry.label.x", "{0} x{1}", i.Name, i.Quantity), c.SystemText("ui.register.entry.help.inspect.a.projected.battle.item", "Inspect a projected battle item."), "battle-target", new MenuAction("select-item", i.Id))).ToArray(), InventoryDetails);
        Add("battle-gf", "Battle · GF", "Choose a Guardian Force.", true, c => c.Data.GuardianForces.Where(g => c.Character?.GuardianForceIds.Contains(g.Id) == true).Select(g => new MenuEntry(g.Id, g.Name, c.SystemText("ui.register.entry.help.choose.a.target.for.the.gf.preview", "Choose a target for the GF preview."), "battle-target", new MenuAction("select-battle-gf", g.Id))).ToArray(), GfDetails);
        Add("battle-draw", "Battle · Draw", "Choose a spell from the selected target's draw list.", true, c => (c.BattleTarget?.DrawSpells ?? []).Select(m => new MenuEntry(m.Id, m.Name, c.SystemText("ui.register.entry.help.choose.stock.or.cast", "Choose Stock or Cast."), "battle-draw-action", new MenuAction("select-magic", m.Id))).ToArray(), c => [c.FormatSystemText("ui.register.details.target", "Target: {0}", c.BattleTarget?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.SystemText("ui.register.details.select.a.spell.then.choose.stock.or.cast", "Select a spell, then choose Stock or Cast.")]);
        Add("battle-draw-action", "Battle · Draw Action", "Choose Stock or Cast.", true, c => [Action(c, "stock", c.SystemText("ui.register.entry.help.stock", "Stock"), c.SystemText("ui.register.entry.help.add.the.spell.to.stock.in.the.explicit", "Add the spell to stock in the explicit fixture."), "battle-draw", value: "Stock"), Action(c, "cast", c.SystemText("ui.register.entry.help.cast", "Cast"), c.SystemText("ui.register.entry.help.preview.drawing.and.casting.this.spell", "Preview drawing and casting this spell."), "battle-draw", value: "Cast")], c => [c.FormatSystemText("ui.register.details.spell", "Spell: {0}", c.Magic?.Name ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.FormatSystemText("ui.register.details.stock", "Stock: {0}", c.Magic?.Quantity.ToString() ?? "?"), c.SystemText("ui.register.details.stock.adds.three.spells.in.the.fixture", "Stock adds three spells in the fixture."), c.SystemText("ui.register.details.cast.previews.an.action.without.combat.effects", "Cast previews an action without combat effects.")]);
        Add("battle-target", "Battle · Target", "Select a target.", true, c => c.BattleCommand == "Draw" ? c.Data.BattleTargets.Select(t => new MenuEntry(t.Id, t.Name, c.SystemText("ui.register.entry.help.inspect.this.target.s.draw.spells", "Inspect this target's draw spells."), "battle-draw", new MenuAction("select-battle-target", t.Id))).ToArray() : [.. c.Data.BattleTargets.Select(t => Action(c, t.Id, c.FormatSystemText("ui.register.entry.help.hp", "{0}   HP {1} / {2}", t.Name, MenuController.Number(t.CurrentHp), MenuController.Number(t.MaximumHp)), c.SystemText("ui.register.entry.help.preview.this.combat.target", "Preview this combat target."), "battle-preview", target: t.Id, value: c.BattleCommand)), .. c.Data.Characters.Where(ch => ch.InParty).Select(ch => Action(c, ch.Id, c.FormatSystemText("ui.register.entry.help.hp.alternate", "{0}   HP {1}", ch.Name, MenuController.Hp(ch)), c.SystemText("ui.register.entry.help.preview.this.party.target", "Preview this party target."), "battle-preview", target: ch.Id, value: c.BattleCommand))], c => [c.FormatSystemText("ui.register.details.command", "Command: {0}", c.BattleCommand), c.IsDemo ? c.SystemText("ui.register.details.choose.a.target.for.the.fixture.action.preview", "Choose a target for the fixture action preview.") : c.SystemText("ui.register.details.native.combat.target.execution.is.unavailable", "Native combat target execution is unavailable.")]);
        Add("battle-victory", "Battle · Results", "Review battle rewards.", true, c => [Link(c, "battle-victory-growth", c.SystemText("ui.register.entry.help.exp.ap", "EXP / AP"), c.SystemText("ui.register.entry.help.review.character.exp.and.gf.ap.rewards", "Review character EXP and GF AP rewards.")), Link(c, "battle-victory-items", c.SystemText("ui.register.entry.help.items.gil", "Items / Gil"), c.SystemText("ui.register.entry.help.review.recovered.items.and.gil", "Review recovered items and gil."))], c => [c.FormatSystemText("ui.register.details.exp.recipients", "EXP recipients: {0}", c.Data.BattleRewards?.CharacterExperience.Count.ToString() ?? c.SystemText("ui.register.value.unavailable", "Unavailable")), c.FormatSystemText("ui.register.details.ap", "AP: {0}", MenuController.Number(c.Data.BattleRewards?.AbilityPoints)), c.FormatSystemText("ui.register.details.gil", "Gil: {0}", MenuController.Number(c.Data.BattleRewards?.Currency)), c.IsDemo ? c.SystemText("ui.register.details.fixture.reward.display.rewards.are.not.applied", "Fixture reward display; rewards are not applied.") : c.SystemText("ui.register.details.battle.result.owner.is.unavailable", "Battle result owner is unavailable.")]);
        Add("battle-victory-growth", "Battle · EXP / AP", "Character experience and GF ability-point rewards.", true, c => c.Data.BattleRewards == null ? [] : [.. c.Data.BattleRewards.CharacterExperience.Select(pair => new MenuEntry(pair.Key, c.FormatSystemText("ui.register.entry.label.exp", "{0}   EXP \u002B{1}", c.Data.Characters.FirstOrDefault(ch => ch.Id == pair.Key)?.Name ?? pair.Key, pair.Value), c.SystemText("ui.register.entry.help.experience.reward.preview", "Experience reward preview."))), .. c.Data.GuardianForces.Where(g => c.Data.Characters.Any(ch => ch.InParty && ch.GuardianForceIds.Contains(g.Id))).Select(g => new MenuEntry(g.Id, c.FormatSystemText("ui.register.entry.label.ap", "{0}   AP \u002B{1}", g.Name, c.Data.BattleRewards.AbilityPoints), c.SystemText("ui.register.entry.help.gf.ability.point.reward.preview", "GF ability-point reward preview.")))], c => [c.SystemText("ui.register.details.review.character.exp.and.junctioned.gf.ap", "Review character EXP and junctioned GF AP."), c.IsDemo ? c.SystemText("ui.register.details.explicit.fixture.values.no.progression.is.changed", "Explicit fixture values; no progression is changed.") : c.SystemText("ui.register.details.native.reward.application.is.unsupported", "Native reward application is unsupported.")]);
        Add("battle-victory-items", "Battle · Items / Gil", "Recovered item and gil list.", true, c => c.Data.BattleRewards?.Items.Select(i => new MenuEntry(i.Id, $"{i.Name} ×{i.Quantity}", c.SystemText("ui.register.entry.help.recovered.item.reward.preview", "Recovered item reward preview."))).ToArray() ?? [], c => [c.FormatSystemText("ui.register.details.gil", "Gil: {0}", MenuController.Number(c.Data.BattleRewards?.Currency)), c.IsDemo ? c.SystemText("ui.register.details.fixture.result.display.inventory.is.unchanged", "Fixture result display; inventory is unchanged.") : c.SystemText("ui.register.details.native.reward.application.is.unsupported", "Native reward application is unsupported.")]);

        Add("debug-battle", "Debug Room / Battle", "Laboratory and encounter execution.", false, c => c.BattleSettingsEntries(), c => c.BattleSettingsDetails());
        Add("debug-policy-confirm", "Confirm automatic victory", "This can immediately finish the active or pending encounter.", false, c => [Action(c, "cancel", c.SystemText("ui.register.entry.help.cancel", "Cancel"), c.SystemText("ui.register.entry.help.keep.the.current.encounter.policy", "Keep the current encounter policy."), "menu-back"), Action(c, "apply", c.SystemText("ui.register.entry.help.use.automatic.victory", "Use automatic victory"), c.SystemText("ui.register.entry.help.finish.the.current.encounter.and.use.automatic.victory", "Finish the current encounter and use automatic victory for later encounters."), "encounter-policy-confirm")]);
        Add("debug-gallery", "Debug Room / UI tools · Preview / Fixture", "Inspect isolated registered menu fixtures.", false, c => [Action(c, "reset", c.SystemText("ui.register.entry.help.reset.all.fixture.data", "Reset all fixture data"), c.SystemText("ui.register.entry.help.reset.only.this.isolated.menu.fixture", "Reset only this isolated menu fixture."), "demo-reset"), .. c.Definitions.Where(s => s.GalleryEligible).Select(s => new MenuEntry(s.Id, s.Title, c.FormatSystemText("ui.register.entry.help.preview", "Preview {0}. {1}", s.Title, s.Help), s.Id, PreviewCharacter(c, s.Id)))], c => [c.FormatSystemText("ui.register.details.registered.screens", "Registered screens: {0}", c.Definitions.Count), c.SystemText("ui.register.details.menu.fixture.writes.stay.in.memory", "Menu fixture writes stay in memory."), c.SystemText("ui.register.details.cancel.returns.to.debug.room", "Cancel returns to Debug Room.")], MenuLayout.Gallery);
        Add("debug-autoplay", "Automatic play", "Run automatic play and inspect saved reproductions.", false, c => c.AutoPlayEntries(), c => c.AutoPlayDetails());
        Add("debug-quit", "Quit", "Return to the title screen.", false, c =>
        [
            new MenuEntry("title", c.SystemText("debug.quit.title-screen", "Return to title screen"), c.SystemText("debug.quit.title-help", "Return to the title screen. Unsaved game progress will be lost."), Action: new MenuAction("return-to-title"), Enabled: c.ReturnToTitleAvailable)
        ], c => [c.SystemText("debug.quit.unsaved", "Unsaved game progress will be lost. Cancel to keep playing.")]);
        Add("debug-session", "Session", "Change names in the current game.", false, c => c.DebugSessionEntries());
        Add("debug-resources", "Scene and resources", "Inspect fields and work with installed or authored resources.", false, c => c.DebugResourceEntries());
        Add("debug-interface", "Interface and translation", "Preview game screens and open the translation workbench.", false, c => c.DebugInterfaceEntries());
        Add("debug-diagnostics", "Diagnostics", "Record frame timings, run automation and edit developer shortcuts.", false, c => c.DebugDiagnosticEntries());
        Add("debug-room", "Debug Room", "Development, inspection and session tools.", false, c => c.DebugRoomEntries());
    }

    private static IEnumerable<MenuEntry> BattleItemOrderLink(MenuController controller)
    {
        if (controller.Data.SupportedActions.Contains(BattleItemArrangementMenu.Exchange))
        {
            yield return Link(controller, "item-battle-order", controller.SystemText("ui.item.battle-order", "Battle order"), controller.SystemText("ui.item.battle-order.help", "Change the order of items in battle."));
        }
    }

    private static MenuEntry[] BattleItemOrderEntries(MenuController controller, bool destination)
    {
        string prompt = destination ? controller.SystemText("ui.item.battle-order.destination", "Choose the destination.") : controller.SystemText("ui.item.battle-order.source", "Choose a battle item to move.");
        bool sourceInStock = controller.Data.BattleItemRows.Any(item => item.Id == controller.BattleOrderSource && item.Quantity > 0);
        return controller.Data.BattleItemRows.Select(item => destination
            ? Action(controller, item.Id, item.Name, prompt, BattleItemArrangementMenu.Exchange, controller.BattleOrderSource, item.Id) with { Enabled = sourceInStock || item.Quantity > 0 }
            : new MenuEntry(item.Id, item.Name, prompt, "item-battle-position", new MenuAction("select-battle-row", item.Id))).ToArray();
    }

    private static MenuEntry Link(MenuController c, string destination, string label, string help) => new(destination, label, help, destination);
    private static MenuEntry Action(MenuController c, string id, string label, string help, string kind, string subject = "", string target = "", string value = "") => new(id, label, help, Action: new MenuAction(kind, subject, target, value));
    private static IReadOnlyList<string> Boundary(MenuController c) => c.ScreenId == "debug-room" ? [c.Data.SourceDescription] : [];
    private static IEnumerable<MenuMagic> CharacterMagic(MenuController c)
    {
        string? characterId = c.Character?.Id;
        return c.Data.Magic.Where(magic => magic.CharacterId == characterId);
    }
    private static IReadOnlyList<MenuEntry> MagicEntries(MenuController c, string destination)
    {
        IEnumerable<MenuEntry> entries = CharacterMagic(c).Select(m => new MenuEntry(m.Id, m.Name, m.Description, destination, new MenuAction("select-magic", m.Id), m.Quantity > 0 && (destination != "magic-target" || c.IsDemo || c.Data.SupportedActions.Contains("magic-use") || c.Data.SupportedActions.Contains($"magic-use:{m.Id}"))));
        if (destination == "magic-target")
        {
            entries = entries.OrderByDescending(entry => entry.Enabled);
        }
        return entries.ToArray();
    }

    private static MenuEntry MagicSortEntry(MenuController c)
    {
        string title = c.SystemText("ui.register.entry.help.rearrange", "Rearrange");
        if (c.Data.SupportedActions.Contains("magic-native-sort"))
        {
            return new MenuEntry("sort", title, c.SystemText("ui.magic.sort.help", "Choose the order of the selected character's spells."), "magic-native-sort", Enabled: c.Data.MagicSortChoices.Count > 0);
        }
        return Action(c, "sort", title, c.SystemText("ui.register.entry.help.sort.explicit.fixture.magic.stocks.by.name", "Sort explicit fixture magic stocks by name."), "magic-sort");
    }
    private static IReadOnlyList<MenuEntry> JunctionMainEntries(MenuController c)
    {
        bool attached = !c.UsesClassicJunctionLayout || c.IsDemo || c.Character?.GuardianForceIds.Count > 0;
        return
        [
            c.WithClassicJunctionText(Link(c, "junction-options", c.SystemText("ui.register.entry.help.junction", "Junction"), c.SystemText("ui.register.entry.help.junction.a.gf.or.magic", "Junction a GF or magic.")), 0, 1),
            c.WithClassicJunctionText(Link(c, "junction-off", c.SystemText("ui.register.entry.help.off", "Off"), c.SystemText("ui.register.entry.help.remove.magic.or.all.junctions", "Remove magic or all junctions.")), 2, 3) with { Enabled = attached && (!c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-off")) },
            c.WithClassicJunctionText(Link(c, "junction-auto", c.SystemText("ui.register.entry.help.auto", "Auto"), c.SystemText("ui.register.entry.help.choose.an.auto.priority", "Choose an Auto priority.")), 4, 5) with { Enabled = attached && (!c.UsesClassicJunctionLayout || c.ClassicJunctionMagicAvailable && c.ClassicJunctionActionAvailable("junction-auto")) },
            c.WithClassicJunctionText(Link(c, "junction-command", c.SystemText("ui.register.entry.help.ability", "Ability"), c.SystemText("ui.register.entry.help.set.command.and.character.abilities", "Set command and character abilities.")), 6, 7) with { Enabled = !c.UsesClassicJunctionLayout || c.ClassicJunctionAbilitiesAvailable }
        ];
    }

    private static IReadOnlyList<MenuEntry> JunctionOptions(MenuController c)
    {
        MenuEntry gf = Link(c, "junction-gf", c.SystemText("ui.register.entry.help.gf", "GF"), c.SystemText("ui.register.entry.help.select.a.guardian.force.to.junction", "Select a Guardian Force to junction."));
        MenuEntry magic = Link(c, "junction-magic", c.SystemText("ui.register.entry.help.magic", "Magic"), c.SystemText("ui.register.entry.help.junction.stocked.magic.to.a.stat", "Junction stocked magic to a stat."));
        if (c.UsesClassicJunctionLayout)
        {
            return
            [
                c.WithClassicJunctionText(gf, 48, 49) with { Enabled = c.Data.GuardianForces.Count > 0 },
                c.WithClassicJunctionText(magic, 50, 51) with { Enabled = c.ClassicJunctionMagicAvailable }
            ];
        }
        return
        [
            gf, magic,
            Link(c, "junction-element", c.SystemText("ui.register.entry.help.elem.atk.def", "Elem-Atk/Def"), c.SystemText("ui.register.entry.help.elemental.attack.and.defense.junction.slots", "Elemental attack and defense junction slots.")),
            Link(c, "junction-status", c.SystemText("ui.register.entry.help.st.atk.def", "ST-Atk/Def"), c.SystemText("ui.register.entry.help.status.attack.and.defense.junction.slots", "Status attack and defense junction slots."))
        ];
    }

    private static IReadOnlyList<MenuEntry> JunctionGuardianForces(MenuController c)
    {
        return c.Data.GuardianForces.Select(force =>
        {
            MenuGuardianForceOwner? owner = c.GuardianForceOwner(force.Id);
            bool transfer = owner is not null && owner.Id != c.Character?.Id;
            string help = transfer
                ? c.FormatSystemText("ui.register.entry.help.transfer.from.to", "Transfer {0} from {1} to {2}.", force.Name, owner!.Name, c.Character?.Name)
                : c.FormatSystemText("ui.register.entry.help.junction.to", "Junction {0} to {1}.", force.Name, c.Character?.Name);
            bool allowed = force.CanJunction(c.Character?.Id);
            if (!allowed)
            {
                help = c.SystemText("guardian.roster.character.locked", "This Guardian Force is reserved for another character.");
            }
            bool enabled = allowed && (!c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-gf", force.Id) && (!transfer || c.ClassicJunctionActionAvailable("junction-gf-reassign", force.Id)));
            return new MenuEntry(force.Id, force.Name, allowed ? c.ClassicJunctionText(74, help) : help, Action: new MenuAction("junction-gf", force.Id), Enabled: enabled);
        }).ToArray();
    }

    private static IReadOnlyList<MenuEntry> JunctionOffEntries(MenuController c)
    {
        MenuEntry magic = Action(c, "magic", c.SystemText("ui.register.entry.help.magic", "Magic"), c.SystemText("ui.register.entry.help.remove.stat.elemental.status.magic.junctions", "Remove stat / elemental / status magic junctions."), "junction-off", value: "Magic");
        MenuEntry all = Action(c, "all", c.SystemText("ui.register.entry.help.all", "All"), c.SystemText("ui.register.entry.help.remove.gf.and.magic.junctions", "Remove GF and magic junctions."), "junction-off", value: "All");
        if (c.UsesClassicJunctionLayout)
        {
            bool enabled = c.ClassicJunctionActionAvailable("junction-off");
            return
            [
                c.WithClassicJunctionText(magic, 68, 69) with { Destination = "junction-off-confirm", Action = null, Enabled = enabled },
                c.WithClassicJunctionText(all, 66, 67) with { Destination = "junction-off-confirm", Action = null, Enabled = enabled }
            ];
        }
        return [magic, all, Action(c, "party-magic", c.MagicText("PartyOffLabel"), c.MagicText("PartyOffHelp"), "junction-magic-off-all")];
    }

    private static IReadOnlyList<MenuEntry> PassiveSlots(MenuController c)
    {
        return Enumerable.Range(0, c.IsDemo ? 3 : c.Character?.AbilitySlots ?? 2).Select(slot => new MenuEntry(slot.ToString(), c.Character?.Abilities.ElementAtOrDefault(slot) ?? "--", c.SystemText("ui.register.entry.help.select.a.learned.ability.for.this.slot", "Select a learned ability for this slot."), "junction-ability-choice", new MenuAction("select-ability-slot", slot.ToString()), !c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-ability"))).ToArray();
    }

    private static IReadOnlyList<MenuEntry> CommandChoices(MenuController c)
    {
        MenuEntry empty = new("0", c.SystemText("ui.commandchoices.entry.label.empty", "Empty"), c.SystemText("ui.commandchoices.entry.help.remove.the.command.from.this.slot", "Remove the command from this slot."), Action: new MenuAction("junction-command", "0", Value: c.SystemText("ui.commandchoices.entry.label.empty", "Empty")));
        MenuEntry[] choices = (c.Character?.AvailableCommands ?? []).Select(choice => new MenuEntry(choice.Id, choice.Name, choice.Description, Action: new MenuAction("junction-command", choice.Id, Value: c.IsDemo ? choice.Name : ""), Enabled: !c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-command", choice.Id))).ToArray();
        if (c.UsesClassicJunctionLayout)
        {
            return choices;
        }
        return c.IsDemo ? choices : [empty, .. choices];
    }

    private static IReadOnlyList<MenuEntry> PassiveChoices(MenuController c)
    {
        MenuEntry empty = new("0", c.SystemText("ui.passivechoices.entry.label.empty", "Empty"), c.SystemText("ui.passivechoices.entry.help.remove.the.ability.from.this.slot", "Remove the ability from this slot."), Action: new MenuAction("junction-ability", "0", Value: c.SystemText("ui.passivechoices.entry.label.empty", "Empty")));
        MenuEntry[] choices = (c.Character?.AvailableAbilities ?? []).Select(choice => new MenuEntry(choice.Id, choice.Name, choice.Description, Action: new MenuAction("junction-ability", choice.Id, Value: c.IsDemo ? choice.Name : ""), Enabled: !c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-ability", choice.Id))).ToArray();
        if (c.UsesClassicJunctionLayout)
        {
            return choices;
        }
        return c.IsDemo ? choices : [empty, .. choices];
    }

    private static IReadOnlyList<MenuEntry> JunctionStock(MenuController c)
    {
        bool available = c.IsDemo || c.Character?.AvailableJunctionSlots.Contains(c.JunctionSlot) == true;
        MenuEntry[] spells = CharacterMagic(c).Where(magic => magic.Quantity > 0).Select(magic =>
        {
            string kind = magic.JunctionAvailable ? "junction-magic" : "junction-magic-reassign";
            var planner = c.Data.JunctionPlanner;
            bool restrictMagic = c.UsesClassicJunctionLayout || (planner?.UsesSignedElementalDefense == true && c.JunctionSlot.StartsWith("Elem-Def", StringComparison.Ordinal));
            bool eligible = (!c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable(kind, magic.Id))
                && (!restrictMagic || planner is null || magic.SpellId is int spell && planner.IsMagicCandidate(magic.CharacterId, spell, c.JunctionSlot));
            string help = c.FormatSystemText("ui.junctionstock.entry.help.junction.to", "Junction {0} to {1}. {2}", magic.Name, c.JunctionSlot, magic.AccessPresentation);
            return new MenuEntry(magic.Id, magic.Name, c.ClassicJunctionText(77, help), Action: new MenuAction(kind, magic.Id, Value: magic.Name), Enabled: available && eligible);
        }).ToArray();
        MenuEntry empty = new("0", c.SystemText("ui.junctionstock.entry.label.empty", "Empty"), c.SystemText("ui.junctionstock.entry.help.remove.magic.from.this.slot", "Remove magic from this slot."), Action: new MenuAction("junction-magic", "0"), Enabled: available);
        if (c.UsesClassicJunctionLayout)
        {
            return spells;
        }
        return c.IsDemo ? spells : [empty, .. spells];
    }

    private static IReadOnlyList<MenuEntry> Slots(MenuController c, string[] slots)
    {
        int count = slots.Length;
        if (c.UsesClassicJunctionLayout && !c.IsDemo && slots[0] is "Elem-Atk" or "ST-Atk")
        {
            count = Math.Max(2, 1 + Array.FindLastIndex(slots, slot => c.Character?.AvailableJunctionSlots.Contains(slot) == true));
        }
        bool actionAvailable = !c.UsesClassicJunctionLayout || c.ClassicJunctionActionAvailable("junction-magic");
        return slots.Take(count).Select(slot =>
        {
            bool enabled = c.IsDemo || c.Character?.AvailableJunctionSlots.Contains(slot) == true;
            string help = enabled
                ? c.SystemText("ui.slots.entry.help.choose.stocked.magic.for.this.slot", "Choose stocked magic for this slot.")
                : c.SystemText("ui.slots.entry.help.learn.this.junction.ability.from.an.equipped.gf", "Learn this junction ability from an equipped GF to unlock the slot.");
            string label = c.UsesClassicJunctionLayout ? c.ClassicJunctionStatText(slot) : c.StatText(slot);
            return new MenuEntry(slot, $"{label}   {c.Character?.Junctions.GetValueOrDefault(slot, "--") ?? "--"}", c.ClassicJunctionSlotHelp(slot, help), "junction-stock", new MenuAction("select-slot", slot), enabled && actionAvailable);
        }).ToArray();
    }

    private static IReadOnlyList<MenuEntry> SwitchSources(MenuController c)
    {
        string help = c.SwitchPartyRestrictionHelp is { Length: > 0 } restriction ? restriction : c.SystemText("ui.register.entry.help.select.the.other.member.next", "Select the other member next.");
        List<MenuEntry> entries = c.Data.Characters.Select(ch => new MenuEntry(ch.Id, $"{ch.Name} {(ch.InParty ? "[Party]" : "[Reserve]")}", help, "switch-party-target", new MenuAction("select-exchange", ch.Id), c.IsDemo || c.Data.PartyCapacity == 3 || c.Data.SupportedActions.Any(action => action.StartsWith($"party-switch:{ch.Id}:", StringComparison.Ordinal)))).ToList();
        if (c.Data.SupportedActions.Contains("party-switch-empty-slot"))
        {
            string vacancyHelp = c.Data.SupportedActions.Contains("party-switch-add-slot") ? c.SystemText("party.switch.add-help", "Choose a reserve member for the open party slot.") : help;
            entries.Add(new(MenuController.EmptySwitchSlotId, c.SwitchEmptySlotLabel, vacancyHelp, "switch-party-target", new MenuAction("select-exchange", MenuController.EmptySwitchSlotId)));
        }
        return entries;
    }

    private static IReadOnlyList<MenuEntry> Targets(MenuController c, string kind)
    {
        if (kind == "item-use" && c.Item?.NativeFieldNameConfirmation == true)
        {
            return [new MenuEntry("rename", c.SystemText("ui.targets.entry.label.change.name", "Change name"), c.SystemText("ui.targets.entry.help.confirm.before.using.this.naming.item", "Confirm before using this naming item."), "item-name-confirm")];
        }
        if (kind == "item-use" && c.Item?.NativeFieldInventoryTarget == true)
        {
            return [Action(c, "use", c.SystemText("ui.targets.entry.label.use", "Use"), c.SystemText("ui.targets.entry.help.use.this.item.with.the.current.party.and", "Use this item with the current party and inventory."), kind, target: "character-0")];
        }
        if (kind == "item-use" && c.Item?.NativeFieldForgetsAbility == true)
        {
            return c.Data.GuardianForces.Select(gf => new MenuEntry(gf.Id, gf.Name, c.SystemText("ui.targets.entry.help.choose.the.ability.to.forget.next", "Choose the ability to forget next."), "item-forget", new MenuAction("select-gf", gf.Id))).ToArray();
        }
        if (kind == "item-use" && c.Item?.NativeFieldTargetsGuardianForce == true)
        {
            return c.Data.GuardianForces.Where(gf => !c.Item.NativeFieldRenamesGuardian || gf.NativeId is < 16).Select(gf => Action(c, gf.Id, c.FormatSystemText("ui.targets.entry.label.hp", "{0}   HP {1} / {2}", gf.Name, MenuController.Number(gf.CurrentHp), MenuController.Number(gf.MaximumHp)), c.SystemText("ui.targets.entry.help.use.the.selected.item.on.this.gf", "Use the selected item on this GF."), kind, target: $"item-target-{gf.NativeId + 16}")).ToArray();
        }
        string help = TargetHelp();
        List<MenuEntry> entries = c.Data.Characters.Where(ch => kind != "item-use" || c.IsDemo || ch.NativeFieldItemTargetAllowed && (c.Item?.NativeFieldQuistisOnly != true || ch.NativeId == 3)).Select(ch => new MenuEntry(ch.Id, c.FormatSystemText("ui.targets.entry.label.hp.alternate", "{0}   HP {1}", ch.Name, MenuController.Hp(ch)), help, Action: new MenuAction(kind, TargetId: ch.Id), Enabled: CanTarget(ch))).ToList();
        if (kind == "party-switch" && (c.Data.PartyCapacity <= 3 || c.ExchangeId != MenuController.EmptySwitchSlotId) && c.Data.SupportedActions.Contains("party-switch-empty-slot"))
        {
            string id = MenuController.EmptySwitchSlotId;
            entries.Add(new(id, c.SwitchEmptySlotLabel, help, Action: new MenuAction(kind, TargetId: id), Enabled: c.Data.SupportedActions.Contains($"party-switch:{c.ExchangeId}:{id}")));
        }
        if (kind == "party-switch" && c.CanStartSwitchAddMode)
        {
            entries.Add(new(MenuController.SwitchAddModeId, c.SwitchAddLabel, c.SystemText("party.switch.add-help", "Choose a reserve member for the open party slot."), Action: new MenuAction("select-exchange", MenuController.EmptySwitchSlotId)));
        }
        return entries;

        bool CanTarget(MenuCharacter character)
        {
            if (kind == "item-use" && character.IsVisitor && c.Item?.SupportsVisitorRecovery != true)
            {
                return false;
            }
            if (kind == "junction-exchange")
            {
                return character.Id != c.ExchangeId && (c.IsDemo || c.Data.SupportedActions.Contains(kind));
            }
            if (c.IsDemo)
            {
                return true;
            }
            if (kind == "party-switch")
            {
                if (c.Data.PartyCapacity > 3 && c.ExchangeId == MenuController.EmptySwitchSlotId && character.InParty == c.Data.SupportedActions.Contains("party-switch-add-slot"))
                {
                    return false;
                }
                return c.Data.SupportedActions.Contains($"party-switch:{c.ExchangeId}:{character.Id}");
            }
            return kind != "magic-use" || character.CurrentHp is not null;
        }

        string TargetHelp()
        {
            if (kind == "party-switch" && c.SwitchPartyRestrictionHelp is { Length: > 0 } restriction)
            {
                return restriction;
            }
            if (kind == "party-switch" && c.Data.PartyCapacity > 3 && c.ExchangeId == MenuController.EmptySwitchSlotId)
            {
                return c.Data.SupportedActions.Contains("party-switch-add-slot")
                    ? c.SystemText("party.switch.add-help", "Choose a reserve member for the open party slot.")
                    : c.SystemText("party.switch.remove-help", "Choose a member to remove from the party.");
            }
            return c.SystemText("ui.targets.entry.help.request.this.action.on.the.selected.target", "Request this action on the selected target.");
        }
    }
    private static IReadOnlyList<string> CharacterDetails(MenuController c)
    {
        var ch = c.Character;
        return ch == null ? [c.SystemText("ui.characterdetails.details.character.data.unavailable", "Character data unavailable."), .. Boundary(c)] : [ch.Name, c.FormatSystemText("ui.characterdetails.details.level", "Level {0}", MenuController.Number(ch.Level)), c.FormatSystemText("ui.characterdetails.details.hp", "HP {0}", MenuController.Hp(ch)), c.FormatSystemText("ui.characterdetails.details.exp", "EXP {0}", MenuController.Number(ch.Experience)), c.FormatSystemText("ui.characterdetails.details.next.level", "Next level {0}", MenuController.Number(ch.NextLevelExperience)), c.FormatSystemText("ui.characterdetails.details.weapon", "Weapon: {0}", ch.Weapon), c.FormatSystemText("ui.characterdetails.details.limit.break", "Limit Break: {0}", StatusLimitTitle(c)), c.FormatSystemText("ui.characterdetails.details.commands.template", "Commands: {0}", (ch.Commands.Count == 0 ? c.SystemText("ui.characterdetails.details.unavailable", "Unavailable") : string.Join(" / ", ch.Commands))), c.FormatSystemText("ui.characterdetails.details.conditions.template", "Conditions: {0}", (ch.Conditions.Count == 0 ? c.SystemText("ui.characterdetails.details.unavailable.none.projected", "Unavailable / none projected") : string.Join(" / ", ch.Conditions)))];
    }
    private static IReadOnlyList<string> Stats(MenuController c)
    {
        var ch = c.Character;
        return ch == null ? [c.SystemText("status.stats.unavailable", "Character stats unavailable."), .. Boundary(c)] : new[] { "HP", "Str", "Vit", "Mag", "Spr", "Spd", "Eva", "Hit", "Luck" }.Select(stat => $"{c.StatText(stat),-5} {(ch.Stats.TryGetValue(stat, out var value) ? value.ToString() : "?")}    {ch.Junctions.GetValueOrDefault(stat, "--")}").Concat(Boundary(c)).ToArray();
    }
    private static IReadOnlyList<MenuEntry> ItemUseEntries(MenuController controller)
    {
        HashSet<string> firstTeachingRows = new(StringComparer.Ordinal);
        List<MenuEntry> entries = [];
        foreach (MenuItem item in controller.Data.Items)
        {
            MenuEntry entry = ItemUseEntry(controller, item);
            if (item.NativeItemSlot is int slot && !firstTeachingRows.Add(item.Id))
            {
                entry = entry with { Id = $"{item.Id}-slot-{slot}" };
            }
            entries.Add(entry);
        }
        return entries;
    }

    private static MenuEntry ItemUseEntry(MenuController controller, MenuItem item)
    {
        string label = $"{item.Name}   {item.Quantity}";
        MenuAction select = new("select-item", item.Id) { NativeItemSlot = item.NativeItemSlot };
        if (item.UseImage.HasValue)
        {
            return new MenuEntry(item.Id, label, item.Description, "item-image", select, item.Quantity > 0);
        }
        bool magazine = item.NativeMagazinePages.Length > 0;
        string? reason = magazine ? item.NativeMagazinePageUnavailableReasons.GetValueOrDefault(item.NativeMagazinePages[0].PageId) : null;
        bool enabled = controller.IsDemo || (magazine ? !item.NativeMagazinePageUnavailableReasons.ContainsKey(item.NativeMagazinePages[0].PageId) : item.NativeFieldUseSupported);
        string? destination = item.NativeFieldBattleUse ? null : magazine ? "magazine" : "item-target";
        MenuAction action = item.NativeFieldBattleUse ? new MenuAction("item-battle", item.Id) : select;
        return new MenuEntry(item.Id, label, reason ?? item.Description, destination, action, enabled);
    }

    private static IReadOnlyList<string> InventoryDetails(MenuController c) => [c.FormatSystemText("ui.inventorydetails.details.inventory.entries", "Inventory entries: {0}", c.Data.Items.Count), c.FormatSystemText("ui.inventorydetails.details.selected.item", "Selected item: {0}", c.SelectedEntry?.Label ?? c.Item?.Name ?? c.SystemText("ui.inventorydetails.value.unavailable", "Unavailable")), c.Item?.Description ?? c.SystemText("ui.inventorydetails.details.item.descriptions.unavailable", "Item descriptions unavailable."), c.FormatSystemText("ui.inventorydetails.details.gil", "Gil {0}", MenuController.Number(c.Data.Currency)), .. Boundary(c)];
    private static IReadOnlyList<string> MagicDetails(MenuController c) => [c.FormatSystemText("ui.magicdetails.details.character", "Character: {0}", c.Character?.Name ?? c.SystemText("ui.magicdetails.value.unavailable", "Unavailable")), c.FormatSystemText("ui.magicdetails.details.stock.entries", "Stock entries: {0}", CharacterMagic(c).Count()), c.SystemText("ui.magicdetails.details.max.stock.100.in.the.explicit.fixture", "Max stock: 100 in the explicit fixture"), c.Magic?.Description ?? c.SystemText("ui.magicdetails.details.magic.descriptions.unavailable", "Magic descriptions unavailable."), .. Boundary(c)];
    private static IReadOnlyList<string> GfDetails(MenuController c)
    {
        MenuGuardianForce? gf = c.GuardianForce;
        if (gf is null)
        {
            return [c.SystemText("ui.gfdetails.details.no.guardian.forces.available", "No Guardian Forces available.")];
        }
        List<string> details = [gf.Name, c.FormatSystemText("ui.gfdetails.details.lv", "Lv {0}", MenuController.Number(gf.Level)), c.FormatSystemText("ui.gfdetails.details.hp", "HP {0} / {1}", MenuController.Number(gf.CurrentHp), MenuController.Number(gf.MaximumHp)), c.FormatSystemText("ui.gfdetails.details.exp", "EXP {0}", MenuController.Number(gf.Experience)), c.FormatSystemText("ui.gfdetails.details.learning", "Learning: {0}", gf.Learning)];
        if (gf.AbilityPoints is int points)
        {
            details.Add(c.FormatSystemText("ui.gfdetails.details.learning.ap", "Learning AP: {0}", points));
        }
        if (gf.Element != "Unavailable")
        {
            details.Add(c.FormatSystemText("ui.gfdetails.details.element", "Element: {0}", gf.Element));
        }
        details.Add(c.FormatSystemText("ui.gfdetails.details.junctioned.to.template", "Junctioned to: {0}", (c.Data.Characters.FirstOrDefault(character => character.GuardianForceIds.Contains(gf.Id))?.Name ?? "--")));
        return details;
    }
    private static IReadOnlyList<string> SelectedGfDetails(MenuController c)
    {
        var gf = c.Data.GuardianForces.FirstOrDefault(g => g.Id == c.SelectedEntry?.Id);
        return gf == null ? [c.SystemText("ui.selectedgfdetails.details.no.guardian.forces.available", "No Guardian Forces available."), .. Boundary(c)] : [c.FormatSystemText("ui.selectedgfdetails.details.lv.hp", "{0}    Lv {1}    HP {2} / {3}", gf.Name, MenuController.Number(gf.Level), MenuController.Number(gf.CurrentHp), MenuController.Number(gf.MaximumHp)), c.FormatSystemText("ui.selectedgfdetails.details.learning", "Learning: {0}", gf.Learning), .. Boundary(c)];
    }
    private static IReadOnlyList<string> SelectedCardDetails(MenuController c) => CardDetails(c, c.Data.Cards.FirstOrDefault(card => card.Id == c.SelectedEntry?.Id));
    private static IReadOnlyList<string> CardDetails(MenuController c, MenuCard? card) => card == null ? [c.SystemText("ui.carddetails.details.no.card.metadata.is.projected", "No card metadata is projected.")] : [c.FormatSystemText("ui.carddetails.details.quantity.level", "{0}    Quantity {1}    Level {2}", card.Name, card.Quantity, MenuController.Number(card.Level)), c.FormatSystemText("ui.carddetails.details.ranks.top.right.bottom.left.template", "Ranks (top / right / bottom / left): {0}", card.Ranks), c.FormatSystemText("ui.carddetails.details.element.template", "Element: {0}", card.Element), card.Description];
    private static IReadOnlyList<string> RecipeDetails(MenuController c)
    {
        var recipe = c.Recipe;
        return recipe == null ? [c.SystemText("ui.recipedetails.details.no.recipes.are.projected", "No recipes are projected."), .. Boundary(c)] : [recipe.Ability, c.FormatSystemText("ui.recipedetails.details.ingredient.x", "Ingredient: {0} x {1}", recipe.IngredientQuantity, recipe.IngredientName ?? c.Data.Items.FirstOrDefault(i => i.Id == recipe.IngredientId)?.Name ?? recipe.IngredientId), c.FormatSystemText("ui.recipedetails.details.result.x", "Result: {0} x {1}", recipe.ResultQuantity, recipe.ResultName), c.FormatSystemText("ui.recipedetails.details.recipient.template", "Recipient: {0}", (recipe.NativeKind is 1 or 3 or 4 ? c.SystemText("ui.recipedetails.details.inventory", "Inventory") : c.Character?.Name ?? c.SystemText("ui.recipedetails.details.unavailable", "Unavailable"))), recipe.CardModOnce ? recipe.CardAlreadyRefined ? c.SystemText("ui.recipedetails.details.already.refined.in.this.game", "Already refined in this game.") : c.SystemText("ui.recipedetails.details.cards.are.kept.this.card.id.can.be", "Cards are kept; this card ID can be refined once per game.") : recipe.NativeRecipeIndex is int index && CrossoverCardKey.TryFromMatchId(index, out _) ? c.SystemText("refinement.card.complete-batches", "Refinement requires room for the complete batch.") : recipe.NativeAbility.HasValue ? c.SystemText("ui.recipedetails.details.original.recipe.final.batch.output.caps.at.100", "Original recipe; final batch output caps at 100.") : c.SystemText("ui.recipedetails.details.fixture.recipe", "Fixture recipe."), .. Boundary(c)];
    }
    private static IReadOnlyList<MenuEntry> RenzokukenEntries(MenuController c)
    {
        var owner = LimitCharacter(c, BattleLimitFamily.Renzokuken);
        List<MenuEntry> entries = [];
        if (c.IsDemo || owner is not null)
        {
            foreach (string setting in new[] { "Auto", "Indicator" })
            {
                bool enabled = owner?.LimitToggles.GetValueOrDefault(setting) == true;
                bool canEdit = c.IsDemo || c.Data.SupportedActions.Contains("limit-setting") && owner?.LimitToggles.ContainsKey(setting) == true;
                bool editable = canEdit && (c.IsDemo || setting == "Auto" || owner?.LimitToggles.GetValueOrDefault("Auto") != true);
                string help = c.IsDemo ? c.SystemText("ui.renzokukenentries.entry.help.toggle.the.isolated.fixture.option", "Toggle the isolated fixture option.") : setting == "Auto"
                    ? c.SystemText("limit.setting.auto.help", "Automatically time Renzokuken inputs. This also hides the indicator.")
                    : c.SystemText("limit.setting.indicator.help", "Show the Renzokuken timing gauge during manual input.");
                MenuAction? action = canEdit ? new("limit-setting", setting, owner?.Id ?? "", enabled ? "Off" : "On") : null;
                entries.Add(new MenuEntry(setting, c.FormatSystemText("limit.setting.summary", "{0}   {1}", c.LimitSettingLabel(setting), c.LimitToggleText(owner, setting)), help, Action: action, Enabled: !canEdit || editable));
            }
        }
        entries.AddRange(c.IsDemo ? LimitEntries(c, BattleLimitFamily.Renzokuken) : VisibleLimitMoves(c, owner).Select(move => new MenuEntry(move.Id, move.Name, move.Description)));
        return entries;
    }

    private static IReadOnlyList<string> LimitOverview(MenuController c)
    {
        var owner = c.Character;
        if (c.IsDemo)
        {
            return [c.FormatSystemText("ui.limitoverview.details.limit", "Limit: {0}", owner?.LimitBreak ?? c.SystemText("ui.limitoverview.value.unavailable", "Unavailable")), c.SystemText("ui.limitoverview.details.learned.moves.limit.conditions.require.native.data", "Learned moves / limit conditions require native data."), .. Boundary(c)];
        }
        return [c.FormatSystemText("ui.limitoverview.details.limit", "Limit: {0}", StatusLimitTitle(c)), .. LimitOwners(c).SelectMany(owner => VisibleLimitMoves(c, owner).Select(move => move.Name))];
    }

    internal static MenuCharacter? LimitCharacter(MenuController c, BattleLimitFamily? family)
    {
        if (family is null)
        {
            return null;
        }
        MenuCharacter? owner = LimitOwners(c).FirstOrDefault(source => MenuLimitFamilies.Resolve(source) == family);
        if (owner is null && family == BattleLimitFamily.AngelWing)
        {
            owner = LimitOwners(c).FirstOrDefault(source => MenuLimitFamilies.Resolve(source) == BattleLimitFamily.Combine && (c.IsDemo || source.LimitAvailability.GetValueOrDefault("Angel Wing")));
        }
        return owner ?? (c.IsDemo ? c.Data.Characters.FirstOrDefault(source => MenuLimitFamilies.Resolve(source) == (family == BattleLimitFamily.AngelWing ? BattleLimitFamily.Combine : family)) : null);
    }

    private static IReadOnlyList<MenuEntry> LimitEntries(MenuController c, BattleLimitFamily family, bool learn = false)
    {
        var owner = LimitCharacter(c, family);
        return VisibleLimitMoves(c, owner).Select(move => new MenuEntry(move.Id, !c.IsDemo ? move.Stock.HasValue ? $"{move.Name}   ×{move.Stock}" : move.Name : $"{move.Name}   {(move.Stock.HasValue ? "×" + move.Stock : move.LearningProgress.HasValue ? move.LearningProgress + "%" : move.Learned == true ? "Learned" : move.Learned == false ? "--" : "?")}", move.Description, Action: learn ? new MenuAction("limit-setting", "Learning", owner?.Id ?? "", move.Name) : null)).ToArray();
    }
    private static IReadOnlyList<MenuEntry> AngeloEntries(MenuController c)
    {
        if (c.IsDemo)
        {
            return LimitEntries(c, BattleLimitFamily.Combine, learn: true);
        }
        MenuCharacter? owner = LimitCharacter(c, BattleLimitFamily.Combine);
        if (MenuLimitFamilies.Resolve(owner) != BattleLimitFamily.Combine)
        {
            return [];
        }
        return VisibleLimitMoves(c, owner).Select(move => new MenuEntry(move.Id, move.Name, move.Description, Action: c.Data.SupportedActions.Contains("angelo-learn") && (move.TrainingAvailable == true || move.Learned == true) ? new MenuAction(move.Learned == true ? "angelo-confirm" : "angelo-learn", move.Id, owner?.Id ?? "") : null, Enabled: move.TrainingAvailable == true || move.Learned == true)).ToArray();
    }
    private static IReadOnlyList<string> LimitDetails(MenuController c, BattleLimitFamily family)
    {
        var owner = LimitCharacter(c, family);
        var move = VisibleLimitMoves(c, owner).FirstOrDefault(m => m.Id == c.SelectedEntry?.Id);
        if (!c.IsDemo)
        {
            if (family == BattleLimitFamily.Renzokuken && c.SelectedEntry is { Action.Kind: "limit-setting" } option)
            {
                return [option.Help];
            }
            if (family == BattleLimitFamily.Renzokuken && c.SelectedEntry?.Id is "Auto" or "Indicator")
            {
                return new[] { "Auto", "Indicator" }.Select(setting => c.FormatSystemText("limit.setting.detail", "{0}: {1}", c.LimitSettingLabel(setting), c.LimitToggleText(owner, setting))).ToArray();
            }
            if (move is null)
            {
                return [c.SystemText("status.limit.no-known-techniques", "No known techniques.")];
            }
            List<string> details = [move.Name, move.Description, $"{(owner?.NativeLimitCommand is 5 or 14 ? "Available" : "Learned")}: {(move.Learned.HasValue ? move.Learned.Value ? "Yes" : "No" : "Unavailable")}"];
            if (move.Stock is int stock)
            {
                details.Add(c.FormatSystemText("ui.limitdetails.details.ammo.stock", "Ammo stock: {0}", stock));
            }
            if (family == BattleLimitFamily.Renzokuken && !c.Data.SupportedActions.Contains("limit-setting"))
            {
                foreach (string setting in new[] { "Auto", "Indicator" })
                {
                    details.Add(c.FormatSystemText("limit.setting.detail", "{0}: {1}", c.LimitSettingLabel(setting), c.LimitToggleText(owner, setting)));
                }
            }
            return details;
        }
        return move == null ? [c.SystemText("ui.limitdetails.details.no.learned.move.owner.is.projected", "No learned-move owner is projected."), .. Boundary(c)] : [$"{owner!.Name} · {move.Name}", c.FormatSystemText("ui.limitdetails.details.learned", "Learned: {0}", (move.Learned.HasValue ? move.Learned.Value ? c.SystemText("ui.limitdetails.value.yes", "Yes") : c.SystemText("ui.limitdetails.value.no", "No") : c.SystemText("ui.limitdetails.value.unavailable", "Unavailable"))), c.FormatSystemText("ui.limitdetails.details.progress", "Progress: {0}", (move.LearningProgress.HasValue ? move.LearningProgress + "%" : c.SystemText("ui.limitdetails.value.unavailable", "Unavailable"))), c.FormatSystemText("ui.limitdetails.details.inputs.template", "Inputs: {0}", move.InputSequence), c.FormatSystemText("ui.limitdetails.details.ammo.stock", "Ammo stock: {0}", MenuController.Number(move.Stock)), c.FormatSystemText("ui.limitdetails.details.learning.template", "Learning: {0}", owner.LimitSettings.GetValueOrDefault("Learning", "--")), c.SystemText("ui.limitdetails.details.fixture.state.and.sequences.native.parity.unproved", "Fixture state and sequences; native parity unproved."), .. Boundary(c)];
    }
    private static IReadOnlyList<string> SlotDetails(MenuController c)
    {
        var owner = LimitCharacter(c, BattleLimitFamily.Slot);
        var index = int.TryParse(owner?.LimitSettings.GetValueOrDefault("Preview index"), out var preview) ? preview : 0;
        var spell = owner is { SlotPreview.Count: > 0 } ? owner.SlotPreview[index % owner.SlotPreview.Count] : "Unavailable";
        return [owner?.Name ?? c.SystemText("ui.slotdetails.details.unavailable", "Unavailable"), c.FormatSystemText("ui.slotdetails.details.spell.preview.template", "Spell preview: {0}", spell), c.SystemText("ui.slotdetails.details.select.accepts.the.fixture.preview", "Select accepts the fixture preview."), c.SystemText("ui.slotdetails.details.do.over.cycles.explicit.fixture.choices", "Do Over cycles explicit fixture choices."), c.SystemText("ui.slotdetails.details.native.random.draws.and.battle.casting.unsupported", "Native random draws and battle casting unsupported."), .. Boundary(c)];
    }
    private static MenuAction? PreviewCharacter(MenuController c, string screenId)
    {
        if (!c.IsDemo)
        {
            return null;
        }
        var family = LimitFamilyForScreen(screenId);
        var character = LimitCharacter(c, family);
        return character == null ? null : new MenuAction("select-character", character.Id);
    }
    internal static BattleLimitFamily? LimitFamilyForScreen(string screenId)
    {
        return MenuLimitFamilies.ForScreen(screenId);
    }
}
