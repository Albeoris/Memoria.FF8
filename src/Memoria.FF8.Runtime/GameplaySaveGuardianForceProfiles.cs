using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace Memoria.FF8.Runtime;

internal static class GameplaySaveGuardianForceProfiles
{
    internal static GameplaySaveGuardianForceIdentity? Capture(NativeCharacterVitals vitals)
    {
        NativeGuardianForceMenuDefinitions menu = vitals.MenuDefinitions;
        bool translated = !menu.RemovedAbilities.IsDefault;
        if (!translated && menu.CanonicalAbilityDefinitionWords.IsDefault)
        {
            return null;
        }
        // A learning-cost override changes the price of future AP, not the identity of earned abilities.
        // Keep the installed resource price in the signature for compatibility with unmodified saves.
        ImmutableSortedDictionary<int, string>.Builder fingerprints = ImmutableSortedDictionary.CreateBuilder<int, string>();
        if (!menu.CanonicalAbilityDefinitionWords.IsDefault)
        {
            for (int id = 1; id < menu.CanonicalAbilityDefinitionWords.Length; id++)
            {
                if (menu.IsAvailableAbility(id))
                {
                    uint data = menu.CanonicalAbilityDefinitionWords[id];
                    fingerprints.Add(id, Fingerprint(menu, id, data, (byte)data));
                }
            }
        }
        ImmutableArray<NativeGuardianForceAbilityExtension> extensions = menu.Extensions.IsDefault ? [] : menu.Extensions;
        foreach (NativeGuardianForceAbilityExtension extension in extensions)
        {
            uint data = extension.AbilityPoints | (uint)extension.Parameter << 8 | (uint)extension.Value << 16 | (uint)extension.Data << 24;
            fingerprints.Add(extension.Ability, Fingerprint(menu, extension.Ability, data, extension.AbilityPoints, extension.Kind));
        }
        return new(vitals.KernelSha256, vitals.InitOutSha256, extensions.Select(extension => new GameplaySaveGuardianForceIdentityBinding(extension.Ability, extension.Id)).ToImmutableArray())
        {
            Translated = translated,
            CompleteBehavior = menu.AbilityBehaviorBound,
            DefinitionFingerprints = fingerprints.Count == 0 ? null : fingerprints.ToImmutable()
        };
    }

    internal static GameplaySaveCharacters Transfer(GameplaySaveCharacters saved, NativeCharacterVitals installed, RareItemProbabilities? savedRareItem)
    {
        GameplaySaveGuardianForceIdentity? source = saved.GuardianForceIdentity;
        GameplaySaveGuardianForceIdentity? destination = Capture(installed);
        if (source is null ? destination?.Translated != true
            : destination is not null && source.Translated == destination.Translated && source.Extensions.SequenceEqual(destination.Extensions)
                && (source.DefinitionFingerprints is null || destination.DefinitionFingerprints is null || source.CompleteBehavior != destination.CompleteBehavior
                    ? source.KernelSha256 == destination.KernelSha256 && source.InitializationSha256 == destination.InitializationSha256
                    : source.DefinitionFingerprints.SequenceEqual(destination.DefinitionFingerprints)))
        {
            return saved;
        }
        ImmutableSortedDictionary<int, string>? previous = source?.DefinitionFingerprints;
        if (previous is null || destination?.DefinitionFingerprints is null)
        {
            throw new NotSupportedException("The saved GF ability definitions could not be established for this profile change. Open the save with its original profile and write a new gameplay snapshot before switching.");
        }

        Dictionary<string, int> extensions = destination.Extensions.ToDictionary(entry => entry.Id, entry => entry.Ability, StringComparer.Ordinal);
        Dictionary<int, int> matches = [];
        HashSet<int> reset = [];
        foreach ((int id, string hash) in previous)
        {
            int resolved = id;
            if (id >= NativeGuardianForceAbilityExtension.FirstAbility)
            {
                string? named = source?.Extensions.FirstOrDefault(entry => entry.Ability == id)?.Id;
                if (named is null || !extensions.TryGetValue(named, out resolved))
                {
                    continue;
                }
            }
            if (!destination.DefinitionFingerprints.TryGetValue(resolved, out string? targetHash))
            {
                continue;
            }
            if (targetHash == hash || source!.KernelSha256 == destination.KernelSha256 && MatchesPreviousPrice(saved, installed.MenuDefinitions, id, resolved, hash) || id == 82 && savedRareItem is not null && MatchesSavedRareItem(installed.MenuDefinitions, savedRareItem, hash))
            {
                matches.Add(id, resolved);
            }
            else
            {
                reset.Add(resolved);
            }
        }
        NativeGuardianForceMenuDefinitions menu = installed.MenuDefinitions;
        NativeCharacterVitals baseline = installed.ApplyGuardianForceTemplates(installed.ResolveGuardianForceTemplates());
        ImmutableArray<ImmutableArray<GuardianForceAbilityTemplate>> templates = installed.ResolveGuardianForceTemplates();
        GameplaySaveGuardianForce[] guardians = saved.GuardianForces.Select((guardian, id) => Transfer(guardian, baseline.GuardianForces[id], menu.ResolveLearning(id), templates[id], matches, reset)).ToArray();
        NativeCharacterVital[] characters = saved.Records.Select(character => character with
        {
            Junction = character.Junction with { Commands = TransferSlots(character.Junction.Commands, matches), Abilities = TransferSlots(character.Junction.Abilities, matches) }
        }).ToArray();
        GameplaySaveGuardianForceRecovery? recovery = saved.PendingGuardianForceRecovery;
        if (recovery is not null)
        {
            recovery = recovery with { GuardianForces = recovery.GuardianForces.Select(row => row is null ? null : row with { Abilities = row.Abilities.Where(entry => matches.ContainsKey(entry.Ability)).Select(entry => entry with { Ability = matches[entry.Ability] }).ToArray() }).ToArray() };
        }
        return saved with { Records = characters, GuardianForces = guardians, PendingGuardianForceRecovery = recovery, GuardianForceIdentity = destination };
    }

    private static GameplaySaveGuardianForce Transfer(GameplaySaveGuardianForce saved, NativeGuardianForceVital baseline, ImmutableArray<NativeGuardianForceLearningRule> rules, ImmutableArray<GuardianForceAbilityTemplate> templates, Dictionary<int, int> matches, HashSet<int> reset)
    {
        Dictionary<int, int> sources = matches.ToDictionary(entry => entry.Value, entry => entry.Key);
        Dictionary<int, GuardianForceAbilityProgress> previous = saved.Progression?.Abilities.ToDictionary(entry => entry.Ability) ?? [];
        Dictionary<int, GuardianForceAbilityProgress> ledger = (baseline.Progression?.Abilities ?? []).Where(entry => !sources.ContainsKey(entry.Ability) && !reset.Contains(entry.Ability)).ToDictionary(entry => entry.Ability);
        NativeGuardianForceLearnedBank learned = new(saved.LearnedBank.Low & 1, saved.LearnedBank.High & (0xFFFUL << 52));
        byte[] points = baseline.AbilityProgress.ToArray();
        uint forgotten = baseline.ForgottenAbilities;
        for (int slot = 0; slot < rules.Length; slot++)
        {
            int ability = rules[slot].Ability;
            if (reset.Contains(ability))
            {
                points[slot] = 0;
                forgotten &= ~(1u << slot);
                continue;
            }
            if (!sources.TryGetValue(ability, out int source))
            {
                continue;
            }
            int occurrence = rules.Take(slot).Count(rule => rule.Ability == rules[slot].Ability);
            int previousSlot = saved.AbilityBindings.IsDefault ? -1 : saved.AbilityBindings.Select((ability, index) => (ability, index)).Where(entry => entry.ability == source).Select(entry => entry.index).Skip(occurrence).FirstOrDefault(-1);
            points[slot] = previousSlot >= 0 ? saved.AbilityProgress[previousSlot] : checked((byte)(previous.GetValueOrDefault(source)?.EarnedPoints ?? 0));
            forgotten &= ~(1u << slot);
            if (previousSlot >= 0 ? (saved.ForgottenAbilities & (1u << previousSlot)) != 0 : previous.GetValueOrDefault(source)?.Forgotten == true)
            {
                forgotten |= 1u << slot;
            }
        }
        HashSet<int> active = templates.Select(entry => entry.Ability).ToHashSet();
        foreach (int ability in active.Where(reset.Contains))
        {
            ledger.Add(ability, new(ability, false));
        }
        NativeGuardianForceLearningRule[] nativeRules = rules.ToArray();
        foreach ((int source, int destination) in matches)
        {
            bool isLearned = saved.LearnedBank.Has(source);
            if (isLearned)
            {
                learned = learned.Add(destination);
            }
            if (previous.TryGetValue(source, out GuardianForceAbilityProgress? progress))
            {
                ledger[destination] = progress with { Ability = destination, ItemTaught = progress.ItemTaught || isLearned && !active.Contains(destination) };
            }
            else if (isLearned || active.Contains(destination))
            {
                int slot = Array.FindIndex(nativeRules, rule => rule.Ability == destination);
                ledger[destination] = new(destination, isLearned, slot < 0 ? 0 : points[slot], !isLearned && slot >= 0 && (forgotten & (1u << slot)) != 0, isLearned && !active.Contains(destination));
            }
        }
        foreach (int ability in ledger.Keys.Where(ability => !sources.ContainsKey(ability) && !reset.Contains(ability) && baseline.LearnedBank.Has(ability)))
        {
            learned = learned.Add(ability);
        }
        return saved with
        {
            LearnedBank = learned,
            AbilityProgress = points.ToImmutableArray(),
            ForgottenAbilities = forgotten,
            Learning = matches.TryGetValue(saved.Learning, out int target) ? checked((byte)target) : (byte)0,
            Progression = new(saved.Progression?.Initialized == true || baseline.Progression?.Initialized == true || (saved.Flags & 1) != 0, ledger.Values.OrderBy(entry => entry.Ability).ToImmutableArray()),
            AbilityBindings = rules.Select(rule => rule.Ability).ToImmutableArray(),
            AlertDisabled = sources.ContainsKey(78) ? saved.AlertDisabled : baseline.AlertDisabled,
            MoveFindDisabled = sources.ContainsKey(79) ? saved.MoveFindDisabled : baseline.MoveFindDisabled,
            EncHalfDisabled = sources.ContainsKey(80) ? saved.EncHalfDisabled : baseline.EncHalfDisabled,
            EncNoneDisabled = sources.ContainsKey(81) ? saved.EncNoneDisabled : baseline.EncNoneDisabled,
            RareItemDisabled = sources.ContainsKey(82) ? saved.RareItemDisabled : baseline.RareItemDisabled
        };
    }

    private static bool MatchesPreviousPrice(GameplaySaveCharacters saved, NativeGuardianForceMenuDefinitions menu, int previous, int ability, string savedHash)
    {
        // Older versions included a selected AP override in the signature. Match it against a known
        // package price or the AP recorded at learning without accepting a change of ability behavior.
        NativeGuardianForceAbilityExtension? extension = menu.FindExtension(ability);
        uint data = extension is null ? menu.CanonicalAbilityDefinitionWords[ability]
            : extension.AbilityPoints | (uint)extension.Parameter << 8 | (uint)extension.Value << 16 | (uint)extension.Data << 24;
        bool Matches(int points) => Fingerprint(menu, ability, data, points, extension?.Kind) == savedHash;

        if (menu.AbilityPointCosts.TryGetValue(ability, out byte price) && Matches(price))
        {
            return true;
        }
        foreach (GameplaySaveGuardianForce guardian in saved.GuardianForces)
        {
            if (guardian.Progression?.Abilities.FirstOrDefault(entry => entry.Ability == previous && entry.Learned && entry.EarnedPoints > 0) is { } learned && Matches(learned.EarnedPoints))
            {
                return true;
            }
        }
        return false;
    }

    private static bool MatchesSavedRareItem(NativeGuardianForceMenuDefinitions menu, RareItemProbabilities probabilities, string savedHash)
    {
        // Older saves included the effective slot distribution in the ability hash.
        // Recreate that hash with the installed definition so changes to the ability itself still invalidate it.
        const int ability = 82;
        if (menu.CanonicalAbilityDefinitionWords.IsDefault || menu.AbilityBehaviorFingerprints.ContainsKey(ability))
        {
            return false;
        }
        byte[] outcomes = Enumerable.Range(0, 256).Select(sample => (byte)probabilities.Select((byte)sample)).ToArray();
        string behavior = Convert.ToHexString(SHA256.HashData(outcomes));
        NativeGuardianForceMenuDefinitions previous = menu with { AbilityBehaviorFingerprints = menu.AbilityBehaviorFingerprints.Add(ability, behavior) };
        uint data = menu.CanonicalAbilityDefinitionWords[ability];
        return Fingerprint(previous, ability, data, menu.ResolveAbilityPointCost(ability, (byte)data)) == savedHash;
    }

    private static uint TransferSlots(uint slots, Dictionary<int, int> matches)
    {
        uint remapped = 0;
        for (int slot = 0; slot < 4; slot++)
        {
            int shift = slot * 8;
            if (matches.TryGetValue((byte)(slots >> shift), out int ability))
            {
                remapped |= (uint)ability << shift;
            }
        }
        return remapped;
    }

    private static string Fingerprint(NativeGuardianForceMenuDefinitions menu, int ability, uint native, int points, NativeGuardianForceAbilityKind? kind = null)
    {
        int command = menu.CommandForAbility(ability);
        BattleDrawPolicy? draw = command == 6 ? menu.DrawPolicy : null;
        BattleDrawPolicy? changedDraw = draw is null ? null : draw with { Quantity = draw.Quantity == BattleDrawQuantityRule.Original ? null : draw.Quantity, Cast = draw.Cast == BattleDrawCastRule.Original ? null : draw.Cast };
        string? commandSource = command > 0 && !menu.BattleCommandDefinitionFingerprints.IsDefault && command < menu.BattleCommandDefinitionFingerprints.Length ? menu.BattleCommandDefinitionFingerprints[command] : null;
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Native = native & 0xFFFFFF00u,
            Points = points,
            Kind = kind,
            Command = commandSource,
            Draw = changedDraw is { Quantity: null, Cast: null, StockPreservingPassiveMask: 0, RequireBattleMagicForSpell: false } ? null : changedDraw,
            Behavior = menu.AbilityBehaviorFingerprints.GetValueOrDefault(ability)
        })));
    }
}
