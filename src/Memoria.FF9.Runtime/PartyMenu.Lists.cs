using System.Text.Json.Serialization;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class Ff9Session
{
    public bool FieldMagicSealed => Machine.Globals[227] != 0;

    internal bool TryCallChocobo()
    {
        if (World == null || Machine.Globals[191] == 0 || Machine.Globals[181] != 0 ||
            WorldPosition?.Terrain.Topography is not (3 or 18 or 21 or 22 or 28) || Actor(Machine.ControlId).Index is not (1 or 2))
        {
            return false;
        }
        Machine.Globals[181] = 1;
        return true;
    }
}

public sealed partial class PartyMenu
{
    private const int ItemPageSize = 16;
    private const int AbilityPageSize = 12;

    internal sealed class ListSelection
    {
        public int Item { get; set; }
        public int KeyItem { get; set; }
        public int Magic { get; set; } = -1;
        public int Support { get; set; } = -1;
        public HashSet<int> SpentItems { get; set; } = [];
    }

    [JsonInclude]
    internal ListSelection Lists { get; set; } = new();

    private bool HasSelection(int[] cells)
    {
        return (uint)Cursor < cells.Length && cells[Cursor] >= 0;
    }

    private static int MoveCell(MenuInput input, int cursor, int count, int pageSize)
    {
        return (input.Buttons & 0xc00) != 0 ? input.MovePage(cursor, count, pageSize) : input.MoveGrid(cursor, count);
    }

    private void RememberListSelection()
    {
        switch (Page)
        {
            case PartyPage.Ability:
                Action = PartyAction.Magic;
                Lists = new();
                Cursor = 0;
                break;
            case PartyPage.ItemCommands:
                Lists = new();
                Cursor = 0;
                break;
            case PartyPage.Magic:
                Lists.Magic = Cursor;
                Cursor = 0;
                break;
            case PartyPage.Support:
                Lists.Support = Cursor;
                Cursor = 0;
                break;
            case PartyPage.MagicTarget:
                AllTargets = false;
                break;
            case PartyPage.Inventory:
            case PartyPage.ArrangeSource:
                Lists.Item = Cursor;
                Cursor = 0;
                break;
            case PartyPage.KeyItems:
                Lists.KeyItem = Cursor;
                Cursor = 0;
                break;
            case PartyPage.Arrange:
                Cursor = 0;
                break;
            case PartyPage.ArrangeTarget:
                Cursor = Target;
                break;
        }
    }

    // Unknown abilities still occupy their original cells. Explicit grants outside a preset follow its rows.
    private static int[] AbilityCells(PartyCatalog catalog, PartyMember member, bool magic)
    {
        int split = catalog.Abilities.Length;
        PartyAbility[] preset = catalog.Learnable.ElementAtOrDefault(member.MenuType) ?? [];
        IEnumerable<int> ids = preset.Select(skill => skill.Id).Union(member.Abilities);
        List<int> cells = [];
        foreach (int id in ids)
        {
            if (id == 0 || (id < split) != magic)
            {
                continue;
            }
            int cell = magic ? id : id - split;
            cells.Add(!member.UsesAbilityPoints || member.Abilities.Contains(id) ? cell : -1);
        }
        return cells.ToArray();
    }

    public static bool CanOpenAbility(PartyCatalog catalog, PartyMember member, bool magic, bool magicSealed)
    {
        bool available = magic ? !magicSealed && member.Hp > 0 && (member.Status & 9) == 0 : member.UsesAbilityPoints;
        return !member.IsGuest && available && AbilityCells(catalog, member, magic).Length != 0;
    }

    private int AbilityCursor(PartyCatalog catalog, PartyMember member, bool highCost)
    {
        bool magic = Action == PartyAction.Magic;
        int[] cells = AbilityCells(catalog, member, magic);
        int remembered = magic ? Lists.Magic : Lists.Support;
        if ((uint)remembered < cells.Length)
        {
            return remembered;
        }
        int first = Array.FindIndex(cells, id => id >= 0 && (magic
            ? FieldMagic.CanCast(member, catalog.Abilities[id], highCost)
            : member.HasSupport((SupportAbility)id) || catalog.Support[id].Cost <= member.Capacity));
        return Math.Max(0, first);
    }

    private void RestoreAbilitySelection(PartyCatalog catalog, GameProgress progress)
    {
        PartyMember member = Members(progress)[Character];
        int[] old = ChoicesFor(catalog, progress, member);
        if (Action == PartyAction.Magic)
        {
            old = [..old, ..member.Abilities.Where(id => (uint)id < catalog.Abilities.Length && (catalog.Abilities[id].Type & 1) == 0)];
        }
        if ((uint)Cursor >= old.Length)
        {
            throw new InvalidDataException("Invalid saved ability selection.");
        }
        Cursor = Array.IndexOf(Choices(catalog, progress), old[Cursor]);
        if (Cursor < 0)
        {
            throw new InvalidDataException("The selected ability is missing from this character's abilities.");
        }
    }
}
