using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed record CrossoverGuestAbility(ushort Key, byte Command, string Category, string Name, BattleNativeAction? NativeAction, int Stock, string? RuleUnsupportedReason)
{
    public int? AbilityLevel { get; init; }
    public int DamagePercent { get; init; }
    public int? MagicStockCapacity { get; init; }
}

internal static class CrossoverGuestAbilityCatalog
{
    public static IReadOnlyList<CrossoverGuestAbility> Read(BattleAssets assets, NativeCharacterVitals vitals, CrossoverFf8BattleKit kit, GameplaySaveLimitProgress? limits, byte crisisLevel, BattleDrawPolicy? drawPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(assets);
        return Read(assets.NativeActions, assets.ActionDefinitions, assets.ReadNativeCommand, vitals, kit, limits, crisisLevel, drawPolicy);
    }

    internal static IReadOnlyList<CrossoverGuestAbility> Read(IReadOnlyList<BattleNativeAction> nativeActions, IReadOnlyList<BattleActionDefinition> actionDefinitions, Func<byte, BattleNativeCommandBinding> readCommand, NativeCharacterVitals vitals, CrossoverFf8BattleKit kit, GameplaySaveLimitProgress? limits, byte crisisLevel, BattleDrawPolicy? drawPolicy = null)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(crisisLevel, 4);
        List<CrossoverGuestAbility> choices = [];
        if (kit.Commands.Contains((byte)2))
        {
            Dictionary<ushort, BattleNativeAction> spells = nativeActions.Where(action => action.Command == 2 && action.ActionId != 0).ToDictionary(action => action.ActionId);
            foreach (NativeMagicStock stock in vitals.GetMagicInventory(kit.RecordRow))
            {
                if (!spells.TryGetValue(stock.SpellId, out BattleNativeAction? action))
                {
                    continue;
                }
                int? resistance = drawPolicy?.RequireBattleMagicForSpell == true ? actionDefinitions.FirstOrDefault(definition => definition.Ability == BattleAbility.Magic && definition.Id == action.ActionId)?.DrawResist : null;
                MagicCastQuote quote = CrossoverBattleBridge.QuoteStockedMagic(vitals, kit, action.ActionId, drawPolicy, resistance);
                if (quote.Capacity > 0)
                {
                    int? capacity = vitals.MagicSystem.InfiniteMagic && !vitals.MagicSystem.UnlimitedMagic ? quote.Capacity : null;
                    choices.Add(Choice(action, "Magic", quote.Available) with { MagicStockCapacity = capacity, RuleUnsupportedReason = quote.Allowed ? null : quote.Reason ?? "This spell has no remaining stock." });
                }
            }
        }
        if (kit.Commands.Contains((byte)3))
        {
            foreach (int id in vitals.Records[kit.RecordRow].Junction.GuardianForceAssignments)
            {
                NativeGuardianForceVital gf = vitals.GuardianForces[id];
                if ((gf.Flags & 1) == 0)
                {
                    continue;
                }
                BattleActionDefinition definition = BattlePartyProjection.ProjectGuardianForceAction(vitals, actionDefinitions.Single(action => action.Ability == BattleAbility.GuardianForce && action.Id == id));
                BattleNativeAction action = definition.NativeAction ?? throw new InvalidDataException("The assigned GF has no original action record.");
                choices.Add(Choice(action, "GF", gf.HitPoints) with { Name = definition.DisplayName ?? definition.Name, AbilityLevel = definition.Level, DamagePercent = definition.DamagePercent, RuleUnsupportedReason = gf.HitPoints == 0 ? "This Guardian Force is knocked out." : null });
            }
        }
        foreach (byte command in kit.Commands.Distinct().Where(command => command is not (0 or 1 or 2 or 3 or 4 or 12)))
        {
            BattleNativeCommandBinding binding = readCommand(command);
            BattleNativeAction? action = nativeActions.SingleOrDefault(action => action.Command == command && action.ActionId == binding.ActionId && action.CrisisLevel is null);
            string category = command == 6 ? "Draw" : binding.Name;
            choices.Add(action is null ? Invocation(binding, category, "This command requires its native selection process.") : Choice(action, category, 1) with { Name = binding.Name, RuleUnsupportedReason = "This equipped command requires native command operations beyond the shared ability transaction." });
        }
        if (crisisLevel != 0)
        {
            if (kit.LimitLoadoutUnsupportedReason is { } unsupported)
            {
                choices.Add(new(Key(5, 0), 5, "Limit", "Limit", null, 0, unsupported));
            }
            else if (!kit.LoadoutLimitsDisabled)
            {
                AddLimits(choices, nativeActions, readCommand, kit, limits, crisisLevel);
            }
        }
        return choices;
    }

    public static byte SelectLimitLevel(CrossoverFf8BattleKit kit, Ff7BattleAiActor source, int deadParty, bool disabled, NativeBattleRandomState random, out NativeBattleRandomState nextRandom, ushort? savedStatuses = null, uint? battleStatuses = null)
    {
        ushort saved = savedStatuses ?? Ff7GuestBattleStatuses.ToOrigin(source.Statuses, kit.Statuses.Saved);
        uint battle = battleStatuses ?? (kit.Statuses.Battle | Ff7GuestBattleStatuses.ToOriginBattle(source.Statuses));
        byte roll = 0;
        nextRandom = disabled || (battle & 0x200) != 0 ? random : random.Draw(out roll);
        return NativeBattleLimitRules.CrisisLevel(kit.Limit, checked((int)source.HitPoints), checked((int)source.MaxHitPoints), saved, battle, deadParty, roll, disabled);
    }

    internal static ushort Key(byte command, ushort actionId)
    {
        if (actionId > byte.MaxValue)
        {
            throw new NotSupportedException("The native action requires an extended selection identifier.");
        }
        return command == 2 ? actionId : (ushort)((command << 8) | actionId);
    }

    private static void AddLimits(List<CrossoverGuestAbility> choices, IReadOnlyList<BattleNativeAction> nativeActions, Func<byte, BattleNativeCommandBinding> readCommand, CrossoverFf8BattleKit kit, GameplaySaveLimitProgress? limits, byte crisis)
    {
        bool addedRinoaProcess = false;
        foreach (BattleNativeLimitFamilyDefinition family in kit.AssignedLimitFamilies)
        {
            byte command = family.Definition.Command;
            if (kit.LimitWeaponUnavailable(family.Family) is { } unsupported)
            {
                choices.Add(new(Key(command, 0), command, "Limit", readCommand(command).Name, null, 0, unsupported));
                continue;
            }
            if (family.Family == BattleLimitFamily.BlueMagic && limits is not null)
            {
                limits.Validate();
                foreach (BattleNativeAction action in nativeActions.Where(action => action.Command == 15 && action.CrisisLevel == crisis && action.ActionId < 16 && (limits.BlueMagicFlags & (1 << action.ActionId)) != 0))
                {
                    choices.Add(Choice(action, "Blue Magic", 1));
                }
                continue;
            }
            if (family.Definition.CharacterId is >= 6 and <= 10)
            {
                ushort id = NativeBattleLimitRules.GuestActionId(family.Definition.CharacterId);
                BattleNativeAction action = nativeActions.Single(action => action.Command == command && action.ActionId == id && (action.CrisisLevel is null || action.CrisisLevel == crisis));
                choices.Add(Choice(action, "Limit", 1));
                continue;
            }
            if (command is 11 or 14 or 16 or 19)
            {
                // Combine and Angel Wing share one original command header, then select independently.
                if (command != 19 || !addedRinoaProcess)
                {
                    choices.Add(new(Key(command, 0), command, "Limit", readCommand(command).Name, null, 1, null));
                    addedRinoaProcess |= command == 19;
                }
                continue;
            }
            string reason = family.Family == BattleLimitFamily.Renzokuken ? "Renzokuken requires its native trigger and finisher selection process."
                : family.Family == BattleLimitFamily.BlueMagic ? "Blue Magic requires the saved learned spell flags."
                : "This Limit requires its native selection process.";
            choices.Add(Invocation(readCommand(command), "Limit", reason));
        }
    }

    private static CrossoverGuestAbility Choice(BattleNativeAction action, string category, int stock)
    {
        return new(Key(action.Command, action.ActionId), action.Command, category, action.Name ?? throw new InvalidDataException("The native ability has no original name."), action, stock, null);
    }

    private static CrossoverGuestAbility Invocation(BattleNativeCommandBinding binding, string category, string reason)
    {
        return new(Key(binding.Command, binding.ActionId), binding.Command, category, binding.Name, null, 1, reason);
    }
}
