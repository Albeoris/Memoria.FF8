using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativePartyRecoveryTests
{
    public static void RunMenuParty()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP FFVII Order and PHS: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session initial = Ff7Session.NewGame(installation);
        Ff7SessionSave source = initial.Capture();
        using Ff7Session session = Ff7Session.Restore(installation, source with
        {
            Progress = source.Progress with { Party = [0, 1, 255], AvailableCharacters = 7, LockedCharacters = 1 }
        });
        byte front = session.Progress.Characters.Single(character => character.Id == 1).NativeRecord[32];
        Equal(true, session.TryChangeMenuOrder(1, 1));
        Equal((byte)(front ^ 1), session.Progress.Characters.Single(character => character.Id == 1).NativeRecord[32]);
        Equal(true, session.TryChangeMenuOrder(0, 1));
        Equal(true, session.Progress.Party.SequenceEqual(new[] { 1, 0, 255 }));

        session.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 29, 1);
        session.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 31, 1);
        Equal(false, session.TryReplaceMenuPartyMember(1, 2));
        session.Machine.Variables.WriteByte(FieldBank.Persistent0Byte, 31, 0);
        Equal(false, session.TryReplaceMenuPartyMember(0, 2));
        Equal(false, session.TryReplaceMenuPartyMember(1, 4));
        Equal(true, session.TryReplaceMenuPartyMember(1, 2));
        Equal(true, session.Progress.Party.SequenceEqual(new[] { 2, 0, 255 }));

        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture(), TurnBasedBattle = false });
        stream.Position = 0;
        CombinedSessionSave restored = CombinedSessionCodec.Read(stream);
        Equal((bool?)false, restored.TurnBasedBattle);
        using Ff7Session resumed = Ff7Session.Restore(installation, restored.Ff7!);
        Equal(true, resumed.Progress.Party.SequenceEqual(session.Progress.Party));
        Equal((byte)(front ^ 1), resumed.Progress.Characters.Single(character => character.Id == 1).NativeRecord[32]);
        RunFlashbackMenu(installation, source);
    }

    private static void RunFlashbackMenu(Ff7Installation installation, Ff7SessionSave source)
    {
        Ff7CharacterState young = source.Progress.Characters.Single(character => character.Id == 6);
        byte[] record = young.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), 100);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(46), 5000);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(56), 5000);
        byte[] variables = source.Vm.PersistentVariables.ToArray();
        variables[512 + 0x6F] &= 0xFE;
        using Ff7Session session = Ff7Session.Restore(installation, source with
        {
            Process = source.Process with { PlayerLocked = false, MenuDisabled = false, Movie = null },
            Vm = source.Vm with { PersistentVariables = variables },
            Progress = source.Progress with
            {
                Party = [9, 10, 255],
                AvailableCharacters = 0x1FF,
                Inventory = [new(0, 2)],
                Materia = [],
                Characters = source.Progress.Characters.Select(character => character.Id == 6 ? young with { HitPoints = 100, NativeRecord = record } : character).ToArray()
            }
        });
        Equal(true, session.CanUsePlayerMenu);
        Ff7CharacterState adult = session.Progress.Characters.Single(character => character.Id == 0);
        Ff7CharacterState sephiroth = Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 10)!;
        Equal(7, sephiroth.Id);
        Equal<Ff7CharacterState?>(null, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 6));
        Equal("Sephiroth", Ff7CharacterDisplayName.Resolve(session.Progress.Characters, 10));

        Equal(true, session.TryChangeMenuOrder(9, 9));
        Equal((byte)(record[32] ^ 1), Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 9)!.NativeRecord[32]);
        Equal(true, session.TryChangeMenuOrder(9, 10));
        Equal(true, session.Progress.Party.SequenceEqual(new[] { 10, 9, 255 }));
        Equal(false, session.TryReplaceMenuPartyMember(9, 1));
        Equal(false, session.TrySetMenuLimitLevel(9, 1));

        Equal(true, session.TryUseFieldItem(0, 9));
        Equal(false, session.TryUseFieldItem(0, 6));
        Equal(200, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 9)!.HitPoints);
        Ff7FieldMagicOption cure = session.ReadFieldMagicOptions(10).Single(spell => spell.Spell.AttackId == 0);
        Equal(true, cure.CanTarget(9));
        Equal(false, cure.CanTarget(6));
        Equal(true, session.TryCastFieldMagic(10, cure.Spell.AttackId, 9));
        Equal(true, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 9)!.HitPoints > 200);
        Equal(sephiroth.MagicPoints - cure.Spell.Attack.CastingCost, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 10)!.MagicPoints);

        Ff7EquippedMateriaSlot equipped = session.EquippedMateria(9).First(slot => slot.MateriaId != 255);
        Equal(true, session.EquipMateria(9, equipped.Slot, null));
        Equal(false, session.EquipMateria(6, equipped.Slot, null));
        Equal(255, session.EquippedMateria(9).Single(slot => slot.Slot == equipped.Slot).MateriaId);
        Equal(equipped.AbilityPoints, session.Progress.Materia.Single(materia => materia.MateriaId == equipped.MateriaId).AbilityPoints);
        Equal(true, session.TryEquipMenuItem(9, Ff7EquipmentSlot.Accessory, null));
        Equal((byte)255, Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 9)!.NativeRecord[30]);
        Equal(true, ReferenceEquals(adult, session.Progress.Characters.Single(character => character.Id == 0)));
        Equal(sephiroth.NativeRecord[30], Ff7NativeCharacterIdentity.ActiveRecord(session.Progress, 10)!.NativeRecord[30]);

        using MemoryStream stream = new();
        CombinedSessionCodec.Write(stream, new() { ActiveGame = SessionGame.Ff7, Ff7 = session.Capture() });
        stream.Position = 0;
        Ff7SessionSave restored = CombinedSessionCodec.Read(stream).Ff7!;
        Equal(true, restored.Progress.Party.SequenceEqual([10, 9, 255]));
        Equal(JsonSerializer.Serialize(session.Progress.Characters), JsonSerializer.Serialize(restored.Progress.Characters));
    }

    public static void RunAll()
    {
        byte[] underwater = new byte[20];
        underwater[14] = 12;
        ReadOnlyMemory<byte>[] materia = [underwater];
        short[] modifiers = new short[17 * 8];
        Ff7CharacterState[] characters = Enumerable.Range(0, 9).Select(id => Character(id, (ushort)(200 + id), (ushort)(50 + id))).ToArray();
        foreach (Ff7CharacterState character in characters)
        {
            character.NativeRecord[31] = 0x30;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(characters[8].NativeRecord.AsSpan(64), 0);
        Ff7Progress progress = new() { InitialKernelData = [1], Characters = characters, Party = [0, 2, 255], Inventory = [], Materia = [], Gil = 678 };
        Ff7PartyRecoveryResult result = Ff7NativePartyRecovery.ApplyAll(progress, materia, modifiers);
        Equal(true, result.Progress.Party.SequenceEqual(progress.Party));
        Equal(false, result.Underwater);
        Equal(678u, result.Progress.Gil);
        for (int id = 0; id < 9; id++)
        {
            Equal(200 + id, result.Progress.Characters[id].HitPoints);
            Equal(50 + id, result.Progress.Characters[id].MagicPoints);
            Equal((byte)0, result.Progress.Characters[id].NativeRecord[31]);
            Equal((byte)0x30, characters[id].NativeRecord[31]);
            Equal(1, characters[id].HitPoints);
            foreach (int index in Enumerable.Range(0, 132).Except(new[] { 31, 44, 45, 48, 49, 56, 57, 58, 59 }))
            {
                Equal(characters[id].NativeRecord[index], result.Progress.Characters[id].NativeRecord[index]);
            }
        }
        Equal(true, Ff7NativePartyRecovery.ApplyAll(progress with { Party = [8, 255, 255] }, materia, modifiers).Underwater);
        Ff7CharacterState active = Character(0, 340, 62);
        Ff7CharacterState reserve = Character(1, 340, 62);
        BinaryPrimitives.WriteUInt16LittleEndian(active.NativeRecord.AsSpan(44), 40000);
        BinaryPrimitives.WriteUInt16LittleEndian(reserve.NativeRecord.AsSpan(44), 40000);
        result = Ff7NativePartyRecovery.ApplyAll(progress with { Characters = [active, reserve], Party = [0, 255, 255] }, materia, modifiers);
        Equal(60000, result.Progress.Characters[0].HitPoints);
        Equal(50000, result.Progress.Characters[1].HitPoints);
        Ff7Progress owner = progress with { Characters = [active, reserve], Party = [0, 255, 255] };
        int applications = 0;
        var field = new Ff7FieldResources("recovery-fixture", null!, null!, null!, [], [], null!, null!, null!);
        var host = new Ff7FieldHost(field, (_, _) => 1, new() { BlinkStateInitialized = true });
        host.ExternalCommand = command =>
        {
            Equal(new FieldPartyRecovery(true), command);
            applications++;
            owner = Ff7NativePartyRecovery.ApplyAll(owner, materia, modifiers).Progress;
            return new(true);
        };
        var request = new FieldHostRequest(1, 0, 6, 16, new FieldPartyRecovery(true));
        host.Execute(request);
        host.Execute(request);
        Equal(1, applications);
        Equal(60000, owner.Characters[0].HitPoints);
        var cold = new Ff7FieldHost(field, (_, _) => 1, JsonSerializer.Deserialize<Ff7FieldProcess>(JsonSerializer.Serialize(host.Capture()))!);
        cold.ExternalCommand = _ => throw new Exception("A saved all-character recovery must not reapply the signed-word additions.");
        cold.Execute(request);
        Equal(60000, owner.Characters[0].HitPoints);
        InstalledContinuation(allCharacters: true);
    }

    public static void Run()
    {
        short[] modifiers = new short[17 * 8];
        modifiers[14] = -2;
        modifiers[15] = 2;
        byte[] magic = new byte[20];
        magic[8] = 1;
        magic[13] = 0xB;
        byte[] plus = Enumerable.Repeat((byte)255, 20).ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(plus, 1);
        plus[8] = 0;
        plus[13] = 0x20;
        plus[14] = 8;
        plus[15] = 10;
        plus[16] = 20;
        byte[] swap = new byte[20];
        swap[14] = 98;
        byte[] underwater = new byte[20];
        underwater[14] = 12;
        ReadOnlyMemory<byte>[] materia = [magic, plus, swap, underwater];
        Ff7CharacterState active = Character(0, 340, 62);
        BinaryPrimitives.WriteUInt32LittleEndian(active.NativeRecord.AsSpan(64), 70u << 8);
        BinaryPrimitives.WriteUInt32LittleEndian(active.NativeRecord.AsSpan(68), 70u << 8);
        Ff7CharacterState reserve = Character(1, 500, 80);
        Ff7Progress progress = new() { InitialKernelData = [], Characters = [active, reserve], Party = [0, 255, 255], Inventory = [], Materia = [] };
        Ff7PartyRecoveryResult result = Ff7NativePartyRecovery.Apply(progress, materia, modifiers);
        Equal(327, result.Progress.Characters[0].HitPoints);
        Equal(64, result.Progress.Characters[0].MagicPoints);
        Equal((ushort)327, BinaryPrimitives.ReadUInt16LittleEndian(result.Progress.Characters[0].NativeRecord.AsSpan(56)));
        Equal(true, ReferenceEquals(reserve, result.Progress.Characters[1]));
        Equal(1, active.HitPoints);
        Equal((byte)255, active.NativeRecord[56]);
        foreach (int index in Enumerable.Range(0, active.NativeRecord.Length).Except(new[] { 44, 45, 48, 49, 56, 57, 58, 59 }))
        {
            Equal(active.NativeRecord[index], result.Progress.Characters[0].NativeRecord[index]);
        }
        byte[] record = active.NativeRecord.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (100u << 8) | 1);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), uint.MaxValue);
        progress = progress with { Characters = [active with { NativeRecord = record }, reserve] };
        Equal(408, Ff7NativePartyRecovery.Apply(progress, materia, modifiers).Progress.Characters[0].HitPoints);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(76), 3);
        result = Ff7NativePartyRecovery.Apply(progress, materia, modifiers);
        Equal(62, result.Progress.Characters[0].HitPoints);
        Equal(408, result.Progress.Characters[0].MagicPoints);
        Equal(true, result.Underwater);
        plus[13] = 0x40;
        plus[16] = 255;
        result = Ff7NativePartyRecovery.Apply(progress, materia, modifiers);
        Equal(374, result.Progress.Characters[0].MagicPoints);
        modifiers[14] = 200;
        modifiers[15] = -200;
        progress = progress with { Characters = [active, reserve] };
        result = Ff7NativePartyRecovery.Apply(progress, materia, modifiers);
        Equal(680, result.Progress.Characters[0].HitPoints);
        Equal(10, result.Progress.Characters[0].MagicPoints);
        Ff7CharacterState signed = Character(0, 340, 62);
        BinaryPrimitives.WriteUInt16LittleEndian(signed.NativeRecord.AsSpan(44), 40000);
        progress = progress with { Characters = [signed], Party = [0, 255, 255] };
        Equal(50000, Ff7NativePartyRecovery.Apply(progress, materia, modifiers).Progress.Characters[0].HitPoints);
        InstalledContinuation();
    }

    private static Ff7CharacterState Character(int id, ushort hp, ushort mp)
    {
        byte[] record = Enumerable.Repeat((byte)255, 132).ToArray();
        record[0] = (byte)id;
        record[1] = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(44), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(46), hp);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(48), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(50), mp);
        return new(id, "Fixture", 8, 0, 1, 1, record);
    }

    private static void InstalledContinuation(bool allCharacters = false)
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF7_AUTOPLAY_CHECKPOINT");
        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("SKIP original-resource party recovery: optional fixture inputs are unset.");
            return;
        }
        CombinedSessionSave envelope;
        using (FileStream input = File.OpenRead(path))
        {
            envelope = CombinedSessionCodec.Read(input);
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7PcExecutableData native = Ff7PcExecutableData.Load(installation);
        Equal(17 * 8, native.NativeMateriaStatModifiers.Count);
        Equal((short)-2, native.NativeMateriaStatModifiers[11 * 8 + 6]);
        Equal((short)2, native.NativeMateriaStatModifiers[11 * 8 + 7]);
        using Ff7Session session = Ff7Session.Restore(installation, envelope.Ff7!);
        string vm = JsonSerializer.Serialize(session.Capture().Vm);
        Ff7Progress before = session.Progress;
        IReadOnlyList<ReadOnlyMemory<byte>> materiaRecords = Ff7MateriaResources.LoadRecords(installation);
        var expected = allCharacters ? Ff7NativePartyRecovery.ApplyAll(before, materiaRecords, native.NativeMateriaStatModifiers) : Ff7NativePartyRecovery.Apply(before, materiaRecords, native.NativeMateriaStatModifiers);
        FieldHostRequest request = new(long.MaxValue - 300, 0, 7, 0, new FieldPartyRecovery(allCharacters));
        Equal(new FieldHostReply(true), session.Host.Execute(request));
        Equal(JsonSerializer.Serialize(expected.Progress.Characters), JsonSerializer.Serialize(session.Progress.Characters));
        Equal(vm, JsonSerializer.Serialize(session.Capture().Vm));
        Ff7SessionSave saved = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(session.Capture()))!;
        using Ff7Session cold = Ff7Session.Restore(installation, saved);
        Equal(new FieldHostReply(true), cold.Host.Execute(request));
        Equal(JsonSerializer.Serialize(session.Progress), JsonSerializer.Serialize(cold.Progress));
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"Expected {expected}, got {actual}.");
        }
    }
}
