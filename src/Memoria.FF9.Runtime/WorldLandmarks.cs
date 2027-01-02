using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class WorldState
{
    public Vector3 CameraShake { get; set; }
}

public sealed partial class Ff9Session
{
    private int worldSoundMask;
    private WorldMotionProfile? worldSoundController;
    private int worldTrack = -1;

    private void UpdateWorldLandmarks(WorldResources world, WorldState state, FieldActor actor, bool controlled)
    {
        state.CameraShake = Vector3.Zero;
        int drift = 0;
        for (int i = 0; i < world.Landmarks.Sources.Count; i++)
        {
            WorldSoundSource source = world.Landmarks.Sources[i];
            int distance = i == 0 && !world.TwisterActive ? 100 : source.Distance(actor.Position);
            int mask = 1 << i;
            bool playing = (worldSoundMask & mask) != 0;
            if (distance < 63)
            {
                if (playing)
                {
                    DispatchWorldSound(21, source.Selector, 127 - distance * 2, 0);
                }
                else
                {
                    worldSoundMask |= mask;
                    DispatchWorldSound(20, source.Selector, 0, 0);
                }
            }
            else if (playing)
            {
                worldSoundMask &= ~mask;
                DispatchWorldSound(23, source.Selector, 0, 0);
            }

            if (i == 1 && distance < 34 && controlled && actor.Index is >= 1 and <= 7 && WorldPosition?.Terrain.Topography == 23)
            {
                drift = 8 * (34 - distance);
            }
            if (i == 2 && distance < 40)
            {
                float extent = (120 - 3 * distance) / (float)WorldGrid.FixedPointScale;
                float Shake() => (state.AmbientRandom.Word() / 65535f - 0.5f) * extent;
                float y = Shake();
                state.CameraShake = new Vector3(Shake(), y, Shake());
            }
        }
        if (drift != 0)
        {
            actor.Position += new Vector3(0, 0, drift);
        }
    }

    private void SelectWorldTrack(WorldMotionProfile profile)
    {
        if (Progress.World!.Parameters.GetValueOrDefault(39) == 3)
        {
            return;
        }
        int track = World!.Landmarks.Track(profile.Music, Progress.World!.Scenario, World.Disc);
        if (track == worldTrack)
        {
            return;
        }
        if (worldTrack >= 0)
        {
            Sound?.Invoke(new FieldSound(0x0100, worldTrack, 0, 0, 0));
        }
        worldTrack = track;
        Sound?.Invoke(new FieldSound(0, track, 0, 0, 0));
    }

    private void StartWorldSounds(WorldMotionProfile profile)
    {
        worldSoundController = profile;
        if (profile.Sound != 0)
        {
            DispatchWorldSound(20, profile.Sound, 0, 0);
            if (profile.Kind != WorldMotionKind.Ship)
            {
                DispatchWorldSound(22, profile.Sound, 63, 60);
            }
            if (profile.Index is 8 or 9)
            {
                DispatchWorldSound(20, 38, 0, 0);
            }
        }
        SelectWorldTrack(profile);
    }

    private void LandWorldVehicle()
    {
        WorldState state = Progress.World!;
        BeginWorldCameraTransition(0, 64);
        state.StopPilot();
        state.CameraTransition = true;
        state.ResetSpeed();
        if (worldSoundController is { Sound: > 0 } previous)
        {
            DispatchWorldSound(22, previous.Sound, 0, 3 * WorldTicksPerSecond);
            DispatchWorldSound(22, 38, 0, 3 * WorldTicksPerSecond);
        }
        SelectWorldTrack(World!.Controllers[0]);
    }

    private void ChangeWorldVehicle(bool landed)
    {
        WorldState state = Progress.World!;
        if (worldSoundController is { Kind: WorldMotionKind.Ship } previous && !landed)
        {
            DispatchWorldSound(22, previous.Sound, 0, WorldTicksPerSecond);
            DispatchWorldSound(23, previous.Sound, 0, 1000);
        }
        else
        {
            StopVehicleSounds();
        }

        int selected = Machine.Globals[190];
        if (!landed && (uint)selected < World!.Controllers.Count)
        {
            bool sameHeightMode = World.Controllers[state.Control].Flying == World.Controllers[selected].Flying;
            BeginWorldCameraTransition(selected, sameHeightMode ? 512 : 64);
        }
        state.ChangeController(World!, selected);
        WorldMotionProfile next = World!.Controllers[state.Control];
        if (landed)
        {
            worldSoundController = next;
        }
        else
        {
            StartWorldSounds(next);
        }
    }

    private void StopVehicleSounds()
    {
        if (worldSoundController is { Sound: > 0 } previous)
        {
            if (previous.Index is 8 or 9)
            {
                DispatchWorldSound(23, 38, 0, 0);
            }
            DispatchWorldSound(23, previous.Sound, 0, 0);
        }
        worldSoundController = null;
    }

    private void StopWorldSounds()
    {
        StopVehicleSounds();
        for (int i = 0; i < World!.Landmarks.Sources.Count; i++)
        {
            if ((worldSoundMask & (1 << i)) != 0)
            {
                DispatchWorldSound(23, World.Landmarks.Sources[i].Selector, 0, 0);
            }
        }
        worldSoundMask = 0;
        worldTrack = -1;
    }
}
