using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class WorldState
{
    public int TrailSpeed { get; set; }
    public int TrailHeight { get; set; }
    public int TrailTargetHeight { get; set; }

    internal void ValidateTrails()
    {
        if (TrailSpeed is < 0 or > 4096 || TrailHeight is < 0 or > 4095 || TrailTargetHeight is < 0 or > 4095)
        {
            throw new InvalidDataException("Invalid world trail intensity.");
        }
    }

    internal void AddTrail(int id, Vector3 position, int size)
    {
        if (Sprites.Count < SpriteLimit)
        {
            Sprites.Add(new WorldSprite { Id = id, Position = position / WorldGrid.FixedPointScale, Size = size, Ambient = true });
        }
    }

    internal void UpdateTrailFade(int speed)
    {
        TrailSpeed += (speed - TrailSpeed) / 32;
        foreach (WorldSprite sprite in Sprites)
        {
            if (sprite.Id is 14 or 18 or 19)
            {
                TrailHeight += (TrailTargetHeight - TrailHeight) / 32;
            }
        }
    }

    public int SpriteFade(int id)
    {
        if (id is 14 or 18 or 19)
        {
            int fade = TrailSpeed * TrailHeight >> 12;
            return fade <= 24 ? 0 : fade;
        }
        return id is 15 or 22 ? TrailSpeed : 256;
    }
}

public sealed partial class Ff9Session
{
    private void UpdateWorldTrails(WorldState state, WorldMotionProfile profile, WorldTerrain terrain, FieldActor actor, Vector3 previous, float speed)
    {
        bool water = World!.IsWater(terrain);
        Vector3 position = ConvertWorldAxes(previous);
        int height = (int)position.Y;
        int magnitude = (int)Math.Abs(speed);
        int frame = State.Frame;
        switch (profile.Kind)
        {
            case WorldMotionKind.Ship:
                DispatchWorldSound(22, profile.Sound, magnitude / 8 + 20, 60);
                if (state.Moved && magnitude > 80)
                {
                    int heading = actor.Direction * 16 + actor.WalkRemainder + (speed < 0 ? 2048 : 0);
                    ShipWake(15, heading, 1024);
                    if ((frame & 1) != 0)
                    {
                        ShipWake(10, heading - 128, 512);
                        ShipWake(10, heading + 128, 512);
                    }
                }
                break;
            case WorldMotionKind.Air when (frame & 1) != 0:
                if (profile.Index == 6)
                {
                    if (water && magnitude > 30 && height <= 100)
                    {
                        state.AddTrail(6, position with { Y = 200 }, 19200);
                    }
                    if (terrain.Topography == 41 && speed != 0 && height <= 1800)
                    {
                        state.AddTrail(14, position with { Y = height - 100 }, 25600);
                    }
                }
                else
                {
                    bool wake = water && magnitude > 60 && height <= 2048;
                    if (wake)
                    {
                        state.TrailTargetHeight = Math.Clamp(4096 - 2 * Math.Abs(height - 400), 0, 4095);
                        state.AddTrail(18, position with { Y = 200 }, 32000);
                    }
                    int volume = (48 - Math.Min(Math.Abs(height) >> 6, 48)) * Math.Min(magnitude, 511) >> 9;
                    DispatchWorldSound(22, 38, wake ? volume : 0, wake ? 20 : 30);
                    if (terrain.Topography == 41 && speed != 0 && height <= 1800)
                    {
                        state.TrailTargetHeight = Math.Clamp(4096 - 2 * (height + 1300), 0, 4095);
                        state.AddTrail(19, position with { Y = height - 100 }, 32000);
                    }
                }
                break;
            case WorldMotionKind.Ground when state.Moved:
                if (water)
                {
                    state.AddTrail(22, position with { Y = 100 }, 24000);
                }
                if ((frame & 3) == 0)
                {
                    if (terrain.Topography is 30 or 34 or 35)
                    {
                        state.AddTrail(7, position, 2304);
                    }
                    if (terrain.Topography == 41)
                    {
                        state.AddTrail(27, position, 8192);
                    }
                }
                if ((frame & 1) == 0 && terrain.Topography is >= 36 and <= 38)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        Vector3 offset = new(state.AmbientRandom.Byte() - 128, 0, state.AmbientRandom.Byte() - 128);
                        state.AddTrail(16, position + offset, 28032);
                    }
                }
                break;
        }

        void ShipWake(int id, int angle, int distance)
        {
            (float sin, float cos) = MathF.SinCos(angle * (MathF.Tau / 4096));
            state.AddTrail(id, new Vector3(position.X + sin * distance, 100, position.Z + cos * distance), 15000);
        }
    }
}
