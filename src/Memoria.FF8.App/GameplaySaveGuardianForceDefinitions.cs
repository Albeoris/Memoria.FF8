using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

/// <summary>Composes selected installed GF layers before saved local intent and progression are overlaid.</summary>
internal static class GameplaySaveGuardianForceDefinitions
{
    internal static NativeCharacterVitals BindAbilityBehavior(NativeCharacterVitals vitals, GameAssets assets, GameplayTuningPolicy policy, GameplayTuning configured)
    {
        if (vitals.MenuDefinitions.CanonicalAbilityDefinitionWords.IsDefault)
        {
            return vitals;
        }
        return BindAbilityBehavior(vitals, assets.ReadNativeRefinementDefinitions(), policy.MenuRules, policy.Apply(configured), NativeBattleCommandVariantResources.Read(assets.Resources));
    }

    internal static NativeCharacterVitals BindAbilityBehavior(NativeCharacterVitals vitals, NativeRefinementDefinitions refinement, NativeMenuRules menuRules, GameplayTuning tuning, IReadOnlyList<NativeBattleCommandVariant>? commandVariants = null)
    {
        NativeGuardianForceMenuDefinitions menu = vitals.MenuDefinitions;
        ImmutableDictionary<int, string>.Builder behavior = ImmutableDictionary.CreateBuilder<int, string>();
        const int rareItem = 82;
        if (menu.IsAvailableAbility(rareItem) && tuning.RareItem != new RareItemProbabilities())
        {
            RareItemProbabilities stock = new();
            byte[] outcomes = Enumerable.Range(0, 256).Select(sample => (byte)tuning.RareItem.Select((byte)sample)).ToArray();
            if (!outcomes.SequenceEqual(Enumerable.Range(0, 256).Select(sample => (byte)stock.Select((byte)sample))))
            {
                behavior.Add(rareItem, Convert.ToHexString(SHA256.HashData(outcomes)));
            }
        }
        if (tuning.MultiItemCommand is int command)
        {
            string fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Command = command, Picks = 2, SeparateActions = true })));
            for (int ability = 1; ability < menu.AbilityCount; ability++)
            {
                if (menu.IsAvailableAbility(ability) && menu.CommandForAbility(ability) == command)
                {
                    behavior.Add(ability, fingerprint);
                }
            }
        }
        if (!refinement.KernelHash.Equals(vitals.KernelSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("Save with the original profile before switching the installed GF ability and refinement definitions.");
        }
        for (int id = 97; id < 116; id++)
        {
            if (!menu.IsAvailableAbility(id))
            {
                continue;
            }
            NativeRefinementAbility ability = refinement.Ability(id);
            NativeRefinementRecipe?[] recipes = refinement.Tables[ability.Kind].AsSpan(ability.First, ability.Last - ability.First + 1).ToArray();
            bool levelGate = menuRules.RequireLearnedGuardianRefinementLevel && recipes.Any(recipe => recipe is { Requirement: > 1 and <= 100 });
            behavior.Add(id, Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Recipes = recipes, LevelGate = levelGate }))));
        }
        foreach (NativeBattleCommandVariant variant in commandVariants ?? [])
        {
            for (int id = 1; id < menu.AbilityCount; id++)
            {
                bool matches = variant.RequiredAbility is string required ? vitals.Definitions.FindAbilityExtension(id)?.Id == required : menu.CommandForAbility(id) == variant.Command;
                if (menu.IsAvailableAbility(id) && matches)
                {
                    behavior[id] = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { Previous = behavior.GetValueOrDefault(id), Variant = variant })));
                }
            }
        }
        return vitals with { MenuDefinitions = menu with { AbilityBehaviorFingerprints = behavior.ToImmutable(), AbilityBehaviorBound = true } };
    }

    internal static NativeCharacterVitals Select(NativeCharacterVitals initialized, GameResourceHost selected)
    {
        return Select(initialized, GuardianForceAbilityProfileCoordinator.ResolveLayers(selected.GuardianForceMods, selected.Mods.Catalog, null));
    }

    internal static NativeCharacterVitals Select(NativeCharacterVitals initialized, ImmutableArray<GuardianForceAbilityPatchLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(initialized);
        if (layers.IsDefault)
        {
            throw new ArgumentException("Selected GF layers must have an explicit value.", nameof(layers));
        }
        if (layers.IsEmpty)
        {
            return initialized;
        }
        ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> source = initialized.GuardianForceProfile?.Source ?? (initialized.MenuDefinitions.SourceTemplates.IsDefault ? initialized.ResolveGuardianForceTemplates() : initialized.MenuDefinitions.SourceTemplates);
        string revision = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(initialized.MenuDefinitions)));
        GuardianForceAbilityProfile profile = new(source, revision, layers, [], []);
        profile.Validate();
        GuardianForceAbilityComposition composition = GuardianForceAbilityProfileCoordinator.Compose(profile, initialized.MenuDefinitions.AbilityPoints);
        NativeCharacterVitals result = initialized.ApplyGuardianForceTemplates(composition.Templates) with { GuardianForceProfile = profile };
        result.Validate();
        return result;
    }
}
