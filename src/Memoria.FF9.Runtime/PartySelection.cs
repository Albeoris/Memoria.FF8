namespace Memoria.FF9.Runtime;

/// <summary>Scripted party changes have a separate draft until the player accepts the formation.</summary>
public sealed class PartySelection
{
    public const int PartySize = 4;
    public const int ReserveSize = 8;
    public int Required { get; set; }
    public int FixedMask { get; set; }
    public int[] Slots { get; set; } = [];
    public int Cursor { get; set; }
    public int? Picked { get; set; }

    public static PartySelection Open(PartyState party, int count, int fixedMask)
    {
        if (count is < 1 or > PartySize)
        {
            throw new InvalidDataException($"Invalid party size {count}.");
        }
        int[] slots = Enumerable.Repeat(-1, PartySize + ReserveSize).ToArray();
        party.Slots.CopyTo(slots, 0);
        int next = PartySize;
        foreach (PartyMember member in party.Members)
        {
            if (member.Available && !party.Slots.Contains(member.Slot) && next < slots.Length)
            {
                slots[next++] = member.Slot;
            }
        }
        return new PartySelection { Required = count, FixedMask = fixedMask, Slots = slots };
    }

    internal void Validate(PartyState party)
    {
        if (Slots == null || Slots.Length != PartySize + ReserveSize || (uint)Cursor >= Slots.Length ||
            Picked is int pick && (uint)pick >= Slots.Length || (uint)FixedMask > ushort.MaxValue)
        {
            throw new InvalidDataException("Invalid party selection.");
        }
        PartySelection initial = Open(party, Required, FixedMask);
        if (!Slots.Order().SequenceEqual(initial.Slots.Order()) || initial.Slots.Take(PartySize).Any(slot => Fixed(slot) && !Slots.AsSpan(0, PartySize).Contains(slot)))
        {
            throw new InvalidDataException("Invalid reserve or fixed party members.");
        }
    }

    public bool Fixed(int slot) => slot >= 0 && (FixedMask & 1 << slot) != 0;

    private static bool CanFight(PartyMember member) => member.Hp != 0 && (member.Status & (int)(BattleCondition.Petrify | BattleCondition.Venom)) == 0;

    public bool CanAccept(PartyState party)
    {
        int selected = 0;
        bool active = false;
        for (int i = 0; i < PartySize; i++)
        {
            if (Slots[i] >= 0)
            {
                selected++;
                active |= CanFight(party.FieldMember(Slots[i]));
            }
        }
        return selected >= Required && active;
    }

    internal bool Handle(MenuInput input, PartyState party)
    {
        if (input.Cancel)
        {
            if (Picked.HasValue)
            {
                Picked = null;
            }
            else if (CanAccept(party))
            {
                for (int i = 0; i < Required; i++)
                {
                    party.SetSlot(i, Slots[i]);
                }
                return false;
            }
            return true;
        }

        int column = (Cursor / PartySize + input.Horizontal + 3) % 3;
        Cursor = column * PartySize + input.Move(Cursor % PartySize, PartySize);
        if (input.Confirm)
        {
            if (Picked is not int from)
            {
                Picked = Cursor;
            }
            else if (CanSwap(from, Cursor))
            {
                (Slots[from], Slots[Cursor]) = (Slots[Cursor], Slots[from]);
                Picked = null;
            }
        }
        return true;
    }

    private bool CanSwap(int from, int to)
    {
        return !(to >= PartySize && Fixed(Slots[from]) || from >= PartySize && Fixed(Slots[to]));
    }

    internal int NextButton(PartyState party)
    {
        if (CanAccept(party))
        {
            return Ff9Session.CancelButton;
        }

        int target = Array.IndexOf(Slots, -1, 0, PartySize);
        if (target < 0)
        {
            target = Array.FindIndex(Slots, 0, PartySize, slot => !Fixed(slot));
        }
        int source = Enumerable.Range(PartySize, ReserveSize)
            .Where(i => Slots[i] >= 0)
            .OrderByDescending(i => CanFight(party.FieldMember(Slots[i])))
            .ThenByDescending(i => party.FieldMember(Slots[i]).Level)
            .FirstOrDefault(-1);
        if (source < 0 || target < 0 || !CanFight(party.FieldMember(Slots[source])) && !Slots.Take(PartySize).Any(slot => slot >= 0 && CanFight(party.FieldMember(slot))))
        {
            throw new InvalidOperationException("No valid party can be selected from the current roster.");
        }
        if (Picked.HasValue && Picked != source)
        {
            return Ff9Session.CancelButton;
        }
        int destination = Picked.HasValue ? target : source;
        if (Cursor / PartySize != destination / PartySize)
        {
            return 0x20;
        }
        return Cursor == destination ? Ff9Session.ConfirmButton : 0x40;
    }
}
