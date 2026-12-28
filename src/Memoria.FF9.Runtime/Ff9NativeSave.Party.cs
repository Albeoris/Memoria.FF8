using Memoria.FF9.Resources;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Memoria.FF9.Runtime;

internal static partial class Ff9NativeSave
{
    private static void ReadParty(ReadOnlySpan<byte> data, GameProgress progress, PartyCatalog catalog, int scenario)
    {
        PartyState party = progress.Party;
        party.Members = new PartyMember[9];
        for (int i = 0; i < party.Slots.Length; i++)
        {
            party.Slots[i] = data[Party + i] == 255 ? -1 : data[Party + i];
        }
        for (int i = 0; i < party.Members.Length; i++)
        {
            ReadOnlySpan<byte> record = data.Slice(Players + i * PlayerSize, PlayerSize);
            int menu = record[42];
            uint capacityGrowth = ReadUInt32LittleEndian(data[(CapacityBonuses + 4 * i)..]);
            if (record[46] != i || record[43] > 1 || menu >= catalog.CharacterIds.Length || capacityGrowth > ushort.MaxValue)
            {
                throw new InvalidDataException($"Invalid FFIX character profile in roster slot {i}.");
            }
            int apCount = catalog.Learnable[catalog.Profiles[i].MenuType].Length;
            if (apCount > 48)
            {
                throw new NotSupportedException("The selected ability table does not fit the Steam FFIX save format.");
            }
            PartyMember member = new()
            {
                Slot = i,
                DexterityGrowth = ReadUInt16LittleEndian(record[8..]),
                MagicGrowth = ReadUInt16LittleEndian(record[10..]),
                StrengthGrowth = ReadUInt16LittleEndian(record[12..]),
                SpiritGrowth = ReadUInt16LittleEndian(record[14..]),
                CapacityGrowth = (ushort)capacityGrowth,
                Category = record[16],
                Equipment = Array.ConvertAll(record.Slice(33, 5).ToArray(), value => (int)value),
                Experience = ReadInt32LittleEndian(record[38..]),
                CharacterId = catalog.CharacterIds[menu],
                BaseCharacterId = catalog.CharacterIds[menu],
                MenuType = menu,
                Available = record[43] == 1,
                Row = record[44],
                VictoryPose = record[47],
                Level = record[48],
                AbilityPoints = Array.ConvertAll(record.Slice(185, apCount).ToArray(), value => (int)value),
                Status = record[241],
                Trance = record[242],
                Commands = new int[4]
            };
            ReadStats(member, record);
            member.Validate(catalog);
            if (member.CapacityGrowth == 0)
            {
                // Older PC saves predate capacity growth. The original loader grants five units per level
                // and an additional rounded-up decade for either of Eiko's two weapon appearances.
                int bonus = member.SerialId is 10 or 11 ? Math.Min(99, (member.Level + 9) / 10 * 10) : 0;
                member.CapacityGrowth = (ushort)((member.Level - 1) * 5 + bonus);
            }
            // Equipment and the selected command preset supply attacks and learnable abilities.
            // Keep the saved effective stats, support bits and remaining stones for validation.
            member.Update(catalog, initialize: false, rebuild: false, scenario);
            ReadStats(member, record);
            member.EquippedSupport = ReadUInt64LittleEndian(record[233..]);
            party.Members[i] = member;
            string name = Ff9NativeSaveBank.ReadText(record[57..]);
            if (!string.IsNullOrEmpty(name))
            {
                progress.Names.Add(i, name);
            }
        }
    }

    private static void ReadStats(PartyMember member, ReadOnlySpan<byte> record)
    {
        member.Capacity = record[20];
        member.Hp = ReadUInt16LittleEndian(record[21..]);
        member.Mp = ReadInt16LittleEndian(record[23..]);
        member.MagicDefense = record[25];
        member.MagicEvasion = record[26];
        member.Defense = record[27];
        member.Evasion = record[28];
        member.Dexterity = record[29];
        member.Magic = record[30];
        member.Strength = record[31];
        member.Spirit = record[32];
        member.SerialId = record[45];
        member.MaxCapacity = record[52];
        member.MaxHp = ReadUInt16LittleEndian(record[53..]);
        member.MaxMp = ReadInt16LittleEndian(record[55..]);
    }

    private static void WriteParty(Span<byte> data, Ff9Session session)
    {
        PartyState party = session.Progress.Party;
        if (party.Members.Length != 9 || party.Slots.Length != 4)
        {
            throw new NotSupportedException("The Steam FFIX save format requires nine roster slots and four party positions.");
        }
        for (int i = 0; i < party.Slots.Length; i++)
        {
            int slot = party.Slots[i];
            if (slot != -1 && ((uint)slot >= party.Members.Length || Array.IndexOf(party.Slots, slot) != i))
            {
                throw new InvalidDataException($"Invalid FFIX party position {i}.");
            }
            data[Party + i] = slot == -1 ? (byte)255 : (byte)slot;
        }
        for (int i = 0; i < party.Members.Length; i++)
        {
            PartyMember member = party.Members[i];
            member.Validate(session.Catalog);
            if (member.Slot != i || member.AbilityPoints.Length > 48)
            {
                throw new NotSupportedException($"Roster slot {i} does not fit the Steam FFIX save format.");
            }
            Span<byte> record = data.Slice(Players + i * PlayerSize, PlayerSize);
            WriteBasis(member, session.Catalog, record);
            WriteUInt16LittleEndian(record[8..], member.DexterityGrowth);
            WriteUInt16LittleEndian(record[10..], member.MagicGrowth);
            WriteUInt16LittleEndian(record[12..], member.StrengthGrowth);
            WriteUInt16LittleEndian(record[14..], member.SpiritGrowth);
            record[16] = (byte)member.Category;
            if (session.Progress.NativeSaveData == null)
            {
                record[19] = 10;
            }
            record[20] = (byte)member.Capacity;
            WriteUInt16LittleEndian(record[21..], (ushort)member.Hp);
            WriteInt16LittleEndian(record[23..], (short)member.Mp);
            record[25] = checked((byte)member.MagicDefense);
            record[26] = checked((byte)member.MagicEvasion);
            record[27] = checked((byte)member.Defense);
            record[28] = checked((byte)member.Evasion);
            record[29] = checked((byte)member.Dexterity);
            record[30] = checked((byte)member.Magic);
            record[31] = checked((byte)member.Strength);
            record[32] = checked((byte)member.Spirit);
            for (int j = 0; j < member.Equipment.Length; j++)
            {
                record[33 + j] = checked((byte)member.Equipment[j]);
            }
            WriteInt32LittleEndian(record[38..], member.Experience);
            record[42] = checked((byte)member.MenuType);
            record[43] = (byte)(member.Available ? 1 : 0);
            record[44] = (byte)member.Row;
            record[45] = (byte)member.SerialId;
            record[46] = (byte)i;
            record[47] = member.VictoryPose;
            record[48] = (byte)member.Level;
            record[52] = (byte)member.MaxCapacity;
            WriteUInt16LittleEndian(record[53..], (ushort)member.MaxHp);
            WriteInt16LittleEndian(record[55..], (short)member.MaxMp);
            Ff9NativeSaveBank.WriteText(record[57..], session.CharacterName(member));
            for (int j = 0; j < member.AbilityPoints.Length; j++)
            {
                record[185 + j] = checked((byte)member.AbilityPoints[j]);
            }
            WriteUInt64LittleEndian(record[233..], member.EquippedSupport);
            record[241] = (byte)member.Status;
            record[242] = (byte)member.Trance;
            WriteUInt32LittleEndian(data[(CapacityBonuses + 4 * i)..], member.CapacityGrowth);
        }
    }

    private static void WriteBasis(PartyMember member, PartyCatalog catalog, Span<byte> record)
    {
        // The PC player stores both equipment-free and effective attributes.
        PartyMember basis = new()
        {
            Slot = member.Slot,
            MenuType = member.MenuType,
            Category = member.Category,
            Level = member.Level,
            BaseCharacterId = member.BaseCharacterId,
            DexterityGrowth = member.DexterityGrowth,
            MagicGrowth = member.MagicGrowth,
            StrengthGrowth = member.StrengthGrowth,
            SpiritGrowth = member.SpiritGrowth,
            AbilityPoints = member.AbilityPoints,
            Equipment = [255, 255, 255, 255, 255]
        };
        basis.Update(catalog, initialize: true, rebuild: false, scenario: 0);
        record[0] = (byte)basis.Dexterity;
        WriteInt16LittleEndian(record[1..], (short)basis.MaxHp);
        WriteInt16LittleEndian(record[3..], (short)basis.MaxMp);
        record[5] = (byte)basis.Magic;
        record[6] = (byte)basis.Strength;
        record[7] = (byte)basis.Spirit;
    }
}
