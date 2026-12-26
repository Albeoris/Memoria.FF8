using System.Numerics;

namespace Memoria.FF9.Runtime;

public sealed class WorldBolt
{
    public int Age { get; set; }
    public int Length { get; set; }
    public int Variant { get; set; }
    public Vector3 Rotation { get; set; }
}

/// <summary>Lightning and expanding arcs in the final world. All randomness is cosmetic.</summary>
public sealed class WorldStorm
{
    public const int Count = 10;
    public WorldBolt[] Bolts { get; set; } = Enumerable.Range(0, Count).Select(_ => new WorldBolt()).ToArray();
    public int[] Arcs { get; set; } = Enumerable.Range(0, Count).Select(i => 512 + 20 * i).ToArray();

    public static int PulseSize(int frame)
    {
        int phase = Math.Max(0, frame - 10) % 94;
        return 46000 + 300 * Math.Min(phase, 94 - phase);
    }

    public static int ArcOpacity(int frame, int index)
    {
        float angle = ((frame * 16 + index * 400) & 4095) * (MathF.Tau / 4096);
        int sine = (int)MathF.Round(MathF.Sin(angle) * 4096);
        return Math.Min(255, 128 + (sine >> 5));
    }

    internal void Validate()
    {
        if (Bolts?.Length != Count || Arcs?.Length != Count || Arcs.Any(distance => distance is < 512 or > 2048))
        {
            throw new InvalidDataException("Invalid world storm.");
        }
        foreach (WorldBolt bolt in Bolts)
        {
            if (bolt == null || bolt.Age is < 0 or > 32 || bolt.Variant is < 0 or > 2 || bolt.Length is < 0 or > 4600 || !float.IsFinite(bolt.Rotation.LengthSquared()))
            {
                throw new InvalidDataException("Invalid world lightning.");
            }
        }
    }

    internal void Advance(GameplayRandom random, int frame)
    {
        for (int i = 0; i < Count; i++)
        {
            WorldBolt bolt = Bolts[i];
            if (bolt.Age == 0)
            {
                if (random.Range(5) == 0)
                {
                    bolt.Rotation = new Vector3(random.Range(4096), random.Range(4096), random.Range(4096));
                    bolt.Length = 1024 + random.Range(1024);
                    bolt.Age = 1;
                }
            }
            else
            {
                bolt.Length += random.Range(86) - 10;
                bolt.Rotation += new Vector3(random.Range(13) - 6, random.Range(13) - 6, 0);
                bolt.Age = bolt.Age == 32 ? 0 : bolt.Age + 1;
            }
            if (bolt.Age > 0)
            {
                bolt.Variant = random.Range(3);
            }
            Arcs[i] = ArcOpacity(frame, i) == 0 ? 1024 : Arcs[i] + 3;
        }
    }
}

public sealed partial class WorldState
{
    public WorldStorm? Storm { get; set; }
}
