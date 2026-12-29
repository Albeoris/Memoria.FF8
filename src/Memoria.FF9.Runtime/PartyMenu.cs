using Memoria.Battle;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public enum PartyPage
{
    Main,
    Character,
    Gear,
    Equipment,
    Inventory,
    Target,
    Status,
    Support,
    Magic,
    MagicTarget,
    Ability,
    Card,
    Order,
    KeyItems,
    KeyItemDetails,
    ItemCommands,
    Arrange,
    ArrangeSource,
    ArrangeTarget,
    EquipCommands,
    Config
}

public enum PartyAction
{
    Equipment,
    Item,
    Status,
    Row,
    Support,
    Magic,
    Card,
    Config
}

internal readonly record struct MenuInput(int Buttons)
{
    internal int Horizontal => ((Buttons & 0x20) >> 5) - ((Buttons & 0x80) >> 7);
    internal int Vertical => ((Buttons & 0x40) >> 6) - ((Buttons & 0x10) >> 4);
    internal bool Confirm => (Buttons & Ff9Session.ConfirmButton) != 0;
    internal bool Cancel => (Buttons & Ff9Session.CancelButton) != 0;

    internal int Move(int cursor, int count) => count == 0 ? 0 : (cursor + count + Vertical) % count;

    internal int MoveGrid(int cursor, int count)
    {
        if (count < 2)
        {
            return 0;
        }
        if (Horizontal != 0)
        {
            return (cursor + count + Horizontal) % count;
        }
        int column = cursor % 2;
        return 2 * Move(cursor / 2, (count + 1 - column) / 2) + column;
    }
}

public sealed partial class PartyMenu : System.Text.Json.Serialization.IJsonOnDeserializing
{
    // Keep serialized enum values independent of the order of the installed command buttons.
    private static readonly PartyAction[] CommandOrder = [PartyAction.Item, PartyAction.Magic, PartyAction.Equipment, PartyAction.Status, PartyAction.Row, PartyAction.Card, PartyAction.Config];
    public static ReadOnlySpan<PartyAction> Commands => CommandOrder;
    public PartyPage Page { get; set; }
    public PartyAction Action { get; set; } = PartyAction.Item;
    public int Character { get; set; }
    public int Slot { get; set; }
    public int Cursor { get; set; }
    public int Target { get; set; }
    public bool AllTargets { get; set; }
    public int StatusSheet { get; set; }
    public bool HelpVisible { get; set; }
    public int Subcommand { get; set; }

    public int CommandIndex => Array.IndexOf(CommandOrder, Action == PartyAction.Support ? PartyAction.Magic : Action);

    private static void PlayMenuSound(Action<FieldSound>? sound, int id)
    {
        sound?.Invoke(FieldSound.MenuEffect(id));
    }

    public static PartyMember[] Members(GameProgress progress)
    {
        return progress.Party.Slots.Where(id => id >= 0).Select(progress.Party.FieldMember).ToArray();
    }

    public bool CanSelect(PartyMember member)
    {
        return !member.IsGuest || Action is PartyAction.Item or PartyAction.Row or PartyAction.Status;
    }

    internal void RefreshMember(GameProgress progress)
    {
        if (Page is PartyPage.EquipCommands or PartyPage.Gear or PartyPage.Equipment or PartyPage.Ability or PartyPage.Magic or PartyPage.MagicTarget or PartyPage.Support && !CanSelect(Members(progress)[Character]))
        {
            Page = PartyPage.Character;
            Cursor = 0;
            AllTargets = false;
        }
    }

    public int[] Choices(PartyCatalog catalog, GameProgress progress)
    {
        if (Page is PartyPage.KeyItems or PartyPage.KeyItemDetails || Page == PartyPage.ItemCommands && Subcommand == 2)
        {
            return progress.ImportantItems.Order().ToArray();
        }
        PartyMember? member = Action == PartyAction.Item ? null : Members(progress)[Character];
        int[] choices = ChoicesFor(catalog, progress, member);
        if (Action == PartyAction.Equipment)
        {
            return choices.Where(id => id != 255).OrderBy(id => catalog.Items[id].Level).ThenBy(id => id).ToArray();
        }
        if (Action == PartyAction.Magic && member is { IsGuest: false })
        {
            // Keep the indices of existing field spells when restoring a saved target selection.
            return [..choices, ..member.Abilities.Where(id => (uint)id < catalog.Abilities.Length && (catalog.Abilities[id].Type & 1) == 0)];
        }
        return choices;
    }

    public int[] ChoicesFor(PartyCatalog catalog, GameProgress progress, PartyMember? selected)
    {
        IEnumerable<int> owned = progress.Inventory.Keys.Where(id => id is >= 0 and < 255 && progress.ItemCount(id) > 0);
        if (Action == PartyAction.Item)
        {
            return owned.ToArray();
        }

        PartyMember member = selected ?? throw new InvalidOperationException("Select a party member.");
        if (member.IsGuest)
        {
            return [];
        }
        if (Action == PartyAction.Magic)
        {
            return member.Abilities.Where(id => (uint)id < catalog.Abilities.Length && (catalog.Abilities[id].Type & 1) != 0).ToArray();
        }
        if (Action == PartyAction.Support)
        {
            return member.Abilities.Where(id => id >= catalog.Abilities.Length).Select(id => id - catalog.Abilities.Length).ToArray();
        }
        int previous = member.Equipment[Slot];
        if (!CanReturn(progress, previous))
        {
            return [];
        }
        IEnumerable<int> candidates = owned.Where(id => id != previous && CanEquip(catalog.Items[id], member, Slot)).Order();
        if (previous != 255 && Slot != 0)
        {
            candidates = candidates.Append(255);
        }
        return candidates.ToArray();
    }

    public static PartyLearning[] EquipmentAbilities(PartyCatalog catalog, PartyMember member, int item)
    {
        if (item == 255)
        {
            return [];
        }

        List<PartyLearning> result = [];
        foreach (int ability in catalog.Items[item].Abilities)
        {
            if (member.Learning(catalog, ability) is { } learning)
            {
                result.Add(learning);
            }
        }
        return result.ToArray();
    }

    internal void Validate(PartyCatalog catalog, GameProgress progress)
    {
        if (!Enum.IsDefined(Page) || !Enum.IsDefined(Action) || (uint)Character >= Members(progress).Length || (uint)Slot >= PartyMember.EquipmentTypes.Length || Cursor < 0)
        {
            throw new InvalidDataException("Invalid party menu selection.");
        }
        if (Subcommand == -1)
        {
            RestoreListSelection(catalog, progress);
        }
        bool valid = Page switch
        {
            PartyPage.EquipCommands => Action == PartyAction.Equipment,
            PartyPage.Gear => Action == PartyAction.Equipment && Subcommand != 1,
            PartyPage.Equipment => Action == PartyAction.Equipment && Subcommand == 0,
            PartyPage.ItemCommands => Action == PartyAction.Item,
            PartyPage.Arrange => Action == PartyAction.Item && Subcommand == 1 && Cursor <= 1,
            PartyPage.ArrangeSource => Action == PartyAction.Item && Subcommand == 1 && Cursor < Choices(catalog, progress).Length,
            PartyPage.ArrangeTarget => Action == PartyAction.Item && Subcommand == 1 && Target >= 0 && Math.Max(Cursor, Target) < Choices(catalog, progress).Length,
            PartyPage.Inventory or PartyPage.Target => Action == PartyAction.Item,
            PartyPage.Status => Action == PartyAction.Status && (uint)StatusSheet <= 6,
            PartyPage.Support => Action == PartyAction.Support,
            PartyPage.Magic => Action == PartyAction.Magic,
            PartyPage.MagicTarget => Action == PartyAction.Magic && (uint)Target < Members(progress).Length,
            PartyPage.Ability => Action is PartyAction.Magic or PartyAction.Support,
            PartyPage.Card => Action == PartyAction.Card && ValidateCard(progress),
            PartyPage.Order => Action == PartyAction.Row && (uint)Target < progress.Party.Slots.Length,
            PartyPage.KeyItems or PartyPage.KeyItemDetails => Action == PartyAction.Item && Cursor < progress.ImportantItems.Count,
            PartyPage.Config => Action == PartyAction.Config && Cursor < ConfigurationRows.Length && Subcommand < 2,
            PartyPage.Character => Action is not (PartyAction.Item or PartyAction.Card or PartyAction.Config),
            _ => true
        };
        if (!valid || (uint)Subcommand > 2 || (Page is PartyPage.Equipment or PartyPage.Inventory or PartyPage.Target or PartyPage.Support or PartyPage.Magic or PartyPage.MagicTarget && Cursor >= Choices(catalog, progress).Length))
        {
            throw new InvalidDataException("Invalid party menu page.");
        }
    }

    internal bool Handle(MenuInput input, Ff9Resources resources, GameProgress progress, int scenario, bool highCost, Action<FieldSound>? sound, PartyConfiguration configuration)
    {
        if (Page == PartyPage.Config)
        {
            HandleConfiguration(input, configuration, sound);
            return true;
        }
        if (Page == PartyPage.Card)
        {
            HandleCard(input, progress, sound);
            return true;
        }
        PartyCatalog catalog = resources.Party;
        if (Page == PartyPage.KeyItemDetails)
        {
            if (input.Confirm || input.Cancel)
            {
                Page = PartyPage.KeyItems;
                PlayMenuSound(sound, 101);
            }
            return true;
        }
        if ((input.Buttons & Ff9Session.SelectButton) != 0 && Page is PartyPage.Main or PartyPage.Character or PartyPage.Order or PartyPage.ItemCommands or PartyPage.Arrange or PartyPage.EquipCommands or PartyPage.Ability)
        {
            HelpVisible = !HelpVisible;
            PlayMenuSound(sound, HelpVisible ? 682 : 101);
            return true;
        }
        if (input.Cancel)
        {
            if (Page == PartyPage.Status && StatusSheet > 0)
            {
                StatusSheet = 0;
                PlayMenuSound(sound, 1047);
                return true;
            }
            PlayMenuSound(sound, 101);
            if (Page == PartyPage.Main)
            {
                configuration.LastCommand = Action;
                return false;
            }
            if (Page is PartyPage.KeyItems or PartyPage.Inventory or PartyPage.Arrange or PartyPage.ArrangeSource)
            {
                Cursor = 0;
            }
            Page = Page switch
            {
                PartyPage.EquipCommands or PartyPage.Status or PartyPage.Ability or PartyPage.Order => PartyPage.Character,
                PartyPage.Gear => PartyPage.EquipCommands,
                PartyPage.Support or PartyPage.Magic => PartyPage.Ability,
                PartyPage.MagicTarget => PartyPage.Magic,
                PartyPage.Equipment => PartyPage.Gear,
                PartyPage.Target => PartyPage.Inventory,
                PartyPage.ArrangeTarget => PartyPage.ArrangeSource,
                PartyPage.Inventory or PartyPage.KeyItems or PartyPage.Arrange or PartyPage.ArrangeSource => PartyPage.ItemCommands,
                _ => PartyPage.Main
            };
            return true;
        }

        PartyMember[] members = Members(progress);
        if (Page is PartyPage.Status or PartyPage.Ability or PartyPage.EquipCommands or PartyPage.Gear && StatusSheet == 0 && (input.Buttons & 0xc00) != 0)
        {
            int direction = (input.Buttons & 0x400) != 0 ? -1 : 1;
            for (int step = 1; step < members.Length; step++)
            {
                int next = (Character + members.Length + direction * step) % members.Length;
                if (CanSelect(members[next]))
                {
                    Character = next;
                    Cursor = 0;
                    PlayMenuSound(sound, 1047);
                    break;
                }
            }
            return true;
        }
        if (Page is PartyPage.Ability or PartyPage.EquipCommands && (input.Buttons & Ff9Session.SpecialButton) != 0)
        {
            Action = Page == PartyPage.Ability ? PartyAction.Equipment : PartyAction.Magic;
            Page = Action == PartyAction.Equipment ? PartyPage.EquipCommands : PartyPage.Ability;
            Subcommand = 0;
            Cursor = 0;
            Slot = 0;
            PlayMenuSound(sound, 103);
            return true;
        }
        var previous = (Page, Action, Character, Slot, Cursor, Target, AllTargets, Subcommand);
        int cue = 0;
        switch (Page)
        {
            case PartyPage.Main:
                if (input.Vertical != 0)
                {
                    Action = Commands[input.Move(CommandIndex, Commands.Length)];
                }
                if (input.Confirm)
                {
                    Character = 0;
                    Cursor = 0;
                    Subcommand = 0;
                    Page = Action switch
                    {
                        PartyAction.Card => PartyPage.Card,
                        PartyAction.Config => PartyPage.Config,
                        PartyAction.Item => PartyPage.ItemCommands,
                        _ => PartyPage.Character
                    };
                    if (Page == PartyPage.Card)
                    {
                        OpenCard(resources, progress, sound);
                        return true;
                    }
                }
                break;
            case PartyPage.Character:
                Character = input.Move(Character, members.Length);
                if (input.Confirm && CanSelect(members[Character]))
                {
                    if (Action == PartyAction.Row)
                    {
                        Target = Array.IndexOf(progress.Party.Slots, members[Character].Slot);
                        Page = PartyPage.Order;
                        break;
                    }
                    if (Action is PartyAction.Support or PartyAction.Magic)
                    {
                        Page = PartyPage.Ability;
                        Cursor = 0;
                        break;
                    }
                    Slot = 0;
                    Subcommand = 0;
                    StatusSheet = 0;
                    Page = Action == PartyAction.Status ? PartyPage.Status : PartyPage.EquipCommands;
                }
                break;
            case PartyPage.Order:
            {
                int[] slots = progress.Party.Slots;
                Target = input.Move(Target, slots.Length);
                if (input.Confirm)
                {
                    int source = Array.IndexOf(slots, members[Character].Slot);
                    if (source == Target)
                    {
                        ToggleRow(progress.Party.Members[slots[source]]);
                    }
                    else
                    {
                        (slots[source], slots[Target]) = (slots[Target], slots[source]);
                        Character = slots.Take(Target).Count(slot => slot >= 0);
                    }
                    Page = PartyPage.Character;
                }
                break;
            }
            case PartyPage.Status:
                if (input.Confirm && !members[Character].IsGuest)
                {
                    StatusSheet = (StatusSheet + 1) % 7;
                    cue = 1047;
                }
                else if (StatusSheet == 0 && input.Vertical != 0 && members.Length > 1)
                {
                    Character = input.Move(Character, members.Length);
                    cue = 1047;
                }
                break;
            case PartyPage.Ability:
                if (input.Horizontal != 0)
                {
                    Action = Action == PartyAction.Magic ? PartyAction.Support : PartyAction.Magic;
                    Cursor = 0;
                }
                if (input.Confirm && Choices(catalog, progress).Length > 0)
                {
                    Cursor = 0;
                    Page = Action == PartyAction.Support ? PartyPage.Support : PartyPage.Magic;
                }
                break;
            case PartyPage.Magic:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.MoveGrid(Cursor, options.Length);
                if (input.Confirm && FieldMagic.CanCast(members[Character], catalog.Abilities[options[Cursor]], highCost))
                {
                    Target = 0;
                    AllTargets = false;
                    Page = PartyPage.MagicTarget;
                }
                break;
            }
            case PartyPage.MagicTarget:
            {
                var spell = catalog.Abilities[Choices(catalog, progress)[Cursor]];
                if ((input.Buttons & (0xc00 | Ff9Session.SpecialButton)) != 0 && FieldMagic.CanSplit(spell))
                {
                    AllTargets = !AllTargets;
                }
                if (!AllTargets)
                {
                    Target = input.Move(Target, members.Length);
                }
                PartyMember caster = members[Character];
                if (input.Confirm && FieldMagic.Cast(catalog, progress, caster, spell, members, Target, AllTargets, highCost))
                {
                    cue = 106;
                    if (!FieldMagic.CanCast(caster, spell, highCost))
                    {
                        Page = PartyPage.Magic;
                        AllTargets = false;
                    }
                }
                break;
            }
            case PartyPage.Support:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.MoveGrid(Cursor, options.Length);
                if (input.Confirm)
                {
                    cue = members[Character].ToggleSupport(catalog, (SupportAbility)options[Cursor]) ? 107 : 102;
                }
                break;
            }
            case PartyPage.EquipCommands:
                Subcommand = (Subcommand + 3 + input.Horizontal) % 3;
                if (input.Confirm)
                {
                    if (Subcommand == 1)
                    {
                        Optimize(catalog, progress, members[Character], scenario);
                        cue = 107;
                    }
                    else
                    {
                        Page = PartyPage.Gear;
                    }
                }
                break;
            case PartyPage.Gear:
                Slot = input.Move(Slot, PartyMember.EquipmentTypes.Length);
                if (input.Confirm && Subcommand == 2)
                {
                    if (CanRemove(progress, members[Character]))
                    {
                        Equip(catalog, progress, members[Character], 255, scenario);
                        cue = 107;
                    }
                }
                else if (input.Confirm && Choices(catalog, progress).Length > 0)
                {
                    Cursor = 0;
                    Page = PartyPage.Equipment;
                }
                break;
            case PartyPage.Equipment:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.Move(Cursor, options.Length);
                if (input.Confirm)
                {
                    Equip(catalog, progress, members[Character], options[Cursor], scenario);
                    Page = PartyPage.Gear;
                    cue = 107;
                }
                break;
            }
            case PartyPage.ItemCommands:
            case PartyPage.Arrange:
            case PartyPage.ArrangeSource:
            case PartyPage.ArrangeTarget:
                HandleItemCommands(input, catalog, progress);
                break;
            case PartyPage.Inventory:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.MoveGrid(Cursor, options.Length);
                if ((input.Buttons & Ff9Session.SpecialButton) != 0 && progress.ImportantItems.Count > 0)
                {
                    Subcommand = 2;
                    Page = PartyPage.KeyItems;
                    Cursor = 0;
                }
                else if (input.Confirm && IsFieldItem(options[Cursor], catalog))
                {
                    Page = PartyPage.Target;
                }
                break;
            }
            case PartyPage.KeyItems:
                Cursor = input.MoveGrid(Cursor, progress.ImportantItems.Count);
                if (input.Confirm)
                {
                    Page = PartyPage.KeyItemDetails;
                }
                else if ((input.Buttons & Ff9Session.SpecialButton) != 0 && progress.Inventory.Values.Any(count => count > 0))
                {
                    Subcommand = 0;
                    Cursor = 0;
                    Page = PartyPage.Inventory;
                }
                break;
            case PartyPage.Target:
                Character = input.Move(Character, members.Length);
                if (input.Confirm)
                {
                    int id = Choices(catalog, progress)[Cursor];
                    if (TryUseOwnedItem(id, catalog, progress, members[Character]))
                    {
                        cue = 106;
                        if (progress.ItemCount(id) == 0)
                        {
                            int count = Choices(catalog, progress).Length;
                            Cursor = Math.Max(0, Math.Min(Cursor, count - 1));
                            Page = count == 0 ? PartyPage.ItemCommands : PartyPage.Inventory;
                        }
                    }
                }
                break;
        }
        if (cue != 0)
        {
            PlayMenuSound(sound, cue);
        }
        else if (input.Confirm)
        {
            PlayMenuSound(sound, previous.Page != Page ? 103 : 102);
        }
        else if (previous != (Page, Action, Character, Slot, Cursor, Target, AllTargets, Subcommand))
        {
            PlayMenuSound(sound, 103);
        }
        return true;
    }

    public static bool IsFieldItem(int id, PartyCatalog catalog)
    {
        int index = id - (catalog.Items.Length - catalog.ItemEffects.Length);
        return (uint)index < catalog.ItemEffects.Length && (catalog.Items[id].Type & 1) != 0 && catalog.ItemEffects[index].Program is 62 or 69 or 70 or 71 or 72 or 73;
    }

    public static bool CanUseItem(int id, PartyCatalog catalog, PartyMember member)
    {
        return ApplicableItem(id, catalog, member) != null;
    }

    private static ItemEffect? ApplicableItem(int id, PartyCatalog catalog, PartyMember member)
    {
        return ApplicableItem(id, catalog, FieldMagic.ReadTarget(member), member.Status);
    }

    private static ItemEffect? ApplicableItem(int id, PartyCatalog catalog, RecoveryTarget target, int status)
    {
        int index = id - (catalog.Items.Length - catalog.ItemEffects.Length);
        if (!IsFieldItem(id, catalog))
        {
            return null;
        }
        ItemEffect effect = catalog.ItemEffects[index];
        bool applicable = effect.Program switch
        {
            69 => target.MissingHp && effect.Power > 0,
            70 => target.MissingMp && effect.Power > 0,
            71 => target.MissingHp || target.MissingMp,
            72 => target.CanRevive,
            62 or 73 => (status & (int)effect.Status) != 0,
            _ => false
        };
        return applicable ? effect : null;
    }

    private static (int Hp, int Mp) Recovery(ItemEffect effect, GameProgress progress, RecoveryTarget target)
    {
        return effect.Program switch
        {
            69 => (Math.Min(target.MaxHp, target.Hp + 10 * effect.Power), target.Mp),
            70 => (target.Hp, Math.Min(target.MaxMp, target.Mp + 10 * effect.Power)),
            71 => (target.MaxHp, target.MaxMp),
            72 => (Math.Min(target.MaxHp, 1 + progress.Random.Byte() % 10), target.Mp),
            _ => throw new InvalidOperationException("The selected item does not restore HP or MP.")
        };
    }

    private static bool UseItem(int id, PartyCatalog catalog, GameProgress progress, PartyMember member)
    {
        if (ApplicableItem(id, catalog, member) is not { } effect)
        {
            return false;
        }
        if (effect.Program is 62 or 73)
        {
            progress.Party.SetFieldVitals(member.Slot, clearStatus: (int)effect.Status);
        }
        else
        {
            (int hp, int mp) = Recovery(effect, progress, FieldMagic.ReadTarget(member));
            progress.Party.SetFieldVitals(member.Slot, hp, mp);
        }
        return true;
    }
}
