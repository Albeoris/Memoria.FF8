using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed class WorldSprite
{
    public int Id { get; set; }
    public int Age { get; set; }
    public int Size { get; set; }
    public Vector3 Position { get; set; }

    public int Frame => Id switch
    {
        2 => Age / 4,
        3 => Age / 2,
        _ => Age
    };

    public int Scale => Id is 2 or 3 ? 6000 + Age * 400 : Size;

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
        if (Sprites == null || Sprites.Count > SpriteLimit)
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
            if (sprite.Id is 2 or 3)
            {
                position.Y += (Progress.Random.Byte() % 24 + 60) / (float)WorldGrid.FixedPointScale;
                position.X += (Progress.Random.Byte() % 60 - (sprite.Id == 2 ? 30 : 60)) / (float)WorldGrid.FixedPointScale;
                position.Z += (Progress.Random.Byte() % 60 - 30) / (float)WorldGrid.FixedPointScale;
            }
            else if (sprite.Id == 24)
            {
                position.X -= (Progress.Random.Byte() % 130 + 40) / (float)WorldGrid.FixedPointScale;
                position.Y += (Progress.Random.Byte() % 80 - 40) / (float)WorldGrid.FixedPointScale;
                position.Z += (Progress.Random.Byte() + 300) / (float)WorldGrid.FixedPointScale;
            }
            sprite.Position = position;
            sprite.Age++;
            bool outOfRange = sprite.Id == 32 && WorldPosition is WorldLocation location && (Math.Abs(position.X - location.Position.X) > 125 || Math.Abs(position.Z - location.Position.Z) > 125);
            if (outOfRange || sprite.Age >= sprite.Duration(world))
            {
                state.Sprites.RemoveAt(i--);
            }
        }
    }
}
