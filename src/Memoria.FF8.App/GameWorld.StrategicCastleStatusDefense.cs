using Memoria.FF8.Events;
using Memoria.FF8.Runtime;

namespace Memoria.FF8;

internal sealed partial class GameWorld
{
    private const int PrisonArmorSupport = 2;
    private const int PrisonArmorGuardian = 0;
    private static readonly (int Item, int Ability)[] PrisonArmorLessons = [(81, 46), (82, 47)];

    private const int PrisonRelicItem = 54;
    private const int PrisonRelicAbility = 19;
    private const int PrisonRelicGuardian = 7;

    internal bool HasStrategicPrisonRelicToTeach() => session.State.CharacterVitals is { } vitals &&
        (vitals.GuardianForces[PrisonRelicGuardian].Flags & 1) != 0 &&
        !vitals.GuardianForces[PrisonRelicGuardian].HasLearnedAbility(PrisonRelicAbility) &&
        session.State.Economy?.Items.Any(stock => stock.ItemId == PrisonRelicItem && stock.Count > 0) == true;

    internal bool TryTeachStrategicPrisonRelic()
    {
        if (HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            !HasStrategicPrisonRelicToTeach() || (session.State.Scene == SceneKind.WorldMap ? WorldScene?.CurrentDialogue is not null : !Events.CanOpenFieldMenu) ||
            FieldItemCatalog.FieldItem(PrisonRelicItem) is not { SupportsGuardianForceUse: true, Type: 17, Power: PrisonRelicAbility })
        {
            return false;
        }
        return Apply(new(PlayerActionKind.UseFieldItem, PrisonRelicItem, Quantity: 16 + PrisonRelicGuardian)).Accepted;
    }

    internal bool TryPrepareStrategicPrisonSupportJunctions()
    {
        if (HasPendingBattle || session.State.CharacterVitals is not { } vitals)
        {
            return false;
        }
        const int support = 4;
        foreach ((int row, int[] guardians) in new (int, int[])[]
        {
            (0, [1, 5, 7]),
            (1, [2, 3, 6]),
            (support, [0, 8, 10])
        })
        {
            foreach (int guardian in guardians)
            {
                if ((vitals.GuardianForces[guardian].Flags & 1) == 0 || (vitals.Records[row].Junction.GuardianForces & 1 << guardian) != 0)
                {
                    continue;
                }
                int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << guardian) != 0);
                if (Apply(owner < 0
                    ? new(PlayerActionKind.JunctionGuardianForce, row, Text: FormattableString.Invariant($"{guardian}"))
                    : new(PlayerActionKind.ReassignGuardianForce, row, Text: FormattableString.Invariant($"{guardian}"), Quantity: owner)).Accepted)
                {
                    return true;
                }
            }
        }
        foreach ((int slot, int spell) in new[] { (0, 44), (2, 26), (3, 9), (5, 35) })
        {
            if (vitals.JunctionMagicSlotAvailable(support, slot) && vitals.GetMagicCount(support, spell) > 0 &&
                vitals.Records[support].Junction.MagicJunctions[slot] != spell &&
                Apply(new(PlayerActionKind.ReassignJunctionMagic, support, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted)
            {
                return true;
            }
        }
        int magic = 20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(2);
        uint commands = vitals.Records[support].Junction.Commands;
        int free = Enumerable.Range(0, 3).FirstOrDefault(slot => (byte)(commands >> (slot * 8)) == 0, -1);
        if (magic >= 20 && free >= 0 && vitals.JunctionLearnedAbilities(support).Contains(magic) &&
            !Enumerable.Range(0, 3).Any(slot => (byte)(commands >> (slot * 8)) == magic) &&
            Apply(new(PlayerActionKind.SetJunctionCommand, support, Text: FormattableString.Invariant($"{magic}"), Quantity: free)).Accepted)
        {
            return true;
        }
        return Equip(0, 40) || Equip(support, 39) || Equip(support, 49);

        bool Equip(int row, int ability)
        {
            uint packed = vitals.Records[row].Junction.Abilities;
            int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(row)).ToArray();
            int empty = slots.FirstOrDefault(slot => (byte)(packed >> (slot * 8)) == 0, -1);
            return empty >= 0 && vitals.JunctionLearnedAbilities(row).Contains(ability) &&
                !slots.Any(slot => (byte)(packed >> (slot * 8)) == ability) &&
                Apply(new(PlayerActionKind.SetJunctionAbility, row, Text: FormattableString.Invariant($"{ability}"), Quantity: empty)).Accepted;
        }
    }

    internal bool TryPrepareStrategicPrisonSupportBattle()
    {
        if (session.State.CharacterVitals is not { } vitals || HasPendingBattle ||
            !vitals.GuardianForces[6].HasLearnedAbility(60) || !vitals.GuardianForces[1].HasLearnedAbility(46))
        {
            return false;
        }
        foreach ((int guardian, int destination) in new[] { (1, 1), (6, 0), (2, 0), (5, 1) })
        {
            int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << guardian) != 0);
            if (owner >= 0 && owner != destination &&
                Apply(new(PlayerActionKind.ReassignGuardianForce, destination, Text: FormattableString.Invariant($"{guardian}"), Quantity: owner)).Accepted)
            {
                return true;
            }
        }
        foreach ((int row, int slot, int spell) in new[] { (0, 1, 3), (0, 2, 24), (1, 0, 26), (1, 1, 12), (1, 2, 23) })
        {
            if (vitals.JunctionMagicSlotAvailable(row, slot) && vitals.GetMagicCount(row, spell) > 0 &&
                vitals.Records[row].Junction.MagicJunctions[slot] != spell &&
                Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted)
            {
                return true;
            }
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        foreach ((int row, int spell) in new[] { (4, 13), (4, 21), (0, 23) })
        {
            if (vitals.GetMagicCount(row, spell) != 0)
            {
                continue;
            }
            int donor = reserves.Where(candidate => vitals.GetMagicCount(candidate, spell) > 0)
                .OrderByDescending(candidate => vitals.GetMagicCount(candidate, spell)).FirstOrDefault(-1);
            if (donor < 0)
            {
                continue;
            }
            int capacity = vitals.GetMagicCapacity(row, spell);
            if (capacity == 2 && TryMakeRoomForStrategicMagic(vitals, row, active, reserves, allowSplit: true))
            {
                return true;
            }
            if (capacity == 0 && Apply(new(PlayerActionKind.TransferMagic, 1, Text: FormattableString.Invariant($"{donor}:{spell}:{row}"))).Accepted &&
                session.State.CharacterVitals?.GetMagicCount(row, spell) > 0)
            {
                return true;
            }
        }

        return Equip(0, 60, 42) || Equip(0, 60, 0) || Equip(0, 46, 0) || Equip(0, 74, 0) || Equip(0, 40, 0) ||
            Equip(1, 45, 0) || Equip(1, 46, 0) || Equip(1, 55, 0) ||
            Equip(4, 46, 0) || Equip(4, 46, 49) || Equip(4, 47, 0) || Equip(4, 47, 39);

        bool Equip(int row, int ability, int replace)
        {
            if (!vitals.JunctionLearnedAbilities(row).Contains(ability))
            {
                return false;
            }
            uint equipped = vitals.Records[row].Junction.Abilities;
            int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(row)).ToArray();
            if (slots.Any(slot => (byte)(equipped >> (slot * 8)) == ability))
            {
                return false;
            }
            int destination = slots.FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == replace, -1);
            return destination >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, row, Text: FormattableString.Invariant($"{ability}"), Quantity: destination)).Accepted;
        }
    }

    internal bool CanTrainStrategicPrisonArmor()
    {
        if (session.State.CharacterVitals is not { } vitals || HasStrategicPrisonArmor())
        {
            return false;
        }
        byte[] party = vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().ToArray();
        return party is [0, 1, PrisonArmorSupport or 4] &&
            (vitals.Records[party[2]].Junction.GuardianForces & 1 << PrisonArmorGuardian) != 0 &&
            vitals.JunctionAbilitySlots(party[2]) >= (party[2] == PrisonArmorSupport ? 3 : 2);
    }

    internal bool HasStrategicPrisonArmor() => session.State.CharacterVitals is { } vitals &&
        PrisonArmorLessons.All(lesson => vitals.GuardianForces[PrisonArmorGuardian].HasLearnedAbility(lesson.Ability));

    internal bool TryTeachStrategicPrisonArmor()
    {
        if (HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None || !CanTrainStrategicPrisonArmor() ||
            session.State.CharacterVitals is not { } vitals || session.State.Economy is not { } economy ||
            (session.State.Scene == SceneKind.WorldMap ? WorldScene?.CurrentDialogue is not null : !Events.CanOpenFieldMenu))
        {
            return false;
        }
        foreach ((int item, int ability) in PrisonArmorLessons)
        {
            if (!vitals.GuardianForces[PrisonArmorGuardian].HasLearnedAbility(ability) && economy.Items.Any(stock => stock.ItemId == item && stock.Count > 0) &&
                FieldItemCatalog.FieldItem(item) is { SupportsGuardianForceUse: true, Type: 17 } metadata && metadata.Power == ability &&
                Apply(new(PlayerActionKind.UseFieldItem, item, Quantity: 16 + PrisonArmorGuardian)).Accepted)
            {
                return true;
            }
        }
        return false;
    }

    internal bool TryPrepareStrategicPrisonHealth()
    {
        const int squall = 0;
        const int diablos = 5;
        const int magicalLamp = 168;
        const int curaga = 23;
        if (HasPendingBattle || session.InputConfiguration?.CommandSeals != NativeCommandSeal.None ||
            session.State.CharacterVitals is not { } vitals || !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Contains((byte)squall) ||
            vitals.JunctionMagicSlotAvailable(squall, 0) && vitals.Records[squall].Junction.MagicJunctions[0] != 0)
        {
            return false;
        }
        bool acquired = (vitals.GuardianForces[diablos].Flags & 1) != 0;
        if (!acquired && session.State.Scene == SceneKind.WorldMap && session.ExamTimer?.DisplayEnabled == false &&
            WorldScene is { CurrentDialogue: null, State.Frame: > 0, State.DrawPoint: null, State.NativeFootRuntime.EntityType: 0 or 1 or 2, State.NativeScriptedRuntime: null, State.NativeTrainRuntime: null } &&
            session.State.Economy?.Items.Any(stock => stock.ItemId == magicalLamp && stock.Count > 0) == true &&
            FieldItemCatalog.FieldItem(magicalLamp) is { SupportsBattleUse: true, Power: 43, StatusMask: 3 })
        {
            return Apply(new(PlayerActionKind.UseFieldItem, magicalLamp, Quantity: 0)).Accepted;
        }
        if (!acquired || !vitals.GuardianForces[diablos].HasLearnedAbility(1))
        {
            return false;
        }
        if (!vitals.JunctionMagicSlotAvailable(squall, 0))
        {
            byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
            int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << diablos) != 0);
            if (owner < 0)
            {
                return Apply(new(PlayerActionKind.JunctionGuardianForce, squall, Text: FormattableString.Invariant($"{diablos}"))).Accepted;
            }
            return IsFinalReserve(vitals, owner, active) &&
                Apply(new(PlayerActionKind.ReassignGuardianForce, squall, Text: FormattableString.Invariant($"{diablos}"), Quantity: owner)).Accepted;
        }
        return vitals.GetMagicCount(squall, curaga) > 0 &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, squall, Text: FormattableString.Invariant($"{curaga}"), Quantity: 0)).Accepted;
    }

    internal bool TryPrepareStrategicPrisonGuardian(bool prepareEndurance = false)
    {
        if (HasPendingBattle || session.State.CharacterVitals is not { } vitals ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]))
        {
            return false;
        }

        const int squall = 0;
        const int zell = 1;
        const int irvine = 2;
        const int carbuncle = 6;
        const int smallVitalityPassive = 45;
        const int vitalitySlot = 2;
        const int vitalityPassive = 46;
        const int spiritPassive = 52;
        const int hpPassive = 39;
        const int curaga = 23;
        const int life = 24;
        const int fullLife = 25;
        const int demi = 13;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active)).ToArray();
        int owner = reserves.FirstOrDefault(row => (vitals.Records[row].Junction.GuardianForces & 1 << carbuncle) != 0, -1);
        if (!vitals.JunctionMagicSlotAvailable(zell, vitalitySlot) && owner >= 0 && vitals.GuardianForces[carbuncle].HasLearnedAbility(3) &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, zell, Text: FormattableString.Invariant($"{carbuncle}"), Quantity: owner)).Accepted)
        {
            return true;
        }

        uint equipped = vitals.Records[squall].Junction.Abilities;
        int[] slots = Enumerable.Range(0, vitals.JunctionAbilitySlots(squall)).ToArray();
        IReadOnlySet<int> squallAbilities = vitals.JunctionLearnedAbilities(squall);
        if (squallAbilities.Contains(vitalityPassive) && !slots.Any(slot => (byte)(equipped >> (slot * 8)) == vitalityPassive))
        {
            int slot = slots.FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) is spiritPassive or 0, -1);
            if (slot >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, squall, Text: FormattableString.Invariant($"{vitalityPassive}"), Quantity: slot)).Accepted)
            {
                return true;
            }
        }
        int freeSlot = slots.FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == 0, -1);
        if (freeSlot >= 0 && squallAbilities.Contains(hpPassive) && !slots.Any(slot => (byte)(equipped >> (slot * 8)) == hpPassive) &&
            Apply(new(PlayerActionKind.SetJunctionAbility, squall, Text: FormattableString.Invariant($"{hpPassive}"), Quantity: freeSlot)).Accepted)
        {
            return true;
        }
        bool trainedZell = (vitals.Records[zell].Junction.GuardianForces & 1 << carbuncle) != 0 &&
            vitals.GuardianForces[carbuncle].HasLearnedAbility(smallVitalityPassive) && vitals.GuardianForces[carbuncle].HasLearnedAbility(vitalityPassive);
        if (trainedZell)
        {
            foreach ((int slot, int passive) in new[] { (0, smallVitalityPassive), (1, vitalityPassive) })
            {
                if ((byte)(vitals.Records[zell].Junction.Abilities >> (slot * 8)) != passive &&
                    Apply(new(PlayerActionKind.SetJunctionAbility, zell, Text: FormattableString.Invariant($"{passive}"), Quantity: slot)).Accepted)
                {
                    return true;
                }
            }
        }
        foreach (int row in new[] { squall, zell })
        {
            if (!vitals.JunctionMagicSlotAvailable(row, vitalitySlot))
            {
                continue;
            }
            if (TryShare(life, row, 100))
            {
                return true;
            }
            bool useCuraga = row == zell && trainedZell && VitalityJunctionBonus(row, curaga) > VitalityJunctionBonus(row, life);
            int vitalitySpell = useCuraga ? curaga : life;
            if ((useCuraga || vitals.GetMagicCount(row, life) == 100) && vitals.Records[row].Junction.MagicJunctions[vitalitySlot] != vitalitySpell &&
                Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{vitalitySpell}"), Quantity: vitalitySlot)).Accepted)
            {
                return true;
            }
        }
        if (vitals.JunctionMagicSlotAvailable(squall, 0))
        {
            if (TryShare(fullLife, squall, 100, includeActive: true))
            {
                return true;
            }
            int current = vitals.Records[squall].Junction.MagicJunctions[0];
            var magic = BattleResources.ReadPlayerNativeStatRules(vitals, squall).MagicRecords;
            if (current != fullLife && magic[fullLife][23] * vitals.GetMagicCount(squall, fullLife) > magic[current][23] * vitals.GetMagicCount(squall, current) &&
                Apply(new(PlayerActionKind.ReassignJunctionMagic, squall, Text: FormattableString.Invariant($"{fullLife}"), Quantity: 0)).Accepted)
            {
                return true;
            }
        }
        if (trainedZell && TryShare(curaga, zell, 100, includeActive: true) || active.Any(row => TryShare(demi, row, 1, includeActive: true)))
        {
            return true;
        }
        if (!prepareEndurance)
        {
            return false;
        }
        const int highHpPassive = 40;
        const int speedPassive = 55;
        const int magicPassive = 49;
        const int speedSlot = 5;
        if (TryUpgradePassive(squall, hpPassive, highHpPassive) || TryUpgradePassive(irvine, magicPassive, speedPassive))
        {
            return true;
        }
        if (vitals.JunctionMagicSlotAvailable(irvine, speedSlot))
        {
            var magic = BattleResources.ReadPlayerNativeStatRules(vitals, irvine).MagicRecords;
            int current = vitals.Records[irvine].Junction.MagicJunctions[speedSlot];
            int bonus = magic[current][23 + speedSlot] * vitals.GetMagicCount(irvine, current);
            NativeMagicStock? strongest = vitals.GetMagicInventory(irvine).Where(stock => !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[irvine], stock.SpellId))
                .OrderByDescending(stock => magic[stock.SpellId][23 + speedSlot] * stock.Count).FirstOrDefault();
            if (strongest is not null && magic[strongest.SpellId][23 + speedSlot] * strongest.Count > bonus &&
                Apply(new(PlayerActionKind.ReassignJunctionMagic, irvine, Text: FormattableString.Invariant($"{strongest.SpellId}"), Quantity: speedSlot)).Accepted)
            {
                return true;
            }
        }
        return active.Any(row => TryShare(21, row, 1) || TryShare(22, row, 1) || TryShare(curaga, row, 1));

        bool TryUpgradePassive(int row, int previous, int next)
        {
            if (!vitals.JunctionLearnedAbilities(row).Contains(next))
            {
                return false;
            }
            uint current = vitals.Records[row].Junction.Abilities;
            int slots = vitals.JunctionAbilitySlots(row);
            if (Enumerable.Range(0, slots).Any(slot => (byte)(current >> (slot * 8)) == next))
            {
                return false;
            }
            int candidate = Enumerable.Range(0, slots).FirstOrDefault(slot => (byte)(current >> (slot * 8)) == previous, -1);
            return candidate >= 0 && Apply(new(PlayerActionKind.SetJunctionAbility, row, Text: FormattableString.Invariant($"{next}"), Quantity: candidate)).Accepted;
        }

        int VitalityJunctionBonus(int row, int spell) =>
            BattleResources.ReadPlayerNativeStatRules(vitals, row).MagicRecords[spell][23 + vitalitySlot] * vitals.GetMagicCount(row, spell);

        bool TryShare(int spell, int row, int target, bool includeActive = false)
        {
            int amount = target - vitals.GetMagicCount(row, spell);
            IEnumerable<int> donors = includeActive ? [.. reserves, .. active.Select(candidate => (int)candidate)] : reserves;
            int donor = donors.FirstOrDefault(candidate => candidate != row && vitals.GetMagicCount(candidate, spell) > 1 &&
                !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[candidate], spell), -1);
            if (amount <= 0 || donor < 0)
            {
                return false;
            }
            int capacity = vitals.GetMagicCapacity(row, spell);
            return capacity == 2 ? TryMakeRoomForStrategicMagic(vitals, row, active, reserves, ArmoryAttackSpells) || TryConsolidateBio(row) : capacity == 0 &&
                Apply(new(PlayerActionKind.TransferMagic, Math.Min(amount, vitals.GetMagicCount(donor, spell) - 1), Text: FormattableString.Invariant($"{donor}:{spell}:{row}"))).Accepted;
        }

        bool TryConsolidateBio(int row)
        {
            // NG-083: The selected prison guardian rejects Bio's Poison status. Preserve the duplicate stock on a reserve.
            const int bio = 12;
            int stock = vitals.GetMagicCount(row, bio);
            int reserve = reserves.FirstOrDefault(candidate => vitals.GetMagicCount(candidate, bio) is > 0 and < 100 &&
                vitals.GetMagicCount(candidate, bio) + stock <= 100, -1);
            return stock > 0 && reserve >= 0 && !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], bio) &&
                Apply(new(PlayerActionKind.TransferMagic, stock, Text: FormattableString.Invariant($"{row}:{bio}:{reserve}"))).Accepted;
        }
    }

    internal bool TryPrepareStrategicChandelierGuardianLoadout(bool preferSpeed = false)
    {
        if (HasPendingBattle || session.State.CharacterVitals is not { } vitals || session.State.Economy is not { } economy ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]))
        {
            return false;
        }

        const int zell = 1;
        const int irvine = 2;
        const int quezacotl = 0;
        const int siren = 3;
        const int speedTeachingItem = 90;
        const int speedPassive = 55;
        const int strengthPassive = 42;
        int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << quezacotl) != 0);
        if (owner >= 3 && vitals.GuardianForces[quezacotl] is { HitPoints: > 0 } &&
            Apply(new(PlayerActionKind.ReassignGuardianForce, irvine, Text: FormattableString.Invariant($"{quezacotl}"), Quantity: owner)).Accepted)
        {
            return true;
        }
        if (owner == irvine)
        {
            foreach ((int slot, int spell) in new[] { (0, 44), (2, 26), (3, 28) })
            {
                if (vitals.JunctionMagicSlotAvailable(irvine, slot) && vitals.GetMagicCount(irvine, spell) > 0 &&
                    vitals.Records[irvine].Junction.MagicJunctions[slot] != spell &&
                    Apply(new(PlayerActionKind.ReassignJunctionMagic, irvine, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted)
                {
                    return true;
                }
            }
        }
        uint equipped = vitals.Records[zell].Junction.Abilities;
        int slots = vitals.JunctionAbilitySlots(zell);
        int free = Enumerable.Range(0, slots).FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == 0, -1);
        if (preferSpeed && free < 0)
        {
            free = Enumerable.Range(0, slots).FirstOrDefault(slot => (byte)(equipped >> (slot * 8)) == strengthPassive, -1);
        }
        if (free >= 0)
        {
            if ((vitals.Records[zell].Junction.GuardianForces & 1 << siren) != 0 && !vitals.GuardianForces[siren].HasLearnedAbility(speedPassive) &&
                !NativeFieldMenuSeals.Blocks(PlayerActionKind.UseFieldItem, session.InputConfiguration) && economy.Items.Any(item => item.ItemId == speedTeachingItem && item.Count > 0) &&
                FieldItemCatalog.FieldItem(speedTeachingItem) is { SupportsGuardianForceUse: true, Type: 17, Power: speedPassive } &&
                Apply(new(PlayerActionKind.UseFieldItem, speedTeachingItem, Quantity: 16 + siren)).Accepted)
            {
                return true;
            }
            IReadOnlySet<int> learned = vitals.JunctionLearnedAbilities(zell);
            int passive = new[] { speedPassive, strengthPassive }.FirstOrDefault(candidate => learned.Contains(candidate) &&
                !Enumerable.Range(0, slots).Any(slot => (byte)(equipped >> (slot * 8)) == candidate));
            if (passive != 0 && Apply(new(PlayerActionKind.SetJunctionAbility, zell, Text: FormattableString.Invariant($"{passive}"), Quantity: free)).Accepted)
            {
                return true;
            }
        }
        return false;
    }

    internal bool TryPrepareStrategicFinalMagic(bool includeReserves)
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals || HasPendingBattle)
        {
            return false;
        }
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        IEnumerable<int> roster = active.Select(row => (int)row);
        if (includeReserves)
        {
            roster = [.. roster, .. Enumerable.Range(0, vitals.Records.Length).Where(row => IsFinalReserve(vitals, row, active))];
        }
        const int hitPoints = 0;
        const int magicPower = 3;
        int magicCommand = 20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(2);
        int drawCommand = 20 + vitals.MenuDefinitions.CommandAbilityCommands.IndexOf(6);
        if (magicCommand < 20 || drawCommand < 20)
        {
            return false;
        }
        foreach (int row in roster)
        {
            if (!vitals.JunctionLearnedAbilities(row).Contains(magicCommand))
            {
                foreach (int donor in roster.Where(donor => donor != row))
                {
                    int[] assigned = vitals.Records[donor].Junction.GuardianForceAssignments.ToArray();
                    int guardian = assigned.FirstOrDefault(id => vitals.GuardianForces[id].HasLearnedAbility(magicCommand) && assigned.Any(other => other != id &&
                        vitals.GuardianForces[other].HasLearnedAbility(magicCommand) && vitals.GuardianForces[other].HasLearnedAbility(drawCommand)), -1);
                    if (guardian >= 0 && Apply(new(PlayerActionKind.ReassignGuardianForce, row, Text: FormattableString.Invariant($"{guardian}"), Quantity: donor)).Accepted)
                    {
                        return true;
                    }
                }
            }
            uint commands = vitals.Records[row].Junction.Commands;
            int free = Enumerable.Range(0, 3).FirstOrDefault(slot => (byte)(commands >> (slot * 8)) == 0, -1);
            foreach (int command in new[] { magicCommand, drawCommand })
            {
                if (free >= 0 && vitals.JunctionLearnedAbilities(row).Contains(command) &&
                    !Enumerable.Range(0, 3).Any(slot => (byte)(commands >> (slot * 8)) == command) &&
                    Apply(new(PlayerActionKind.SetJunctionCommand, row, Text: FormattableString.Invariant($"{command}"), Quantity: free)).Accepted)
                {
                    return true;
                }
            }
        }
        foreach (int row in roster)
        {
            BattleNativePlayerStatRules rules = BattleResources.ReadPlayerNativeStatRules(vitals, row);
            foreach (int slot in new[] { hitPoints, magicPower, 4, 2, 5 })
            {
                if (!vitals.JunctionMagicSlotAvailable(row, slot))
                {
                    continue;
                }
                int current = vitals.Records[row].Junction.MagicJunctions[slot];
                int currentBonus = rules.MagicRecords[current][23 + slot] * vitals.GetMagicCount(row, current);
                NativeMagicStock? strongest = vitals.GetMagicInventory(row)
                    .Where(stock => stock.Count > 0 && stock.SpellId != StrategicAutoPlayParty.ScanSpell && !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], stock.SpellId))
                    .OrderByDescending(stock => rules.MagicRecords[stock.SpellId][23 + slot] * stock.Count).FirstOrDefault();
                if (strongest is not null && rules.MagicRecords[strongest.SpellId][23 + slot] * strongest.Count > currentBonus &&
                    Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{strongest.SpellId}"), Quantity: slot)).Accepted)
                {
                    return true;
                }
            }
        }
        return false;
    }

    internal bool TryPrepareStrategicSphinxAttack()
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            !vitals.GetBattlePartyRows(EffectiveBattleAllyCount).Order().SequenceEqual((byte[])[0, 1, 2]) ||
            !vitals.GuardianForces[3].HasLearnedAbility(16) || !vitals.GuardianForces[6].HasLearnedAbility(13))
        {
            return false;
        }

        const int squall = 0;
        const int zell = 1;
        const int irvine = 2;
        const int reflect = 31;
        const int petrify = 42;
        const int zombie = 48;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length)
            .Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        if (TryMoveSpell(irvine, zell, petrify) || TryMoveSpell(irvine, zell, reflect) || TryMoveSpell(irvine, squall, zombie))
        {
            return true;
        }
        if (vitals.GetMagicCount(zell, petrify) != 100 || vitals.GetMagicCount(zell, reflect) != 100 || vitals.GetMagicCount(squall, zombie) == 0)
        {
            return false;
        }
        if (TryMoveGuardian(6, squall) || TryMoveGuardian(3, zell) || TryMoveGuardian(0, irvine))
        {
            return true;
        }
        if (TryJunction(zell, 15, petrify) || TryJunction(zell, 16, reflect) || TryJunction(squall, 15, zombie))
        {
            return true;
        }
        return active.Any(row => vitals.JunctionMagicSlotAvailable(row, 2) && TryJunction(row, 2, BestStrengthSpell(row)));

        bool TryMoveSpell(int source, int target, int spell)
        {
            int amount = Math.Min(100 - vitals.GetMagicCount(target, spell), vitals.GetMagicCount(source, spell));
            if (amount <= 0)
            {
                return false;
            }
            int capacity = vitals.GetMagicCapacity(target, spell);
            return capacity == 2 ? TryMakeRoomForStrategicMagic(vitals, target, active, reserves) :
                capacity == 0 && Apply(new(PlayerActionKind.TransferMagic, amount, Text: FormattableString.Invariant($"{source}:{spell}:{target}"))).Accepted;
        }

        bool TryMoveGuardian(int guardian, int target)
        {
            int owner = Array.FindIndex(vitals.Records, record => (record.Junction.GuardianForces & 1 << guardian) != 0);
            return owner >= 0 && owner != target &&
                Apply(new(PlayerActionKind.ReassignGuardianForce, target, Text: FormattableString.Invariant($"{guardian}"), Quantity: owner)).Accepted;
        }

        int BestStrengthSpell(int row)
        {
            BattleNativePlayerStatRules rules = BattleResources.ReadPlayerNativeStatRules(vitals, row);
            int current = vitals.Records[row].Junction.MagicJunctions[2];
            return vitals.GetMagicInventory(row)
                .Where(stock => stock.Count > 0 && stock.SpellId != StrategicAutoPlayParty.ScanSpell && stock.SpellId != reflect && stock.SpellId != petrify && stock.SpellId != zombie &&
                    (stock.SpellId == current || !NativeCharacterVitals.IsMagicJunctioned(vitals.Records[row], stock.SpellId)))
                .OrderByDescending(stock => rules.MagicRecords[stock.SpellId][25] * stock.Count)
                .Select(stock => (int)stock.SpellId).FirstOrDefault(current);
        }

        bool TryJunction(int row, int slot, int spell) =>
            spell > 0 && vitals.JunctionMagicSlotAvailable(row, slot) && vitals.Records[row].Junction.MagicJunctions[slot] != spell &&
            Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;
    }

    internal bool TryPrepareStrategicCastleStatusDefense()
    {
        if (session.State.CharacterVitals is not { MagicSystem: { SharedMagicStock: false, Reservations.Length: 0 } } vitals ||
            session.State.Economy is not { } economy)
        {
            return false;
        }

        const int reflect = 31;
        const int petrify = 42;
        const int zombie = 48;
        const int supportMagicRefinement = 103;
        const int reflectIngredient = 153;
        const int firstStatusDefense = 15;
        const int secondStatusDefense = 16;
        byte[] active = vitals.GetBattlePartyRows(EffectiveBattleAllyCount);
        int[] reserves = Enumerable.Range(0, vitals.Records.Length)
            .Where(row => !active.Contains((byte)row) && vitals.IsMenuCharacterAvailable(row, session.State.WorldControls)).ToArray();
        int defender = active.Where(row => vitals.JunctionMagicSlotAvailable(row, secondStatusDefense))
            .OrderByDescending(row => vitals.GetMagicCount(row, petrify)).Select(row => (int)row).FirstOrDefault(-1);
        if (defender < 0)
        {
            return false;
        }

        int breakStock = vitals.GetMagicCount(defender, petrify);
        int reflectStock = vitals.GetMagicCount(defender, reflect);
        if (vitals.GetMagicCapacity(defender, reflect) == 2 && TryMakeRoomForStrategicMagic(vitals, defender, active, reserves))
        {
            return true;
        }
        if (TryConsolidateSpell(petrify, breakStock))
        {
            return true;
        }
        if (reflectStock < 100 && economy.Items.Any(item => item.ItemId == reflectIngredient && item.Count > 0))
        {
            NativeRefinementDefinitions definitions = assets.ReadNativeRefinementDefinitions();
            int recipe = definitions.FindRecipeIndex(supportMagicRefinement, reflectIngredient);
            if (recipe >= 0 && definitions.Recipe(supportMagicRefinement, recipe) is { Output: reflect, IngredientCount: 1, OutputCount: 20 })
            {
                int batches = definitions.MaximumBatches(vitals, economy, session.State.CardInventory, supportMagicRefinement, recipe, defender);
                if (batches > 0 && Apply(new(PlayerActionKind.RefineItems, supportMagicRefinement, Text: FormattableString.Invariant($"{recipe}:{defender}"), Quantity: batches)).Accepted)
                {
                    return true;
                }
            }
        }
        if (TryConsolidateSpell(reflect, reflectStock) || TryJunction(defender, firstStatusDefense, petrify) || TryJunction(defender, secondStatusDefense, reflect))
        {
            return true;
        }
        return active.Any(row => row != defender && vitals.JunctionMagicSlotAvailable(row, firstStatusDefense) &&
            TryJunction(row, firstStatusDefense, zombie));

        bool TryConsolidateSpell(int spell, int current)
        {
            if (current >= 100 || vitals.GetMagicCapacity(defender, spell) != 0)
            {
                return false;
            }
            int donor = reserves.FirstOrDefault(row => vitals.GetMagicCount(row, spell) > 0, -1);
            return donor >= 0 && Apply(new(PlayerActionKind.TransferMagic, Math.Min(100 - current, vitals.GetMagicCount(donor, spell)),
                Text: FormattableString.Invariant($"{donor}:{spell}:{defender}"))).Accepted;
        }

        bool TryJunction(int row, int slot, int spell)
        {
            if (vitals.Records[row].Junction.MagicJunctions[slot] == spell || vitals.GetMagicCount(row, spell) == 0)
            {
                return false;
            }
            return Apply(new(PlayerActionKind.ReassignJunctionMagic, row, Text: FormattableString.Invariant($"{spell}"), Quantity: slot)).Accepted;
        }
    }
}
