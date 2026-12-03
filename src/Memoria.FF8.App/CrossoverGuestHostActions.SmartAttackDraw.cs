using System.Collections.Immutable;
using System.Text;
using Memoria.FF7.Runtime;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private readonly record struct SmartDrawInput(ushort Sources, ImmutableArray<CrossoverGuestDrawSource> Consumed, ImmutableArray<byte> Discovered);

    private SmartDrawInput ReadSmartDrawInput()
    {
        ushort sources = 0;
        IReadOnlyList<Ff7BattleActorState> actors = host.Actors;
        for (int index = 0; index < actors.Count; index++)
        {
            Ff7BattleAiActor actor = actors[index].Actor;
            if (IsAvailableDrawSource(actor))
            {
                sources |= (ushort)(1 << actor.Slot);
            }
        }
        return new(sources, encounter.ConsumedDrawSources, encounter.KnownDrawMagic);
    }

    private IReadOnlyList<Ff7ResolvedEnemyExtension> ReadSmartDrawSources(ushort liveSlots)
    {
        return liveSlots == 0 ? [] : Enumerable.Range(4, 6).Where(slot => (liveSlots & (1 << slot)) != 0).Select(host.EnemyExtension).OfType<Ff7ResolvedEnemyExtension>().Where(source => source.DrawSlots.Length != 0).ToArray();
    }

    private bool AppendSmartDrawCandidates(BattleActionDefinition spell, int targetSlot, IReadOnlyList<Ff7ResolvedEnemyExtension> sources, List<BattleSmartAttackCandidate> candidates, StringBuilder revision)
    {
        byte magic = checked((byte)spell.Id);
        if (sources.Count == 0 || !encounter.KnowsMagic(magic))
        {
            return false;
        }

        bool pendingCapability = false;
        Ff7BattleGuestPhysicalHit? hit = null;
        Ff7BattleGuestContactContext? context = null;
        foreach (Ff7ResolvedEnemyExtension source in sources)
        {
            int sourceSlot = source.ActorSlot;
            if (!encounter.CanDraw(sourceSlot, magic) ||
                Array.Find(source.DrawSlots, slot => slot.MagicId == magic) is not { } drawSlot || DrawQuantity(source, drawSlot, spell, 31) == 0)
            {
                continue;
            }

            ushort ability = DrawCastAbility(sourceSlot, magic);
            if (AbilityTargetUnsupportedReason(ability, targetSlot) is { } reason)
            {
                pendingCapability |= reason == CapabilityPreparing;
                continue;
            }

            hit ??= ApplyDrawCastScale(CrossoverBattleAbilityRules.Describe(kit, spell.NativeAction!));
            context ??= host.GuestContactContext(ActorSlot, targetSlot, hit, physical: false);
            var forecast = ForecastSmartMagicContact(hit, context, drawAdmission: roll => DrawQuantity(source, drawSlot, spell, roll) > 0);
            candidates.Add(new(spell, 1, 0, 1, forecast.Damage, sourceSlot.ToString(), sourceSlot, forecast.CanApplyParameterStatus));
            revision.Append('|').Append(ability).Append('|').Append(source.Level).Append('|').Append(drawSlot.Resistance).Append('|').Append(context with { RandomKernel = default });
        }
        return pendingCapability;
    }
}
