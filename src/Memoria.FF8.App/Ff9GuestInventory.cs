using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;
using Memoria.FF9.Formats;
using Memoria.FF9.Runtime;

namespace Memoria.FF8;

internal sealed class Ff9GuestInventory(CombinedSessionSave source, CharacterAppearanceMapping actor, CharacterAppearanceMapping[] mappings, Func<string, string, string> localize) : GuestInventory(source, actor, mappings, localize)
{
    private CrossoverFf9Guest guest = null!;
    private Ff9Session Session => guest.Session;
    private GameProgress Progress => Session.Progress;
    private PartyMember Member => guest.Member(Character);
    private string Item(int item) => item == byte.MaxValue ? Remove : Progress.ItemName(guest.Resources, item);
    internal override string Name => Session.CharacterName(Member);
    internal override string Summary => $"HP {Member.Hp}/{Member.MaxHp}   MP {Member.Mp}/{Member.MaxMp}";

    protected override void Load(LaunchOptions options)
    {
        guest = new(options.Ff9GameDirectory, Source.Ff9Payload!);
    }

    protected override void Release()
    {
        guest?.Dispose();
    }

    private int[] Choices(PartyAction action, int slot = 0)
    {
        PartyMenu menu = new() { Action = action, Slot = slot };
        return menu.ChoicesFor(Session.Catalog, Progress, Member);
    }

    internal override Entry[] Sections()
    {
        return
        [
            Category(GuestInventorySection.Items, "Items", Items),
            Category(GuestInventorySection.Magic, "Magic", Magic),
            Category(GuestInventorySection.Equipment, "Equipment", Equipment),
            Category(GuestInventorySection.Support, "Support abilities", Support, $"{Member.Capacity}/{Member.MaxCapacity}"),
            Category(GuestInventorySection.Row, "Row", SwapRow, Member.Row == 0 ? Text("front", "Front") : Text("back", "Back"))
        ];
    }

    private Entry[] Items()
    {
        return Choices(PartyAction.Item).Where(item => (Session.Catalog.Items[item].Type & 1) != 0).Select(item =>
            Action(Item(item), $"×{Progress.ItemCount(item)}", () => Changed(Session.UseVisitorItem(Character, item)), PartyMenu.CanUseItem(item, Session.Catalog, Member) ? null : Unavailable)).ToArray();
    }

    private Entry[] Magic()
    {
        return Choices(PartyAction.Magic).Select(spell =>
        {
            var action = Session.Catalog.Abilities[spell];
            return Group(Session.SpellName(spell), $"MP {FieldMagic.Cost(action, Session.HighSpellCost)}", () =>
            {
                List<Entry> targets = Party.Select(guest.Member).Select(target =>
                    Action(Session.CharacterName(target), $"HP {target.Hp}/{target.MaxHp}", () => Changed(Session.CastVisitorMagic(Character, spell, [target.Slot])), FieldMagic.CanTarget(Session.Catalog, action, target) ? null : Unavailable)).ToList();
                if (targets.Count > 1 && targets.Count <= Progress.Party.Slots.Length && FieldMagic.CanSplit(action))
                {
                    targets.Add(Action(Text("all", "All guests"), "FFIX", () => Changed(Session.CastVisitorMagic(Character, spell, Party)), targets.Any(entry => entry.Unavailable is null) ? null : Unavailable));
                }
                return targets.ToArray();
            }, FieldMagic.CanCast(Member, action, Session.HighSpellCost) ? null : Unavailable);
        }).ToArray();
    }

    private Entry[] Equipment()
    {
        string[] labels = [Text("Weapon", "Weapon"), Text("head", "Head"), Text("arms", "Arms"), Text("Armor", "Armor"), Text("Accessory", "Accessory")];
        return Member.Equipment.Select((previous, slot) => Group(labels[slot], previous == byte.MaxValue ? "—" : Item(previous), () => Choices(PartyAction.Equipment, slot).Select(item =>
            Action(Item(item), item == byte.MaxValue ? "" : $"×{Progress.ItemCount(item)}", () =>
            {
                Session.EquipVisitor(Character, slot, item);
                return Changed(true);
            })).ToArray())).ToArray();
    }

    private Entry[] Support()
    {
        return Choices(PartyAction.Support).Select(id =>
        {
            int cost = Session.Catalog.Support[id].Cost;
            bool equipped = Member.HasSupport((SupportAbility)id);
            return Action(FieldMessages.PlainText(guest.Resources.SupportNames[id]), $"{(equipped ? "✓ " : "")}{cost}", () => Changed(Member.ToggleSupport(Session.Catalog, (SupportAbility)id)), equipped || Member.Capacity >= cost ? null : Unavailable);
        }).ToArray();
    }

    private Entry[] SwapRow()
    {
        return [Action(Member.Row == 0 ? Text("back", "Back") : Text("front", "Front"), Name, () =>
        {
            PartyMenu.ToggleRow(Member);
            return Changed(true);
        })];
    }

    private CombinedSessionSave Changed(bool changed)
    {
        if (!changed)
        {
            throw new InvalidOperationException(Unavailable);
        }
        return Source with { Ff9Payload = Session.Capture() };
    }
}
