using System.Buffers.Binary;
using System.Text;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed partial class Ff7PcExecutableData
{
    public static IReadOnlyList<byte> LoadBeatRushReel(Ff7Installation installation)
    {
        return LoadTifaReelRows(installation, 1);
    }

    public static IReadOnlyList<byte> LoadTifaReels(Ff7Installation installation)
    {
        // The native rows use the learned-limit bit index, including the empty third slot of each level.
        return LoadTifaReelRows(installation, 10);
    }

    private static IReadOnlyList<byte> LoadTifaReelRows(Ff7Installation installation, int count)
    {
        byte[] symbols = GetNativeImage(installation).ReadVirtual(0x91EAD0, count * 16);
        if (symbols.Any(symbol => symbol > 2))
        {
            throw new InvalidDataException("The selected FFVII executable has an invalid Tifa reel symbol.");
        }
        return Array.AsReadOnly(symbols);
    }

    public static IReadOnlyList<Ff7BattleAttack> LoadBattleLimits(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        const int limitCount = 0x38;
        byte[] records = image.ReadVirtual(0x91F6D4, limitCount * Ff7BattleAttack.RecordSize);
        Ff7BattleAttack[] attacks = new Ff7BattleAttack[limitCount];
        for (int index = 0; index < attacks.Length; index++)
        {
            attacks[index] = Ff7BattleAttack.Read(records.AsSpan(index * Ff7BattleAttack.RecordSize, Ff7BattleAttack.RecordSize));
        }
        return Array.AsReadOnly(attacks);
    }

    public static Ff7BattleLimitAnimationResources LoadBattleLimitAnimations(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        IReadOnlyList<Ff7BattleAttack> attacks = LoadBattleLimits(installation);
        byte[] directory = image.ReadVirtual(0x7C1B58, (attacks.Max(attack => attack.AttackEffect) + 1) * sizeof(uint));
        string?[] members = new string?[attacks.Count];
        for (int index = 0; index < attacks.Count; index++)
        {
            uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(attacks[index].AttackEffect * sizeof(uint)));
            if (pointer == 0)
            {
                continue;
            }
            byte[] raw = image.ReadVirtual(pointer, 13);
            int length = Array.IndexOf(raw, (byte)0);
            if (length <= 4 || !raw.AsSpan(length - 4, 4).SequenceEqual(".DAT"u8))
            {
                throw new InvalidDataException("The native FFVII Limit animation bank has an invalid filename.");
            }
            string stem = Encoding.ASCII.GetString(raw, 0, length - 4);
            if (!stem.All(char.IsAsciiLetterOrDigit))
            {
                throw new InvalidDataException("The native FFVII Limit animation bank has an invalid stem.");
            }
            members[index] = stem.ToLowerInvariant() + ".a00";
        }
        return new(Array.AsReadOnly(members));
    }
}
