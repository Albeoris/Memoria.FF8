using Memoria.Battle;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal abstract partial class GuestInventory
{
    protected sealed record Delivery(int Character, FieldRecovery Transfer);
    protected sealed record GroupMember(int Character, bool Local, RecoveryTarget Target);

    private readonly CharacterAppearanceMapping[] roster;
    private LaunchOptions options = null!;
    private GuestInventory? recipient;
    internal Func<SessionGame, int, string>? DisplayName { get; set; }
    protected virtual RecoveryTarget ReadTarget(int character) => throw new InvalidOperationException(Unavailable);
    protected virtual Entry[] RecoveryActions(RecoveryTarget target) => [];
    protected virtual Entry[] GroupActions(GroupMember[] members) => [];
    protected virtual bool SupportsGroups(int count) => false;
    protected virtual CombinedSessionSave Receive(CombinedSessionSave paid, Delivery[] changes) => throw new InvalidOperationException(Unavailable);

    internal Entry[] Sections()
    {
        Entry[] native = OwnerSections();
        CharacterAppearanceMapping[] mapped = roster.Where(mapping => Source.HasWorld(mapping.AppearanceGame)).OrderBy(mapping => mapping.StoryCharacter).DistinctBy(mapping => (mapping.AppearanceGame, mapping.AppearanceCharacter)).ToArray();
        CharacterAppearanceMapping[] others = mapped.Where(mapping => mapping.AppearanceGame != Origin).ToArray();
        if (others.Length == 0)
        {
            return native;
        }
        Entry recover = Category(GuestInventorySection.Recovery, "Heal another guest", () =>
        {
            List<Entry> options = others.Select(mapping => Group(DisplayName?.Invoke(mapping.AppearanceGame, mapping.AppearanceCharacter) ?? CrossWorldSession.Name(mapping.AppearanceGame),
                CrossWorldSession.Name(mapping.AppearanceGame), () => SelectRecipient(mapping))).ToList();
            if (SupportsGroups(mapped.Length) && others.All(mapping => mapping.AppearanceGame == others[0].AppearanceGame))
            {
                options.Add(Group(Text("all", "All guests"), $"×{mapped.Length}", () => SelectGroup(mapped, others[0])));
            }
            return options.ToArray();
        });
        return [.. native, recover];
    }

    private Entry[] SelectRecipient(CharacterAppearanceMapping mapping)
    {
        CloseRecipient();
        recipient = Open(options, Source, mapping, roster, localize);
        RecoveryTarget target = recipient.ReadTarget(mapping.AppearanceCharacter);
        if (!target.Available || target.Hp == target.MaxHp && target.Mp == target.MaxMp && target.Conditions == CombatCondition.None)
        {
            return [Group(recipient.Name, recipient.Summary, () => [], Unavailable)];
        }
        return RecoveryActions(target);
    }

    private Entry[] SelectGroup(CharacterAppearanceMapping[] members, CharacterAppearanceMapping foreign)
    {
        CloseRecipient();
        recipient = Open(options, Source, foreign, roster, localize);
        return GroupActions(members.Select(mapping =>
        {
            bool local = mapping.AppearanceGame == Origin;
            return new GroupMember(mapping.AppearanceCharacter, local, (local ? this : recipient).ReadTarget(mapping.AppearanceCharacter));
        }).ToArray());
    }

    protected Entry Treat(string title, string detail, RecoveryTarget target, Func<FieldRecovery, CombinedSessionSave> execute, bool allowed)
    {
        GuestInventory selected = recipient ?? throw new InvalidOperationException(Unavailable);
        FieldRecovery transfer = new(target);
        return new Entry(this, title, detail, null, null, () => execute(transfer), allowed ? null : Unavailable)
        {
            Recipient = selected,
            Publish = paid => Publish(paid, selected, [new(selected.Character, transfer)])
        };
    }

    protected Entry TreatGroup(string title, string detail, GroupMember[] members, Func<IReadOnlyList<FieldRecovery>, CombinedSessionSave> execute, bool allowed)
    {
        GuestInventory selected = recipient ?? throw new InvalidOperationException(Unavailable);
        FieldRecovery[] targets = members.Select(member => new FieldRecovery(member.Target)).ToArray();
        Delivery[] Changes(bool local) => members.Select((member, index) => member.Local == local && targets[index].Result.HasValue ? new Delivery(member.Character, targets[index]) : null).OfType<Delivery>().ToArray();
        return new Entry(this, title, detail, null, null, () => execute(targets), allowed ? null : Unavailable)
        {
            Recipient = selected,
            GroupRecovery = true,
            Publish = paid =>
            {
                Delivery[] native = Changes(true);
                Delivery[] other = Changes(false);
                if (native.Length > 0)
                {
                    paid = Publish(paid, this, native);
                }
                return other.Length > 0 ? Publish(paid, selected, other) : native.Length > 0 ? paid : throw new InvalidOperationException(Unavailable);
            }
        };
    }

    private static CombinedSessionSave Publish(CombinedSessionSave paid, GuestInventory receiver, Delivery[] changes)
    {
        if (changes.Any(change => !change.Transfer.Result.HasValue))
        {
            throw new InvalidOperationException(receiver.Unavailable);
        }
        CombinedSessionSave changed = receiver.Receive(paid, changes);
        return receiver.Origin switch
        {
            SessionGame.Ff7 when !ReferenceEquals(changed.Ff7, paid.Ff7) => paid with { Ff7 = changed.Ff7 },
            SessionGame.Ff8 when !ReferenceEquals(changed.Ff8Payload, paid.Ff8Payload) => paid with { Ff8Payload = changed.Ff8Payload },
            SessionGame.Ff9 when !ReferenceEquals(changed.Ff9Payload, paid.Ff9Payload) => paid with { Ff9Payload = changed.Ff9Payload },
            _ => throw new InvalidOperationException(receiver.Unavailable)
        };
    }

    private void CloseRecipient()
    {
        recipient?.Dispose();
        recipient = null;
    }
}
