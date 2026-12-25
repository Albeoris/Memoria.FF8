using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Runtime;

public sealed partial class Ff7BattleSession
{
    private Func<int, Vector3>? secondaryActorTranslation;

    public Ff7BattleSecondaryState? SecondaryEffects
    {
        get
        {
            if (state.Camera is not { ScreenFlashes: > 0 } camera)
            {
                return state.SecondaryEffects;
            }

            Ff7BattleSecondaryState secondary = state.SecondaryEffects ?? new();
            return secondary with
            {
                ScreenPulses = [.. Enumerable.Repeat(new Ff7BattleActorScreenPulse(250, 250, 250), camera.ScreenFlashes), .. secondary.ScreenPulses],
                DrawOrder = [.. Enumerable.Range(0, camera.ScreenFlashes).Select(index => new Ff7BattleSecondaryDraw(Ff7BattleSecondaryDrawKind.ScreenPulse, index)), .. secondary.DrawOrder.Select(draw => draw.Kind == Ff7BattleSecondaryDrawKind.ScreenPulse ? draw with { Index = draw.Index + camera.ScreenFlashes } : draw)]
            };
        }
    }
    public Ff7BattleStageFadeState? StageFade => state.StageFade;
    public Ff7BattleStageFadeState? RenderStageFade => state.RenderStageFade ?? state.StageFade;

    private void ApplyPrimarySecondaryReceipts(Ff7BattlePrimaryState primary)
    {
        if (primary.SecondaryCallbacks.Count != 0)
        {
            state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleCallbacks(EnsureSecondaryEffects(), primary.SecondaryCallbacks) };
        }
    }

    private static void ValidateSecondaryReceipts(Ff7BattlePrimaryState primary)
    {
        if (primary.SecondaryCallbacks is null || primary.SecondaryCallbacks.Count > Ff7BattleSecondaryEffects.Capacity || primary.SecondaryCallbacks.Any(callback => callback is not { Age: 0 } || !(IsValidTailLaserSecondary(callback) || IsValidElectromagSecondary(callback) || callback is Ff7BattleTimedBillboard { IsValid: true } or Ff7BattleReviveFade { Position: not null } or Ff7BattleGunDustCallback { Position: not null } or Ff7BattleWaveSpark { Position: not null, Napalm: true })))
        {
            throw new InvalidDataException("FFVII primary effect produced invalid secondary callbacks.");
        }
    }

    private void ScheduleActionScreenPulse(byte delay)
    {
        state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleCallback(EnsureSecondaryEffects(), new Ff7BattleDelayedScreenPulseCallback(delay)) };
    }

    private void ScheduleActionScreenFade()
    {
        state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleCallback(EnsureSecondaryEffects(), new Ff7BattleScreenFadeCallback()) };
    }

    private void ScheduleActorDust(int slot, ReadOnlySpan<byte> operands)
    {
        state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleDust(EnsureSecondaryEffects(), slot, operands) };
    }

    private void ScheduleActorGun(int slot, ReadOnlySpan<byte> operands)
    {
        int bone = unchecked((sbyte)animations!.JointSelector(ActorModel(slot), operands[0]));
        state = state with { SecondaryEffects = Ff7BattleSecondaryEffects.ScheduleGun(EnsureSecondaryEffects(), slot, bone, BinaryPrimitives.ReadInt16LittleEndian(operands[1..]), operands[3], operands[4]) };
    }

    private Ff7BattleSecondaryState EnsureSecondaryEffects()
    {
        if (state.SecondaryEffects is { } current)
        {
            return current;
        }
        Ff7BattleSecondaryState secondary = new();
        foreach (Ff7BattleDelayedSound sound in state.Sounds?.Pending ?? [])
        {
            secondary = Ff7BattleSecondaryEffects.ScheduleSound(secondary, sound.Sound, sound.Delay);
        }
        foreach (Ff7BattleHitmarkState hitmark in state.Hitmarks)
        {
            secondary = hitmark.Anchor is null
                ? Ff7BattleSecondaryEffects.ScheduleHitmark(secondary, hitmark.Target, hitmark.Definition, ImpactAnchor(hitmark.Target), CollisionRadius(hitmark.Target), hitmark.Flipped)
                : Ff7BattleSecondaryEffects.ImportHitmark(secondary, hitmark);
        }
        state = state with { SecondaryEffects = secondary, Hitmarks = [], Sounds = state.Sounds is { } sounds ? sounds with { Pending = [] } : null };
        return secondary;
    }

    private Vector3 SecondaryActorPoint(int slot, int bone, Vector3 point)
    {
        (int clip, int frame) = RenderActorPose(slot);
        string model = ActorModel(slot);
        Ff7BattlePlacement placement = RenderActorPlacement(slot);
        BattleActorPoseTransform? extra = ActorModelOutput(slot).PoseTransform;
        if (RenderActorLimit(slot) is not null)
        {
            ushort limit = ActorModelState(slot).Render?.Limit ?? VisualLimitId(slot)!.Value;
            return bone < 0
                ? animations!.LimitWeaponPosition(model, clip, frame, placement, limit, point, extra)
                : animations!.LimitBonePosition(model, clip, frame, placement, limit, bone, point, extra);
        }
        return bone < 0
            ? animations!.BaseWeaponPosition(model, clip, frame, placement, point, extra)
            : animations!.BaseBonePoint(model, clip, frame, placement, bone, point, extra);
    }

    private static Ff7BattleSecondaryState CopySecondaryEffects(Ff7BattleSecondaryState source)
    {
        return source with { Slots = source.Slots.ToArray(), Muzzles = source.Muzzles.ToArray(), Casings = source.Casings.ToArray(), Sparks = source.Sparks.ToArray(), Dust = source.Dust.ToArray(), Hitmarks = source.Hitmarks.ToArray(), SoundIds = source.SoundIds.ToArray(), ActorWrites = source.ActorWrites.ToArray(), ScreenPulses = source.ScreenPulses.ToArray(), LimitPreparations = source.LimitPreparations.ToArray(), SummonSparks = source.SummonSparks.ToArray(), WaveSparks = source.WaveSparks.ToArray(), TailLaserDraws = source.TailLaserDraws.ToArray(), ElectromagSprites = source.ElectromagSprites.ToArray(), Trails = source.Trails.ToArray(), ReviveModels = source.ReviveModels.ToArray(), Billboards = source.Billboards.ToArray(), DrawOrder = source.DrawOrder.ToArray() };
    }

    private static bool IsValidElectromagSecondary(Ff7BattleSecondaryCallback? callback) => callback switch
    {
        Ff7BattleElectromagFragment { Age: >= 0 and <= 15, Position: not null, Frame: >= 0 } => true,
        Ff7BattleElectromagSpinningFragment { Age: >= 0 and <= 15, Position: not null, Velocity: not null, Frame: >= 0 } => true,
        _ => false
    };

    private static void ValidateSecondaryEffects(Ff7BattleSnapshot snapshot)
    {
        if (snapshot.SecondaryEffects is not { } secondary)
        {
            return;
        }
        if (secondary.Slots is not { Count: Ff7BattleSecondaryEffects.Capacity } || secondary.Muzzles is null || secondary.Casings is null || secondary.Sparks is null || secondary.Dust is null || secondary.Hitmarks is null || secondary.SoundIds is null || secondary.DrawOrder is null || secondary.ActorWrites is null || secondary.ScreenPulses is null || secondary.SummonSparks is null || secondary.LimitPreparations is null || secondary.WaveSparks is null || secondary.TailLaserDraws is null || secondary.ReviveModels is null || secondary.Billboards is null || secondary.Trails is null || secondary.ElectromagSprites is null || secondary.ElectromagSprites.Any(draw => draw is null || draw.Position is null || draw.Resource is < 0 or >= 20 || draw.Frame < 0) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.Electromag && (uint)draw.Index >= secondary.ElectromagSprites.Count) || secondary.TailLaserDraws.Any(draw => !IsValidTailLaserDraw(draw)) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.TailLaser && (uint)draw.Index >= secondary.TailLaserDraws.Count) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.WaveSpark && (uint)draw.Index >= secondary.WaveSparks.Count) || secondary.DrawOrder.Count > Ff7BattleSecondaryEffects.Capacity || secondary.Muzzles.Count + secondary.Casings.Count + secondary.Sparks.Count + secondary.Dust.Count + secondary.Hitmarks.Count + secondary.SoundIds.Count + secondary.ScreenPulses.Count + secondary.SummonSparks.Count + secondary.LimitPreparations.Count + secondary.WaveSparks.Count + secondary.TailLaserDraws.Count + secondary.ElectromagSprites.Count + secondary.Trails.Count + secondary.ReviveModels.Count + secondary.Billboards.Count > Ff7BattleSecondaryEffects.Capacity)
        {
            throw new InvalidDataException("FFVII secondary effects require their original callback slots and draw receipts.");
        }
        if (secondary.Billboards.Any(draw => draw is not { IsValid: true }) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.Billboard && (uint)draw.Index >= secondary.Billboards.Count))
        {
            throw new InvalidDataException("Invalid FFVII secondary billboard.");
        }
        if (secondary.ReviveModels.Any(draw => draw is not { Position: not null, FadeOut: >= 0 and < 15 } || draw.ScriptAge != 32 + draw.FadeOut) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.Revive && (uint)draw.Index >= secondary.ReviveModels.Count))
        {
            throw new InvalidDataException("FFVII revival fade lost its original pose or draw index.");
        }
        if (secondary.Trails.Any(draw => draw is null || !ValidEdge(draw.Start) || !ValidEdge(draw.End) || (uint)draw.StartColor > 0xFFFFFF || (uint)draw.EndColor > 0xFFFFFF) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.Trail && (uint)draw.Index >= secondary.Trails.Count))
        {
            throw new InvalidDataException("FFVII battle trail lost a segment or draw receipt.");
        }
        if (secondary.SummonSparks.Any(spark => !ValidSpark(spark)) || secondary.LimitPreparations.Any(draw => draw is null || draw.Position is null || (uint)draw.Frame > 15 || !Enum.IsDefined(draw.Kind)) || secondary.DrawOrder.Any(draw => draw.Kind == Ff7BattleSecondaryDrawKind.SummonSpark && (uint)draw.Index >= secondary.SummonSparks.Count || draw.Kind == Ff7BattleSecondaryDrawKind.LimitPreparation && (uint)draw.Index >= secondary.LimitPreparations.Count))
        {
            throw new InvalidDataException("FFVII battle preparation lost its mesh or sprite receipt.");
        }
        static bool ValidSpark(Ff7BattleSummonSpark? spark) => spark is { Position: not null, Age: >= 0 and < 8, Palette: 2 or 7 or 9 or 13 or 14, X: >= -200 and <= 200, Y: >= -200 and <= 200 };
        bool ValidLink(int index) => (uint)index < secondary.Slots.Count && secondary.Slots[index] is Ff7BattleTrailSegment;
        static bool ValidEdge(Ff7BattleBraverTrail? edge) => edge is { Base: not null, Tip: not null };
        foreach (Ff7BattleSecondaryCallback? callback in secondary.Slots)
        {
            if (callback is null)
            {
                continue;
            }
            if (callback is Ff7BattleDelayedDustCallback dust && (dust.Actor < 0 || dust.Offset is null || dust.Age > dust.Delay))
            {
                throw new InvalidDataException("FFVII delayed dust lost its source, local offset or delay.");
            }
            int actor = callback switch
            {
                Ff7BattleActorUvAnimationCallback uvCallback => uvCallback.Actor,
                Ff7BattleGunEmitter emitter => emitter.Actor,
                Ff7BattleDelayedDustCallback sourceDust => sourceDust.Actor,
                Ff7BattleTrailEmitter trail => trail.Actor,
                Ff7BattleGunMuzzleCallback muzzle => muzzle.Actor,
                Ff7BattleHitmarkOwnerCallback owner => owner.Target,
                Ff7BattleHitmarkSpriteCallback sprite => sprite.Target,
                Ff7BattleDelayedActorHitmarkCallback delayed => delayed.Actor,
                Ff7BattleBossDeathShakeCallback shake => shake.State.Target,
                Ff7BattleLimitPreparationEntry preparation => preparation.Actor,
                _ => -1
            };
            if (callback.Age is < 0 or int.MaxValue || actor != -1 && snapshot.Actors.All(candidate => candidate.Actor.Slot != actor) || callback is Ff7BattleBossDeathShakeCallback { State.Remaining: < 0 or > 64 } || callback is Ff7BattleLimitPreparationEntry { Bone: < 0 } || callback is Ff7BattleWaveSpark { Age: > 7 } || callback is Ff7BattleTailLaserSecondary && !IsValidTailLaserSecondary(callback) || (callback is Ff7BattleElectromagFragment or Ff7BattleElectromagSpinningFragment) && !IsValidElectromagSecondary(callback) || callback is Ff7BattleDelayedSoundCallback { Delay: < 0 or > 255 } || callback is Ff7BattleGunEmitter { Bone: < -1 } || callback is Ff7BattleGunMuzzleCallback { Bone: < -1 } || callback is Ff7BattleGunCasingCallback { Bounces: < 0 or > 1 } || callback is Ff7BattleHitmarkOwnerCallback { Definition: null } or Ff7BattleHitmarkOwnerCallback { Definition.Cues: null })
            {
                throw new InvalidDataException("FFVII secondary effect callback has an invalid owner or cursor.");
            }
            bool invalidPreparation = callback switch
            {
                Ff7BattleLimitPreparationEntry entry => !Enum.IsDefined(entry.Kind) || (uint)entry.Actor >= 10,
                Ff7BattleLimitPreparationEmitter wrapper => !Enum.IsDefined(wrapper.Kind) || wrapper.Position is null || wrapper.Age > 12,
                Ff7BattleLimitPreparationMesh mesh => !Enum.IsDefined(mesh.Kind) || mesh.Position is null || mesh.Age > 15,
                Ff7BattleSummonSparkEmitter sparks => sparks.Position is null || sparks.Age > 22,
                Ff7BattleTimedBillboard billboard => !billboard.IsValid,
                Ff7BattleReviveFade revive => revive.Position is null || revive.Age > 15,
                Ff7BattleSummonSpark spark => !ValidSpark(spark),
                _ => false
            };
            if (invalidPreparation)
            {
                throw new InvalidDataException("FFVII battle preparation lost its source, geometry or callback cursor.");
            }
            if (callback is Ff7BattleTrailEmitter ownerTrail)
            {
                bool invalidSample = ownerTrail.Age == 0 ? ownerTrail.Previous is not null : !ValidEdge(ownerTrail.Previous);
                bool invalidLink = ownerTrail.Age == 0 || ownerTrail.Color == 0 ? ownerTrail.Last.HasValue : ownerTrail.Last is not int last || !ValidLink(last);
                bool invalidColor = (uint)ownerTrail.Color > 0xFFFFFF || (uint)ownerTrail.Decrement > ownerTrail.Color || ownerTrail.Color > 0 && ownerTrail.Decrement == 0;
                if ((uint)ownerTrail.Actor >= 10 || ownerTrail.Age >= Math.Max(1, (int)ownerTrail.Duration) || invalidSample || invalidLink || invalidColor)
                {
                    throw new InvalidDataException("FFVII battle trail emitter has an invalid cursor, packed color or previous sample.");
                }
            }
            if (callback is Ff7BattleTrailSegment edge && (!ValidEdge(edge.Edge) || (uint)edge.Color > 0xFFFFFF || edge.Decrement is <= 0 or > 0xFFFFFF || edge.Next is int next && (!ValidLink(next) || ReferenceEquals(secondary.Slots[next], edge))))
            {
                throw new InvalidDataException("FFVII battle trail edge has an invalid color, point or link.");
            }
            if (callback is Ff7BattleScreenFadeCallback fade && (fade.Age > Ff7BattleScreenFadeCallback.HoldAge || fade.Age != 0 && secondary.ScreenFadeOpacity is null))
            {
                throw new InvalidDataException("FFVII screen fade has an invalid callback or lost its shared opacity.");
            }
            if (callback is Ff7BattleActorUvAnimationCallback uv && (uv.State is null || uv.State.Delay > 255 || uv.Selector >= 8 || string.IsNullOrWhiteSpace(uv.Model)))
            {
                throw new InvalidDataException("FFVII actor UV animation lost its original selector, source model or delay.");
            }
            if (callback is Ff7BattleDelayedActorHitmarkCallback hitmark && (hitmark.Delay is < 0 or > 255 || hitmark.Definition?.Cues is null))
            {
                throw new InvalidDataException("FFVII delayed actor hitmark has an invalid definition or delay.");
            }
        }
    }
}
