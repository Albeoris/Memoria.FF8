using System.Buffers.Binary;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Runtime;

/// <summary>Explicit debug result policy: defeat the formation's original enemies without combat turns, damage, steals or morphs.</summary>
public static class Ff7DebugVictory
{
    public static Ff7Progress Apply(Ff7Progress progress, SceneFormation formation, IReadOnlyList<KernelSection> kernel, long fieldGeneration, long requestId, int? dormantGuestStoryCharacter = null, IReadOnlyCollection<int>? guestStoryCharacters = null)
    {
        return ApplyRequest(progress, formation, kernel, fieldGeneration, requestId, 0, dormantGuestStoryCharacter, guestStoryCharacters);
    }

    internal static Ff7Progress ApplyRequest(Ff7Progress progress, SceneFormation formation, IReadOnlyList<KernelSection> kernel, long fieldGeneration, long requestId, ushort requestFlags, int? dormantGuestStoryCharacter = null, IReadOnlyCollection<int>? guestStoryCharacters = null)
    {
        if (kernel.Count < 9)
        {
            throw new InvalidDataException("FFVII victory requires its original growth and equipment kernel sections.");
        }
        Ff7BattleRng random = new(kernel[2].Data.Span, Ff7BattleRng.BeginBattle(progress.BattleRng?.CrtSeed ?? 1));
        return Project(progress, formation, kernel, fieldGeneration, requestId, random, dormantGuestStoryCharacter: dormantGuestStoryCharacter, guestStoryCharacters: guestStoryCharacters, suppressRewards: Ff7BattleSession.RequestSuppressesRewards(requestFlags)).Progress;
    }

    internal static Ff7VictoryProjection Project(Ff7Progress progress, SceneFormation formation, IReadOnlyList<KernelSection> kernel, long fieldGeneration, long requestId, Ff7BattleRng random, Func<SceneEnemyInstance, bool>? defeated = null, int? dormantGuestStoryCharacter = null, IReadOnlyCollection<int>? guestStoryCharacters = null, bool suppressRewards = false, Func<SceneEnemyInstance, uint>? experienceReward = null, Func<SceneEnemyInstance, uint>? gilReward = null, int? maximumCharacterLevel = null, Func<SceneEnemyInstance, bool>? suppressItemDrop = null, Func<SceneEnemyInstance, SceneEnemyReward>? occurrenceReward = null, Func<int, bool>? activePetrified = null, short[]? capturedCardEnemyIds = null, Ff7MonsterCardReward[]? droppedMonsterCards = null, Func<SceneEnemyInstance, byte>? ff8AbilityPoints = null, int removedCharacterMask = 0)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(formation);
        progress.Validate();
        Ff7BattleReceipt? previous = progress.CompletedBattles.SingleOrDefault(receipt => receipt.FieldGeneration == fieldGeneration && receipt.RequestId == requestId);
        if (previous is not null)
        {
            if (previous.Formation != formation.FormationId)
            {
                throw new InvalidDataException("The FFVII victory request changed formation identity.");
            }
            return new(progress, previous.Reward, [], [], []);
        }
        if (suppressRewards)
        {
            Ff7BattleReward empty = new(0, 0, 0, []);
            Ff7Progress completed = progress with { CompletedBattles = [.. progress.CompletedBattles, new(fieldGeneration, requestId, checked((ushort)formation.FormationId), empty)] };
            completed.Validate();
            return new(completed, empty, [], [], []);
        }
        if (kernel.Count < 9)
        {
            throw new InvalidDataException("FFVII victory requires its original growth and equipment kernel sections.");
        }
        Ff7BattleReward reward = ResolveRewards(formation, random, defeated, experienceReward, gilReward, suppressItemDrop, occurrenceReward, ff8AbilityPoints) with { CapturedCardEnemyIds = capturedCardEnemyIds, DroppedMonsterCards = droppedMonsterCards };
        Dictionary<int, Ff7EquipmentPassives> activePassives = [];
        foreach (int id in progress.Party)
        {
            if ((removedCharacterMask & (1 << id)) != 0 || id == dormantGuestStoryCharacter || guestStoryCharacters?.Contains(id) == true || Ff7NativeCharacterIdentity.ActiveRecord(progress, id) is not { } resident)
            {
                continue;
            }
            activePassives.Add(id, Ff7NativeEquipmentEffects.ReadPassives(resident, kernel));
        }
        reward = ApplyGilBonus(reward, activePassives.Values.Sum(passive => passive.GilBonusUnits));
        Ff7NativeGrowth growth = new(KernelGrowthTables.Read(kernel[2].Data.Span));
        List<Ff7MateriaState> materia = [.. progress.Materia];
        Dictionary<int, Ff7CharacterState> changed = [];
        List<Ff7VictoryCharacterGrowth> characterGrowth = [];
        List<Ff7VictoryMateriaGrowth> materiaGrowth = [];
        bool IsActive(int id) => progress.Party.Contains(id) && (removedCharacterMask & (1 << id)) == 0;
        IEnumerable<int> ordered = progress.Party.Where(id => id != 255 && IsActive(id)).Concat(progress.Characters.Where(character => !IsActive(character.Id) && (progress.AvailableCharacters & 1 << character.Id) != 0).Select(character => character.Id));
        foreach (int id in ordered)
        {
            if (id == dormantGuestStoryCharacter || guestStoryCharacters?.Contains(id) == true)
            {
                continue;
            }
            Ff7CharacterState character = progress.Characters.Single(character => character.Id == id);
            bool active = IsActive(id);
            if (active && (character.HitPoints == 0 || activePetrified?.Invoke(id) == true))
            {
                continue;
            }
            int experienceUnits = activePassives.GetValueOrDefault(id).ExperienceUnits;
            Ff7CharacterState updated = AwardCharacter(character, active ? reward.Experience : reward.Experience / 2, active ? reward.AbilityPoints : null, experienceUnits, kernel, materia, materiaGrowth, growth, random, maximumCharacterLevel);
            changed.Add(id, updated);
            if (updated.Experience != character.Experience || updated.Level != character.Level)
            {
                characterGrowth.Add(new(id, character.Name, character.Experience, updated.Experience, character.Level, updated.Level));
            }
        }
        Ff7CharacterState[] characters = progress.Characters.Select(character => changed.GetValueOrDefault(character.Id, character)).ToArray();
        List<Ff7InventorySlot> inventory = [.. progress.Inventory];
        List<Ff7VictoryItem> items = [];
        foreach (Ff7RewardItem item in reward.Items)
        {
            if (item.ItemId >= 384)
            {
                int accepted = Math.Min(item.Quantity, Ff7NativeMateriaInventory.SlotCount - materia.Count);
                for (int count = 0; count < accepted; count++)
                {
                    materia.Add(new(item.ItemId - 384, 0));
                }
                items.Add(new(item.ItemId, accepted, item.Quantity - accepted));
                continue;
            }
            int index = inventory.FindIndex(slot => slot.ItemId == item.ItemId);
            int previousQuantity = index >= 0 ? inventory[index].Quantity : 0;
            int acceptedQuantity = index >= 0 || inventory.Count < Ff7NativeInventory.SlotCount ? Math.Min(Math.Max(0, 99 - previousQuantity), item.Quantity) : 0;
            if (index >= 0)
            {
                inventory[index] = inventory[index] with { Quantity = previousQuantity + acceptedQuantity };
            }
            else if (acceptedQuantity > 0)
            {
                inventory.Add(new(item.ItemId, acceptedQuantity));
            }
            items.Add(new(item.ItemId, acceptedQuantity, item.Quantity - acceptedQuantity));
        }
        Ff7Progress result = progress with { Characters = characters, Inventory = Ff7NativeInventory.Normalize(inventory), Materia = materia.ToArray(), Gil = (uint)Math.Min((ulong)progress.Gil + reward.Gil, uint.MaxValue), BattleRng = random.Capture(), CompletedBattles = [.. progress.CompletedBattles, new(fieldGeneration, requestId, checked((ushort)formation.FormationId), reward)] };
        result.Validate();
        return new(result, reward, characterGrowth, materiaGrowth, items);
    }

    internal static Ff7BattleReward ApplyGilBonus(Ff7BattleReward reward, int bonusUnits) => reward with { Gil = ScaleReward(reward.Gil, Math.Min(32, 16 + bonusUnits)) };

    internal static Ff7CharacterState AwardCharacter(Ff7CharacterState character, uint experience, uint? ap, int experienceUnits, IReadOnlyList<KernelSection> kernel, List<Ff7MateriaState> materia, List<Ff7VictoryMateriaGrowth> materiaGrowth, Ff7NativeGrowth growth, Ff7BattleRng random, int? maximumCharacterLevel)
    {
        byte[] record = character.NativeRecord.ToArray();
        if (ap is uint points)
        {
            ApplyMateria(character, record, points, kernel, materia, materiaGrowth);
        }
        record = growth.Apply(record, ScaleReward(experience, experienceUnits == 0 ? 16 : experienceUnits), random, character.Level, maximumCharacterLevel, out int level);
        return character with { NativeRecord = record, Level = level, Experience = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(60)), HitPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(44)), MagicPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(48)) };
    }

    private static uint ScaleReward(uint reward, int units) => (uint)Math.Min(uint.MaxValue, (ulong)reward * (uint)units / 16);

    public static Ff7BattleReward ResolveRewards(SceneFormation formation, Ff7BattleRng random, Func<SceneEnemyInstance, bool>? defeated = null, Func<SceneEnemyInstance, uint>? experienceReward = null, Func<SceneEnemyInstance, uint>? gilReward = null, Func<SceneEnemyInstance, bool>? suppressItemDrop = null, Func<SceneEnemyInstance, SceneEnemyReward>? occurrenceReward = null, Func<SceneEnemyInstance, byte>? ff8AbilityPoints = null)
    {
        ulong experience = 0;
        ulong gil = 0;
        uint ap = 0;
        uint guardianAp = 0;
        List<Ff7RewardItem> items = [];
        foreach (SceneEnemyInstance instance in formation.Enemies.Where(enemy => enemy.EnemyId != -1 && (defeated is null || defeated(enemy))))
        {
            SceneEnemyReward enemy = occurrenceReward?.Invoke(instance) ?? formation.EnemyRewards.Single(enemy => enemy.EnemyId == instance.EnemyId);
            experience += experienceReward?.Invoke(instance) ?? enemy.Experience;
            gil += gilReward?.Invoke(instance) ?? enemy.Gil;
            ap = unchecked(ap + enemy.AbilityPoints);
            guardianAp += ff8AbilityPoints?.Invoke(instance) ?? 0;
            if (suppressItemDrop?.Invoke(instance) == true)
            {
                continue;
            }
            foreach (SceneItemSlot slot in enemy.Items)
            {
                if ((slot.Rate & 192) != 0)
                {
                    continue;
                }
                if ((random.NextByte() & 63) > (slot.Rate & 63))
                {
                    continue;
                }
                if (slot.ItemId != -1)
                {
                    if (slot.ItemId is < 0 or > 638)
                    {
                        throw new NotSupportedException("The FFVII reward item identifier is unsupported.");
                    }
                    int existing = items.FindIndex(item => item.ItemId == slot.ItemId);
                    if (existing >= 0)
                    {
                        items[existing] = items[existing] with { Quantity = items[existing].Quantity + 1 };
                    }
                    else
                    {
                        items.Add(new(slot.ItemId, 1));
                    }
                }
                break;
            }
        }
        return new((uint)Math.Min(gil, uint.MaxValue), (uint)Math.Min(experience, uint.MaxValue), ap, items.ToArray()) { Ff8AbilityPoints = guardianAp };
    }

    private static void ApplyMateria(Ff7CharacterState character, byte[] record, uint ap, IReadOnlyList<KernelSection> kernel, List<Ff7MateriaState> inventory, List<Ff7VictoryMateriaGrowth> changes)
    {
        int weapon = record[28];
        int armor = record[29];
        if (weapon >= kernel[5].Data.Length / 44 || armor >= kernel[6].Data.Length / 36)
        {
            throw new InvalidDataException("FFVII equipped weapon or armor is outside the original kernel table.");
        }
        int weaponRate = kernel[5].Data.Span[weapon * 44 + 6];
        int armorRate = kernel[6].Data.Span[armor * 36 + 17];
        for (int slot = 0; slot < 16; slot++)
        {
            int offset = 64 + slot * 4;
            uint encoded = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(offset));
            int id = (byte)encoded;
            uint oldAp = encoded >> 8;
            if (id is 255 or 44 || oldAp == 0xFFFFFF)
            {
                continue;
            }
            int rate = slot < 8 ? weaponRate : armorRate;
            int multiplier = Ff7NativeMateriaInventory.GrowthMultiplier(rate);
            uint updatedAp = unchecked(oldAp + (ushort)ap * (uint)multiplier) & 0xFFFFFF;
            if (id >= kernel[8].Data.Length / 20)
            {
                throw new InvalidDataException("FFVII equipped materia is outside the original kernel table.");
            }
            ReadOnlySpan<byte> definition = kernel[8].Data.Span.Slice(id * 20, 20);
            int maximum = 0;
            int learnedLevels = 0;
            for (int level = 0; level < 4; level++)
            {
                ushort threshold = BinaryPrimitives.ReadUInt16LittleEndian(definition.Slice(level * 2));
                if (threshold != 65535)
                {
                    int requiredAp = threshold * 100;
                    maximum = Math.Max(maximum, requiredAp);
                    if (oldAp < requiredAp && updatedAp >= requiredAp)
                    {
                        learnedLevels++;
                    }
                }
            }
            bool mastered = maximum > 0 && oldAp < maximum && updatedAp >= maximum;
            bool offspringAdded = mastered && inventory.Count < Ff7NativeMateriaInventory.SlotCount;
            uint earnedAp = updatedAp;
            if (mastered)
            {
                if (offspringAdded)
                {
                    inventory.Add(new(id, 0));
                }
                updatedAp = 0xFFFFFF;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(offset), (updatedAp << 8) | (uint)id);
            if (updatedAp != oldAp)
            {
                changes.Add(new(character.Id, character.Name, slot, id, oldAp, updatedAp, earnedAp, learnedLevels, mastered, offspringAdded));
            }
        }
    }
}
