using System.Collections.Immutable;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private readonly Func<GameplayTuningPolicy>? readGameplayPolicy;
    private GameplayTuningPolicy GameplayPolicy => readGameplayPolicy?.Invoke() ?? (modelOverrides as GameResourceHost)?.GameplayPolicy ?? GameplayTuningPolicy.Empty;

    public GameplayTuning ReadGameplayTuning() => (session.State.PendingGameplayPreferences ?? session.State.GameplayPreferences).Tuning;

    public string? GameplayTuningUnavailableReason(string field) => GameplayPolicy.UnavailableReason(field) ?? session.MagicMutationUnavailableReason;

    public string GameplayTuningStatus => session.State.PendingGameplayPreferences is not null ? "Changes take effect after the current battle." : "Changes apply to this playthrough.";

    public void EditGameplayTuning(GameplayTuning submitted)
    {
        GameplayTuning configured = session.State.ConfiguredGameplayTuning ?? session.State.GameplayPreferences.Tuning;
        GameplayTuningPolicy policy = GameplayPolicy;
        GameplayTuning next = policy.EditConfigured(configured, submitted);
        session.ConfigureGameplayTuning(next, policy.Apply(next));
    }

    public void SynchronizeGameplayTuning()
    {
        BattleDifficulty difficulty = session.State.GameplayPreferences.Difficulty;
        if (session.State.Scene != SceneKind.Title && modelOverrides is GameResourceHost host && !host.HasGameplayDifficulty(difficulty))
        {
            throw host.DifficultyPreparationException(difficulty);
        }
        GameplayTuningPolicy policy = GameplayPolicy;
        if (!session.HasActiveBattle)
        {
            if (modelOverrides is GameResourceHost guardianHost)
            {
                session.SynchronizeGuardianRoster(guardianHost.GuardianRules.Roster);
            }
            ImmutableDictionary<int, byte> costs = (modelOverrides as GameResourceHost)?.GuardianRules.AbilityPointCosts ?? ImmutableDictionary<int, byte>.Empty;
            session.SetGuardianForceAbilityPointCosts(costs, policy.DrawPolicy);
        }
        SynchronizeExtendedRoster(policy);
        SynchronizeStatPolicies();
        GameplayTuning configured = session.State.ConfiguredGameplayTuning ?? session.State.GameplayPreferences.Tuning;
        GameplayTuning effective = policy.Apply(configured);
        if (ReadGameplayTuning() == effective || session.MagicMutationUnavailableReason is not null)
        {
            return;
        }
        session.ConfigureGameplayTuning(configured, effective);
    }

    private void SynchronizeStatPolicies()
    {
        if (session.State.CharacterVitals is not { } vitals || session.HasActiveBattle || session.State.PendingBattleEncounter is not null || session.MagicMutationUnavailableReason is not null)
        {
            return;
        }
        NativeStatDefinitions selected = assets.SelectStatPolicies(vitals.Definitions);
        if (vitals.Definitions != selected)
        {
            session.SetCharacterVitals(vitals with { Definitions = selected }, updateFieldCheckpoints: true);
        }
    }

    private void SynchronizeExtendedRoster(GameplayTuningPolicy policy)
    {
        GameState state = session.State;
        if (legacyGameplayProjection || readGameplayPolicy is null && modelOverrides is not GameResourceHost || state.Scene is not (SceneKind.Field or SceneKind.WorldMap) || state.Scene == SceneKind.Field && state.EventState is not null && !HasCurrentFieldAllocation || session.HasActiveBattle || state.PendingBattleEncounter is not null || session.MagicMutationUnavailableReason is not null)
        {
            return;
        }
        Events.ConfigureExtendedRoster(policy.ExtendedRosterEnabled || state.NewGamePlus?.RequiresExpandedRoster == true);
    }

    public void ConfigureGameplayPreferences(GameplayPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (session.State.GameplayPreferences.Difficulty != BattleDifficulty.Hardcore)
        {
            preferences = preferences.NormalizeForDifficulty();
        }
        if (battle is not null && preferences.DrawOncePerSpell != session.State.GameplayPreferences.DrawOncePerSpell)
        {
            throw new InvalidOperationException("Draw once per spell cannot change until the battle ends.");
        }
        if (battle is not null && preferences.InvincibilityOncePerBattle != session.State.GameplayPreferences.InvincibilityOncePerBattle)
        {
            throw new InvalidOperationException("Invincibility once per battle cannot change until the battle ends.");
        }
        if (battle is not null && preferences.LimitOncePerTurn != session.State.GameplayPreferences.LimitOncePerTurn)
        {
            throw new InvalidOperationException("Limit once per turn cannot change until the battle ends.");
        }
        if (battle is not null && preferences.SelphieCardSlots != session.State.GameplayPreferences.SelphieCardSlots)
        {
            throw new InvalidOperationException("Selphie card Slots cannot change until the battle ends.");
        }
        if (battle is not null && preferences.GuardianFormsEnabled != session.State.GameplayPreferences.GuardianFormsEnabled)
        {
            throw new InvalidOperationException("GF Transformations cannot change until the battle ends.");
        }
        BattleDifficulty previous = session.State.GameplayPreferences.Difficulty;
        if (modelOverrides is GameResourceHost host && !host.TryPrepareGameplayDifficulty(preferences.Difficulty))
        {
            InvalidOperationException failure = host.DifficultyPreparationException(preferences.Difficulty);
            host.RequestGameplayDifficulty(previous);
            throw failure;
        }
        session.SetGameplayPreferences(preferences);
        if (battle is not null)
        {
            battle.SetDifficulty(preferences.Difficulty);
            battle.SetMode(preferences.AtbMode);
            battle.SetGunbladeMode(preferences.GunbladeMode);
            session.SetLiveBattle(battle);
        }
    }

    internal static BattleSession CreateLiveBattleSession(BattleDefinition definition, GameplayPreferences preferences, GameAssets game, BattleAssets assets, BattleEncounter? encounter = null)
    {
        preferences.Validate();
        ImmutableArray<BattleGuardianFormResources> forms = preferences.GuardianFormsEnabled ? definition.GuardianFormResources : [];
        if (preferences.GuardianFormsEnabled && !definition.GuardianFormsEnabled && forms.IsDefaultOrEmpty)
        {
            forms = InstalledGuardianForms.Read(game).Resources;
        }
        BattleSession active = new(definition with { LimitOncePerTurn = preferences.LimitOncePerTurn, InvincibilityOncePerBattle = preferences.InvincibilityOncePerBattle, SelphieCardSlots = preferences.SelphieCardSlots, DrawOncePerSpell = preferences.DrawOncePerSpell, GuardianFormsEnabled = preferences.GuardianFormsEnabled, Tuning = preferences.Tuning, GuardianFormResources = forms }, preferences.AtbMode);
        active.SetDifficulty(preferences.Difficulty);
        active.SetGunbladeMode(preferences.GunbladeMode);
        return InstalledBattlePresentation.Attach(active, game, assets, encounter);
    }
}
