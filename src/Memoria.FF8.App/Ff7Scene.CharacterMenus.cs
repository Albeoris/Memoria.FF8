using System.Globalization;
using Memoria.FF7.Formats;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Ui;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private const string NativeMenuCharacterPrefix = "ff7-character/";
    private int selectedNativeMenuCharacter;

    private void RegisterNativeCharacterMenus(MenuController menu)
    {
        RegisterStatusMenu(menu, character => ReadCharacterSheet(character));
        AddCharacterMenu("magic", "Magic", "ff7.magic.select", "View spell costs or choose a recovery spell.", ReadNativeFieldMagic, BuildNativeFieldMagic);
        RegisterNativeEquipmentMenu(menu);
        AddCharacterMenu("order", "Order", "ff7.order.select", "Choose the first party member.", ReadNativeOrder, (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection(NativeMenuMember(controller, selectedNativeMenuCharacter).Id)), includeGuests: true);
        AddCharacterMenu("limit", "Limit", "ff7.menu.limit.help", "View learned Limits or change the active level.", ReadNativeLimit, BuildNativeLimits, includeFlashbackAliases: false);
        RegisterNativeLimitMenu(menu);
        menu.Register(new()
        {
            Id = "ff7-phs",
            Title = "PHS",
            TitleText = controller => controller.SystemText("ff7.menu.phs", "PHS"),
            Help = "Choose the active member to replace.",
            HelpText = controller => controller.SystemText("ff7.phs.active", "Choose the active member to replace."),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection()),
            Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
            {
                int id = NativeMenuCharacterId(character.Id);
                bool locked = Ff7NativeCharacterIdentity.IsFlashbackAlias(id) || IsPartyMemberLocked(id);
                return new MenuEntry(character.Id, character.Name, locked ? controller.SystemText("ff7.phs.locked", "Locked by the current story.") : controller.SystemText("ff7.phs.reserve", "Choose a reserve member."), Action: new("ff7-character-menu-select", character.Id, Value: "ff7-phs-reserve"), Enabled: !locked);
            }).ToArray()
        });
        menu.Register(new()
        {
            Id = "ff7-phs-reserve",
            Title = "PHS",
            TitleText = controller => controller.SystemText("ff7.menu.phs", "PHS"),
            Help = "Choose a reserve member.",
            HelpText = controller => controller.SystemText("ff7.phs.reserve", "Choose a reserve member."),
            BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7ReserveSelection(NativeMenuMember(controller, selectedNativeMenuCharacter))),
            Entries = controller => controller.Data.Characters.Where(character => !character.InParty).Select(character =>
            {
                int id = NativeMenuCharacterId(character.Id);
                bool locked = IsPartyMemberLocked(id);
                bool duplicate = ConflictsWithActiveGuest(id);
                string help = locked ? controller.SystemText("ff7.phs.locked", "Locked by the current story.") : duplicate ? controller.SystemText("ff7.phs.duplicate", "This FFVIII guest already occupies another party slot.") : controller.SystemText("ff7.phs.replace", "Bring this member into the active party.");
                return new MenuEntry(character.Id, character.Name, help, Action: new("ff7-phs-apply", character.Id), Enabled: !locked && !duplicate);
            }).ToArray()
        });

        void AddCharacterMenu(string command, string title, string helpId, string help, Func<MenuController, Ff7CharacterState, IReadOnlyList<MenuEntry>> details, Action<MenuController, UiPanel> buildDetails, bool includeGuests = false, bool includeFlashbackAliases = true)
        {
            string id = "ff7-" + command;
            string destination = id + "-character";
            string ReadTitle(MenuController controller) => controller.SystemText("ff7.menu." + command, title);
            string ReadHelp(MenuController controller) => controller.SystemText(helpId, help);
            menu.Register(new()
            {
                Id = id,
                Title = title,
                TitleText = ReadTitle,
                Help = "Choose a party member.",
                HelpText = controller => controller.SystemText("ff7.equip.choose-character.help", "Choose a party member."),
                BuildContent = (controller, panel) => panel.Children.Add(controller.BuildFf7PartySelection()),
                Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
                {
                    int story = NativeMenuCharacterId(character.Id);
                    bool guest = IsGuestStoryCharacter(story);
                    bool unavailableAlias = !includeFlashbackAliases && Ff7NativeCharacterIdentity.IsFlashbackAlias(story);
                    string detail = unavailableAlias ? controller.SystemText("ff7.limit.unavailable", "Limits are unavailable for this party member.") : guest && !includeGuests ? controller.SystemText("ff7.menu.guest", "Use the Final Fantasy VIII page for this guest.") : ReadHelp(controller);
                    return new MenuEntry(character.Id, character.Name, detail, Action: new("ff7-character-menu-select", character.Id, Value: destination), Enabled: !unavailableAlias && (includeGuests || !guest));
                }).ToArray()
            });
            menu.Register(new()
            {
                Id = destination,
                Title = title,
                TitleText = ReadTitle,
                Help = help,
                HelpText = ReadHelp,
                BuildContent = buildDetails,
                Entries = controller => Ff7NativeCharacterIdentity.ActiveRecord(Session!.Progress, selectedNativeMenuCharacter) is { } character ? details(controller, character) : []
            });
        }
    }

    internal static void RegisterStatusMenu(MenuController menu, Func<MenuCharacter, Ff7CharacterSheet?> readSheet)
    {
        menu.Register(new()
        {
            Id = "ff7-status",
            Title = "Status",
            TitleText = controller => controller.SystemText("ff7.sheet.status", "Status"),
            Help = "Choose a party member to view their status.",
            HelpText = controller => controller.SystemText("ff7.sheet.choose-character.help", "Choose a party member to view their status."),
            BuildContent = (controller, panel) =>
            {
                MenuCharacter? selected = SelectedNativeMenuMember(controller);
                Ff7CharacterSheet? sheet = selected is null ? null : readSheet(selected);
                panel.Children.Add(controller.BuildFf7CharacterSheet(sheet));
            },
            Entries = controller => controller.Data.Characters.Where(character => character.InParty).Select(character =>
            {
                string help = string.Join("   ", new[] { controller.Ff7SheetMagicPoints(character), controller.Ff7SheetExperience(character) }.OfType<string>());
                return new MenuEntry(character.Id, controller.Ff7SheetCharacterName(character), help.Length > 0 ? help : controller.CurrentScreen.Help);
            }).ToArray(),
            Details = controller =>
            {
                MenuCharacter? character = SelectedNativeMenuMember(controller);
                if (character is null)
                {
                    return [];
                }
                return controller.Ff7SheetReadouts(character, readSheet(character)?.MaximumHp);
            }
        });
    }

    private static MenuCharacter? SelectedNativeMenuMember(MenuController controller)
    {
        string? selected = controller.SelectedEntry?.Id;
        return controller.Data.Characters.FirstOrDefault(character => character.Id == selected && character.InParty);
    }

    private static MenuCharacter NativeMenuMember(MenuController controller, int id)
    {
        return controller.Data.Characters.Single(member => member.InParty && NativeMenuCharacterId(member.Id) == id);
    }

    private void BuildNativeFieldMagic(MenuController menu, UiPanel panel)
    {
        MenuCharacter caster = NativeMenuMember(menu, selectedNativeMenuCharacter);
        IReadOnlyList<Ff7BattleSpell> spells = Session!.ReadFieldMagic(selectedNativeMenuCharacter);
        string? selectedId = menu.SelectedEntry?.Id;
        Ff7BattleSpell? selected = spells.FirstOrDefault(spell => $"spell-{spell.AttackId}" == selectedId);
        string description = selected is null ? "" : Ff7BattleText.Plain(installation.KernelText.ReadSection(1).ElementAtOrDefault(selected.AttackId) ?? "");
        panel.Children.Add(menu.BuildFf7Magic(caster, spells.Select(spell => (BattleSpellName(spell.AttackId), spell.Attack.CastingCost)).ToArray(), description));
    }

    private IReadOnlyList<MenuEntry> ReadNativeOrder(MenuController menu, Ff7CharacterState _)
        => ReadNativeOrderEntries(menu.Data.Characters, Session!.Progress, selectedNativeMenuCharacter, menu.SystemText);

    internal static IReadOnlyList<MenuEntry> ReadNativeOrderEntries(IEnumerable<MenuCharacter> characters, Ff7Progress progress, int selectedCharacter, Func<string, string, string>? text = null)
    {
        text ??= static (_, original) => original;
        return characters.Where(character => character.InParty).Select(character =>
        {
            int id = NativeMenuCharacterId(character.Id);
            bool same = id == selectedCharacter;
            string row = (Ff7NativeCharacterIdentity.ActiveRecord(progress, id)!.NativeRecord[32] & 1) == 0 ? text("ff7.sheet.back", "Back") : text("ff7.sheet.front", "Front");
            string help = !same ? text("ff7.order.swap", "Swap the two party slots.") : text("ff7.order.row", "Switch this character's front/back row.");
            return new MenuEntry(character.Id, $"{character.Name}   {row}", help, Action: new("ff7-order-apply", character.Id));
        }).ToArray();
    }

    private bool IsGuestStoryCharacter(int id) => Session?.GuestFieldVitals?.StoryCharacters.Contains(id) == true;

    private bool IsPartyMemberLocked(int id) => (Session!.Progress.LockedCharacters & (1 << id)) != 0;

    private bool ConflictsWithActiveGuest(int reserve)
    {
        CharacterAppearanceMapping[] mappings = envelope.MappingsFor(SessionGame.Ff7);
        CharacterAppearanceMapping? mapping = mappings.SingleOrDefault(candidate => candidate.StoryCharacter == reserve);
        return mapping is not null && envelope.HasWorld(mapping.AppearanceGame) && mappings.Any(candidate => candidate.StoryCharacter != selectedNativeMenuCharacter && Session!.Progress.Party.Contains(candidate.StoryCharacter) && candidate.AppearanceGame == mapping.AppearanceGame && candidate.AppearanceCharacter == mapping.AppearanceCharacter);
    }

    private static int NativeMenuCharacterId(string id) => int.Parse(id.AsSpan(NativeMenuCharacterPrefix.Length), CultureInfo.InvariantCulture);

    private bool ApplyNativeCharacterMenuAction(MenuAction action)
    {
        if (action.Kind == "ff7-character-menu-select")
        {
            if (!action.SubjectId.StartsWith(NativeMenuCharacterPrefix, StringComparison.Ordinal) ||
                !int.TryParse(action.SubjectId.AsSpan(NativeMenuCharacterPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int story))
            {
                playerMenu!.SetActionSound(MenuSound.Error);
                return true;
            }
            if (action.Value.StartsWith("ff7-equip", StringComparison.Ordinal) &&
                (action.Value != "ff7-equip-character" || playerMenu!.ScreenId != "ff7-equip" || !CanEditNativeEquipment(story)))
            {
                playerMenu!.SetActionSound(MenuSound.Error);
                return true;
            }
            selectedNativeMenuCharacter = story;
            playerMenu!.Push(action.Value);
            return true;
        }
        if (action.Kind == "ff7-order-apply")
        {
            if (Session!.TryChangeMenuOrder(selectedNativeMenuCharacter, NativeMenuCharacterId(action.SubjectId)))
            {
                playerMenu!.InvalidateLiveData();
                playerMenu.BackCore(playSound: false);
            }
            return true;
        }
        if (action.Kind == "ff7-phs-apply")
        {
            int reserve = NativeMenuCharacterId(action.SubjectId);
            if (!ConflictsWithActiveGuest(reserve) && Session!.TryReplaceMenuPartyMember(selectedNativeMenuCharacter, reserve))
            {
                Session.PublishNativeMenuPartyStatistics();
                playerMenu!.InvalidateLiveData();
                playerMenu.BackCore(playSound: false);
            }
            return true;
        }
        return ApplyNativeEquipmentMenuAction(action) || ApplyNativeLimitMenuAction(action);
    }
}
