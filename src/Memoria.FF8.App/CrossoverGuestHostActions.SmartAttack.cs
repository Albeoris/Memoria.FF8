using System.Security.Cryptography;
using System.Text;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private readonly Dictionary<(int Target, ushort Ability, int Casts), (Ff7BattleGuestPhysicalHit Hit, Ff7BattleGuestContactContext Context, BattleDamageForecast Forecast, bool CanApplyParameterStatus)> smartForecasts = [];
    private readonly Dictionary<(int Target, bool ForcePhysical), (SmartPreviewInput Input, BattleSmartAttackPreview Preview)> smartPreviews = [];

    private readonly record struct SmartPreviewInput(CrossoverFf8BattleKit Kit, NativeCharacterVitals Working, Ff7BattleGuestContactContext Physical, Ff7BattleAiActor Target, bool MugHasItem, uint SourceStatuses, bool HasVisual, bool TargetReady, CapabilityKey Capability, long CapabilityVersion, bool ProcessActive, CrossoverSelectedActionContinuation? Continuation, ushort? Prepaid, SmartDrawInput Draw);

    public BattleSmartAttackPreview PreviewSmartAttack(int targetSlot, bool forcePhysical = false)
    {
        ushort savedStatuses = host.GetOriginSavedStatuses(ActorSlot);
        short timing = NativeGunbladeAttack.ForecastTiming(attack.GunbladeMode, (savedStatuses & 8) != 0);
        Ff7BattleGuestPhysicalHit physicalHit = ApplyOriginDamageLimit(CrossoverGunbladeHostAttack.ProjectContact(kit, timing), kit.Attack);
        Ff7BattleGuestContactContext physicalContext = host.GuestContactContext(ActorSlot, targetSlot, physicalHit, physical: true);
        bool mugHasItem = host.GuestMugHasItem(ActorSlot, targetSlot);
        uint statuses = host.GetGuestOriginBattleStatuses(ActorSlot);
        MagicAttackMode mode = encounter.Working.MagicSystem.AttackModes[kit.RecordRow];
        bool hasCommands = !kit.Commands.IsDefaultOrEmpty;
        bool canStockMagic = hasCommands && kit.Commands.Contains((byte)2);
        bool canDrawMagic = hasCommands && mode == MagicAttackMode.SmartMagic && !forcePhysical && !mugHasItem && targetSlot >= 4 && kit.Commands.Contains((byte)6);
        SmartDrawInput draw = canDrawMagic ? ReadSmartDrawInput() : default;
        var key = (targetSlot, forcePhysical);
        var input = new SmartPreviewInput(kit, encounter.Working, physicalContext, ReadSmartTarget(targetSlot), mugHasItem, statuses, attack.Visual is not null, host.IsActorPresentationReady(targetSlot), AbilityCapabilityKey(0, targetSlot, (ushort)(1 << targetSlot)), capabilityVersion, ProcessActive, selectedContinuation, host.GuestMagicPrepaidAbility(ActorSlot), draw);
        if (smartPreviews.TryGetValue(key, out var cached) && cached.Input == input)
        {
            return cached.Preview;
        }

        (BattleDamageForecast physical, _) = ReadSmartForecast(targetSlot, 0, physicalHit, physicalContext);
        List<BattleSmartAttackCandidate> candidates = [];
        StringBuilder revision = new();
        revision.Append(physicalContext with { RandomKernel = default }).Append('|').Append(mode).Append('|').Append(PlayerAttackTheftLevel);
        bool pendingCapability = false;
        bool canCast = mode == MagicAttackMode.SmartMagic &&
            hasCommands && kit.Commands[0] is 1 or 12 && (canStockMagic || draw.Sources != 0) && targetSlot >= 4 &&
            physicalContext.SourceVitals.Hp > 0 && physicalContext.TargetVitals.Hp > 0 &&
            Ff7GuestBattleStatuses.CanCastMagic(physicalContext.SourceVitals.Statuses);
        if (canCast && BattleSmartAttackSelector.ShouldConsiderMagic(forcePhysical, mugHasItem, physical.KillProbability))
        {
            IReadOnlyList<Ff7ResolvedEnemyExtension> drawSources = ReadSmartDrawSources(draw.Sources);
            foreach (BattleActionDefinition definition in assets.ActionDefinitions.Where(BattleSession.IsSmartSpell))
            {
                BattleNativeAction native = definition.NativeAction!;
                if ((physicalContext.TargetVitals.Statuses & Ff7NativeBattleStatuses.Reflect) != 0 && NativeBattleReflectionRules.CanReflect(native.Command, native.AttackFlags, native.AttackType))
                {
                    continue;
                }
                pendingCapability |= AppendSmartDrawCandidates(definition, targetSlot, drawSources, candidates, revision);
                if (!canStockMagic)
                {
                    continue;
                }
                MagicCastQuote quote = QuoteStockedMagic(definition);
                if (!quote.Allowed || quote.Available <= 0)
                {
                    continue;
                }
                if (AbilityTargetUnsupportedReason((ushort)definition.Id, targetSlot) is { } reason)
                {
                    pendingCapability |= reason == CapabilityPreparing;
                    continue;
                }
                Ff7BattleGuestPhysicalHit hit = DescribeOriginAction(native);
                Ff7BattleGuestContactContext context = host.GuestContactContext(ActorSlot, targetSlot, hit, physical: false);
                int stock = encounter.Working.GetMagicCount(kit.RecordRow, definition.Id);
                int casts = NativeBattleMagicRepetition.PlayerCounts(statuses, quote.Available, kit.StatusPassives)[^1];
                if (UsesBloodMagic((ushort)definition.Id) && (long)casts * BattleBloodMagic.Cost(checked((int)physicalContext.SourceVitals.MaxHp)) >= physicalContext.SourceVitals.Hp)
                {
                    continue;
                }
                if ((statuses & 0x40000) != 0)
                {
                    context = context with { Attack = context.Attack with { DamageScalePercent = context.Attack.DamageScalePercent * 75 / 100 } };
                }
                (BattleDamageForecast forecast, bool statusPriority) = ReadSmartForecast(targetSlot, (ushort)definition.Id, hit, context, casts);
                candidates.Add(new(definition, quote.Available, stock, casts, forecast, CanApplyParameterStatus: statusPriority));
                revision.Append('|').Append(native).Append('|').Append(quote.Available).Append('|').Append(stock).Append('|').Append(casts).Append('|').Append(context with { RandomKernel = default });
            }
        }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision.ToString())));
        string physicalName = PlayerAttackTheftLevel.HasValue ? assets.ReadNativeCommand(12).Name : kit.Attack.Name ?? "Attack";
        BattleSmartAttackPreview preview = new(ActorSlot.ToString(), targetSlot.ToString(), BattleAbility.Attack, 0, physicalName, 1, forcePhysical, hash, targetSlot, physical.ExpectedDamage, physical.KillProbability);
        BattleSmartAttackPreview selected = candidates.Count != 0 ? BattleSmartAttackSelector.Select(preview, candidates) : preview;
        if (!pendingCapability)
        {
            smartPreviews[key] = (input with { CapabilityVersion = capabilityVersion }, selected);
        }
        return selected;
    }

    private Ff7BattleAiActor ReadSmartTarget(int targetSlot)
    {
        IReadOnlyList<Ff7BattleActorState> actors = host.Actors;
        for (int index = 0; index < actors.Count; index++)
        {
            Ff7BattleAiActor actor = actors[index].Actor;
            if (actor.Slot == targetSlot)
            {
                return actor;
            }
        }
        throw new InvalidOperationException("The selected Smart Attack target is not in the host battle.");
    }

    public bool SubmitSmartAttack(BattleSmartAttackPreview preview)
    {
        if (PlayerAttackUnsupportedReason is not null || preview.TargetIndex is not int targetIndex || preview.ActorId != ActorSlot.ToString() || preview != PreviewSmartAttack(targetIndex, preview.ForcePhysical))
        {
            return false;
        }
        return preview.Ability switch
        {
            BattleAbility.Draw when preview.DrawSourceIndex is int source => host.SubmitGuestMagic(ActorSlot, targetIndex, DrawCastAbility(source, checked((byte)preview.ActionId))),
            BattleAbility.Magic => host.SubmitGuestMagicSequence(ActorSlot, checked((ushort)preview.ActionId), Enumerable.Repeat(checked((ushort)(1 << targetIndex)), preview.CastCount).ToArray()),
            BattleAbility.Attack => host.SubmitGuestAttack(ActorSlot, targetIndex),
            _ => false
        };
    }

    private (BattleDamageForecast Damage, bool CanApplyParameterStatus) ReadSmartForecast(int target, ushort ability, Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int casts = 1)
    {
        var key = (target, ability, casts);
        if (smartForecasts.TryGetValue(key, out var cached) && cached.Hit == hit && cached.Context == context)
        {
            return (cached.Forecast, cached.CanApplyParameterStatus);
        }
        (BattleDamageForecast forecast, bool statusPriority) = ForecastSmartMagicContact(hit, context, casts);
        smartForecasts[key] = (hit, context, forecast, statusPriority);
        return (forecast, statusPriority);
    }

    internal static BattleDamageForecast ForecastSmartContact(Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int casts = 1)
    {
        return ForecastSmartMagicContact(hit, context, casts).Damage;
    }

    internal static (BattleDamageForecast Damage, bool CanApplyParameterStatus) ForecastSmartMagicContact(Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int casts = 1, Func<byte, bool>? drawAdmission = null)
    {
        int hitPoints = checked((int)Math.Max(1, context.TargetVitals.Hp));
        Ff7BattleDamageActor? withReducedStats = context.TargetWithParameterStatus is { } reduced &&
            (reduced.Defense < context.Target.Defense || reduced.MagicDefense < context.Target.MagicDefense) ? reduced : null;
        bool statusApplied = false;
        int simulatedCasts = withReducedStats is null ? 1 : casts;
        int repeatedCasts = withReducedStats is null ? casts : 1;
        IReadOnlyList<byte>? resists = context.OriginStatusResistances;
        BattleDamageForecast forecast = BattleActionForecaster.FromSamples(Samples(), hitPoints, repeatedCasts);
        return (forecast, statusApplied);

        IEnumerable<(int Damage, double Weight)> Samples()
        {
            Ff7BattleRngState phaseState = new(new byte[8]);
            Ff7BattleRng random = new(context.RandomKernel.Span, phaseState);
            for (int phase = 0; phase < 256; phase++)
            {
                phaseState.Indices.AsSpan().Fill((byte)phase);
                random.Restore(phaseState);
                if (drawAdmission is not null && !drawAdmission(random.NextByte()))
                {
                    yield return (0, 1d);
                    continue;
                }

                Ff7BattleDamageActor target = context.Target;
                Ff7BattleActionVitals vitals = context.TargetVitals;
                int damage = 0;
                for (int cast = 0; cast < simulatedCasts && damage < hitPoints; cast++)
                {
                    Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, target, vitals, context.Attack, hit.StatusRecord, random, originStatusResistances: resists, originBattleStatuses: target.OriginBattleStatuses, originSourceStatuses: context.SourceVitals.OriginSavedStatuses, originTargetStatuses: vitals.OriginSavedStatuses);
                    damage += receipt.Damage.Damage;
                    vitals = receipt.Target;
                    if (withReducedStats is { } next && receipt.AddedParameterStatus is not null)
                    {
                        target = next;
                        statusApplied = true;
                    }
                }
                yield return (damage, 1d);
            }
        }
    }
}
