using System.Security.Cryptography;
using System.Text;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private readonly Dictionary<(int Target, ushort Ability, int Casts), (Ff7BattleGuestPhysicalHit Hit, Ff7BattleGuestContactContext Context, BattleDamageForecast Forecast)> smartForecasts = [];

    public BattleSmartAttackPreview PreviewSmartAttack(int targetSlot, bool forcePhysical = false)
    {
        Ff7BattleGuestPhysicalHit physicalHit = CrossoverGunbladeHostAttack.ProjectContact(kit, 0);
        Ff7BattleGuestContactContext physicalContext = host.GuestContactContext(ActorSlot, targetSlot, physicalHit, physical: true);
        BattleDamageForecast physical = ReadSmartForecast(targetSlot, 0, physicalHit, physicalContext);
        List<BattleSmartAttackCandidate> candidates = [];
        StringBuilder revision = new();
        revision.Append(physicalContext with { RandomKernel = default }).Append('|').Append(encounter.Working.MagicSystem.AttackModes[kit.RecordRow]).Append('|').Append(PlayerAttackTheftLevel);
        bool canCast = !forcePhysical && encounter.Working.MagicSystem.AttackModes[kit.RecordRow] == MagicAttackMode.SmartMagic &&
            !kit.Commands.IsDefaultOrEmpty && kit.Commands[0] is 1 or 12 && kit.Commands.Contains((byte)2) && targetSlot >= 4 &&
            physicalContext.SourceVitals.Hp > 0 && physicalContext.TargetVitals.Hp > 0 &&
            Ff7GuestBattleStatuses.CanCastMagic(physicalContext.SourceVitals.Statuses);
        if (canCast && physical.KillProbability <= 0.9)
        {
            foreach (BattleActionDefinition definition in assets.ActionDefinitions.Where(BattleSession.IsSmartSpell))
            {
                BattleNativeAction native = definition.NativeAction!;
                MagicCastQuote quote = MagicCastingService.Quote(encounter.Working, kit.RecordRow, definition.Id, MagicCastContext.Battle, characterId: kit.CharacterId);
                if (!quote.Allowed || quote.Available <= 0 || AbilityTargetUnsupportedReason((ushort)definition.Id, targetSlot) is not null)
                {
                    continue;
                }
                Ff7BattleGuestPhysicalHit hit = CrossoverBattleAbilityRules.Describe(kit, native);
                Ff7BattleGuestContactContext context = host.GuestContactContext(ActorSlot, targetSlot, hit, physical: false);
                int stock = encounter.Working.GetMagicCount(kit.RecordRow, definition.Id);
                uint statuses = host.GetGuestOriginBattleStatuses(ActorSlot);
                int casts = NativeBattleMagicRepetition.PlayerCounts(statuses, quote.Available, kit.StatusPassives)[^1];
                if ((statuses & 0x40000) != 0)
                {
                    context = context with { Attack = context.Attack with { DamageScalePercent = context.Attack.DamageScalePercent * 75 / 100 } };
                }
                candidates.Add(new(definition, quote.Available, stock, casts, ReadSmartForecast(targetSlot, (ushort)definition.Id, hit, context, casts)));
                revision.Append('|').Append(native).Append('|').Append(quote.Available).Append('|').Append(stock).Append('|').Append(casts).Append('|').Append(context with { RandomKernel = default });
            }
        }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revision.ToString())));
        string physicalName = PlayerAttackTheftLevel.HasValue ? assets.ReadNativeCommand(12).Name : kit.Attack.Name ?? "Attack";
        BattleSmartAttackPreview preview = new(ActorSlot.ToString(), targetSlot.ToString(), BattleAbility.Attack, 0, physicalName, 1, forcePhysical, hash, targetSlot, physical.ExpectedDamage, physical.KillProbability);
        return BattleSmartAttackSelector.Select(preview, candidates);
    }

    public bool SubmitSmartAttack(BattleSmartAttackPreview preview)
    {
        if (PlayerAttackUnsupportedReason is not null || preview.TargetIndex is not int targetIndex || preview.ActorId != ActorSlot.ToString() || preview != PreviewSmartAttack(targetIndex, preview.ForcePhysical))
        {
            return false;
        }
        return preview.Ability == BattleAbility.Magic
            ? host.SubmitGuestMagicSequence(ActorSlot, checked((ushort)preview.ActionId), Enumerable.Repeat(checked((ushort)(1 << targetIndex)), preview.CastCount).ToArray())
            : host.SubmitGuestAttack(ActorSlot, targetIndex);
    }

    private BattleDamageForecast ReadSmartForecast(int target, ushort ability, Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int casts = 1)
    {
        var key = (target, ability, casts);
        if (smartForecasts.TryGetValue(key, out var cached) && cached.Hit == hit && cached.Context == context)
        {
            return cached.Forecast;
        }
        BattleDamageForecast forecast = ForecastSmartContact(hit, context, casts);
        smartForecasts[key] = (hit, context, forecast);
        return forecast;
    }

    internal static BattleDamageForecast ForecastSmartContact(Ff7BattleGuestPhysicalHit hit, Ff7BattleGuestContactContext context, int casts = 1)
    {
        return BattleActionForecaster.FromSamples(Samples(), checked((int)Math.Max(1, context.TargetVitals.Hp)), casts);

        IEnumerable<(int Damage, double Weight)> Samples()
        {
            Ff7BattleRngState phaseState = new(new byte[8]);
            Ff7BattleRng random = new(context.RandomKernel.Span, phaseState);
            for (int phase = 0; phase < 256; phase++)
            {
                phaseState.Indices.AsSpan().Fill((byte)phase);
                random.Restore(phaseState);
                Ff7BattleActionReceipt receipt = Ff7NativeBattleActionResolver.ResolveGuestContact(context.Source, context.SourceVitals, context.Target, context.TargetVitals, context.Attack, hit.StatusRecord, random);
                yield return (receipt.Damage.Damage, 1d);
            }
        }
    }
}
