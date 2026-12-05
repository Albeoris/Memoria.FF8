using System.Numerics;
using Memoria.FF7.Runtime;
using Memoria.FF8.GameUi;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    internal BattleMagicRecoveryCandidate<int>? PreviewMagicRecovery(IEnumerable<Ff7BattleCommandOption> options)
    {
        List<BattleMagicRecoveryCandidate<int>> candidates = [];
        foreach (Ff7BattleCommandOption option in options.Where(option => option.UnsupportedReason is null))
        {
            BattleActionDefinition definition = SpellDefinition(checked((byte)option.Argument));
            if (BattleMagicMenu.Classify(definition) != BattleMagicSection.Recovery || definition.NativeAction is not { } native)
            {
                continue;
            }

            foreach (Ff7BattleActorState state in host.Actors.Where(actor => actor.Actor.Slot < 3))
            {
                Ff7BattleAiActor target = state.Actor;
                int slot = target.Slot;
                if (((option.CandidateTargets ?? option.ValidTargets) & (1 << slot)) == 0 ||
                    (target.Statuses & Ff7NativeBattleStatuses.Reflect) != 0 && NativeBattleReflectionRules.CanReflect(native.Command, native.AttackFlags, native.AttackType))
                {
                    continue;
                }

                Ff7BattleRecoveryKind kind = host.DescribeRecovery(ActorSlot, option, slot, includePendingPresentation: true);
                if (kind == Ff7BattleRecoveryKind.Revive)
                {
                    int divisor = native.AttackType == 6 ? 1 : encounter.Tuning.BattleMinorRevivalDivisor;
                    candidates.Add(new(option.Argument, slot, slot, 0, Revived: Math.Max(1, target.MaxHitPoints / divisor)));
                    continue;
                }

                ushort saved = host.GetOriginSavedStatuses(slot);
                uint battle = host.GetOriginBattleStatuses(slot);
                int removed = native.AttackType is 3 or 4 or 21 or 25 or 32 && target.HitPoints != 0 && (saved & 0x40) == 0
                    ? BitOperations.PopCount((uint)(native.Statuses0 & saved & 0x7E)) + BitOperations.PopCount(native.Statuses1 & battle & 0x40560Du)
                    : 0;
                int missingHp = checked((int)(target.MaxHitPoints - target.HitPoints));
                BattleDamageForecast? healing = null;
                if (kind == Ff7BattleRecoveryKind.HitPoints && missingHp > 0)
                {
                    Ff7BattleGuestPhysicalHit hit = DescribeMagic(option.Argument);
                    Ff7BattleGuestContactContext context = host.GuestContactContext(ActorSlot, slot, hit, physical: false);
                    healing = ForecastMagicRecovery(hit, context, missingHp);
                }
                if (removed > 0 || healing?.ExpectedDamage > 0)
                {
                    candidates.Add(new(option.Argument, slot, slot, missingHp, removed, Healing: healing));
                }
            }
        }
        return BattleMagicRecoveryRules.Choose(candidates);
    }

    private static BattleDamageForecast ForecastMagicRecovery(Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int missingHp)
    {
        return BattleActionForecaster.FromSamples(Samples(), missingHp);

        IEnumerable<(int Damage, double Weight)> Samples()
        {
            Ff7BattleRngState phaseState = new(new byte[8]);
            Ff7BattleRng random = new(context.RandomKernel.Span, phaseState);
            for (int phase = 0; phase < 256; phase++)
            {
                phaseState.Indices.AsSpan().Fill((byte)phase);
                random.Restore(phaseState);
                Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, context.Target, context.TargetVitals, context.Attack, hit.StatusRecord, random, originStatusResistances: context.OriginStatusResistances, originBattleStatuses: context.Target.OriginBattleStatuses, originSourceStatuses: context.SourceVitals.OriginSavedStatuses, originTargetStatuses: context.TargetVitals.OriginSavedStatuses);
                yield return (Math.Max(0, -receipt.Damage.Damage), 1);
            }
        }
    }
}
