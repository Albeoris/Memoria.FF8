using Memoria.FF8.Runtime;

namespace Memoria.FF8.App.Tests;

public sealed partial class NativeBattleComponentSourceTests
{
    internal static (int Formation, int TargetModel) OriginalRenzokukenEncounter(ushort effect)
    {
        return effect switch
        {
            141 or 160 => (71, 36),
            159 => (9, 92),
            161 => (738, 131),
            259 or 332 or 333 => (94, 61),
            334 => (326, 67),
            335 => (63, 77),
            336 => (354, 90),
            337 => (813, 117),
            339 => (796, 112),
            340 => (982, 126),
            341 => (712, 84),
            342 => (510, 124),
            343 => (509, 122),
            _ => throw new InvalidDataException("The selected original Renzokuken component is unsupported.")
        };
    }

    internal static BattleSession PrepareOriginalEffect141Component(GameWorld world, EffectPreviewRequest request, (int Formation, int TargetModel)? encounter = null)
    {
        ushort effect = request.EffectId ?? throw new InvalidDataException("The component requires its selected original timeline.");
        (int formation, int targetModel) = encounter ?? OriginalRenzokukenEncounter(effect);
        bool towerPrelude = formation == 29 && targetModel == 91 && effect == 161;
        bool finalePrelude = formation is 508 or 511 && targetModel is 122 or 124 or 126;
        DiagnosticCharacterPreparation squall = new(0, 0, [], [0]) { HitPoints = finalePrelude ? null : (ushort)1, Weapon = 0, MagicCommand = new(0, 20) };
        BattleSession source = world.StartDiagnosticBattle(new(formation, request.Seed, 0x80, 0, 0)
        {
            BattleMusic = 5,
            PrimaryMusicChannel = -1,
            AtbMode = BattleAtbMode.Normal,
            Fixture = new([new(0, true)], [squall], true) { CombatParty = towerPrelude ? [0, 1, 5] : finalePrelude ? [0, 1, 2] : [0, 255, 255] }
        });
        BattleCombatant actor = source.Combatants.Single(candidate => candidate.IsPlayer && candidate.NativeActorIndex == 0);
        bool requiresNaturalPrelude = effect is 335 or 337 || towerPrelude || finalePrelude;
        BattleCombatant? target = requiresNaturalPrelude ? null : source.Combatants.First(candidate => !candidate.IsPlayer && candidate.IsActive && candidate.ModelId == targetModel);
        if (actor.ModelId != 0 || target is not null && (target.NativeRenzokukenMagicIds.Length != 7 || !target.NativeRenzokukenMagicIds.Contains(effect)))
        {
            throw new InvalidDataException("The component requires its original Renzokuken caster and target selectors.");
        }
        for (int callback = 0; callback < 3600 && (!source.NativeEntryReady || source.ObserveDiagnosticDrainBlockers().Count != 0 || !source.CanChoosePlayerCommand(actor.Id)); callback++)
        {
            source.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
        }
        if (!source.NativeEntryReady || source.ObserveDiagnosticDrainBlockers().Count != 0 || !source.CanChoosePlayerCommand(actor.Id))
        {
            throw new InvalidDataException("The original component caster did not reach ordinary command readiness.");
        }
        if (requiresNaturalPrelude)
        {
            if (finalePrelude)
            {
                AdvanceOriginalFinaleRenzokukenPrelude(source, actor, targetModel);
                actor.CurrentHp = 1;
            }
            else if (towerPrelude)
            {
                AdvanceOriginalElvoretPrelude(source, actor);
            }
            else
            {
                AdvanceOriginalRenz335337Prelude(world, source, effect);
            }
            target = source.Combatants.First(candidate => !candidate.IsPlayer && candidate.IsActive && candidate.ModelId == targetModel);
            if (target.NativeRenzokukenMagicIds.Length != 7 || !target.NativeRenzokukenMagicIds.Contains(effect))
            {
                throw new InvalidDataException("The component requires its original Renzokuken caster and target selectors.");
            }
        }
        if (target is null)
        {
            throw new InvalidDataException("The original Renzokuken target is absent.");
        }
        if (!target.IsActive || !target.IsAlive || target.Untargetable || target.Suspended)
        {
            throw new InvalidDataException("The original Renzokuken target did not reach its living targetable native lifecycle boundary.");
        }
        byte desiredCrisis = Enumerable.Range(1, 4).Where(crisis => target.NativeRenzokukenMagicIds[crisis + 1] == effect || target.NativeRenzokukenMagicIds[crisis + 2] == effect).Select(crisis => checked((byte)crisis)).FirstOrDefault();
        if (desiredCrisis == 0)
        {
            throw new InvalidDataException("The requested timeline lacks a selectable original crisis entry.");
        }
        bool selected = false;
        for (int attempt = 0; attempt < 256 && !selected; attempt++)
        {
            BattleDiagnosticLimitSelectionReceipt receipt = source.SelectDiagnosticLimit(actor.Id, new(desiredCrisis, desiredCrisis, 256));
            if (!receipt.Accepted)
            {
                break;
            }
            BattleSnapshot forecast = source.CaptureForContinuation();
            NativeBattleRandomState next = forecast.Random!.Draw(out byte variantRoll);
            next.Draw(out byte finisherRoll);
            byte crisis = source.GetNativeLimitLevel(actor.Id);
            selected = target.NativeRenzokukenMagicIds[crisis + variantRoll % 2 + 1] == effect && !NativeBattleRenzokukenRules.HasFinisher(crisis, finisherRoll);
        }
        if (!selected)
        {
            throw new InvalidDataException("The bounded ordinary Limit selections did not select the requested original timeline without a finisher.");
        }
        world.ApplyBattleInput(new(BattleInputKind.Action, ActorId: actor.Id, TargetId: target.Id, Ability: BattleAbility.LimitBreak, ActionId: 5 << 16));
        for (int callback = 0; callback < 3600; callback++)
        {
            BattlePresentationProcess process = source.Presentation!;
            if (process.ActiveActionToken is not null && process.ActionPackets.PublishedHeaders().Any(entry => entry.Slot.Effect == effect))
            {
                _ = GameWorld.ValidateEffectComponentSource(source, effect);
                if (source.GetNativeRenzokuken(actor.Id)?.MagicId != effect || source.CaptureForContinuation().LogicalContinuation?.Event?.Renzokuken is null)
                {
                    throw new InvalidDataException("The component lost its actual logical Renzokuken invocation owner.");
                }
                return source;
            }
            try
            {
                source.AdvanceNativeGraphicsPresentation(BattlePresentationTiming.ElapsedForCallbacks(1));
            }
            catch (InvalidDataException error) when (error.Message == "Saved expanded Renzokuken lacks its logical command5 transaction.")
            {
                BattleAttackCommand? queued = source.QueuedActions.FirstOrDefault(command => command.ActorId == actor.Id);
                throw new InvalidDataException($"Ordinary Renzokuken publication failed: effect={effect}, atb={actor.Atb}, nativeCurrent={actor.NativeAtb?.Current}, nativeMaximum={actor.NativeAtb?.Maximum}, busy={actor.IsBusy}, queuedCommand={queued?.NativeQueuedCommand}, ability={queued?.Ability}, action={queued?.ActionId}, hasNativeAction={queued?.NativeAction is not null}, crisis={queued?.NativeRenzokuken?.CrisisLevel}, selection={queued?.TargetRequest.Selection.GetType().Name}, callback={source.NativeHostCallbacks}.", error);
            }
        }
        throw new InvalidDataException("The ordinary Limit input did not publish its unstarted requested component.");
    }

    private static void AdvanceOriginalElvoretPrelude(BattleSession battle, BattleCombatant attacker)
    {
        BattleCombatant biggs = battle.Combatants.Single(actor => !actor.IsPlayer && actor.ModelId == 74);
        BattleCombatant wedge = battle.Combatants.Single(actor => !actor.IsPlayer && actor.ModelId == 73);
        StrikeBiggs();
        AdvanceUntil(() => !wedge.Suspended && battle.ActiveAction is null && battle.QueuedActions.Count == 0, "Wedge's arrival");
        StrikeBiggs();
        AdvanceUntil(() => !biggs.IsActive && !wedge.IsActive && battle.ActiveAction is null && battle.QueuedActions.Count == 0 && battle.ObserveDiagnosticDrainBlockers().Count == 0 && battle.CanChoosePlayerCommand(attacker.Id), "Elvoret's arrival");
        BattleCombatant elvoret = Assert.Single(battle.Combatants, actor => !actor.IsPlayer && actor.ModelId == 91 && actor.IsActive);
        Assert.True(elvoret.IsAlive);
        Assert.False(elvoret.Suspended);

        void StrikeBiggs()
        {
            biggs.CurrentHp = 1;
            attacker.Atb = BattleSession.AtbMaximum;
            battle.QueueAttack(attacker.Id, biggs.Id);
        }

        void AdvanceUntil(Func<bool> reached, string boundary)
        {
            for (int callback = 0; callback < 3600 && !reached(); callback++)
            {
                battle.Tick();
            }
            Assert.True(reached(), $"The original tower battle did not reach {boundary}.");
        }
    }
}
