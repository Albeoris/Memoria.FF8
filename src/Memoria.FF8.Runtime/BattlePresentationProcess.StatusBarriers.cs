using System.Collections.Immutable;

namespace Memoria.FF8.Runtime;

public sealed partial class BattlePresentationProcess
{
    private NativeBattleGraphicsState BreakReflectedBarrier(NativeBattleGraphicsState graphics, BattleModelOwner reflector, NativeBattleModelLifecycleServices? services)
    {
        var barriers = resources.NativeGraphics!.Rules.StatusBarriers;
        if (barriers.IsDefaultOrEmpty || barriers.FirstOrDefault(barrier => barrier.ImpactResource == 38 && barrier.ImpactOnBreakOnly) is not { ImpactEffect: ushort effect } rule ||
            !graphics.ActorModels.TryGet(reflector, out NativeBattleGraphicsModel? model) || model.Flags8 is not uint flags || (flags & (1u << rule.ModelStatusBit)) == 0 ||
            services is not null && services.Facts.TryGetValue(reflector, out NativeBattleModelActorFacts? actor) && (actor.RawBattleStatuses.GetValueOrDefault() & 0x80) != 0)
        {
            return graphics;
        }
        model = SetNativeGraphicsFlags(reflector, model, flags & ~(1u << rule.ModelStatusBit), graphics);
        graphics = graphics with { ActorModels = graphics.ActorModels.Set(reflector, model) };
        TryScheduleNativeShatter(effect, reflector, graphics);
        return graphics;
    }

    private (NativeBattleGraphicsState Graphics, NativeBattleGraphicsModel Model) AdvanceStatusBarriers(NativeBattleGraphicsState graphics, BattleModelOwner owner, NativeBattleGraphicsModel model)
    {
        NativeBattleGraphicsRules rules = resources.NativeGraphics!.Rules;
        if (rules.StatusBarriers.IsDefaultOrEmpty || (model.Flags0 & 0x4004) != 0 || (graphics.Flags & 1) != 0 ||
            !NativeBattleStatusIcons.VisibleDuringAction(graphics.Flags, rules.ShowStatusDuringEffects) || model.Flags8 is not uint flags || (flags & 0x400002) != 0)
        {
            return (graphics, model);
        }
        foreach (NativeBattleStatusBarrier barrier in rules.StatusBarriers)
        {
            if (!barrier.ShowDome || (flags & (1u << barrier.ModelStatusBit)) == 0)
            {
                continue;
            }
            ImmutableDictionary<byte, ushort> angles = model.StatusBarrierAngles ?? ImmutableDictionary<byte, ushort>.Empty;
            ushort angle = angles.GetValueOrDefault(barrier.BattleStatusBit);
            NativeBattleModuleDraw draw = new(NativeBattleModuleDrawKind.Defensive, 0)
            {
                Anchor = ReadNativeModelAnchor(graphics, owner),
                Phase = 7,
                Variant = barrier.MeshVariant,
                Scale = (short)barrier.Scale,
                Rotation = model.Rotation14 ?? throw new InvalidDataException("A visible barrier requires its actor’s orientation."),
                Orientation = (short)angle,
                PilotIdentity = NativePilotModelIdentity(0x570650, owner, barrier.BattleStatusBit)
            };
            int index = graphics.ModuleDraws.Length;
            graphics = graphics with { ModuleDraws = graphics.ModuleDraws.Add(draw) };
            graphics = SubmitNativeModulePackets(graphics, index, index + 1);
            model = model with { StatusBarrierAngles = angles.SetItem(barrier.BattleStatusBit, (ushort)((angle + barrier.RotationStep) & 4095)) };
        }
        return (graphics, model);
    }
}
