using Memoria.Battle;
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
        guest = new(options.Ff9GameDirectory, Source.Ff9Payload!, options);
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

    protected override Entry[] OwnerSections()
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

    protected override RecoveryTarget ReadTarget(int character) => FieldMagic.ReadTarget(guest.Member(character));

    protected override CombinedSessionSave Receive(CombinedSessionSave paid, Delivery[] changes)
    {
        foreach ((int character, FieldRecovery transfer) in changes)
        {
            RecoveryTarget result = transfer.Result!.Value;
            int clear = (int)(Ff9BattleProfile.Conditions.Write(transfer.Cleared) & byte.MaxValue);
            int? mp = result.Mp == transfer.Target.Mp ? null : result.Mp;
            Progress.Party.SetFieldVitals(character, result.Hp, mp, clear);
        }
        return paid with { Ff9Payload = Session.Capture() };
    }

    private IEnumerable<int> GroupSpells()
    {
        return Choices(PartyAction.Magic).Where(spell => FieldMagic.CanSplit(Session.Catalog.Abilities[spell]));
    }

    protected override bool SupportsGroups(int count) => count <= Progress.Party.Slots.Length && GroupSpells().Any();

    protected override Entry[] GroupActions(GroupMember[] members)
    {
        return GroupSpells().Select(spell =>
        {
            var action = Session.Catalog.Abilities[spell];
            bool eligible = !Session.FieldMagicSealed && FieldMagic.CanCast(Member, action, Session.HighSpellCost) && members.Any(member => FieldMagic.CanRecover(Session.Catalog, action, member.Target));
            return TreatGroup(Session.SpellName(spell), $"MP {FieldMagic.Cost(action, Session.HighSpellCost)}", members,
                transfers => Changed(Session.RecoverWithMagic(Character, spell, transfers)), eligible);
        }).ToArray();
    }

    protected override Entry[] RecoveryActions(RecoveryTarget target)
    {
        List<Entry> actions = [];
        foreach (int item in Choices(PartyAction.Item).Where(item => (Session.Catalog.Items[item].Type & 1) != 0))
        {
            actions.Add(Treat(Item(item), $"×{Progress.ItemCount(item)}", target,
                transfer => Changed(Session.RecoverWithItem(Character, item, transfer)),
                PartyMenu.CanRecover(item, Session.Catalog, target)));
        }
        foreach (int spell in Choices(PartyAction.Magic))
        {
            var action = Session.Catalog.Abilities[spell];
            actions.Add(Treat(Session.SpellName(spell), $"MP {FieldMagic.Cost(action, Session.HighSpellCost)}", target,
                transfer => Changed(Session.RecoverWithMagic(Character, spell, transfer)),
                !Session.FieldMagicSealed && FieldMagic.CanCast(Member, action, Session.HighSpellCost) && FieldMagic.CanRecover(Session.Catalog, action, target)));
        }
        return actions.ToArray();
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
            }, !Session.FieldMagicSealed && FieldMagic.CanCast(Member, action, Session.HighSpellCost) ? null : Unavailable);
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
