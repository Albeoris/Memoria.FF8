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
        return this with
        {
            PoseSource = pose,
            AnimationFrames = NativeBattlePoseDecoder.ReadFrameCounts(pose.Animations.AsSpan()),
            LinkedPoseSource = weapon,
            LinkedAnimationFrames = weapon is null ? [] : NativeBattlePoseDecoder.ReadFrameCounts(weapon.Animations.AsSpan())
        };
    }

    public NativeBattleGraphicsResource ApplyAnimationBankOverrides(string? bank, uint? directory = null)
    {
        NativeBattlePoseSource? body = Replace(PoseSource, false);
        NativeBattlePoseSource? weapon = Replace(LinkedPoseSource, true);
        BattleVisualPose? Visual(bool linked) => AnimationBankOverrides.FirstOrDefault(item => item.Linked == linked && (bank is not null ? item.Bank == bank : directory.HasValue && item.SourceDirectory == directory))?.VisualPose;
        return this with { PoseSource = body, LinkedPoseSource = weapon, AnimationFrames = body is null ? AnimationFrames : NativeBattlePoseDecoder.ReadFrameCounts(body.Animations.AsSpan()), LinkedAnimationFrames = weapon is null ? LinkedAnimationFrames : NativeBattlePoseDecoder.ReadFrameCounts(weapon.Animations.AsSpan()), VisualBody = Visual(false) ?? VisualBody, VisualWeapon = Visual(true) ?? VisualWeapon };

        NativeBattlePoseSource? Replace(NativeBattlePoseSource? source, bool linked)
        {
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
