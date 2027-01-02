using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public string CharacterName(Ff9Resources resources, PartyMember member)
    {
        return Names.GetValueOrDefault(member.Slot, resources.Catalog.CharacterNames[member.MenuType]);
    }
}

public sealed class PartyState
{
    public PartyMember[] Members { get; set; } = [];
    public int[] Slots { get; set; } = [0, -1, -1, -1];
    internal IBattleGuestProvider? Guests { get; set; }

    /// <summary>Reads the current occupant of a roster slot. Members retains the original IX story records for serialization.</summary>
    public PartyMember FieldMember(int slot)
    {
        PartyMember story = Members[slot];
        if (Guests?.FieldMember(slot) is not { } visitor)
        {
            return story;
        }
        if (visitor == story)
        {
            throw new InvalidDataException("A visiting party member must own a separate field profile.");
        }
        visitor.UseRole(story);
        return visitor;
    }

    internal PartyMember? FindFieldMember(int oldIndex) => Find(oldIndex) is { } member ? FieldMember(member.Slot) : null;

    /// <summary>Applies a field change in the owning world before exposing the new values to menus and scripts.</summary>
    public void SetFieldVitals(int slot, int? hp = null, int? mp = null, int clearStatus = 0)
    {
        PartyMember member = FieldMember(slot);
        int nextHp = hp is int health ? Math.Clamp(health, 0, member.MaxHp) : member.Hp;
        int nextMp = mp is int magic ? Math.Clamp(magic, 0, member.MaxMp) : member.Mp;
        int nextStatus = member.Status & ~clearStatus;
        if (nextHp == member.Hp && nextMp == member.Mp && nextStatus == member.Status)
        {
            return;
        }
        if (member.IsGuest)
        {
            Guests!.SetFieldVitals(slot, nextHp, nextMp, nextStatus);
        }
        member.Hp = nextHp;
        member.Mp = nextMp;
        member.Status = nextStatus;
    }

    public static void Initialize(PartyCatalog catalog, GameProgress progress)
    {
        PartyState party = new()
        {
            Members = new PartyMember[catalog.Profiles.Length],
            Slots = [..catalog.InitialSlots]
        };
        foreach (PartyProfile profile in catalog.Profiles)
        {
            int id = catalog.CharacterIds[profile.MenuType];
            PartyMember member = new()
            {
                Slot = profile.Slot,
                MenuType = profile.MenuType,
                Row = profile.Row,
                VictoryPose = checked((byte)profile.VictoryPose),
                Category = catalog.Categories[id],
                Available = catalog.Available[profile.Slot],
                Equipment = [..catalog.DefaultEquipment[id]],
                AbilityPoints = new int[catalog.Learnable[profile.MenuType].Length]
            };
            member.Update(catalog, initialize: true, rebuild: true, scenario: 0);
            party.Members[profile.Slot] = member;
        }
        progress.Party = party;
        progress.Gil = catalog.InitialGil;
        progress.Inventory = new OrderedDictionary<int, int>(catalog.InitialInventory);
    }

    public void ValidateAndRestore(PartyCatalog catalog)
    {
        if (Members is null || Members.Length != catalog.Profiles.Length || Slots is null || Slots.Length != catalog.InitialSlots.Length)
        {
            throw new InvalidDataException("Invalid party roster or active slot count.");
        }
        HashSet<int> active = [];
        foreach (int slot in Slots)
        {
            if (slot != -1 && ((uint)slot >= Members.Length || !active.Add(slot)))
            {
                throw new InvalidDataException($"Invalid or duplicate active party slot {slot}.");
            }
        }
        for (int i = 0; i < Members.Length; i++)
        {
            if (Members[i] is not PartyMember member || member.Slot != i)
            {
                throw new InvalidDataException($"Invalid party member at roster slot {i}.");
            }
            member.Validate(catalog);
        }

        // Early saves predate both fields. The initial stat profile belongs to the roster slot,
        // even while a scripted command preset temporarily replaces its menu.
        foreach (PartyMember member in Members)
        {
            if (member.AbilityPoints.Length == 0)
            {
                int menu = catalog.Profiles[member.Slot].MenuType;
                member.AbilityPoints = new int[catalog.Learnable[menu].Length];
                member.BaseCharacterId = catalog.CharacterIds[menu];
            }
        }
    }

    public PartyMember? Find(int oldIndex)
    {
        int slot = oldIndex < 9 ? oldIndex : oldIndex - 4;
        return (uint)slot < Members.Length ? Members[slot] : null;
    }

    public bool Contains(int oldIndex)
    {
        PartyMember? member = Find(oldIndex);
        return member is not null && Slots.Contains(member.Slot) && (member.SerialId >= 14) == (oldIndex >= 8);
    }

    public void SetSlot(int position, int memberIndex)
    {
        if ((uint)memberIndex >= Members.Length)
        {
            Slots[position] = -1;
            return;
        }
        Members[memberIndex].Available = true;
        Slots[position] = memberIndex;
    }

    public bool TryAdd(int oldIndex)
    {
        PartyMember? member = Find(oldIndex);
        int position = Array.IndexOf(Slots, -1);
        if (member is null || Contains(oldIndex) || position < 0)
        {
            return false;
        }
        SetSlot(position, member.Slot);
        return true;
    }

    public void Remove(int oldIndex)
    {
        PartyMember? member = Find(oldIndex);
        if (member is null)
        {
            return;
        }
        int position = Array.IndexOf(Slots, member.Slot);
        if (position >= 0)
        {
            SetSlot(position, -1);
        }
    }

    public void SetReserve(int mask)
    {
        mask |= (mask >> 4) & 0xE0;
        foreach (PartyMember member in Members)
        {
            member.Available = (mask & 1 << member.Slot) != 0;
        }
    }

    public void Join(PartyCatalog catalog, int oldIndex, bool updateLevel, int equipmentSet, int category, int preset, int scenario = 0)
    {
        PartyMember? member = Find(oldIndex);
        if (member is null)
        {
            return;
        }
        if (preset != 255 && (uint)preset >= catalog.CharacterIds.Length || equipmentSet != 255 && (uint)equipmentSet >= catalog.DefaultEquipment.Length)
        {
            throw new InvalidDataException($"Invalid party preset {preset} or equipment set {equipmentSet}.");
        }
        if (category != 255)
        {
            member.Category = category;
        }
        if (preset != 255)
        {
            member.MenuType = preset;
        }
        if (equipmentSet != 255)
        {
            member.Equipment = [..catalog.DefaultEquipment[equipmentSet]];
        }
        if (updateLevel)
        {
            int[] others = Members.Where(other => other != member && other.Available).Select(other => other.Level).ToArray();
            int average = others.Length == 0 ? 1 : others.Sum() / others.Length;
            int character = catalog.SlotCharacters[member.Slot][(member.Category >> 4) & 1];
            int level = character == 6 ? average : Math.Max(member.Level, average);
            if (level != member.Level)
            {
                member.Level = level;
                member.Experience = catalog.Experience[level - 1];
            }
        }
        member.Update(catalog, initialize: false, rebuild: updateLevel, scenario);
    }
}
