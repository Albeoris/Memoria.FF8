using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed class WorldSprite
{
    public int Id { get; set; }
    public int Age { get; set; }
    public int Size { get; set; }
    public bool Ambient { get; set; }
    public bool Reverse { get; set; }
    public Vector3 Position { get; set; }

    public int Frame => Id switch
    {
        2 => Age / 4,
        3 => Age / 2,
        _ => Age
    };

    public int Scale => Id switch
    {
        2 or 3 => 6000 + Age * 400,
        16 => (8 - Age) * 4000,
        _ => Size
    };

    public int BlendRate => Id switch
    {
        2 or 3 => 2,
        16 when Reverse => 2,
        _ => 1
    };

    public Matrix4x4 Transform()
    {
        const float degree = MathF.PI / 180;
        Vector3 position = Position;
        float yaw = 0;
        float pitch = 0;
        switch (Id)
        {
            case 15:
            case 22:
                // The service supplies this literal directly to Unity's Euler rotation.
                pitch = 1024 * degree;
                break;
            case 16:
                position.Y += 400f / WorldGrid.FixedPointScale;
                pitch = MathF.PI / 2;
                yaw = Age * (Reverse ? 200 : 128) * degree;
                break;
            case 25:
            case 26:
                float dx = 196657f / WorldGrid.FixedPointScale - position.X;
                float dz = -81774f / WorldGrid.FixedPointScale - position.Z;
                int bearing = (int)(MathF.Atan2(dx, dz) / degree);
                yaw = (int)(bearing * (4096f / 360)) * degree;
                break;
        }
        float scale = Scale / (4096f * WorldGrid.FixedPointScale);
        return Matrix4x4.CreateScale(scale) * Matrix4x4.CreateFromYawPitchRoll(yaw, pitch, 0) * Matrix4x4.CreateTranslation(position);
    }

    internal int Duration(WorldResources world) => Id switch
    {
        2 => 77,
        3 => 46,
        16 or 17 => 9,
        32 => int.MaxValue,
        _ => world.Sprite(Id).Frames.Length
    };
}

public sealed partial class WorldState
{
    private const int SpriteLimit = 50;
    public List<WorldSprite> Sprites { get; set; } = [];
    public GameplayRandom AmbientRandom { get; set; } = new();
    public bool ReverseSprite { get; set; }

    internal void EmitAmbient(WorldResources world)
    {
        foreach (WorldEmitter row in world.Emitters)
        {
            bool enabled = row.Group switch
            {
                2 => world.AlteredBlocks.Contains(31),
                3 => Scenario is >= 9450 and <= 9890,
                4 or 5 => true,
                10 => world.AlteredBlocks.Contains(219),
                _ => false
            };
            if (!enabled || Sprites.Count >= SpriteLimit || AmbientRandom.Range(4096) >= row.Chance)
            {
                continue;
            }

            Vector3 position = row.Center + new Vector3(Offset(row.Width.X), Offset(row.Width.Y), Offset(row.Width.Z));
            if (row.Group == 3)
            {
                position.Y += (int)(-1.229375f * WorldGrid.FixedPointScale);
            }
            position.Y = -position.Y;
            Sprites.Add(new WorldSprite { Id = row.Sprite, Position = position / WorldGrid.FixedPointScale, Size = row.Scale, Ambient = true });
        }

        int Offset(float width) => width == 0 ? 0 : AmbientRandom.Word() % (int)width - (int)width / 2;
    }

    public void RegisterSprite(int id)
    {
        if ((uint)id >= 40 || Sprites.Count >= SpriteLimit)
        {
            return;
        }

        Vector3 position = new(Parameters.GetValueOrDefault(16), -Parameters.GetValueOrDefault(17), Parameters.GetValueOrDefault(18));
        Sprites.Add(new WorldSprite { Id = id, Position = position / WorldGrid.FixedPointScale, Size = Parameters.GetValueOrDefault(19) });
    }

    internal void ValidateSprites(WorldResources world)
    {
        if (Sprites == null || Sprites.Count > SpriteLimit || AmbientRandom == null)
        {
            throw new InvalidDataException("Invalid world sprite list.");
        }
        foreach (WorldSprite sprite in Sprites)
        {
            if (sprite == null || (uint)sprite.Id >= 40 || sprite.Age < 0 || sprite.Age >= sprite.Duration(world) || !float.IsFinite(sprite.Position.LengthSquared()))
            {
                throw new InvalidDataException("Invalid world sprite.");
            }
        }
    }
}

public sealed partial class Ff9Session
{
    private void UpdateWorldSprites(WorldResources world, WorldState state)
    {
        for (int i = 0; i < state.Sprites.Count; i++)
        {
            WorldSprite sprite = state.Sprites[i];
            Vector3 position = sprite.Position;
            GameplayRandom random = sprite.Ambient ? state.AmbientRandom : Progress.Random;
            if (sprite.Id == 16)
            {
                sprite.Reverse = state.ReverseSprite;
                state.ReverseSprite = !state.ReverseSprite;
            }
            if (sprite.Id is 2 or 3)
            {
                position.Y += (random.Byte() % 24 + 60) / (float)WorldGrid.FixedPointScale;
                position.X += (random.Byte() % 60 - (sprite.Id == 2 ? 30 : 60)) / (float)WorldGrid.FixedPointScale;
                position.Z += (random.Byte() % 60 - 30) / (float)WorldGrid.FixedPointScale;
            }
            else if (sprite.Id == 24)
            {
                position.X -= (random.Byte() % 130 + 40) / (float)WorldGrid.FixedPointScale;
                position.Y += (random.Byte() % 80 - 40) / (float)WorldGrid.FixedPointScale;
                position.Z += (random.Byte() + 300) / (float)WorldGrid.FixedPointScale;
            }
            sprite.Position = position;
            sprite.Age++;
            bool outOfRange = sprite.Id == 32 && WorldPosition is WorldLocation location && (Math.Abs(position.X - location.Position.X) > 125 || Math.Abs(position.Z - location.Position.Z) > 125);
            if (outOfRange || sprite.Age >= sprite.Duration(world))
            {
                state.Sprites.RemoveAt(i--);
            }
        }
        state.EmitAmbient(world);
    }
}
