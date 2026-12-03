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
        Ff7Progress progress = session.Progress;
        IFf7GuestFieldVitals? guests = session.GuestFieldVitals;
        Span<Ff7FieldRecoveryVitals> targets = stackalloc Ff7FieldRecoveryVitals[progress.Party.Length];
        targets = targets[..Ff7NativeFieldRecovery.ReadPartyHitPoints(progress, guests, targets)];
        bool needsRecovery = false;
        foreach (Ff7FieldRecoveryVitals target in targets)
        {
            if (target.HitPoints == 0 || target.MaximumHitPoints != 0 && (long)target.HitPoints * 2 <= target.MaximumHitPoints)
            {
                needsRecovery = true;
                break;
            }
        }
        if (!needsRecovery)
        {
            return false;
        }

        List<(int? Item, int Caster, int Spell, int Target)> commands = [];
        List<AutoPlayBattleRecoveryOption> options = [];
        AutoPlayBattleRecoveryTarget[] vitals = new AutoPlayBattleRecoveryTarget[targets.Length];
        List<(int Identity, IReadOnlyList<Ff7FieldMagicOption> Spells)> casters = [];
        for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
        {
            Ff7FieldRecoveryVitals target = targets[targetIndex];
            bool knockedOut = target.HitPoints == 0;
            vitals[targetIndex] = new((uint)target.HitPoints, (uint)target.MaximumHitPoints, knockedOut);
            if (!knockedOut && !target.IsGuest)
            {
                casters.Add((target.Identity, session.ReadFieldMagicOptions(target.Identity)));
            }
        }

        for (int targetIndex = 0; targetIndex < targets.Length; targetIndex++)
        {
            Ff7FieldRecoveryVitals target = targets[targetIndex];
            foreach ((int casterId, IReadOnlyList<Ff7FieldMagicOption> spells) in casters)
            {
                foreach (Ff7FieldMagicOption spell in spells)
                {
                    if (spell.CanTarget(target.Identity))
                    {
                        options.Add(new(commands.Count, targetIndex, vitals[targetIndex].KnockedOut));
                        commands.Add((null, casterId, spell.Spell.AttackId, target.Identity));
                    }
                }
            }
            foreach (Ff7InventorySlot item in progress.Inventory)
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
            return TryReplaceAutoPlayKnockedOutPartyMember(session, targets, guests?.StoryCharacters);
        }
        var command = commands[selected.CommandIndex];
        bool applied = command.Item is int itemId ? session.TryUseFieldItem(itemId, command.Target) : session.TryCastFieldMagic(command.Caster, command.Spell, command.Target);
        if (!applied)
        {
            throw new InvalidOperationException("The native field menu rejected the selected automatic recovery command.");
        }
        return true;
    }

    private static bool TryReplaceAutoPlayKnockedOutPartyMember(Ff7Session session, ReadOnlySpan<Ff7FieldRecoveryVitals> targets, IReadOnlyList<int>? guestIdentities)
    {
        Ff7CharacterState[]? reserves = null;
        foreach (Ff7FieldRecoveryVitals target in targets)
        {
            if (target.HitPoints != 0 || target.IsGuest || Ff7NativeCharacterIdentity.IsFlashbackAlias(target.Identity))
            {
                continue;
            }
            if (reserves is null)
            {
                if (!session.CanUseMenuPhs)
                {
                    return false;
                }
                Ff7Progress progress = session.Progress;
                reserves = progress.Characters.Where(character => character.HitPoints > 0 && !Ff7NativeCharacterIdentity.IsPartyMember(progress.Party, character.Id) && guestIdentities?.Contains(character.Id) != true)
                    .OrderByDescending(character => character.HitPoints).ThenBy(character => character.Id).ToArray();
            }

            foreach (Ff7CharacterState reserve in reserves)
            {
                if (session.TryReplaceMenuPartyMember(target.Identity, reserve.Id))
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
