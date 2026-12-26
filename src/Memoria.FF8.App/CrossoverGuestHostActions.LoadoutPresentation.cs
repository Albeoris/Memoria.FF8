using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class CrossoverGuestHostActions
{
    private readonly Dictionary<BattleLimitFamily, NativeBattleGraphicsResource> familyResources = [];
    private readonly Dictionary<BattleLimitFamily, string> familyResourceFailures = [];

    private void BindLoadoutFamilyResources()
    {
        if (!kit.UsesEffectiveEquipment)
        {
            return;
        }
        BattleCombatantDefinition actor = new()
        {
            IsPlayer = true,
            ModelId = kit.CharacterId,
            Costume = kit.Costume,
            WeaponId = kit.Weapon,
            WeaponProfile = kit.WeaponProfile
        };
        foreach (BattleNativeLimitFamilyDefinition family in kit.AssignedLimitFamilies)
        {
            if (!kit.HasLimitFamily(family.Family) || family.Definition.CharacterId == actor.ModelId && actor.WeaponProfile?.ResourceOwner == actor.ModelId)
            {
                continue;
            }
            try
            {
                familyResources.Add(family.Family, assets.ReadNativeLimitPresentationResource(actor, family.Family, attack.StandingResource));
            }
            catch (Exception error) when (error is NotSupportedException or FileNotFoundException)
            {
                familyResourceFailures.Add(family.Family, error.Message);
            }
        }
    }

    private bool CanUseLimitFamily(BattleLimitFamily family)
    {
        return kit.HasLimitFamily(family) && !familyResourceFailures.ContainsKey(family);
    }

    private NativeBattleGraphicsResource ReadLimitFamilyResource(BattleLimitFamily family)
    {
        return familyResources.GetValueOrDefault(family) ?? attack.StandingResource;
    }

    private NativeBattleGraphicsResource ReadActionSource(BattleNativeAction action, BattleLimitFamily? retainedFamily)
    {
        return (retainedFamily ?? ReadActionFamily(action.Command, action.ActionId)) is { } family ? ReadLimitFamilyResource(family) : attack.StandingResource;
    }

    private BattleLimitFamily? ReadActionFamily(byte command, ushort actionId)
    {
        return command switch
        {
            5 or 249 or 250 => BattleLimitFamily.Renzokuken,
            11 or 239 or 241 => BattleLimitFamily.Duel,
            14 or 237 or 238 => BattleLimitFamily.Shot,
            15 => BattleLimitFamily.BlueMagic,
            16 or 247 => BattleLimitFamily.Slot,
            19 => actionId == 4 ? BattleLimitFamily.AngelWing : BattleLimitFamily.Combine,
            _ => kit.AssignedLimitFamilies.FirstOrDefault(entry => entry.Definition.Command == command && entry.Definition.CharacterId is >= 6 and <= 10)?.Family
        };
    }

    private IReadOnlyList<CrossoverGuestAbility> ApplyFamilyPresentationAvailability(IReadOnlyList<CrossoverGuestAbility> choices)
    {
        if (familyResourceFailures.Count == 0)
        {
            return choices;
        }
        return choices.Select(choice =>
        {
            // The two Rinoa selections are expanded separately when their original story conditions allow them.
            if (choice.Command == 19 || choice.RuleUnsupportedReason is not null)
            {
                return choice;
            }
            BattleLimitFamily? family = choice.GuardianSummon?.Attacks.Any(attack => attack.SummonEffect is { Kind: GuardianEffectKind.Angelo or GuardianEffectKind.Howl }) == true
                ? BattleLimitFamily.Combine
                : ReadActionFamily(choice.Command, choice.NativeAction?.ActionId ?? 0);
            return family.HasValue && familyResourceFailures.TryGetValue(family.Value, out string? reason) ? choice with { RuleUnsupportedReason = reason } : choice;
        }).ToArray();
    }

    private BattleLimitFamily? RetainedCastFamily(BattleNativeAction action)
    {
        if (action.SummonEffect is { Kind: GuardianEffectKind.Angelo or GuardianEffectKind.Howl })
        {
            return BattleLimitFamily.Combine;
        }
        return angelWingCast && action.Command == 2 ? BattleLimitFamily.AngelWing : null;
    }

    private CrossoverFf8BattleActorVisual CastVisual(CrossoverFf8BattleActorVisual basis, CrossoverGuestFireHostState current)
    {
        CrossoverNativeMagicPresentationState presentation = current.Presentation;
        NativeBattleGraphicsResource resource = presentation.Action is { } action ? ReadActionSource(action, presentation.SourceLimitFamily) : attack.StandingResource;
        return basis with { Model = presentation.Cast.Model, OriginToHost = current.Placement.ActorMatrix, BodyTextures = presentation.BodyTextures, Textures = presentation.Textures, SuppressEquipment = resource.EquipmentPresentationRole == NativeBattleEquipmentPresentationRole.FreeHands };
    }
}
