using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeFieldRecoveryTests
{
    public static void Run()
    {
        KernelSection[] kernel = Kernel();
        CheckItems(kernel);
        CheckMagic(kernel);
    }

    public static void RunOriginal()
    {
        string path = Environment.GetEnvironmentVariable("MEMORIA_FF7_RECOVERY_CONTINUATION") ?? throw new InvalidOperationException("Select an external native field-recovery continuation.");
        string root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR") ?? throw new InvalidOperationException("Select the original FFVII installation.");
        Ff7Installation installation = Ff7Installation.Discover(root);
        byte[] source = File.ReadAllBytes(path);
        using MemoryStream input = new(source, writable: false);
        Ff7SessionSave saved = CombinedSessionCodec.Read(input).Ff7!;
        Ff7CharacterState original = saved.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = original.NativeRecord.ToArray();
        int wounded = original.HitPoints - 1;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), checked((ushort)wounded));
        Ff7CharacterState injured = original with { NativeRecord = record, HitPoints = wounded };
        saved = saved with { Progress = saved.Progress with { Characters = saved.Progress.Characters.Select(character => character.Id == injured.Id ? injured : character).ToArray() } };
        using Ff7Session session = Ff7Session.Restore(installation, saved);
        Check(session.CanUsePlayerMenu, "The original continuation must admit native menu input.");
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        Ff7BattleSpell stale = new(0, Ff7BattleAttack.Read(kernel.Single(section => section.Type == 1).Data.Span[..Ff7BattleAttack.RecordSize]));
        Check(!session.ReadFieldMagic(injured.Id).Any(spell => spell.AttackId == stale.AttackId), "The original caster must start without equipped Cure.");
        List<Ff7NativeSoundRequest> sounds = [];
        session.Host.NativeSoundRequested = sounds.Add;
        Check(!session.CanCastFieldMagic(injured.Id, stale, injured.Id) && !session.TryCastFieldMagic(injured.Id, stale.AttackId, injured.Id) && sounds.Count == 0, "An old Cure row must not enable an unequipped spell or publish sound.");

        Ff7CharacterState current = session.Progress.Characters.Single(character => character.Id == injured.Id);
        BinaryPrimitives.WriteUInt32LittleEndian(current.NativeRecord.AsSpan(64), 53);
        Ff7BattleSpell equipped = session.ReadFieldMagic(injured.Id).Single(spell => spell.AttackId == stale.AttackId);
        Check(session.CanCastFieldMagic(injured.Id, stale, injured.Id) && session.TryCastFieldMagic(injured.Id, stale.AttackId, injured.Id), "The same spell ID must be admitted once its original materia is equipped.");
        Ff7CharacterState healed = session.Progress.Characters.Single(character => character.Id == injured.Id);
        Check(healed.HitPoints > injured.HitPoints && healed.MagicPoints == original.MagicPoints - equipped.Attack.CastingCost && sounds.SequenceEqual([new(5, 263)]), "Self-cure must restore HP, debit the installed MP cost, and publish one native sound.");
        Check(source.AsSpan().SequenceEqual(File.ReadAllBytes(path)), "The external source continuation changed.");
        Console.WriteLine("PASS installed FFVII stale Cure, self-cure, MP and sound from a detached field continuation");
    }

    private static void CheckItems(KernelSection[] kernel)
    {
        Ff7CharacterState injured = Character(0, 500, 150);
        Ff7CharacterState down = Character(1, 0, 30);
        Ff7CharacterState reserve = Character(2, 100, 60);
        Ff7Progress original = Progress(injured, down, reserve);
        foreach ((int item, int hp, int mp) in new[] { (0, 600, 150), (1, 1000, 150), (2, 1001, 150), (3, 500, 200), (4, 500, 200), (5, 1001, 200) })
        {
            Check(Ff7NativeFieldRecovery.CanUseItem(original, item, 0, kernel, null), $"Item {item} must be admitted by preview.");
            Check(Ff7NativeFieldRecovery.TryUseItem(original, item, 0, kernel, null, out Ff7Progress result), $"Item {item} must apply.");
            CheckVitals(result.Characters[0], hp, mp);
            Check(result.Inventory.Single(slot => slot.ItemId == item).Quantity == 1, "Each successful use spends one original item.");
            Check(ReferenceEquals(down, result.Characters[1]) && ReferenceEquals(reserve, result.Characters[2]), "Other character records must retain their owners.");
            CheckVitals(injured, 500, 150);
        }

        Check(Ff7NativeFieldRecovery.TryUseItem(original, 7, 1, kernel, null, out Ff7Progress revived), "Phoenix Down must revive a downed resident.");
        CheckVitals(revived.Characters[1], 250, 30);
        Check(revived.Inventory.All(item => item.ItemId != 7), "An exhausted stack must disappear.");
        Check(revived.FieldRandomIndex == original.FieldRandomIndex && revived.Gil == original.Gil, "Recovery must preserve RNG and unrelated progression.");

        foreach ((int item, int target, int[]? guests) in new (int, int, int[]?)[] { (0, 1, null), (3, 1, null), (7, 0, null), (6, 0, null), (8, 0, null), (0, 2, null), (0, 0, [0]) })
        {
            Check(!Ff7NativeFieldRecovery.CanUseItem(original, item, target, kernel, guests), $"Preview must reject item {item} on {target}.");
            Check(!Ff7NativeFieldRecovery.TryUseItem(original, item, target, kernel, guests, out Ff7Progress rejected) && ReferenceEquals(original, rejected), $"Invalid item {item} on {target} must preserve the exact state.");
        }

        Ff7Progress full = Progress(Character(0, 1001, 200), down, reserve);
        Check(!Ff7NativeFieldRecovery.TryUseItem(full, 0, 0, kernel, null, out Ff7Progress unchanged) && ReferenceEquals(full, unchanged), "A full target must cost no stock.");
        Check(!Ff7NativeFieldRecovery.TryUseItem(revived, 7, 1, kernel, null, out unchanged) && ReferenceEquals(revived, unchanged), "Repeating a spent Phoenix Down must preserve the result.");
        Ff7Progress exhausted = original with { Inventory = revived.Inventory };
        Check(!Ff7NativeFieldRecovery.CanUseItem(exhausted, 7, 1, kernel, null), "Preview must reject an exhausted item on an otherwise eligible target.");
    }

    private static void CheckMagic(KernelSection[] kernel)
    {
        Ff7CharacterState caster = Character(0, 40, 30);
        Ff7CharacterState target = Character(1, 10, 30);
        Ff7CharacterState reserve = Character(2, 10, 30);
        Ff7Progress original = Progress(caster, target, reserve);
        caster.NativeRecord[4] = 16;
        caster.NativeRecord[10] = 2;
        caster.NativeRecord[30] = 0;
        caster.NativeRecord[64] = 53;
        caster.NativeRecord[68] = 26;
        caster.NativeRecord[72] = 3;
        short[] modifiers = new short[17 * 8];
        modifiers[11 * 8 + 2] = 1;

        Ff7BattleSpell spell = Ff7NativeFieldRecovery.ReadMagic(caster, kernel).Single();
        Check(spell.AttackId == 0 && spell.Attack.CastingCost == 6, "A linked level-one MP Turbo adds one MP to Cure.");
        Ff7FieldMagicOption originalOption = Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, null, canCast: true).Single();
        Check(originalOption.Spell == spell && originalOption.CanTarget(0) && originalOption.CanTarget(1) && !originalOption.CanTarget(2), "Menu projection must admit the same spell and two resident targets.");
        Check(!originalOption.CanTarget(-1) && !originalOption.CanTarget(255), "Absent party IDs must not alias a target bit.");
        Check(Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, [0], canCast: true).Count == 0, "A guest cannot provide native field menu rows.");
        Check(Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, [1], canCast: true).Single().ValidTargets == 1, "A guest cannot appear in the target mask.");
        Ff7FieldMagicOption disabled = Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, null, canCast: false).Single();
        Check(!disabled.CanSelectTarget && disabled.ValidTargets == 0, "Browsing a disabled menu must preserve the installed spell and reject all targets.");
        Check(Ff7NativeFieldRecovery.CanCastMagic(original, 0, spell.AttackId, 0, kernel, null), "Preview must admit native self-cure.");
        Check(Ff7NativeFieldRecovery.TryCastMagic(original, 0, 0, 1, kernel, modifiers, null, out Ff7Progress cast), "Cure must restore a living target.");
        CheckVitals(cast.Characters[0], 40, 24);
        CheckVitals(cast.Characters[1], 336, 30);
        Check(ReferenceEquals(original.Inventory, cast.Inventory) && ReferenceEquals(reserve, cast.Characters[2]), "Casting must preserve inventory and reserve records.");

        Check(Ff7NativeFieldRecovery.TryCastMagic(original, 0, 0, 0, kernel, modifiers, null, out Ff7Progress self), "Cure must atomically debit and heal its own caster.");
        CheckVitals(self.Characters[0], 366, 24);

        caster.NativeRecord[30] = 25;
        Check(Ff7NativeFieldRecovery.TryCastMagic(original, 0, 0, 0, kernel, modifiers, null, out Ff7Progress withSpecialAccessory), "Field Cure must include the accessory's native extra Magic before the percentage.");
        CheckVitals(withSpecialAccessory.Characters[0], 450, 24);
        caster.NativeRecord[30] = 0;
        CheckVitals(caster, 40, 30);
        CheckVitals(target, 10, 30);

        foreach ((int source, int id, int recipient, int[]? guests) in new (int, int, int, int[]?)[] { (0, 1, 1, null), (0, 27, 1, null), (1, 0, 0, null), (2, 0, 1, null), (0, 0, 2, null), (0, 0, 1, [0]), (0, 0, 1, [1]) })
        {
            Check(!Ff7NativeFieldRecovery.CanCastMagic(original, source, id, recipient, kernel, guests), "Preview must reject an unequipped spell or ineligible party member.");
            Check(!Ff7NativeFieldRecovery.TryCastMagic(original, source, id, recipient, kernel, modifiers, guests, out Ff7Progress rejected) && ReferenceEquals(original, rejected), "An unequipped spell or ineligible party member must cost no MP.");
        }

        Ff7CharacterState depleted = Character(0, 40, 5);
        depleted.NativeRecord[64] = 53;
        Ff7Progress tooLittleMp = Progress(depleted, target, reserve);
        Check(Ff7NativeFieldRecovery.CanCastMagic(tooLittleMp, 0, 0, 1, kernel, null), "Unlinked Cure needs five MP.");
        depleted.NativeRecord[68] = 26;
        Ff7FieldMagicOption repriced = Ff7NativeFieldRecovery.ReadMagicOptions(tooLittleMp, 0, kernel, null, canCast: true).Single();
        Check(repriced.Spell.Attack.CastingCost == 6 && repriced.CanSelectTarget && repriced.ValidTargets == 0, "A fresh projection must apply the new linked MP cost before admitting the same spell ID.");
        Check(!Ff7NativeFieldRecovery.CanCastMagic(tooLittleMp, 0, 0, 1, kernel, null), "Preview must read the new linked MP cost before admitting the same spell ID.");
        Check(!Ff7NativeFieldRecovery.TryCastMagic(tooLittleMp, 0, 0, 1, kernel, modifiers, null, out Ff7Progress unchanged) && ReferenceEquals(tooLittleMp, unchanged), "Cure needs at least its exact MP cost.");
        caster.NativeRecord[64] = byte.MaxValue;
        Check(Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, null, canCast: true).Count == 0 && originalOption.CanTarget(1), "A fresh view must drop unequipped Cure without modifying the earlier view.");
        Check(!Ff7NativeFieldRecovery.CanCastMagic(original, 0, spell.AttackId, 1, kernel, null) &&
            !Ff7NativeFieldRecovery.TryCastMagic(original, 0, spell.AttackId, 1, kernel, modifiers, null, out unchanged) && ReferenceEquals(original, unchanged),
            "A previous Cure preview must not admit or charge an unequipped spell.");
        caster.NativeRecord[64] = 55;
        Ff7FieldMagicOption replacement = Ff7NativeFieldRecovery.ReadMagicOptions(original, 0, kernel, null, canCast: true).Single();
        Check(replacement.Spell.AttackId == 7 && replacement.CanSelectTarget && replacement.ValidTargets == 0, "A replacement Life materia must keep its own current target and MP restrictions.");
        Check(!Ff7NativeFieldRecovery.CanCastMagic(original, 0, spell.AttackId, 1, kernel, null), "A replacement Life materia cannot admit its previously equipped Cure.");

        Ff7CharacterState down = Character(0, 0, 34);
        Ff7CharacterState allyDown = Character(1, 0, 60);
        down.NativeRecord[64] = 55;
        allyDown.NativeRecord[64] = 55;
        Ff7Progress downed = Progress(down, allyDown, reserve);
        Ff7FieldMagicOption life = Ff7NativeFieldRecovery.ReadMagicOptions(downed, 0, kernel, null, canCast: true).Single();
        Check(life.Spell.AttackId == 7 && !life.CanSelectTarget && life.ValidTargets == 0, "A knocked-out caster can browse their equipped Life without a target selection.");
        foreach (int targetId in new[] { 0, 1 })
        {
            Check(!Ff7NativeFieldRecovery.CanCastMagic(downed, 0, 7, targetId, kernel, null), "A knocked-out caster cannot select Life.");
            Check(!Ff7NativeFieldRecovery.TryCastMagic(downed, 0, 7, targetId, kernel, modifiers, null, out unchanged) && ReferenceEquals(downed, unchanged), "A knocked-out caster cannot spend MP or apply a recovery effect.");
        }
        CheckVitals(down, 0, 34);

        Ff7CharacterState living = Character(1, 40, 34);
        living.NativeRecord[64] = 55;
        Ff7Progress withLivingCaster = Progress(down, living, reserve);
        Check(Ff7NativeFieldRecovery.ReadMagicOptions(withLivingCaster, 1, kernel, null, canCast: true).Single().ValidTargets == 1, "A living caster can target the knocked-out ally with Life at exact cost.");
        Check(Ff7NativeFieldRecovery.TryCastMagic(withLivingCaster, 1, 7, 0, kernel, modifiers, null, out Ff7Progress revived), "A living ally can revive the same knocked-out character.");
        CheckVitals(revived.Characters[0], 250, 34);
        CheckVitals(revived.Characters[1], 40, 0);

        Ff7CharacterState sephiroth = Character(7, 40, 34);
        sephiroth.NativeRecord[64] = 55;
        Ff7Progress flashback = Progress(down, sephiroth, reserve) with { Party = [0, 10, 255] };
        Check(Ff7NativeFieldRecovery.TryCastMagic(flashback, 10, 7, 0, kernel, modifiers, null, out revived), "Sephiroth can cast Life at exact cost.");
        CheckVitals(Ff7NativeCharacterIdentity.ActiveRecord(revived, 10)!, 40, 34);
        CheckVitals(revived.Characters[0], 250, 34);
        byte[] lowMpRecord = sephiroth.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(lowMpRecord.AsSpan(48), 33);
        Ff7CharacterState lowMp = sephiroth with { MagicPoints = 33, NativeRecord = lowMpRecord };
        Ff7Progress insufficient = flashback with { Characters = [down, lowMp, reserve] };
        Ff7FieldMagicOption insufficientLife = Ff7NativeFieldRecovery.ReadMagicOptions(insufficient, 10, kernel, null, canCast: true).Single();
        Check(insufficientLife.CanSelectTarget && insufficientLife.ValidTargets == 0, "Entering Life targeting as Sephiroth does not imply the cast can be paid.");
        Check(!Ff7NativeFieldRecovery.CanCastMagic(insufficient, 10, 7, 0, kernel, null), "Sephiroth must still have enough MP to cast.");
        Ff7Progress cid = flashback with { Party = [0, 7, 255] };
        Check(Ff7NativeFieldRecovery.TryCastMagic(cid, 7, 7, 0, kernel, modifiers, null, out revived), "Cid's physical record can also cast Life as Cid.");
        CheckVitals(Ff7NativeCharacterIdentity.ActiveRecord(revived, 7)!, 40, 0);
        Console.WriteLine("PASS FFVII native field recovery preview, admission and spending");
    }

    private static KernelSection[] Kernel()
    {
        byte[] attacks = new byte[128 * Ff7BattleAttack.RecordSize];
        attacks[4] = 5;
        attacks[7 * Ff7BattleAttack.RecordSize + 4] = 34;
        byte[] weapons = new byte[128 * 44];
        weapons[20] = 2;
        weapons[24] = 3;
        weapons[28] = 2;
        weapons[29] = 3;
        byte[] accessories = new byte[32 * 16];
        accessories[0] = 2;
        accessories[2] = 2;
        byte[] materia = new byte[96 * 20];
        materia.AsSpan().Fill(byte.MaxValue);
        materia[53 * 20 + 8] = 11;
        materia[53 * 20 + 13] = 0x19;
        materia[53 * 20 + 14] = 0;
        materia[55 * 20 + 13] = 0x19;
        materia[55 * 20 + 14] = 7;
        materia[26 * 20 + 13] = 0x25;
        materia[26 * 20 + 14] = 0x58;
        materia[3 * 20 + 13] = 0x20;
        materia[3 * 20 + 14] = 2;
        materia[3 * 20 + 15] = 10;
        return [new(1, attacks), new(4, new byte[128 * Ff7BattleAttack.RecordSize]), new(5, weapons), new(6, new byte[32 * 36]), new(7, accessories), new(8, materia)];
    }

    private static Ff7Progress Progress(params Ff7CharacterState[] characters)
    {
        return new()
        {
            InitialKernelData = [1],
            Characters = characters,
            Party = [0, 1, 255],
            Inventory = Enumerable.Range(0, 9).Select(id => new Ff7InventorySlot(id, id == 7 ? 1 : 2)).ToArray(),
            Materia = [],
            Gil = 97,
            FieldRandomIndex = 8
        };
    }

    private static Ff7CharacterState Character(int id, ushort hp, ushort mp)
    {
        byte[] native = new byte[132];
        native[1] = 10;
        native[30] = byte.MaxValue;
        native[31] = 0x30;
        native.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(44), hp);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(48), mp);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(56), 1001);
        BinaryPrimitives.WriteUInt16LittleEndian(native.AsSpan(58), 200);
        return new(id, $"Member {id}", 10, 0, hp, mp, native);
    }

    private static void CheckVitals(Ff7CharacterState character, int hp, int mp)
    {
        Check(character.HitPoints == hp && BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(44)) == hp, "Saved HP and native HP must agree.");
        Check(character.MagicPoints == mp && BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(48)) == mp, "Saved MP and native MP must agree.");
        Check(character.NativeRecord[31] == 0x30, "Field recovery must preserve saved status flags.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
