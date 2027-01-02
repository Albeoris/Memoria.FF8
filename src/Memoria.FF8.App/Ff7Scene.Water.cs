using Memoria.FF7.Runtime;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7Scene
{
    private readonly Dictionary<int, (Ff7NativeWaterEffectSample Sample, IFf7ActorAppearance? Appearance, int PartyCharacter, long AppearanceEpoch, Ff7NativePartVisibilityState? Visibility, Ff7ModelRenderOverrides Effects)> waterAppearanceEffects = [];

    private IReadOnlyDictionary<int, Ff7ModelRenderOverrides> PrepareWaterAppearanceEffects(Ff7Session session, Ff7FieldProcess process)
    {
        Dictionary<int, Ff7ModelRenderOverrides>? prepared = null;
        IFf7ActorAppearance? mapped = FieldAppearance is { SupportsVertexColorBindings: true } selected ? selected : null;
        foreach (Ff7Actor actor in process.Actors)
        {
            if (!actor.Visible || actor.NativeWaterEffect is not { OwnsColors: true, DisplayedSample: { } sample } water || mapped is null && actor.NativeCustomLighting?.Displayed is not null)
            {
                continue;
            }
            prepared ??= [];
            if (waterAppearanceEffects.TryGetValue(actor.Slot, out var cached) && ReferenceEquals(cached.Sample, sample) && ReferenceEquals(cached.Appearance, mapped) && cached.PartyCharacter == actor.PartyCharacter && cached.AppearanceEpoch == actor.AppearanceEpoch && ReferenceEquals(cached.Visibility, actor.PartVisibility))
            {
                prepared.Add(actor.Slot, cached.Effects);
                continue;
            }
            Ff7ModelRenderOverrides effects = mapped is null ? CreateWaterModelEffects(water, actor.PartVisibility) : PrepareMappedWaterEffects(session, actor, water, sample, mapped);
            waterAppearanceEffects[actor.Slot] = (sample, mapped, actor.PartyCharacter, actor.AppearanceEpoch, actor.PartVisibility, effects);
            prepared.Add(actor.Slot, effects);
        }
        if (prepared is null)
        {
            waterAppearanceEffects.Clear();
            return System.Collections.ObjectModel.ReadOnlyDictionary<int, Ff7ModelRenderOverrides>.Empty;
        }
        foreach (int slot in waterAppearanceEffects.Keys)
        {
            if (!prepared.ContainsKey(slot))
            {
                waterAppearanceEffects.Remove(slot);
            }
        }
        return prepared;
    }

    private static Ff7ModelRenderOverrides PrepareMappedWaterEffects(Ff7Session session, Ff7Actor actor, Ff7NativeWaterEffectState water, Ff7NativeWaterEffectSample sample, IFf7ActorAppearance appearance)
    {
        Ff7NativeWaterEffectPose? pose = sample.SamplingPose;
        if (pose is null)
        {
            Ff7Actor presented = session.PrepareActorPresentation(actor);
            pose = new(actor.Model, actor.Animation, (actor.AnimationFrame16 >> 4) << 4, checked((byte)actor.Direction), presented.X4096 / 4096f, presented.Y4096 / 4096f, presented.Z4096 / 4096f);
        }
        Ff7FieldWaterColorRegion region = sample.ColorRegion ?? (session.Host.NativeWaterGeometryCapture ?? throw new InvalidOperationException("Water appearance restoration requires the selected native geometry owner."))(actor, session.Field.Cameras[0], sample.Parameters).ColorRegion ?? throw new InvalidDataException("Water appearance restoration requires its sampled native color region.");
        Ff7ActorVisual visual = new(actor.Entity, pose.ModelIndex, checked((int)(pose.X * 4096)), checked((int)(pose.Y * 4096)), checked((int)(pose.Z * 4096)), pose.Direction, pose.AnimationIndex, pose.AnimationFrame16)
        {
            PartyCharacter = actor.PartyCharacter
        };
        return CreateWaterAppearanceEffects(water, appearance, visual, session.Field.Models.Models[pose.ModelIndex], session.Models[pose.ModelIndex], region, actor.PartVisibility);
    }

    internal static Ff7ModelRenderOverrides CreateWaterAppearanceEffects(Ff7NativeWaterEffectState water, IFf7ActorAppearance appearance, Ff7ActorVisual pose, Memoria.FF7.Formats.PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, Ff7FieldWaterColorRegion region, Ff7NativePartVisibilityState? visibility = null)
    {
        Ff7ModelRenderOverrides effects = CreateWaterModelEffects(water, visibility);
        if ((pose.AnimationFrame16 & 15) != 0 || pose.AnimationBlend is not null)
        {
            throw new InvalidDataException("Water appearance colors require their captured native pose.");
        }
        if (!appearance.SupportsVertexColorBindings || !appearance.TrySampleVertices(pose, descriptor, original, region.LocalVertexScale, out IReadOnlyList<System.Numerics.Vector3> vertices))
        {
            return effects;
        }
        region.Validate();
        bool[] modified = Ff7FieldRenderer.CaptureAppearanceVertexColorMask(vertices, region);
        Ff7FieldWaterParameters parameters = water.DisplayedSample!.Parameters;
        return effects with
        {
            AppearanceVertexColor = (vertex, color) =>
            {
                if ((uint)vertex >= modified.Length)
                {
                    throw new InvalidDataException("Water appearance colors require the captured target vertex identity.");
                }
                short blue = region.ProfileSix ? Ff7FieldWaterGeometryMath.ProfileSixBlueOffset(parameters.Blue, vertex) : parameters.Blue;
                return modified[vertex] ? Ff7NativeColorOffset.Shade(color, parameters.Red, parameters.Green, blue) : color;
            }
        };
    }

    internal static Ff7ModelRenderOverrides CreateWaterModelEffects(Ff7NativeWaterEffectState water, Ff7NativePartVisibilityState? visibility = null)
    {
        water.Validate();
        visibility?.Validate();
        Ff7NativeWaterEffectSample sample = water is { OwnsColors: true, DisplayedSample: { } displayed } ? displayed : throw new InvalidDataException("Native water colors require their captured material owner.");
        Dictionary<int, Ff7FieldWaterPartMask> parts = sample.Parts.ToDictionary(part => part.Part);
        return new(part => visibility is null || Ff7NativePartVisibility.PartVisible(visibility, part), null, false)
        {
            SourceVertexColor = (part, vertex, original) =>
            {
                if (!parts.TryGetValue(part, out Ff7FieldWaterPartMask? sampled))
                {
                    return original;
                }
                if ((uint)vertex >= sampled.ModifiedVertices.Length)
                {
                    throw new InvalidDataException("Native water colors require their original vertex topology.");
                }
                short blue = sampled.BlueOffsets?[vertex] ?? sample.Parameters.Blue;
                return sampled.ModifiedVertices[vertex] ? Ff7NativeColorOffset.Shade(original, sample.Parameters.Red, sample.Parameters.Green, blue) : original;
            }
        };
    }
}
