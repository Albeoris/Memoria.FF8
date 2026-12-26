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

    // Older snapshots did not record the starting orientations. Use a private
    // stream for that initial pose without advancing either saved generator.
    public WorldStorm() : this(new GameplayRandom())
    {
    }

    internal WorldStorm(GameplayRandom random)
    {
        ArcHeadings = new int[Count];
        for (int i = 0; i < Count; i++)
        {
            ArcHeadings[i] = random.Range(4096);
        }
    }

    public int[] ArcHeadings { get; set; }
    public WorldBolt[] Bolts { get; set; } = Enumerable.Range(0, Count).Select(_ => new WorldBolt()).ToArray();
    public int[] Arcs { get; set; } = Enumerable.Range(0, Count).Select(i => 512 + 20 * i).ToArray();

    public static int PulseSize(int frame)
    {
        int phase = Math.Max(0, frame - 10) % 94;
        return 46000 + 300 * Math.Min(phase, 94 - phase);
    }

    public static int ArcOpacity(int frame, int index)
    {
        float angle = (frame * 16 + index * 400) / 4096f * 360 * (MathF.PI / 180);
        int sine = (int)(MathF.Sin(angle) * 4096);
        return Math.Min(255, 128 + (sine >> 5));
    }

    public Matrix4x4 ArcRotation(int frame, int index)
    {
        // Each orbit spins about its own tilted Y axis.
        const float unit = MathF.Tau / 4096;
        float turn = (frame * (10 + index / 4) & 4095) * unit;
        Matrix4x4 orbit = Matrix4x4.CreateFromYawPitchRoll(ArcHeadings[index] * unit, index * 128 * unit, 0);
        return Matrix4x4.CreateRotationY(turn) * orbit;
    }

    internal void Validate()
    {
        if (Bolts?.Length != Count || Arcs?.Length != Count || Arcs.Any(distance => distance is < 512 or > 2048) ||
            ArcHeadings?.Length != Count || ArcHeadings.Any(angle => (uint)angle >= 4096))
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
