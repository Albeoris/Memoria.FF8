using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public static class NativeRefinementInput
{
    public static (int Recipe, int Row) Validate(PlayerAction action)
    {
        string[] parts = action.Text?.Split(':') ?? [];
        if (action.Kind != PlayerActionKind.RefineItems || !NativeRefinementDefinitions.IsRefinementAbility(action.Value) || action.Quantity is null or < 1 or > 100 || parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int recipe) || recipe is < 0 or > 255 || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int row) || row is < 0 or > 7 || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.CameraHorizontal != 0)
        {
            throw new ArgumentException("Refinement requires a supported native menu ability, recipe:row text and an explicit batch count from 1 through 100.", nameof(action));
        }
        return (recipe, row);
    }
}

public sealed partial class EventEngine
{
    public Func<NativeRefinementDefinitions>? ResolveNativeRefinementDefinitions { get; set; }

    private bool ApplyRefinementAction(PlayerAction action)
    {
        (int recipe, int row) = NativeRefinementInput.Validate(action);
        bool activeMenu = partyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
        if (!activeMenu && !CanOpenFieldMenu)
        {
            return false;
        }
        NativeRefinementDefinitions definitions = ResolveNativeRefinementDefinitions?.Invoke() ?? throw new NotSupportedException("Refinement requires original installed recipe definitions.");
        int kind = definitions.Ability(action.Value).Kind;
        if (kind is 0 or 2 && services.CharacterVitals?.IsMenuCharacterAvailable(row, services.WorldControls) != true)
        {
            throw new InvalidOperationException("Refinement selected a character outside the current native menu roster.");
        }
        NativeRefinementResult next = definitions.Refine(services.CharacterVitals ?? throw new NotSupportedException("Refinement has no character owner."), services.Economy ?? throw new NotSupportedException("Refinement has no inventory owner."), services.CardInventory, action.Value, recipe, row, action.Quantity!.Value, services.GameplayPreferences.CardModOnce, services.RefinedCardIds, NativeItemOrderAliases.From(services), ResolveNativeMenuRules?.Invoke().RequireLearnedGuardianRefinementLevel == true, services.GameplayPreferences.Tuning.ProtectedCommonCardMaximumId);
        if (activeMenu)
        {
            PublishPartyMenuCallback(next.Vitals, next.Economy, services.ShotAvailability!, services.SalaryPresentation!.Advance(1), advanceVibration: true, cardInventory: next.Cards);
            partyMenu = partyMenu! with { Callbacks = checked(partyMenu.Callbacks + 1) };
        }
        else
        {
            services.SetNativePartyMenuOwners(next.Vitals, next.Economy, services.ShotAvailability!, services.SalaryPresentation!, cardInventory: next.Cards);
        }
        if (kind == 4)
        {
            services.RecordCardRefinement(definitions.Recipe(action.Value, recipe).Ingredient);
        }
        return true;
    }
}
