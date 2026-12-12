using System.Collections.Immutable;
using System.Security.Cryptography;

namespace Memoria.FF8.Runtime;

/// <summary>An explicit owner-scoped source bank replacement, resolved before native pose decoding.</summary>
public sealed record NativeBattleAnimationBankOverride(string Bank, uint? SourceDirectory, bool Linked, string SourceFingerprint, ImmutableArray<byte> Animations)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public BattleVisualPose? VisualPose { get; init; }
    public ImmutableArray<byte> ActionBoneAliases { get; init; } = [];
    public ImmutableArray<NativeBattleActionMatrix> ActionBoneFrames { get; init; } = [];
    public NativeBattlePoseRetargetBinding? RetargetBinding { get; init; }
}

public sealed partial record NativeBattleGraphicsResource
{
    public ImmutableArray<NativeBattleAnimationBankOverride> AnimationBankOverrides { get; init; } = [];

    public NativeBattleGraphicsResource BindPartyEntryAnimationBank()
    {
        ImmutableArray<NativeBattleModelDatSource> sources = ModelLoadSources ?? throw new InvalidDataException("Party entry requires its selected model files.");
        ImmutableArray<byte> body = sources.Single(source => !source.Linked).ReadPartyEntryAnimations();
        if (body.IsEmpty)
        {
            return this;
        }
        ImmutableArray<byte> linked = LinkedPoseSource is null ? [] : sources.Single(source => source.Linked).ReadPartyEntryAnimations();
        return BindAnimationBytes(body, linked);
    }

    internal NativeBattleGraphicsResource BindAnimationBytes(ImmutableArray<byte> body, ImmutableArray<byte> linked)
    {
        NativeBattlePoseSource pose = (PoseSource ?? throw new InvalidDataException("A party animation bank requires its selected body skeleton.")) with { Animations = body };
        NativeBattlePoseSource? weapon = LinkedPoseSource;
        if (!linked.IsDefaultOrEmpty)
        {
            weapon = (weapon ?? throw new InvalidDataException("A paired party animation bank requires its selected weapon skeleton.")) with { Animations = linked };
        }
        NativeBattleGraphicsResource selected = this with
        {
            PoseSource = pose,
            AnimationFrames = NativeBattlePoseDecoder.ReadFrameCounts(pose.Animations.AsSpan()),
            LinkedPoseSource = weapon,
            LinkedAnimationFrames = weapon is null ? [] : NativeBattlePoseDecoder.ReadFrameCounts(weapon.Animations.AsSpan()),
            UsesBodyVisualSlots = UsesBodyVisualSlots && (VisualBody is null || body.AsSpan().SequenceEqual(PoseSource!.Animations.AsSpan())),
            UsesWeaponVisualSlots = UsesWeaponVisualSlots && (VisualWeapon is null || (LinkedGeometryUsesBodySkeleton == true ? body.AsSpan().SequenceEqual(PoseSource!.Animations.AsSpan()) : linked.IsDefaultOrEmpty || linked.AsSpan().SequenceEqual(LinkedPoseSource!.Animations.AsSpan())))
        };
        // Both the staged loader and the direct resource reader call this method with the actual party-entry DAT slab.
        return selected.ApplyAnimationBankOverrides("entry");
    }

    public NativeBattleGraphicsResource ApplyAnimationBankOverrides(string? bank, uint? directory = null)
    {
        NativeBattlePoseSource? body = Replace(PoseSource, false, out BattleVisualPose? visualBody);
        NativeBattlePoseSource? weapon = Replace(LinkedPoseSource, true, out BattleVisualPose? visualWeapon);
        bool embedded = bank is null && directory is null || bank is "embedded" or "entry";
        return this with
        {
            PoseSource = body,
            LinkedPoseSource = weapon,
            AnimationFrames = body is null ? AnimationFrames : NativeBattlePoseDecoder.ReadFrameCounts(body.Animations.AsSpan()),
            LinkedAnimationFrames = weapon is null ? LinkedAnimationFrames : NativeBattlePoseDecoder.ReadFrameCounts(weapon.Animations.AsSpan()),
            VisualBody = visualBody ?? VisualBody,
            VisualWeapon = visualWeapon ?? VisualWeapon,
            UsesBodyVisualSlots = VisualBody is null || visualBody is not null || embedded && UsesBodyVisualSlots,
            UsesWeaponVisualSlots = VisualWeapon is null || visualWeapon is not null || embedded && UsesWeaponVisualSlots
        };

        NativeBattlePoseSource? Replace(NativeBattlePoseSource? source, bool linked, out BattleVisualPose? visual)
        {
            visual = null;
            NativeBattleAnimationBankOverride[] matches = AnimationBankOverrides.Where(item => item.Linked == linked && (bank is not null ? item.Bank == bank : directory is not null && item.SourceDirectory == directory)).ToArray();
            if (matches.Length == 0 || source is null)
            {
                return source;
            }
            if (matches.Length != 1)
            {
                throw new InvalidDataException("The active model has duplicate overrides for an explicitly bound animation bank.");
            }
            NativeBattleAnimationBankOverride replacement = matches[0];
            visual = replacement.VisualPose;
            string fingerprint = Convert.ToHexString(SHA256.HashData(source.Animations.AsSpan()));
            if (fingerprint != replacement.SourceFingerprint)
            {
                if (source.Animations.AsSpan().SequenceEqual(replacement.Animations.AsSpan()))
                {
                    NativeBattlePoseSource existing = source with { ActionBoneAliases = replacement.ActionBoneAliases.IsDefaultOrEmpty ? source.ActionBoneAliases : replacement.ActionBoneAliases, ActionBoneFrames = replacement.ActionBoneFrames.IsDefaultOrEmpty ? source.ActionBoneFrames : replacement.ActionBoneFrames, RetargetBinding = replacement.RetargetBinding ?? source.RetargetBinding };
                    existing.Validate();
                    return existing;
                }
                throw new InvalidDataException("An animation bank override no longer matches its bound source revision.");
            }
            NativeBattlePoseSource result = source with { Animations = replacement.Animations, ActionBoneAliases = replacement.ActionBoneAliases.IsDefaultOrEmpty ? source.ActionBoneAliases : replacement.ActionBoneAliases, ActionBoneFrames = replacement.ActionBoneFrames.IsDefaultOrEmpty ? source.ActionBoneFrames : replacement.ActionBoneFrames, RetargetBinding = replacement.RetargetBinding ?? source.RetargetBinding };
            result.Validate();
            return result;
        }
    }
}
