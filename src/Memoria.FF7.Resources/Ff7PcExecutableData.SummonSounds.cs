using System.Buffers.Binary;

namespace Memoria.FF7.Resources;

public readonly record struct Ff7BattleSummonSound(ushort Sound, int Channel = 0, int? ReleaseBank = null);

public sealed class Ff7BattleSummonSounds
{
    private readonly Dictionary<(byte Attack, int Age), Ff7BattleSummonSound[]> events;
    private readonly Dictionary<byte, int> endings = [];

    internal Ff7BattleSummonSounds(Dictionary<(byte Attack, int Age), List<Ff7BattleSummonSound>> rows)
    {
        events = new(rows.Count);
        foreach (var (key, sounds) in rows)
        {
            events.Add(key, sounds.ToArray());
            endings[key.Attack] = Math.Max(endings.GetValueOrDefault(key.Attack), key.Age);
        }
    }

    public ReadOnlySpan<Ff7BattleSummonSound> At(byte attack, int age) => events.GetValueOrDefault((attack, age));
    public int LastFrame(byte attack) => endings[attack];
}

public sealed partial class Ff7PcExecutableData
{
    private readonly record struct SummonSoundRow(int Start, int Release, int? ReleaseBank = null);

    private static Ff7BattleSummonSounds ReadSummonSounds(Ff7PcExecutableImage image)
    {
        Dictionary<(byte Attack, int Age), List<Ff7BattleSummonSound>> rows = [];
        Schedule(0x38, 0x898560, [new(5, 150, 15), new(65, 150, 15)]);
        Schedule(0x39, 0x8B4450, [new(5, 170), new(85, 200), new(170, 255), new(200, 255)]);
        Schedule(0x3A, 0x8B8690, [new(4, 94), new(44, 162), new(94, 212), new(162, 212)]);
        Schedule(0x3B, 0x8C0608, [new(24, 259, 15), new(4, 259, 15), new(104, 259, 15), new(114, 259, 15), new(184, 259, 15)]);
        Schedule(0x3C, 0x8C4B60, [new(19, 134, 1), new(4, 164, 0), new(134, 204), new(164, 204)]);
        Schedule(0x3D, 0x803E98, [new(10, 215), new(145, 230), new(215, 245), new(-1, 275, 15), new(260, 275)]);
        Schedule(0x3E, 0x8F36E8, [new(105, 243, 15)]);
        Schedule(0x3F, 0x7FBD18, [new(10, 255), new(145, 315), new(255, 360), new(315, 360)]);
        Schedule(0x40, 0x857CE0, [new(90, 180, 1), new(10, 268, 0), new(180, 335), new(268, 335)]);
        Schedule(0x41, 0x87B750, [new(5, 155), new(85, 215), new(155, 291), new(215, 291)]);
        Schedule(0x42, 0x89A5B8, [new(10, 215, 15), new(55, 215, 15), new(150, 215, 15)]);
        Schedule(0x43, 0x7F6D78, [new(5, 388), new(170, 520), new(388, 561), new(520, 561)]);
        Schedule(0x44, 0x809D10, [new(5, 276), new(178, 348), new(276, 443), new(348, 443)]);
        Schedule(0x45, 0x82F030, [new(5, 280), new(120, 310), new(280, 405), new(310, 405)]);
        Schedule(0x46, 0x7F60D8, [new(5, 440), new(240, 595), new(440, 665), new(595, 755), new(665, 755)]);
        Schedule(0x47, 0x7F3958,
        [
            new(15, 169), new(105, 228), new(189, 272), new(233, 336),
            new(307, 387), new(336, 429), new(387, 493), new(429, 536),
            new(503, 652), new(536, 718), new(667, 779), new(738, 850),
            new(809, 895), new(850, 1080), new(900, 1130), new(1080, 1130)
        ]);
        Schedule(0x60, 0x898090, [new(1, 91, 15)]);
        Schedule(0x61, 0x7FFDF0, [new(5, 190), new(130, 300), new(190, 365), new(300, 395), new(365, 395)]);
        foreach (List<Ff7BattleSummonSound> frame in rows.Values)
        {
            frame.Sort(static (left, right) => left.ReleaseBank.HasValue != right.ReleaseBank.HasValue
                ? left.ReleaseBank.HasValue.CompareTo(right.ReleaseBank.HasValue)
                : left.Sound.CompareTo(right.Sound));
        }
        return new(rows);

        void Schedule(byte attack, uint directory, ReadOnlySpan<SummonSoundRow> schedule)
        {
            byte[] pointers = image.ReadVirtual(directory, schedule.Length * sizeof(uint));
            for (int row = 0; row < schedule.Length; row++)
            {
                uint address = BinaryPrimitives.ReadUInt32LittleEndian(pointers.AsSpan(row * sizeof(uint)));
                byte[] bank = image.ReadVirtual(address, 4 * sizeof(uint));
                SummonSoundRow cue = schedule[row];
                for (int channel = 1; channel <= 4; channel++)
                {
                    uint id = BinaryPrimitives.ReadUInt32LittleEndian(bank.AsSpan((channel - 1) * sizeof(uint)));
                    if (id == 0)
                    {
                        continue;
                    }
                    ushort sound = checked((ushort)id);
                    if (attack == 0x3E)
                    {
                        Add(attack, channel == 3 ? 0 : cue.Start, new(sound, channel));
                    }
                    else if (cue.Start >= 0)
                    {
                        Add(attack, cue.Start, new(sound));
                        if (attack == 0x3D && row == 2)
                        {
                            Add(attack, 230, new(sound));
                            Add(attack, 245, new(sound));
                        }
                    }
                    Add(attack, cue.Release, new(sound, ReleaseBank: cue.ReleaseBank ?? row));
                }
            }
        }

        void Add(byte attack, int age, Ff7BattleSummonSound sound)
        {
            if (!rows.TryGetValue((attack, age), out var frame))
            {
                frame = [];
                rows.Add((attack, age), frame);
            }
            frame.Add(sound);
        }
    }
}
