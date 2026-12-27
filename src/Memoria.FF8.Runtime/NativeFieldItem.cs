using Memoria.Battle;
using Memoria.Battle.Profiles;

namespace Memoria.FF8.Runtime;

public readonly record struct FieldRecoveryVitals(ushort Hp, ushort Maximum, ushort Status)
{
    internal static FieldRecoveryVitals From(RecoveryTarget target)
    {
        ushort status = (ushort)(Ff8BattleProfile.Conditions.Write(target.Conditions) & 0x7E);
        if (target.Hp == 0)
        {
            status |= 1;
        }
        return new(checked((ushort)target.Hp), checked((ushort)target.MaxHp), status);
    }

    internal bool Stage(FieldRecovery transfer, int hp, int status)
    {
        CombatCondition clear = Ff8BattleProfile.Conditions.Read((ulong)(Status & ~status & 0x7E));
        return transfer.Stage(hp, clear: clear);
    }
}

public interface IFieldRecoveryTargets
{
    FieldRecoveryVitals? Read(int row);
    bool Stage(int row, ushort hp, ushort status, bool rest = false);
}

public sealed record NativeFieldItemContext(bool RestAllowed, byte MenuFlags)
{
    public IFieldRecoveryTargets? OtherTargets { get; init; }
    public bool PreserveOtherGuardianCompatibility { get; init; }
    public static bool AllowsRest(SceneKind scene, byte? fieldMenuSelection)
    {
        // The original world map opens the normal menu with selection 0xFFFF.
        return scene == SceneKind.WorldMap || scene == SceneKind.Field && (fieldMenuSelection.GetValueOrDefault() & 1) != 0;
    }
}

/// <summary>The four original menu/mitem.bin bytes consumed by4F9365.</summary>
public sealed record NativeFieldItem(byte Type, byte TargetFlags, byte Power, byte StatusMask)
{
    public NativeSolomonRingDefinition? SolomonRingDefinition { get; init; }
    public bool SupportsNameUse => Type is 11 or 12 or 13;
    public bool SupportsBattleUse => Type == 14 && TargetFlags == 1;
    public bool SupportsInventoryUse => Type == 15 && TargetFlags == 1 && SolomonRingDefinition is not null;
    public bool SupportsRestUse => Type == 6 && (TargetFlags & 1) != 0;
    public bool SupportsCharacterUse => Type is 0 or 1 or 2 or 16 or 20 or 21 && (TargetFlags & 3) == 3 && (TargetFlags & 4) == 0;
    public bool SupportsRecovery => SupportsCharacterUse && Type is 0 or 1 or 2 or 21;
    public bool SupportsGuardianForceUse => Type is 3 or 4 or 5 or 17 or 18 && (TargetFlags & 5) == 5 && (TargetFlags & 2) == 0;
    public bool IsResurrectionItem => Type is 1 or 2 or 4 or 5;
    public bool SupportsBlueMagicUse => Type == 19 && (TargetFlags & 0x43) == 0x43 && Power < 16;

    public bool CanLearnBlueMagic(NativeLimitProgress? progress)
    {
        return SupportsBlueMagicUse && progress is not null && (progress.BlueMagicFlags & (1 << Power)) == 0;
    }

    public (NativeCharacterVitals Vitals, NativeEconomy Economy, ushort Encounter, int MenuResult) BeginBattle(NativeCharacterVitals vitals, NativeEconomy economy, int itemId, bool contextBlocked)
    {
        vitals.Validate();
        economy.Validate();
        if (!SupportsBattleUse || itemId is <= 0 or > 255 || vitals.InitOutSha256 != economy.InitOutSha256)
        {
            throw new NotSupportedException("Battle item use requires original battle-item metadata and matching saved owners.");
        }
        if (vitals.DreamEnabled || contextBlocked)
        {
            throw new InvalidOperationException("The current native menu context forbids battle items.");
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0)
        {
            throw new InvalidOperationException("The selected battle item stock is exhausted.");
        }
        ushort encounter = (ushort)(Power | StatusMask << 8);
        // Native47E480 acquires GF5 at item use, before battle entry, without rebuilding saved HP.
        return (vitals.AcquireGuardianForce(5), Consume(economy, slot), encounter, encounter << 16 | 4);
    }

    public (NativeEconomy Economy, int Subject) BeginNaming(NativeCharacterVitals vitals, NativeEconomy economy, int itemId, int target)
    {
        vitals.Validate();
        economy.Validate();
        if (!SupportsNameUse || itemId is <= 0 or > 255 || vitals.InitOutSha256 != economy.InitOutSha256)
        {
            throw new NotSupportedException("Item naming requires original rename-item metadata and matching saved owners.");
        }
        int subject;
        if (Type == 11)
        {
            if (target is < 16 or > 31 || !vitals.IsGuardianAvailable(target - 16))
            {
                throw new InvalidOperationException("Rename Card requires an acquired Guardian Force target.");
            }
            subject = target;
        }
        else
        {
            if (target != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(target));
            }
            subject = Type == 12 ? 2 : GameNames.BokoSubject;
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0)
        {
            throw new InvalidOperationException("The selected naming item stock is exhausted.");
        }
        // Native4FA2A0 spends the item before4FA329 opens menu15; selector bit80 preserves the saved name.
        return (Consume(economy, slot), subject);
    }

    public (NativeEconomy Economy, NativeLimitProgress Progress, bool Changed) LearnBlueMagic(NativeCharacterVitals vitals, NativeEconomy economy, NativeLimitProgress progress, int itemId, int row, byte? requiredStock = null, int? inventorySlot = null)
    {
        vitals.Validate();
        economy.Validate();
        progress.Validate();
        if (!SupportsBlueMagicUse || (uint)row >= vitals.Records.Length || vitals.InitOutSha256 != economy.InitOutSha256 || progress.InitOutSha256 != economy.InitOutSha256)
        {
            throw new NotSupportedException("Blue Magic items require their original metadata and matching saved owners.");
        }
        NativeCharacterVital character = vitals.Records[row];
        if (vitals.DreamEnabled || character.CharacterId != 3 || (character.MemberFlags & 1) == 0)
        {
            throw new InvalidOperationException("Blue Magic items require the current native Quistis menu target.");
        }
        int slot = BlueMagicStockSlot(economy, itemId, requiredStock is null ? null : inventorySlot);
        if (requiredStock is null && slot < 0)
        {
            throw new InvalidOperationException("The selected Blue Magic item stock is exhausted.");
        }
        if (!CanLearnBlueMagic(progress))
        {
            return (economy, progress, false);
        }
        byte cost = requiredStock ?? 1;
        if (cost == 0)
        {
            return (economy, progress, false);
        }
        if (slot < 0 || economy.Items[slot].Count < cost)
        {
            throw new InvalidOperationException("The selected Blue Magic item stack has fewer copies than the learning requirement.");
        }
        return (Consume(economy, slot, cost), progress with { BlueMagicFlags = (ushort)(progress.BlueMagicFlags | (1 << Power)) }, true);
    }

    public static int BlueMagicStockSlot(NativeEconomy economy, int itemId, int? inventorySlot)
    {
        return inventorySlot is int slot
            ? (uint)slot < economy.Items.Length && economy.Items[slot].ItemId == itemId && economy.Items[slot].Count != 0 ? slot : -1
            : Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
    }

    public (NativeCharacterVitals Vitals, NativeEconomy Economy, bool Changed) Use(NativeCharacterVitals vitals, NativeEconomy economy, int itemId, int row, BattleNativePlayerStatRules? statRules = null, int? forgottenAbility = null, NativeFieldItemContext? context = null)
    {
        vitals.Validate();
        economy.Validate();
        if (SupportsInventoryUse)
        {
            return SolomonRingDefinition!.Use(vitals, economy, itemId);
        }
        if (SupportsRestUse)
        {
            return UseRest(vitals, economy, itemId, context ?? throw new NotSupportedException("Rest items require the original menu's save-context operand."));
        }
        if (IsResurrectionItem && ((NativeCommandSeal)(context?.MenuFlags ?? 0)).HasFlag(NativeCommandSeal.Resurrection))
        {
            throw new InvalidOperationException("The current native menu context forbids revival items.");
        }
        bool guardian = SupportsGuardianForceUse && row >= 16 && row - 16 < vitals.GuardianForces.Length;
        if ((!SupportsCharacterUse || (uint)row >= vitals.Records.Length) && !guardian || itemId is <= 0 or > 255 || vitals.InitOutSha256 != economy.InitOutSha256)
        {
            throw new NotSupportedException("Field item requires its original supported character record and matching saved owners.");
        }
        if (guardian ? !vitals.IsGuardianAvailable(row - 16) : !vitals.IsRosterMember(row) || vitals.DreamEnabled && !vitals.CombatParty.Contains((byte)row))
        {
            throw new InvalidOperationException("The selected item target is absent from the original native menu mask.");
        }
        if ((TargetFlags & 8) != 0)
        {
            NativeFieldItem single = this with { TargetFlags = (byte)(TargetFlags & ~8) };
            NativeCharacterVitals current = vitals;
            NativeEconomy groupInventory = economy;
            bool changed = false;
            IEnumerable<int> targets = guardian ? Enumerable.Range(0, vitals.GuardianForces.Length).Where(vitals.IsGuardianAvailable).Select(id => id + 16) : Enumerable.Range(0, vitals.Records.Length).Where(id => vitals.IsRosterMember(id) && (!vitals.DreamEnabled || vitals.CombatParty.Contains((byte)id)));
            foreach (int groupTarget in targets)
            {
                var result = single.Use(current, economy, itemId, groupTarget, context: context);
                current = result.Vitals;
                if (result.Changed)
                {
                    groupInventory = result.Economy;
                    changed = true;
                }
            }
            return (current, groupInventory, changed);
        }
        if (guardian)
        {
            return UseGuardianForce(vitals, economy, itemId, row - 16, forgottenAbility);
        }
        NativeCharacterVital target = vitals.Records[row];
        FieldRecoveryVitals? alternate = context?.OtherTargets?.Read(row);
        if (alternate is not null && !SupportsRecovery)
        {
            return (vitals, economy, false);
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0)
        {
            throw new InvalidOperationException("The selected field item stock is exhausted.");
        }
        if (Type == 16)
        {
            ushort[] compatibility = target.GuardianForceCompatibility?.ToArray() ?? throw new NotSupportedException("Compatibility item use requires the saved Guardian Force compatibility values.");
            if (Power != 255 && (Power >= vitals.GuardianForces.Length || !vitals.IsGuardianAvailable(Power) || compatibility[Power] == 1000))
            {
                return (vitals, economy, false);
            }
            bool changed = false;
            for (int id = 0; id < vitals.GuardianForces.Length; id++)
            {
                if (Power == 255 && !vitals.IsGuardianAvailable(id))
                {
                    continue;
                }
                int amount = Power == 255 || Power == id ? -StatusMask : (TargetFlags & 0x80) != 0 && context?.PreserveOtherGuardianCompatibility != true ? StatusMask / 2 : 0;
                ushort value = (ushort)Math.Clamp(compatibility[id] + amount, 1000, 6000);
                changed |= value != compatibility[id];
                compatibility[id] = value;
            }
            if (!changed)
            {
                return (vitals, economy, false);
            }
            NativeCharacterVitals compatible = vitals.DeepCopy();
            compatible.Records[row] = target with { GuardianForceCompatibility = compatibility };
            return (compatible, Consume(economy, slot), true);
        }
        if (alternate is null && target.HitPoints.Minimum != target.HitPoints.Maximum)
        {
            throw new NotSupportedException("Field item use requires exact saved HP; explicitly resolve the current HP domain first.");
        }
        if (Type == 20)
        {
            BattleNativePlayerStatRules rules = statRules ?? throw new NotSupportedException("Stat items require the original unjunctioned, initial-weapon stat projection.");
            BattleNativePlayerStatistics stats = rules.Project(target.MagicInventory, target.Growth);
            int[] values = [stats.MaximumHp, stats.Strength, stats.Vitality, stats.Magic, stats.Spirit, stats.Speed, stats.Luck];
            int hpGain = 0;
            int[] statGains = new int[6];
            bool changed = false;
            for (int stat = 0; stat < 7; stat++)
            {
                if ((StatusMask & (1 << stat)) == 0 || values[stat] >= (stat == 0 ? 9999 : 255))
                {
                    continue;
                }
                changed = true;
                if (stat == 0)
                {
                    hpGain = Power;
                }
                else
                {
                    statGains[stat - 1] = Power;
                }
            }
            if (!changed)
            {
                return (vitals, economy, false);
            }
            NativeCharacterVitals grown = vitals.DeepCopy();
            NativeCharacterVital updated = target.WithBonusSources(target.Growth.Sources.Add(NativeStatBonusSources.Items, hpGain, statGains, vitals.LevelBasedStatBonuses));
            grown.Records[row] = updated;
            ushort maximumHp = grown.GetMagicMaximumHitPoints(row);
            ushort hitPoints = Math.Min(updated.HitPoints.Minimum, maximumHp);
            grown.Records[row] = updated with { HitPoints = new NativeHpWord(hitPoints, hitPoints), Status = RecomputeStatus(hitPoints, maximumHp, updated.Status) };
            return (grown.RebuildParty(), Consume(economy, slot), true);
        }
        int hp = alternate?.Hp ?? target.HitPoints.Minimum;
        int maximum = alternate?.Maximum ?? vitals.GetMagicMaximumHitPoints(row);
        ushort status = alternate?.Status ?? target.Status;
        if (Recovery(vitals, itemId, hp, maximum, status) is not { } recovery)
        {
            return (vitals, economy, false);
        }
        (hp, status) = recovery;
        if (alternate.HasValue)
        {
            return context!.OtherTargets!.Stage(row, checked((ushort)hp), status) ? (vitals, Consume(economy, slot), true) : (vitals, economy, false);
        }
        if (hp == target.HitPoints.Minimum && status == target.Status)
        {
            return (vitals, economy, false);
        }
        NativeCharacterVitals next = vitals.DeepCopy();
        next.Records[row] = target with { HitPoints = new NativeHpWord((ushort)hp, (ushort)hp), Status = status };
        NativeEconomy inventory = economy.DeepCopy();
        NativeItemStock stock = inventory.Items[slot];
        inventory.Items[slot] = stock.Count == 1 ? new NativeItemStock(0, 0) : stock with { Count = (byte)(stock.Count - 1) };
        return (next, inventory, true);
    }

    public bool CanRecover(int itemId, NativeCharacterVitals vitals, NativeInputConfiguration input, RecoveryTarget target, bool all = false)
    {
        return target.Available && StageRecovery(itemId, vitals, input, new FieldRecovery(target), all);
    }

    private bool StageRecovery(int itemId, NativeCharacterVitals vitals, NativeInputConfiguration input, FieldRecovery transfer, bool all)
    {
        if (!SupportsRecovery || ((TargetFlags & 8) != 0) != all || !transfer.Target.Available || itemId is <= 0 or > 255 ||
            input.CommandSeals.HasFlag(NativeCommandSeal.Item) || IsResurrectionItem && input.CommandSeals.HasFlag(NativeCommandSeal.Resurrection))
        {
            return false;
        }
        FieldRecoveryVitals state = FieldRecoveryVitals.From(transfer.Target);
        return Recovery(vitals, itemId, state.Hp, state.Maximum, state.Status) is { } effect && state.Stage(transfer, effect.Hp, effect.Status);
    }

    public NativeEconomy Recover(int itemId, NativeCharacterVitals vitals, NativeEconomy economy, NativeInputConfiguration input, FieldRecovery transfer)
    {
        return Recover(itemId, vitals, economy, input, [transfer]);
    }

    public NativeEconomy Recover(int itemId, NativeCharacterVitals vitals, NativeEconomy economy, NativeInputConfiguration input, IReadOnlyList<FieldRecovery> transfers)
    {
        vitals.Validate();
        economy.Validate();
        if (vitals.InitOutSha256 != economy.InitOutSha256)
        {
            throw new InvalidDataException("Field recovery requires matching saved owners.");
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0 || !FieldRecovery.IsFreshGroup(transfers))
        {
            return economy;
        }
        bool applied = false;
        foreach (FieldRecovery transfer in transfers)
        {
            applied |= StageRecovery(itemId, vitals, input, transfer, transfers.Count > 1);
        }
        return applied ? Consume(economy, slot) : economy;
    }

    private (int Hp, ushort Status)? Recovery(NativeCharacterVitals vitals, int itemId, int hp, int maximum, ushort status)
    {
        if (Type is 0 or 21)
        {
            //4FC1F0: Zombie rejects ordinary recovery; KO suppresses HP recovery.
            bool zombie = (status & 0x40) != 0 && (StatusMask & 0x40) == 0;
            if (zombie && Type == 0)
            {
                return null;
            }
            hp = Math.Clamp(hp + ((status & 1) == 0 && !zombie ? Power * 50 : 0), 0, maximum);
            status = (ushort)(RecomputeStatus(hp, maximum, status) & ~StatusMask);
        }
        else
        {
            //4F93E4 and4FC350 accept only KO, then restore partial or full HP.
            if ((status & 1) == 0)
            {
                return null;
            }
            hp = Type == 1 ? maximum / vitals.Definitions.FieldItemRevivalDivisor : maximum;
            if (Type == 1 && vitals.Definitions.Revival?.Items == true)
            {
                byte percent = vitals.Definitions.RevivalItems?.GetValueOrDefault(itemId, Power) ?? Power;
                hp = RevivalParameters.Restore(maximum, percent, vitals.Definitions.FieldItemRevivalDivisor);
            }
            status = RecomputeStatus(hp, maximum, status);
        }
        return (hp, status);
    }

    private (NativeCharacterVitals Vitals, NativeEconomy Economy, bool Changed) UseGuardianForce(NativeCharacterVitals vitals, NativeEconomy economy, int itemId, int id, int? forgottenAbility)
    {
        NativeGuardianForceVital gf = vitals.GuardianForces[id];
        if ((gf.Flags & 1) == 0)
        {
            throw new InvalidOperationException("The selected GF has not been acquired.");
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0)
        {
            throw new InvalidOperationException("The selected field item stock is exhausted.");
        }
        if (Type == 18)
        {
            int ability = forgottenAbility ?? throw new ArgumentException("Amnesia Greens require an explicit ability to forget.");
            return (vitals.ForgetGuardianForceAbility(id, ability), Consume(economy, slot), true);
        }
        if (Type == 17)
        {
            IReadOnlyList<NativeGuardianForceAbility> abilities = vitals.GuardianForceAbilities(id);
            NativeGuardianForceAbility? existing = abilities.FirstOrDefault(ability => ability.Ability == Power);
            if (!vitals.MenuDefinitions.IsAvailableAbility(Power) || existing?.Learned == true)
            {
                return (vitals, economy, false);
            }
            NativeCharacterVitals taught = vitals.TeachGuardianForceAbility(id, Power);
            return (taught.RebuildParty(), Consume(economy, slot), true);
        }
        int maximum = vitals.Definitions.GuardianForceMaximum(id, gf);
        int hp = Type == 3 ? gf.HitPoints == 0 ? 0 : Math.Min(maximum, gf.HitPoints + Power * 50) : gf.HitPoints != 0 ? gf.HitPoints : Type == 4 ? maximum / 8 : maximum;
        if (Type == 4 && gf.HitPoints == 0 && vitals.Definitions.Revival?.GuardianItems == true)
        {
            hp = RevivalParameters.Restore(maximum, Power, 8);
        }
        if (hp == gf.HitPoints)
        {
            return (vitals, economy, false);
        }
        NativeCharacterVitals next = vitals.DeepCopy();
        next.GuardianForces[id] = gf with { HitPoints = (ushort)hp };
        NativeEconomy inventory = economy.DeepCopy();
        NativeItemStock stock = inventory.Items[slot];
        inventory.Items[slot] = stock.Count == 1 ? new NativeItemStock(0, 0) : stock with { Count = (byte)(stock.Count - 1) };
        return (next, inventory, true);
    }

    private static ushort RecomputeStatus(int hp, int maximum, ushort status)
    {
        //4BFB00 refreshes KO and the two menu HP threshold bits.
        if (hp <= 0)
        {
            return 1;
        }
        int result = status & 0xFCFE;
        if (hp < maximum / 2)
        {
            result |= 0x200;
        }
        if (hp < maximum / 4)
        {
            result |= 0x300;
        }
        return (ushort)result;
    }

    private static NativeEconomy Consume(NativeEconomy economy, int slot, byte quantity = 1)
    {
        NativeEconomy inventory = economy.DeepCopy();
        NativeItemStock stock = inventory.Items[slot];
        inventory.Items[slot] = stock.Count == quantity ? new NativeItemStock(0, 0) : stock with { Count = (byte)(stock.Count - quantity) };
        return inventory;
    }

    private (NativeCharacterVitals Vitals, NativeEconomy Economy, bool Changed) UseRest(NativeCharacterVitals vitals, NativeEconomy economy, int itemId, NativeFieldItemContext context)
    {
        if (!context.RestAllowed)
        {
            throw new InvalidOperationException("Rest items require the original menu's save-context bit.");
        }
        if (vitals.InitOutSha256 != economy.InitOutSha256)
        {
            throw new InvalidDataException("Rest item inventory and saved characters have different resource provenance.");
        }
        int slot = Array.FindIndex(economy.Items, stock => stock.ItemId == itemId && stock.Count > 0);
        if (slot < 0)
        {
            throw new InvalidOperationException("The selected rest item stock is exhausted.");
        }
        NativeCharacterVitals next = vitals.DeepCopy();
        bool changed = false;
        if ((TargetFlags & 2) != 0)
        {
            for (int row = 0; row < vitals.Records.Length; row++)
            {
                NativeCharacterVital character = next.Records[row];
                if (!vitals.IsRosterMember(row) || vitals.DreamEnabled && !vitals.CombatParty.Contains((byte)row))
                {
                    continue;
                }
                FieldRecoveryVitals? alternate = context.OtherTargets?.Read(row);
                if ((context.MenuFlags & 0x40) != 0 && ((alternate?.Status ?? character.Status) & 1) != 0)
                {
                    continue;
                }
                if (alternate is { } member)
                {
                    changed |= context.OtherTargets!.Stage(row, member.Maximum, 0, rest: true);
                    continue;
                }
                ushort maximum = next.GetMagicMaximumHitPoints(row);
                ushort status = (ushort)(character.Status & 0x80);
                changed |= character.HitPoints.Minimum != maximum || character.HitPoints.Maximum != maximum || character.Status != status;
                next.Records[row] = character with { HitPoints = new NativeHpWord(maximum, maximum), Status = status };
            }
        }
        if ((TargetFlags & 4) != 0)
        {
            for (int id = 0; id < vitals.GuardianForces.Length; id++)
            {
                NativeGuardianForceVital gf = next.GuardianForces[id];
                if (!vitals.IsGuardianAvailable(id) || (context.MenuFlags & 0x40) != 0 && gf.HitPoints == 0)
                {
                    continue;
                }
                ushort maximum = next.Definitions.GuardianForceMaximum(id, gf);
                changed |= gf.HitPoints != maximum;
                next.GuardianForces[id] = gf with { HitPoints = maximum };
            }
        }
        return changed ? (next, Consume(economy, slot), true) : (vitals, economy, false);
    }
}
