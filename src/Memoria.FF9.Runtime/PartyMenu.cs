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
    MagicTarget
}

public enum PartyAction
{
    Equipment,
    Item,
    Status,
    Row,
    Support,
    Magic
}

internal readonly record struct MenuInput(int Buttons)
{
    internal int Horizontal => ((Buttons & 0x20) >> 5) - ((Buttons & 0x80) >> 7);
    internal int Vertical => ((Buttons & 0x40) >> 6) - ((Buttons & 0x10) >> 4);
    internal bool Confirm => (Buttons & Ff9Session.ConfirmButton) != 0;
    internal bool Cancel => (Buttons & Ff9Session.CancelButton) != 0;

    internal int Move(int cursor, int count) => count == 0 ? 0 : (cursor + count + Vertical) % count;
}

public sealed class PartyMenu
{
    public PartyPage Page { get; set; }
    public PartyAction Action { get; set; }
    public int Character { get; set; }
    public int Slot { get; set; }
    public int Cursor { get; set; }
    public int Target { get; set; }
    public bool AllTargets { get; set; }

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
        if (Page is PartyPage.Gear or PartyPage.Equipment or PartyPage.Magic or PartyPage.MagicTarget or PartyPage.Support && !CanSelect(Members(progress)[Character]))
        {
            Page = PartyPage.Character;
            Cursor = 0;
            AllTargets = false;
        }
    }

    public int[] Choices(PartyCatalog catalog, GameProgress progress)
    {
        IEnumerable<int> owned = progress.Inventory.Keys.Where(id => id is >= 0 and < 255 && progress.ItemCount(id) > 0);
        if (Action == PartyAction.Item)
        {
            return owned.OrderBy(id => catalog.Items[id].Sort).ThenBy(id => id).ToArray();
        }

        PartyMember member = Members(progress)[Character];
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
        int type = PartyMember.EquipmentTypes[Slot];
        int equip = 0x800 >> member.CharacterId;
        int previous = member.Equipment[Slot];
        if (previous != 255 && progress.ItemCount(previous) >= 99)
        {
            return [];
        }
        IEnumerable<int> candidates = owned.Where(id => id != previous && (catalog.Items[id].Type & type) != 0 && (catalog.Items[id].EquipMask & equip) != 0).Order();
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
        bool valid = Page switch
        {
            PartyPage.Gear or PartyPage.Equipment => Action == PartyAction.Equipment,
            PartyPage.Inventory or PartyPage.Target => Action == PartyAction.Item,
            PartyPage.Status => Action == PartyAction.Status,
            PartyPage.Support => Action == PartyAction.Support,
            PartyPage.Magic => Action == PartyAction.Magic,
            PartyPage.MagicTarget => Action == PartyAction.Magic && (uint)Target < Members(progress).Length,
            PartyPage.Character => Action != PartyAction.Item,
            _ => true
        };
        if (!valid || (Page is PartyPage.Equipment or PartyPage.Inventory or PartyPage.Target or PartyPage.Support or PartyPage.Magic or PartyPage.MagicTarget && Cursor >= Choices(catalog, progress).Length))
        {
            throw new InvalidDataException("Invalid party menu page.");
        }
    }

    internal bool Handle(MenuInput input, PartyCatalog catalog, GameProgress progress, int scenario, bool highCost)
    {
        if (input.Cancel)
        {
            if (Page == PartyPage.Main)
            {
                return false;
            }
            Page = Page switch
            {
                PartyPage.Gear or PartyPage.Status or PartyPage.Support or PartyPage.Magic => PartyPage.Character,
                PartyPage.MagicTarget => PartyPage.Magic,
                PartyPage.Equipment => PartyPage.Gear,
                PartyPage.Target => PartyPage.Inventory,
                _ => PartyPage.Main
            };
            return true;
        }

        PartyMember[] members = Members(progress);
        switch (Page)
        {
            case PartyPage.Main:
                Action = (PartyAction)input.Move((int)Action, (int)PartyAction.Magic + 1);
                if (input.Confirm && (Action != PartyAction.Item || Choices(catalog, progress).Length > 0))
                {
                    Character = 0;
                    Cursor = 0;
                    Page = Action == PartyAction.Item ? PartyPage.Inventory : PartyPage.Character;
                }
                break;
            case PartyPage.Character:
                Character = input.Move(Character, members.Length);
                if (input.Confirm && CanSelect(members[Character]))
                {
                    if (Action == PartyAction.Row)
                    {
                        progress.Party.Members[members[Character].Slot].Row ^= 1;
                        break;
                    }
                    if (Action is PartyAction.Support or PartyAction.Magic)
                    {
                        if (Choices(catalog, progress).Length > 0)
                        {
                            Page = Action == PartyAction.Support ? PartyPage.Support : PartyPage.Magic;
                            Cursor = 0;
                        }
                        break;
                    }
                    Slot = 0;
                    Page = Action == PartyAction.Status ? PartyPage.Status : PartyPage.Gear;
                }
                break;
            case PartyPage.Status:
                Character = input.Move(Character, members.Length);
                break;
            case PartyPage.Magic:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.Move(Cursor, options.Length);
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
                if (input.Confirm && FieldMagic.Cast(catalog, progress, caster, spell, members, Target, AllTargets, highCost) && !FieldMagic.CanCast(caster, spell, highCost))
                {
                    Page = PartyPage.Magic;
                    AllTargets = false;
                }
                break;
            }
            case PartyPage.Support:
            {
                int[] options = Choices(catalog, progress);
                Cursor = input.Move(Cursor, options.Length);
                if (input.Confirm)
                {
                    members[Character].ToggleSupport(catalog, (SupportAbility)options[Cursor]);
                }
                break;
            }
            case PartyPage.Gear:
                Slot = input.Move(Slot, PartyMember.EquipmentTypes.Length);
                if (input.Confirm && Choices(catalog, progress).Length > 0)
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
                    PartyMember member = members[Character];
                    int previous = member.Equipment[Slot];
                    int next = options[Cursor];
                    if (next != 255)
                    {
                        progress.RemoveItem(next, 1);
                    }
                    if (previous != 255)
                    {
                        progress.AddItem(previous, 1);
                    }
                    member.Equipment[Slot] = next;
                    member.Update(catalog, initialize: false, rebuild: false, scenario);
                    Page = PartyPage.Gear;
                }
                break;
            }
            case PartyPage.Inventory:
                Cursor = input.Move(Cursor, Choices(catalog, progress).Length);
                if (input.Confirm)
                {
                    Page = PartyPage.Target;
                }
                break;
            case PartyPage.Target:
                Character = input.Move(Character, members.Length);
                if (input.Confirm)
                {
                    int id = Choices(catalog, progress)[Cursor];
                    if (UseItem(id, catalog, progress, members[Character]))
                    {
                        progress.RemoveItem(id, 1);
                        if (progress.ItemCount(id) == 0)
                        {
                            int count = Choices(catalog, progress).Length;
                            Cursor = Math.Max(0, Math.Min(Cursor, count - 1));
                            Page = count == 0 ? PartyPage.Main : PartyPage.Inventory;
                        }
                    }
                }
                break;
        }
        return true;
    }

    public static bool CanUseItem(int id, PartyCatalog catalog, PartyMember member)
    {
        return ApplicableItem(id, catalog, member) != null;
    }

    private static ItemEffect? ApplicableItem(int id, PartyCatalog catalog, PartyMember member)
    {
        int index = id - (catalog.Items.Length - catalog.ItemEffects.Length);
        if ((uint)index >= catalog.ItemEffects.Length || (catalog.Items[id].Type & 1) == 0)
        {
            return null;
        }
        ItemEffect effect = catalog.ItemEffects[index];
        bool applicable = effect.Program switch
        {
            69 => FieldMagic.CanRecover(member) && member.Hp < member.MaxHp,
            70 => FieldMagic.CanRecover(member) && member.Mp < member.MaxMp,
            71 => FieldMagic.CanRecover(member) && (member.Hp < member.MaxHp || member.Mp < member.MaxMp),
            72 => FieldMagic.CanRevive(member),
            62 or 73 => (member.Status & (int)effect.Status) != 0,
            _ => false
        };
        return applicable ? effect : null;
    }

    private static bool UseItem(int id, PartyCatalog catalog, GameProgress progress, PartyMember member)
    {
        if (ApplicableItem(id, catalog, member) is not { } effect)
        {
            return false;
        }
        switch (effect.Program)
        {
            case 69:
                progress.Party.SetFieldVitals(member.Slot, hp: member.Hp + 10 * effect.Power);
                return true;
            case 70:
                progress.Party.SetFieldVitals(member.Slot, mp: member.Mp + 10 * effect.Power);
                return true;
            case 71:
                progress.Party.SetFieldVitals(member.Slot, hp: member.MaxHp, mp: member.MaxMp);
                return true;
            case 72:
                progress.Party.SetFieldVitals(member.Slot, hp: 1 + progress.Random.Byte() % 10);
                return true;
            case 62 or 73:
                progress.Party.SetFieldVitals(member.Slot, clearStatus: (int)effect.Status);
                return true;
            default:
                return false;
        }
    }
}
