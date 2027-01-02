using System.Globalization;
using Memoria.Battle;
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
        if (action.Kind == PlayerActionKind.TransferMagic)
        {
            if (!vitals.IsMenuCharacterAvailable(selection.Source, controls) || !vitals.IsMenuCharacterAvailable(selection.Target, controls))
            {
                throw new InvalidOperationException("Magic input selected a character outside the current native menu roster.");
            }
            return vitals.TransferMagic(selection.Source, selection.Spell, selection.Target, action.Value, out _);
        }
        return Cast(vitals, selection.Source, selection.Spell, selection.Target, sourceRules, controls, readRules, input, isFieldMagic, otherTargets, null);
    }

    public static NativeCharacterVitals ApplyRecovery(NativeCharacterVitals vitals, int source, int spell, FieldRecovery transfer, NativeWorldControlState? controls, Func<int, BattleNativePlayerStatRules> readRules, NativeInputConfiguration input, Func<int, NativeCommandSeal, bool> isFieldMagic)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)source, (uint)vitals.Records.Length);
        ArgumentOutOfRangeException.ThrowIfLessThan(spell, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(spell, NativeMagicStock.MaximumSpellId);
        return Cast(vitals, source, spell, null, null, controls, readRules, input, isFieldMagic, null, transfer);
    }

    private static NativeCharacterVitals Cast(NativeCharacterVitals vitals, int source, int spell, int? target, BattleNativePlayerStatRules? sourceRules, NativeWorldControlState? controls, Func<int, BattleNativePlayerStatRules>? readRules, NativeInputConfiguration? input, Func<int, NativeCommandSeal, bool>? isFieldMagic, IFieldRecoveryTargets? otherTargets, FieldRecovery? transfer)
    {
        if (NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldMagic, input) || isFieldMagic?.Invoke(spell, input?.CommandSeals ?? NativeCommandSeal.None) == false)
        {
            return vitals;
        }
        if (vitals.MagicSystem.SharedMagicStock)
        {
            int? caster = vitals.ResolveFieldMagicCaster(source, spell, readRules ?? (_ => sourceRules ?? throw new NotSupportedException("Shared field casting requires current actor statistics.")), controls, otherTargets);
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
        if (!vitals.IsMenuCharacterAvailable(source, controls) || target.HasValue && !vitals.IsMenuCharacterAvailable(target.Value, controls))
        {
            throw new InvalidOperationException("Magic input selected a character outside the current native menu roster.");
        }
        BattleNativePlayerStatRules rules = sourceRules ?? readRules?.Invoke(source) ?? throw new NotSupportedException("Field magic requires the caster's authenticated kernel statistic inputs.");
        if (input?.CommandSeals.HasFlag(NativeCommandSeal.Resurrection) == true && NativeCharacterVitals.IsFieldResurrectionMagic(rules.MagicRecords[spell][7]))
        {
            return vitals;
        }
        if (otherTargets?.Read(source) is not null)
        {
            return vitals;
        }
        return target is int row ? vitals.CastFieldMagic(source, spell, row, rules, out _, otherTargets) : vitals.CastRecovery(source, spell, rules, transfer!);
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
