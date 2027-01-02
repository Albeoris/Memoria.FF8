using System.Buffers.Binary;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeMateriaCatalogTests
{
    public static void Run(Ff7Installation installation, IReadOnlyList<KernelSection> kernel)
    {
        using Ff7Session basis = Ff7Session.NewGame(installation);
        Ff7CharacterState[] members = basis.Progress.Characters.ToArray();
        byte[] record = members[0].NativeRecord.ToArray();
        record[28] = 3;
        record[29] = 3;
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        members[0] = members[0] with { NativeRecord = record };
        Ff7Progress progress = basis.Progress with { Party = [0, 255, 255], Characters = members, Materia = [] };
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 33);
        IReadOnlyList<short> modifiers = Ff7PcExecutableData.Load(installation).NativeMateriaStatModifiers;
        IReadOnlyList<string> names = installation.KernelText.MateriaNames;
        int named = 0;
        int levels = 0;
        long allocated = 0;
        long peak = 0;
        (byte Materia, int Rank) largest = default;
        for (byte id = 0; id < 96; id++)
        {
            if (string.IsNullOrWhiteSpace(names[id]))
            {
                continue;
            }
            named++;
            ReadOnlySpan<byte> materia = kernel[8].Data.Span.Slice(id * 20, 20);
            int rank = 1;
            uint threshold = 0;
            VerifyRank(id, threshold, rank);
            for (int index = 0; index < 4; index++)
            {
                ushort units = BinaryPrimitives.ReadUInt16LittleEndian(materia[(index * 2)..]);
                if (units == ushort.MaxValue)
                {
                    break;
                }
                threshold = 100u * units;
                Check(Ff7NativeMateriaInventory.ReadLevel(materia, threshold - 1) == rank, $"Materia {id} unlocked rank {rank + 1} too early.");
                VerifyRank(id, threshold, ++rank);
            }
            Check(Ff7NativeMateriaInventory.ReadLevel(materia, 0xFFFFFF) == rank, $"Materia {id} lost its last rank at mastery.");
            if (threshold == 0)
            {
                continue;
            }
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), ((threshold - 1) << 8) | id);
            Ff7Progress won = Ff7DebugVictory.Apply(progress, formation, kernel, 1, 1);
            uint mastered = BinaryPrimitives.ReadUInt32LittleEndian(won.Characters[0].NativeRecord.AsSpan(64));
            Check(mastered == (0xFFFFFF00u | id) && won.Materia is [{ AbilityPoints: 0 } offspring] && offspring.MateriaId == id, $"Mastering materia {id} must retain the original socket and produce one fresh copy.");
        }
        Check(named == 83 && levels == 305, $"The selected original directory has {named} named materia and {levels} ranks.");
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 48);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 28);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(72), 15);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(76), 44 | 1 << 8);
        var effects = Ff7NativeBattlePlayerStats.Create(members[0], kernel, modifiers).LinkedCommandEffects;
        Check(effects.Any(link => link is { Command: (byte)Ff7BattleCommand.DoubleCut, Effects: Ff7MateriaCommandEffect.AbsorbHp }) && !effects.Any(link => link.Command is (byte)Ff7BattleCommand.Attack or (byte)Ff7BattleCommand.EnemySkill), "Master Command support must follow the actual weapon command and leave learned Enemy Skills independent.");
        Console.WriteLine($"PASS FFVII materia catalogue, {named} named records and {levels} ranks");
        Console.WriteLine($"Materia equipment and command projection averaged {allocated / levels} B per rank. Peak {peak} B for materia {largest.Materia:X2} rank {largest.Rank}.");

        void VerifyRank(byte id, uint ap, int rank)
        {
            levels++;
            ReadOnlySpan<byte> materia = kernel[8].Data.Span.Slice(id * 20, 20);
            BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (ap << 8) | id);
            Ff7CharacterState owner = members[0];
            long before = GC.GetAllocatedBytesForCurrentThread();
            Ff7BattlePlayerStats stats = Ff7NativeBattlePlayerStats.Create(owner, kernel, modifiers);
            var grantedSpells = Ff7NativeBattleSpells.Read(owner, kernel);
            IReadOnlyList<Ff7BattleSummon> summons = Ff7NativeBattleSummons.Read(owner, kernel);
            var grants = Ff7NativeBattleCommandGrants.Read(owner, kernel);
            Ff7BattleCommand? weaponCommand = Ff7NativeBattleCommandGrants.ReadAttackReplacement(owner, kernel);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            allocated += bytes;
            if (bytes > peak)
            {
                peak = bytes;
                largest = (id, rank);
            }
            Check(Ff7NativeMateriaInventory.ReadLevel(materia, ap) == rank && stats.Actor.EquippedMateriaCount == 1, $"Materia {id} failed battle equipment admission at rank {rank}.");
            int kind = materia[13] & 15;
            byte[] entries = materia.Slice(14, rank).ToArray().Where(value => value != byte.MaxValue).ToArray();
            byte[] spells = kind switch
            {
                9 => entries.Distinct().Order().ToArray(),
                10 => Enumerable.Range(0, 54).Select(value => (byte)value).ToArray(),
                _ => []
            };
            Check(grantedSpells.Select(spell => spell.AttackId).SequenceEqual(spells), $"Materia {id} published the wrong spells at rank {rank}.");
            bool validSummons = kind switch
            {
                11 => summons.Count == 1 && summons[0].AttackId == materia[14] && summons[0].InitialUses == rank,
                12 => summons.Count == 16 && summons.All(summon => summon.InitialUses == byte.MaxValue),
                _ => summons.Count == 0
            };
            Check(validSummons, $"Materia {id} published the wrong summon stock at rank {rank}.");
            byte[] expected = kind switch
            {
                6 => [entries[^1]],
                7 => [13],
                8 => [5, 6, 7, 9, 10, 11, 12],
                _ => []
            };
            Check(grants.Select(grant => grant.Command).SequenceEqual(expected), $"Materia {id} published the wrong commands at rank {rank}.");
            Ff7BattleCommand? replacement = kind switch
            {
                2 => (Ff7BattleCommand)entries[^1],
                4 => Ff7BattleCommand.SlashAll,
                _ => null
            };
            Check(weaponCommand == replacement, $"Materia {id} published the wrong weapon command at rank {rank}.");
            Check(kind == 3 ? stats.DoubleCommands.Single() == materia[14] : stats.DoubleCommands.Count == 0, $"Materia {id} published the wrong double command at rank {rank}.");
        }
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
