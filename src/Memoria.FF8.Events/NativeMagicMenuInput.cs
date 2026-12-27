using System.Globalization;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Events;

public static class NativeMagicMenuInput
{
    public static bool IsMenuAction(PlayerActionKind kind) => kind is PlayerActionKind.UseFieldMagic or PlayerActionKind.TransferMagic;

    public static (int Source, int Spell, int Target) Validate(PlayerAction action)
    {
        string[] fields = action.Text?.Split(':') ?? [];
        if (!IsMenuAction(action.Kind) || fields.Length != 3 || !int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int source) || !int.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out int spell) || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int target) || (uint)source >= NativeCharacterVitals.ExtendedRecordCount || (uint)target >= NativeCharacterVitals.ExtendedRecordCount || spell is < 1 or > NativeMagicStock.MaximumSpellId || action.Value is < 1 or > 100 || action.Kind == PlayerActionKind.UseFieldMagic && action.Value != 1 || action.Quantity is not null || action.Frames != 1 || action.Horizontal != 0 || action.Vertical != 0 || action.CameraHorizontal != 0)
        {
            throw new ArgumentException("Magic input requires explicit physical source/spell/target identities, a valid quantity and one ordinary menu action.", nameof(action));
        }
        return (source, spell, target);
    }

    public static NativeCharacterVitals Apply(NativeCharacterVitals vitals, PlayerAction action, BattleNativePlayerStatRules? sourceRules = null, NativeWorldControlState? controls = null, Func<int, BattleNativePlayerStatRules>? readRules = null, NativeInputConfiguration? input = null, Func<int, NativeCommandSeal, bool>? isFieldMagic = null, IFieldRecoveryTargets? otherTargets = null)
    {
        var selection = Validate(action);
        if (action.Kind == PlayerActionKind.UseFieldMagic && (NativeFieldMenuSeals.Blocks(action.Kind, input) || isFieldMagic?.Invoke(selection.Spell, input?.CommandSeals ?? NativeCommandSeal.None) == false))
        {
            return vitals;
        }
        int source = selection.Source;
        if (action.Kind == PlayerActionKind.UseFieldMagic && vitals.MagicSystem.SharedMagicStock)
        {
            int? caster = vitals.ResolveFieldMagicCaster(source, selection.Spell, readRules ?? (_ => sourceRules ?? throw new NotSupportedException("Shared field casting requires current actor statistics.")), controls, otherTargets);
            if (caster is null && otherTargets is not null)
            {
                return vitals;
            }
            source = caster ?? throw new InvalidOperationException("No eligible field caster can use this shared spell.");
            if (readRules is not null)
            {
                sourceRules = readRules(source);
            }
        }
        if (!vitals.IsMenuCharacterAvailable(source, controls) || !vitals.IsMenuCharacterAvailable(selection.Target, controls))
        {
            throw new InvalidOperationException("Magic input selected a character outside the current native menu roster.");
        }
        if (action.Kind == PlayerActionKind.TransferMagic)
        {
            return vitals.TransferMagic(selection.Source, selection.Spell, selection.Target, action.Value, out _);
        }
        BattleNativePlayerStatRules rules = sourceRules ?? throw new NotSupportedException("Field magic requires the caster's authenticated kernel statistic inputs.");
        if (input?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) == true && NativeCharacterVitals.IsFieldResurrectionMagic(rules.MagicRecords[selection.Spell][7]))
        {
            return vitals;
        }
        if (otherTargets?.Read(source) is not null)
        {
            return vitals;
        }
        return vitals.CastFieldMagic(source, selection.Spell, selection.Target, rules, out _, otherTargets);
    }
}

public sealed partial class EventEngine
{
    public Func<NativeCharacterVitals, int, BattleNativePlayerStatRules>? ReadFieldMagicStatRules { get; set; }
    public Func<int, NativeCommandSeal, bool>? IsFieldMagicAvailable { get; set; }

    private bool ApplyMagicMenuAction(PlayerAction action)
    {
        NativeMagicMenuInput.Validate(action);
        bool activeMenu = partyMenu is { Kind: NativeFieldMenuKind.Normal, Phase: NativePartyMenuPhase.Active };
        if (!activeMenu && (partyMenu is not null || !CanAcceptFieldMovement || CurrentDialogue is not null || !Scene.MenuEnabled))
        {
            return false;
        }
        NativeCharacterVitals source = services.CharacterVitals ?? throw new NotSupportedException("Magic input requires authentic saved characters.");
        BattleNativePlayerStatRules? rules = action.Kind == PlayerActionKind.UseFieldMagic ? ReadFieldMagicStatRules?.Invoke(source, NativeMagicMenuInput.Validate(action).Source) : null;
        NativeCharacterVitals next = NativeMagicMenuInput.Apply(source, action, rules, services.WorldControls, ReadFieldMagicStatRules is null ? null : row => ReadFieldMagicStatRules(source, row), services.InputConfiguration, IsFieldMagicAvailable, OtherRecoveryTargets);
        if (activeMenu)
        {
            PublishPartyMenuCallback(next, services.Economy!, services.ShotAvailability!, services.SalaryPresentation!.Advance(1), advanceVibration: true);
            partyMenu = partyMenu! with { Callbacks = checked(partyMenu.Callbacks + 1) };
        }
        else
        {
            services.SetCharacterVitals(next);
        }
        return true;
    }
}
