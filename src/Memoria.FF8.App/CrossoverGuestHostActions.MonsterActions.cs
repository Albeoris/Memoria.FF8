using Memoria.FF7.Runtime;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private static bool IsMonsterOperation(ushort ability) => (ability >> 8) is 7 or 29;

    internal bool TryForkActiveMonsterPresentation(out string? reason)
    {
        if (fire is not { } current || !IsMonsterOperation(current.Invocation.GuestAbility))
        {
            reason = null;
            return false;
        }
        int target = current.Invocation.TargetSlot;
        return fireProgram.TryPreflight(current.Presentation, () => ReadAbilityAnchor(current.Placement, target), () => ReadAbilityTransform(current.Placement, target), CrossoverNativeSpriteRenderer.Camera(host.RenderCameraOutput, current.Placement.Matrix), readForeignGeometry is null ? null : () => ReadAbilityForeign(current.Placement, target), out reason, readGroupForeign: readForeignGeometry is null ? null : slot => ReadAbilityForeign(current.Placement, slot));
    }

    private bool MonsterOperationAvailable(ushort ability, int targetSlot)
    {
        byte command = (byte)(ability >> 8);
        if (!kit.Commands.Contains(command) || !host.CanResolveGuestMonsterAction(targetSlot, command == 29 ? Ff7GuestMonsterAction.Card : Ff7GuestMonsterAction.Devour))
        {
            return false;
        }
        uint? immunity = command == 29 ? encounter.CardImmunityMask : encounter.DevourImmunityMask;
        if (immunity is uint mask && (host.GetOriginBattleStatuses(targetSlot) & mask) != 0)
        {
            return false;
        }
        return command == 29
            ? encounter.OriginCards is not null
            : (host.GetOriginSavedStatuses(targetSlot) & 4) == 0;
    }

    private bool PrepareMonsterCard(Ff7BattleAiActor target, Func<byte> nextRandomByte, out string? refusal)
    {
        refusal = null;
        int multiplier = encounter.Tuning.CardRate is { } rule && kit.CharacterId == rule.CharacterId && kit.Weapon == rule.WeaponId ? rule.Multiplier : 1;
        if (!NativeBattleMonsterActionRules.RollCard(target.HitPoints, target.MaxHitPoints, multiplier, nextRandomByte))
        {
            return false;
        }
        // Both native draw slots refer to the same crossover collectible.
        _ = nextRandomByte();
        short enemyId = host.EnemyExtension(target.Slot)!.EnemyId;
        int count = Math.Max(0, encounter.OriginCards!.CrossoverCardCount(new(enemyId)));
        int acquired = host.GuestMonsterDefeats.Count(defeat => defeat.EnemyId == enemyId && defeat.Card is not null);
        if (count + acquired >= CrossoverCardKey.MaximumCopies)
        {
            refusal = "There is no room for another copy of this card.";
            return false;
        }
        return true;
    }

    private string ExecuteMonsterOperation(ushort ability, int targetSlot, Func<byte> nextRandomByte, bool? preparedCard)
    {
        if (!MonsterOperationAvailable(ability, targetSlot))
        {
            return "The selected monster is no longer available.";
        }
        Ff7ResolvedEnemyExtension source = host.EnemyExtension(targetSlot)!;
        Ff7EnemyExtensionDelta profile = source.LevelProfile!;
        Ff7BattleAiActor target = host.GuestAbilityTarget(targetSlot).Actor;
        if ((ability >> 8) == 29)
        {
            return preparedCard == true && host.ResolveGuestMonsterDefeat(ActorSlot, targetSlot, Ff7GuestMonsterAction.Card) ? $"Acquired {profile.Card!.Name} card." : "Card failed.";
        }

        Ff7BattleAiActor eater = host.GuestAbilityTarget(ActorSlot).Actor;
        NativeDevourHpRule? hpRule = encounter.Tuning.DevourHp;
        int position = targetSlot - 4;
        byte recipeByte = hpRule is null || position == 0 ? byte.MaxValue : unchecked((byte)((encounter.WeaponRecipeBits ?? throw new InvalidDataException("Devour requires the saved weapon recipe owner.")) >> (8 * (position - 1))));
        int eaterHp = NativeBattleMonsterActionRules.DevourHp(checked((int)eater.HitPoints), hpRule, recipeByte, encounter.Working.Records[0].Weapon, kit.CharacterId);
        if (!NativeBattleMonsterActionRules.RollDevour(target.HitPoints, eaterHp, nextRandomByte))
        {
            host.ResolveGuestDevourMiss(ActorSlot, targetSlot);
            return "Devour failed.";
        }
        int effectIndex = profile.Devour!.EffectFor(target.Level ?? source.Level);
        BattleNativeDevourEffect effect = assets.ReadNativeDevourEffects()[effectIndex];
        if (effect.Effect is not (30 or 31))
        {
            throw new InvalidDataException("Devour requires a supported native meal effect.");
        }
        NativeCharacterVitals working = CrossoverGuestMonsterSettlement.ApplyMealGrowth(encounter.Working, kit.RecordRow, effect, encounter.Tuning);
        if (!host.ResolveGuestMonsterDefeat(ActorSlot, targetSlot, Ff7GuestMonsterAction.Devour))
        {
            return "Devour failed.";
        }
        int amount = checked((int)Math.Min(effect.Effect == 31 ? encounter.Tuning.MaximumDamage : 9999, (long)effect.Quantity * eater.MaxHitPoints / 16));
        host.ApplyGuestDevourMeal(ActorSlot, amount, effect.Effect == 30, effect.SavedStatuses, effect.BattleStatuses);
        if (!ReferenceEquals(working, encounter.Working))
        {
            encounter.Working = working;
            encounter.ReprojectKits(ActorSlot);
        }
        return string.IsNullOrWhiteSpace(effect.Description) ? "Devoured the monster." : effect.Description;
    }
}
