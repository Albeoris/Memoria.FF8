using Memoria.FF7.Runtime;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    internal static bool TryApplyAutoPlayFieldRecovery(Ff7Session session)
    {
        if (!session.CanUsePlayerMenu)
        {
            return false;
        }
        var targets = session.Progress.Party.Select(identity => (Identity: identity, Vitals: session.ReadFieldRecoveryHitPoints(identity))).Where(target => target.Vitals.HasValue).ToArray();
        AutoPlayBattleRecoveryTarget[] vitals = targets.Select(target => new AutoPlayBattleRecoveryTarget((uint)target.Vitals!.Value.Hp, (uint)target.Vitals.Value.MaximumHp, target.Vitals.Value.Hp == 0)).ToArray();
        if (vitals.All(target => !target.KnockedOut && (target.MaximumHitPoints == 0 || (ulong)target.HitPoints * 2 > target.MaximumHitPoints)))
        {
            return false;
        }
        List<(int? Item, int Caster, int Spell, int Target)> commands = [];
        List<AutoPlayBattleRecoveryOption> options = [];
        var casters = targets.Select(target => (target.Identity, Spells: session.ReadFieldMagicOptions(target.Identity))).ToArray();
        for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
        {
            var target = targets[targetIndex];
            foreach (var caster in casters)
            {
                foreach (Ff7FieldMagicOption spell in caster.Spells)
                {
                    if (spell.CanTarget(target.Identity))
                    {
                        options.Add(new(commands.Count, targetIndex, vitals[targetIndex].KnockedOut));
                        commands.Add((null, caster.Identity, spell.Spell.AttackId, target.Identity));
                    }
                }
            }
            foreach (Ff7InventorySlot item in session.Progress.Inventory)
            {
                if (item.ItemId is 0 or 1 or 2 or 5 or 7 && session.CanUseFieldItem(item.ItemId, target.Identity))
                {
                    options.Add(new(commands.Count, targetIndex, vitals[targetIndex].KnockedOut));
                    commands.Add((item.ItemId, -1, -1, target.Identity));
                }
            }
        }
        if (AutoPlayBattlePolicy.ChooseRecovery(vitals, options) is not { } selected)
        {
            return TryReplaceAutoPlayKnockedOutPartyMember(session, targets.Where(target => target.Vitals!.Value.Hp == 0).Select(target => target.Identity));
        }
        var command = commands[selected.CommandIndex];
        bool applied = command.Item is int itemId ? session.TryUseFieldItem(itemId, command.Target) : session.TryCastFieldMagic(command.Caster, command.Spell, command.Target);
        if (!applied)
        {
            throw new InvalidOperationException("The native field menu rejected the selected automatic recovery command.");
        }
        return true;
    }

    private static bool TryReplaceAutoPlayKnockedOutPartyMember(Ff7Session session, IEnumerable<int> knockedOut)
    {
        if (!session.CanUseMenuPhs)
        {
            return false;
        }
        IReadOnlyList<int> guests = session.GuestFieldVitals?.StoryCharacters ?? [];
        foreach (int active in knockedOut.Where(identity => !guests.Contains(identity)))
        {
            foreach (Ff7CharacterState reserve in session.Progress.Characters.Where(character => character.HitPoints > 0 && !Ff7NativeCharacterIdentity.IsPartyMember(session.Progress.Party, character.Id) && !guests.Contains(character.Id)).OrderByDescending(character => character.HitPoints).ThenBy(character => character.Id))
            {
                if (session.TryReplaceMenuPartyMember(active, reserve.Id))
                {
                    session.PublishNativeMenuPartyStatistics();
                    session.CompleteWorldPlayerMenu();
                    return true;
                }
            }
        }
        return false;
    }
}
