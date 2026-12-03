using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeEquipmentReactionLoadoutTests
{
    internal static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII reaction loadout and passive statistics: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(directory);
        var kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        var modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        var cloud = KernelInitialData.Read(kernel[3].Data.Span).Characters[0];
        byte[] record = cloud.Raw.ToArray();
        record[28] = GearWithTwoPairs(kernel[5].Data.Span, 44, 28);
        record[29] = GearWithTwoPairs(kernel[6].Data.Span, 36, 9);
        record[30] = byte.MaxValue;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        Ff7CharacterState actor = new(cloud.Id, "", cloud.Level, cloud.Experience, cloud.CurrentHp, cloud.CurrentMp, record);
        Put(0, 0x31, 0xFFFFFF);
        Put(1, 0x19);
        Put(2, 0x1F);
        Put(3, 0x25);
        Put(8, 0x20, 0xFFFFFF);
        Put(9, 0x35);
        Put(10, 0x0D, 0xFFFFFF);
        Put(11, 0x0D);
        var before = record.ToArray();
        var stats = Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers);
        Ff7EquipmentReaction[] expected =
        [
            new(10, 0x0D, Ff7EquipmentReactionTrigger.OnHit, 1, 0, 100),
            new(11, 0x0D, Ff7EquipmentReactionTrigger.OnHit, 1, 0, 30),
            new(1, 0x19, Ff7EquipmentReactionTrigger.OnHit, 2, 0x1D, 30),
            new(2, 0x1F, Ff7EquipmentReactionTrigger.BattleStart, 6, 0, 20),
            new(8, 0x20, Ff7EquipmentReactionTrigger.OnDeath, 2, 0, 5)
        ];
        Check(stats.Reactions.SequenceEqual(expected), "Native reaction order, linked spell/command, AP chance or Final Attack budget changed.");
        foreach (Ff7EquipmentReactionPool pool in new[] { Ff7EquipmentReactionPool.Command, Ff7EquipmentReactionPool.Magic, Ff7EquipmentReactionPool.Summon })
        {
            Ff7EquipmentReaction master = new() { RandomPool = pool };
            for (int choice = 0; choice < Ff7NativeEquipmentReactions.PoolSize(pool); choice++)
            {
                var (command, argument) = Ff7NativeEquipmentReactions.Pick(master, choice);
                Check(Ff7NativeEquipmentReactions.SupportsAction(command, argument, kernel), $"Master {pool} reaction selected unsupported command {command:X2}/{argument:X2}.");
            }
        }
        Check(record.AsSpan().SequenceEqual(before), "Projecting reactions changed the native character.");

        Put(0, 0x25);
        Put(3, 0x19);
        Put(9, 0x30);
        var masters = Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Reactions;
        Check(masters.Count == 3 && masters[^1].RandomPool == Ff7EquipmentReactionPool.Command, "Ineligible links must be ignored and a Master Command roll deferred until battle.");
        Put(9, 0x49);
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Reactions[^1].RandomPool == Ff7EquipmentReactionPool.Magic, "Master Magic must defer its random spell until battle.");
        Put(9, 0x5A);
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Reactions[^1].RandomPool == Ff7EquipmentReactionPool.Summon, "Master Summon must defer its random summon until battle.");

        record.AsSpan(64, 64).Fill(byte.MaxValue);
        for (int slot = 0; slot < 10; slot++)
        {
            Put(slot, 0x0D);
        }
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Reactions.Select(entry => entry.Slot).SequenceEqual(Enumerable.Range(0, 8)), "A resident has eight reaction entries ordered by physical slot.");

        record.AsSpan(64, 64).Fill(byte.MaxValue);
        record[6] = 38;
        record[12] = 2;
        byte baseSpeed = Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Actor.Dexterity;
        Put(0, 2);
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Actor.Dexterity == baseSpeed + baseSpeed / 10, "Speed Plus rank one must add ten percent of the equipment-adjusted stat.");
        Put(0, 2, 0xFFFFFF);
        Put(1, 2, 0xFFFFFF);
        Put(2, 2, 0xFFFFFF);
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Actor.Dexterity == Math.Min(255, baseSpeed * 2), "Stacked Speed Plus must cap at a one-hundred-percent bonus.");
        Put(3, 0x0B);
        Check(Ff7NativeBattlePlayerStats.Create(actor, kernel, modifiers).Attack.LongRange, "Long Range must reach the weapon damage action.");

        void Put(int slot, byte id, uint abilityPoints = 0)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64 + slot * 4), id | (abilityPoints << 8));
        }
    }

    private static byte GearWithTwoPairs(ReadOnlySpan<byte> directory, int stride, int offset)
    {
        for (int id = 0; id < directory.Length / stride; id++)
        {
            ReadOnlySpan<byte> slots = directory.Slice(id * stride + offset, 4);
            if ((slots[0], slots[1]) is (6, 7) or (2, 3) && (slots[2], slots[3]) is (6, 7) or (2, 3))
            {
                return checked((byte)id);
            }
        }
        throw new InvalidDataException("Installed FFVII equipment directory has no gear with two linked pairs.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
