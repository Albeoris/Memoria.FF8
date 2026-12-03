using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMenuEquipmentTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP original-resource Equip menu transactions: MEMORIA_FF7_GAME_DIR is not configured.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7SessionSave source = original.Capture();
        byte[] cloud = source.Progress.Characters.Single(character => character.Id == 0).NativeRecord.ToArray();
        cloud[28] = 2;
        cloud[29] = 2;
        cloud[30] = 0;
        cloud.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(cloud.AsSpan(64), 0x12345632);
        BinaryPrimitives.WriteUInt32LittleEndian(cloud.AsSpan(72), 0x6543212C);
        BinaryPrimitives.WriteUInt32LittleEndian(cloud.AsSpan(76), 0xABCDEF11);
        BinaryPrimitives.WriteUInt32LittleEndian(cloud.AsSpan(100), 0xFFFFFE34);
        byte[] variables = source.Vm.PersistentVariables.ToArray();
        variables[75] = 0xA0;
        variables[122] = 0xC0;
        variables[512 + 0x6F] = 0;
        Ff7SessionSave fixture = source with
        {
            Process = source.Process with { PlayerLocked = false, MenuDisabled = false, Movie = null },
            Vm = source.Vm with { PersistentVariables = variables },
            Progress = source.Progress with
            {
                Party = [0, 1, 255],
                Characters = source.Progress.Characters.Select(character => character.Id == 0 ? character with { NativeRecord = cloud } : character).ToArray(),
                Inventory = [new(128, 2), new(130, 3), new(161, 1), new(257, 1), new(298, 1), new(131, 0)],
                Materia = [new(49, 6, 1)]
            }
        };
        FieldTransactions(installation, fixture);
        CharacterSheetsProjectEquipmentGrants(installation, fixture);
        CharacterSheetsPreserveAliasesAndUnsupportedEffects(installation, fixture);
        MateriaPublishesResidentFlags(installation, fixture);
        RejectedTransactions(installation, fixture);
        WorldTransactions(installation, fixture);
        Console.WriteLine("PASS original-resource Equip compatibility, materia and AP transfer, stock, field/world admission and cold continuation");
    }

    private static void FieldTransactions(Ff7Installation installation, Ff7SessionSave fixture)
    {
        using Ff7Session session = Ff7Session.Restore(installation, fixture);
        session.GuestFieldVitals = new Guest();
        Ff7CharacterState dormant = session.Progress.Characters.Single(character => character.Id == 1);
        Ff7CharacterState reserve = session.Progress.Characters.Single(character => character.Id == 2);
        Check(session.CanUsePlayerMenu, "The fixture must admit ordinary field menu edits.");
        Check(session.MenuEquipmentChoices(0, Ff7EquipmentSlot.Weapon).Select(choice => choice.ItemId).SequenceEqual(new int?[] { 128, 130 }), "Weapon choices must use the original character compatibility mask and positive stock.");
        Check(session.MenuEquipmentChoices(1, Ff7EquipmentSlot.Weapon).Count == 0 && session.MenuEquipmentChoices(2, Ff7EquipmentSlot.Weapon).Count == 0, "Guests and reserve members must have no Equip choices.");
        Ff7CharacterSheetStats current = session.ReadMenuCharacterStats(0) ?? throw new InvalidOperationException("The active resident must have a character sheet.");
        Check(current is { Weapon.ItemId: 130, Armor.ItemId: 258, Accessory.ItemId: 288 } && current.Weapon.MateriaGrowthMultiplier is not null && current.Armor.MateriaGrowthMultiplier is not null && current.Accessory.MateriaGrowthMultiplier is null, "The sheet must show native gear and only the weapon and armor have Materia growth.");
        Check(current.MagicAttack == current.Magic && current.MagicDefense == current.Spirit, "The sheet must use the original PC Magic and Spirit inputs.");
        Check(current.Weapon!.MateriaSlots.Any(slot => slot is { Slot: 2, MateriaId: 44, AbilityPoints: 0x654321 }) && current.Armor!.MateriaSlots.Any(slot => slot is { Slot: 9, MateriaId: 52, AbilityPoints: 0xFFFFFE }), "The sheet must read the equipped Materia from the selected physical gear slots.");
        Check(session.ReadMenuCharacterStats(1) is null && session.ReadMenuCharacterStats(2) is null && session.PreviewMenuEquipment(1, Ff7EquipmentSlot.Weapon, 128) is null, "Dormant guests and reserves must not expose native gear statistics.");
        Ff7EquipmentPreview weapon = PreviewWithoutChange(session, 0, Ff7EquipmentSlot.Weapon, 128);
        Check(weapon.ReturnedMateria.SequenceEqual(new Ff7MateriaState[] { new(44, 0x654321), new(17, 0xABCDEF) }) && weapon.Stats.Weapon!.MateriaSlots.All(slot => slot.Slot is not (2 or 3)), "The prospective weapon must expose the same displaced materia and AP as the commit.");
        Check(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 128), "Cloud's compatible replacement weapon was refused.");
        CheckStats(weapon, session, 0);
        byte[] record = session.Progress.Characters.Single(character => character.Id == 0).NativeRecord;
        Check(record[28] == 0 && record[29] == 2 && record[30] == 0, "Equipping the weapon changed other equipment slots.");
        Check(ReadMateria(record, 64) == 0x12345632 && ReadMateria(record, 72) == uint.MaxValue && ReadMateria(record, 76) == uint.MaxValue && ReadMateria(record, 100) == 0xFFFFFE34, "Only lost slots in the selected equipment row should lose their materia.");
        Check(session.Progress.Materia.SequenceEqual(new Ff7MateriaState[] { new(44, 0x654321, 0), new(49, 6, 1), new(17, 0xABCDEF, 2) }), "Displaced materia did not return to the first free physical slots in order with all AP bits.");
        Check(session.Progress.Inventory[0] == new Ff7InventorySlot(128, 1, 0) && session.Progress.Inventory[1] == new Ff7InventorySlot(130, 4, 1), "Weapon inventory did not spend one replacement and return one equipped weapon in their native slots.");
        Check(session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 75) == 0xA2 && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) == 0x40, "The Equip update did not publish the native materia and Underwater flags.");
        Ff7EquipmentPreview armor = PreviewWithoutChange(session, 0, Ff7EquipmentSlot.Armor, 257);
        Check(armor.ReturnedMateria.SequenceEqual(new Ff7MateriaState[] { new(52, 0xFFFFFE) }), "The armor preview must keep the original AP of the returned materia.");
        Check(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Armor, 257), "Cloud's compatible replacement armor was refused.");
        CheckStats(armor, session, 0);
        record = session.Progress.Characters.Single(character => character.Id == 0).NativeRecord;
        Check(record[29] == 1 && ReadMateria(record, 100) == uint.MaxValue && session.Progress.Materia[^1] == new Ff7MateriaState(52, 0xFFFFFE, 3), "Armor did not return its displaced materia with all AP bits.");
        Check(session.Progress.Inventory.All(item => item.ItemId != 257) && session.Progress.Inventory.Contains(new Ff7InventorySlot(258, 1, 3)), "Armor inventory did not erase spent stock and return the previous armor to its first free native slot.");
        Check(session.MenuEquipmentChoices(0, Ff7EquipmentSlot.Accessory).Single(choice => choice.ItemId == 298).UnavailableReason is not null, "Accessory effects without battle support must remain unavailable.");
        Ff7EquipmentPreview removal = PreviewWithoutChange(session, 0, Ff7EquipmentSlot.Accessory, null);
        Check(removal.Stats.Accessory is null && removal.ReturnedMateria.Count == 0, "Accessory removal must project the empty accessory slot.");
        Check(!session.TryEquipMenuItem(0, Ff7EquipmentSlot.Accessory, 298) && session.TryEquipMenuItem(0, Ff7EquipmentSlot.Accessory, null), "Equip must permit clearing an accessory without equipping unsupported accessory effects.");
        CheckStats(removal, session, 0);
        Check(session.Progress.Characters.Single(character => character.Id == 0).NativeRecord[30] == byte.MaxValue && session.Progress.Inventory.Contains(new Ff7InventorySlot(288, 1, 6)), "Removing the accessory did not restore it to the first free native inventory slot.");
        Check(ReferenceEquals(dormant, session.Progress.Characters.Single(character => character.Id == 1)) && ReferenceEquals(reserve, session.Progress.Characters.Single(character => character.Id == 2)), "Equip updated a dormant guest or reserve character record.");
        Check(fixture.Progress.Characters[0].NativeRecord[28] == 2 && fixture.Progress.Inventory[0].Quantity == 2 && fixture.Progress.Materia.Length == 1, "Equip mutated the prior saved state.");
        using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(session.Capture()))!);
        Check(JsonSerializer.Serialize(cold.Progress) == JsonSerializer.Serialize(session.Progress), "Equipment, inventory and effective stats did not survive cold restoration.");
    }

    private static void CharacterSheetsProjectEquipmentGrants(Ff7Installation installation, Ff7SessionSave fixture)
    {
        Ff7CharacterState cloud = fixture.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record[14] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(34), (1 << 3) | 1);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 53);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 74);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(76), 36);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(100), 2);
        Ff7Progress progress = fixture.Progress with
        {
            Characters = fixture.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray()
        };
        using Ff7Session session = Ff7Session.Restore(installation, fixture with { Progress = progress });
        string snapshot = JsonSerializer.Serialize(session.Capture());
        Ff7CharacterSheetStats current = session.ReadMenuCharacterStats(0) ?? throw new InvalidOperationException("The active resident must have a character sheet.");
        Check(current.GrantedSpells.SequenceEqual(new byte[] { 0 }) && current.GrantedSummons.SequenceEqual(new byte[] { 56 }) && current.GrantedCommands.SequenceEqual(new byte[] { 5 }), "The sheet must read the equipped Cure, Choco/Mog and Steal grants at their saved AP.");
        Check(current.LimitTechniques.SequenceEqual(new byte[] { 130 }), "The sheet must list the learned technique at the chosen Limit level.");
        Check(current.UnsupportedBattleMateria.SequenceEqual(new[] { 2 }) && current.UnsupportedBattleAccessory is null, "The sheet must identify the unsupported stat-plus effect separately from supported grants.");
        Check(snapshot == JsonSerializer.Serialize(session.Capture()), "Reading battle grants and Limit techniques changed the native state.");
        Ff7EquipmentPreview weapon = PreviewWithoutChange(session, 0, Ff7EquipmentSlot.Weapon, 128);
        Check(weapon.Stats.GrantedSpells.SequenceEqual(current.GrantedSpells) && weapon.Stats.GrantedSummons.Count == 0 && weapon.Stats.GrantedCommands.Count == 0 && weapon.Stats.LimitTechniques.SequenceEqual(current.LimitTechniques), "A prospective weapon must remove only the grants of displaced materia.");
        Ff7EquipmentPreview armor = PreviewWithoutChange(session, 0, Ff7EquipmentSlot.Armor, 257);
        Check(armor.Stats.UnsupportedBattleMateria.Count == 0, "A prospective armor replacing the unsupported materia must clear the note source.");
    }

    private static void CharacterSheetsPreserveAliasesAndUnsupportedEffects(Ff7Installation installation, Ff7SessionSave fixture)
    {
        Ff7CharacterState physical = fixture.Progress.Characters.Single(character => character.Id == 6);
        byte[] record = physical.NativeRecord.ToArray();
        record[14] = 1;
        record[30] = 10;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(34), 1);
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        Ff7Progress progress = fixture.Progress with
        {
            Party = [9, 255, 255],
            Characters = fixture.Progress.Characters.Select(character => character.Id == 6 ? character with { NativeRecord = record } : character).ToArray()
        };
        using Ff7Session session = Ff7Session.Restore(installation, fixture with { Progress = progress });
        Ff7CharacterSheetStats? current = session.ReadMenuCharacterStats(9);
        Check(current is { Accessory.ItemId: 298, UnsupportedBattleAccessory: 298 } && session.ReadMenuCharacterStats(6) is null, "The flashback alias must expose its physical record and allow viewing a loaded accessory with unsupported battle effects.");
        Check(current?.LimitTechniques.Count == 0, "The flashback alias must not expose Limit techniques of the original character.");
        Ff7EquipmentPreview removal = PreviewWithoutChange(session, 9, Ff7EquipmentSlot.Accessory, null);
        Check(removal.Stats.UnsupportedBattleAccessory is null, "Removing an unsupported accessory must clear the note source.");
        Check(session.TryEquipMenuItem(9, Ff7EquipmentSlot.Accessory, null), "The flashback alias must be able to remove the accessory from its physical record.");
        CheckStats(removal, session, 9);
    }

    private static Ff7EquipmentPreview PreviewWithoutChange(Ff7Session session, int characterId, Ff7EquipmentSlot slot, int? itemId)
    {
        Ff7Progress before = session.Progress;
        string snapshot = JsonSerializer.Serialize(session.Capture());
        Ff7EquipmentPreview preview = session.PreviewMenuEquipment(characterId, slot, itemId) ?? throw new InvalidOperationException("The legal equipment candidate must have a preview.");
        Check(ReferenceEquals(before, session.Progress) && snapshot == JsonSerializer.Serialize(session.Capture()), "Preview changed native progression, caches, inventory, materia or flags.");
        return preview;
    }

    private static void CheckStats(Ff7EquipmentPreview expected, Ff7Session session, int characterId)
    {
        string snapshot = JsonSerializer.Serialize(session.Capture());
        Ff7CharacterSheetStats? actual = session.ReadMenuCharacterStats(characterId);
        Check(actual is not null && JsonSerializer.Serialize(expected.Stats) == JsonSerializer.Serialize(actual), "The committed equipment and derived stats differ from the preview.");
        Check(snapshot == JsonSerializer.Serialize(session.Capture()), "Reading the current character sheet changed the native state.");
    }

    private static void MateriaPublishesResidentFlags(Ff7Installation installation, Ff7SessionSave fixture)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> materiaRecords = Ff7MateriaResources.LoadRecords(installation);
        int underwater = Enumerable.Range(0, materiaRecords.Count).Single(id => materiaRecords[id].Span[13] == 0 && materiaRecords[id].Span[14] == 12);
        Ff7MateriaState[] stock = Ff7NativeMateriaInventory.Acquire(fixture.Progress.Materia, underwater, 4800);
        Ff7CharacterState resident = fixture.Progress.Characters.Single(character => character.Id == 0);
        byte[] residentRecord = resident.NativeRecord.ToArray();
        residentRecord.AsSpan(64, 64).Fill(byte.MaxValue);
        Ff7CharacterState guest = fixture.Progress.Characters.Single(character => character.Id == 1);
        byte[] dormantRecord = guest.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(dormantRecord.AsSpan(64), (uint)underwater);
        Ff7Progress progress = fixture.Progress with
        {
            Characters = fixture.Progress.Characters.Select(character => character.Id switch
            {
                0 => resident with { NativeRecord = residentRecord },
                1 => guest with { NativeRecord = dormantRecord },
                _ => character
            }).ToArray(),
            Materia = stock
        };

        using Ff7Session session = Ff7Session.Restore(installation, fixture with { Progress = progress });
        session.GuestFieldVitals = new Guest();
        Ff7CharacterState dormant = session.Progress.Characters.Single(character => character.Id == 1);
        int slot = session.EquippedMateria(0).First(choice => choice.MateriaId == byte.MaxValue).Slot;
        int? stockSlot = stock.Single(materia => materia.MateriaId == underwater).NativeSlot;
        session.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 122, 0x40);
        Check(session.EquipMateria(0, slot, stockSlot), "Equip Materia must admit the resident character.");
        Check(session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) == 0xC0, "Adding Underwater materia did not publish its flag.");
        Check(session.EquipMateria(0, slot, null), "The equipped materia should return to stock.");
        Check(session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) == 0x40, "Removing the resident's Underwater materia must ignore dormant guest materia.");
        Check(session.Progress.Materia.Any(materia => materia.MateriaId == underwater && materia.AbilityPoints == 4800), "Returning Underwater materia changed its AP.");
        Check(ReferenceEquals(dormant, session.Progress.Characters.Single(character => character.Id == 1)), "Equip Materia must preserve the dormant guest record.");
    }

    private static void RejectedTransactions(Ff7Installation installation, Ff7SessionSave fixture)
    {
        Ff7MateriaState[] full = Enumerable.Range(0, 199).Select(slot => new Ff7MateriaState(49, (uint)slot, slot)).ToArray();
        using Ff7Session capacity = Ff7Session.Restore(installation, fixture with { Progress = fixture.Progress with { Materia = full } });
        Ff7Progress before = capacity.Progress;
        Check(capacity.MenuEquipmentChoices(0, Ff7EquipmentSlot.Weapon).Single(choice => choice.ItemId == 128).UnavailableReason is not null && !capacity.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 128), "Weapon changes must refuse when two displaced materia cannot fit into the one free slot.");
        Check(capacity.PreviewMenuEquipment(0, Ff7EquipmentSlot.Weapon, 128) is null && capacity.PreviewMenuEquipment(0, Ff7EquipmentSlot.Weapon, 131) is null, "A preview cannot bypass displaced materia capacity or positive equipment stock.");
        Check(!capacity.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 161) && !capacity.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 130) && !capacity.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 131), "Equip accepted incompatible, already-equipped, or empty stock.");
        Check(ReferenceEquals(before, capacity.Progress), "A refused Equip transaction partially wrote progression.");
        using Ff7Session saturated = Ff7Session.Restore(installation, fixture with { Progress = fixture.Progress with { Inventory = [new(128, 2), new(130, 99)] } });
        Check(!saturated.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 128), "Equip must preserve the returned item at the native stack limit.");
        using Ff7Session locked = Ff7Session.Restore(installation, fixture with { Process = fixture.Process with { MenuDisabled = true } });
        Check(!locked.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 128), "Equip must obey the native field menu gate.");
        capacity.Machine.Variables.WriteByte(FieldBank.Persistent2Byte, 0x6F, 1);
        Check(!capacity.TryEquipMenuItem(0, Ff7EquipmentSlot.Accessory, null), "Accessory removal must honor its original menu restriction bit.");
        Check(capacity.PreviewMenuEquipment(0, Ff7EquipmentSlot.Accessory, null) is null, "Accessory preview must honor the original removal restriction bit.");
    }

    private static void WorldTransactions(Ff7Installation installation, Ff7SessionSave fixture)
    {
        byte[] persistent = fixture.Vm.PersistentVariables.ToArray();
        byte[] party = persistent.AsSpan(256 + 9, 3).ToArray();
        using Ff7WorldRuntime original = new(installation, persistent, 1, party);
        original.Advance();
        Ff7WorldProcess idle = original.Process with { MainState = 1, FadeRate = 0, FadeAlpha = 0, FadeDisplayedAlpha = 0, MovementEnabled = true, ControlLock = 0 };
        using Ff7Session session = Ff7Session.Restore(installation, fixture with { World = idle, Process = fixture.Process with { MenuDisabled = true } });
        Check(session.TryEquipMenuItem(0, Ff7EquipmentSlot.Weapon, 128), "Equip must use the active world menu gate even if the suspended field menu is disabled.");
        Check(session.World!.ReadPersistentByte(75) == 0xA2 && session.World.ReadPersistentByte(122) == 0x40, "Equip failed to publish its flags to the world owner.");
        Check(session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 75) == 0xA0 && session.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 122) == 0xC0, "A world Equip update changed the suspended field flags.");
        Check(session.Capture().Vm.PersistentVariables[122] == 0x40, "Equip flags were absent from the captured world overlay.");
        session.World.Restore(session.World.Process with { ControlLock = 1, MovementEnabled = false });
        Check(!session.TryEquipMenuItem(0, Ff7EquipmentSlot.Armor, 257), "Equip ignored the disabled world controls.");
    }

    private static uint ReadMateria(byte[] record, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(offset));

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class Guest : IFf7GuestFieldVitals
    {
        public Ff7GuestFieldVitalsView Read() => new(1, "Guest", 1, 1, 1);

        public void Recover(bool clearStatuses)
        {
            throw new InvalidOperationException("Equip must leave guest vitals alone.");
        }

        public void AddHitPoints(short amount)
        {
            throw new InvalidOperationException("Equip must leave guest vitals alone.");
        }
    }
}
