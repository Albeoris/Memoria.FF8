using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public WorldState? World { get; set; }
    public byte Chocograph { get; set; }
}

public sealed partial class WorldState
{
    public ushort Scenario { get; set; }
    public byte? FormFlags { get; set; }
    public Dictionary<int, int> Parameters { get; set; } = [];
    public int Clock { get; set; } = Ff9Session.FieldTicksPerSecond - Ff9Session.WorldTicksPerSecond;
    public int PendingButtons { get; set; }
    public bool Moved { get; set; }
    public byte EncounterRate { get; set; }
    public float EncounterDistance { get; set; } = -1440;
    public int EncounterBase { get; set; }
    public int LastEncounter { get; set; }

    public int Title => Scenario switch
    {
        2400 => 0,
        5990 => 1,
        9605 => 2,
        9890 => 3,
        _ => -1
    };

    private int TitleStart => Parameters.TryGetValue(11, out int time) ? time + 5 : 20;

    internal void AdvanceTitle(int frame, Span<byte> globals)
    {
        // The introduction belongs to the entry scenario. Do not rewind a script
        // that has already progressed while the title was waiting to appear.
        if (Title >= 0 && frame == TitleStart + 1 && BinaryPrimitives.ReadUInt16LittleEndian(globals) == Scenario)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(globals, (ushort)(Scenario + 10));
        }
    }

    public float TitleAlpha(int frame)
    {
        int age = frame - TitleStart;
        return TitlePhase(frame) switch
        {
            1 => Math.Clamp((age - 1) * (float)Ff9Session.FieldTicksPerSecond / (119 * Ff9Session.WorldTicksPerSecond), 0, 1),
            2 => Math.Clamp(1 - (age - 121) * (float)Ff9Session.FieldTicksPerSecond / (59 * Ff9Session.WorldTicksPerSecond), 0, 1),
            _ => 0
        };
    }

    public int TitlePhase(int frame)
    {
        if (Title < 0)
        {
            return 3;
        }

        int age = frame - TitleStart;
        return age > 180 ? 3 : age > 120 ? 2 : age > 0 ? 1 : 0;
    }

    public void SetEncounterRate(int rate)
    {
        EncounterRate = (byte)rate;
        if (EncounterRate == 0)
        {
            EncounterBase = 0;
        }
    }

    public void ResetEncounter()
    {
        EncounterDistance = -1440;
        EncounterBase = 0;
        EncounterRate = 0;
    }
}

public sealed partial class Ff9Session
{
    public const int WorldTicksPerSecond = 20;
    private const int WorldStartupFrames = WorldResources.StartupFrames;
    private bool worldEncounterEnabled;

    public WorldResources? World { get; private set; }

    /// <summary>Ground below the active world actor, in world map units. Event actor coordinates remain in fixed-point units.</summary>
    public WorldLocation? WorldPosition
    {
        get
        {
            if (World is null || Machine.ControlId == 0 || !State.Actors.TryGetValue(Machine.ControlId, out FieldActor? actor))
            {
                return null;
            }

            Vector3 position = actor.Position / WorldGrid.FixedPointScale;
            return World.TryProject(position.X, position.Z, out WorldLocation location, flying: World.Controllers[Progress.World!.Control].Flying, actorHeight: -position.Y) ? location : null;
        }
    }

    private FieldResources LoadScene(int map, byte[] globals)
    {
        if (World != null)
        {
            StopWorldSounds();
        }
        if (map is < 9000 or > 9012)
        {
            World = null;
            return resources.LoadField(map);
        }

        if (globals?.Length != 2048)
        {
            throw new InvalidDataException("Invalid world event memory.");
        }
        WorldState state = Progress.World ??= new WorldState { Scenario = BinaryPrimitives.ReadUInt16LittleEndian(globals) };
        if (state.Parameters == null || state.Clock is < 0 or >= FieldTicksPerSecond || !float.IsFinite(state.EncounterDistance) || state.EncounterDistance < -1440 || state.EncounterBase is < 0 or >= 2048 || state.LastEncounter is < 0 or > ushort.MaxValue)
        {
            throw new InvalidDataException("Invalid saved world state.");
        }
        if (!state.FormFlags.HasValue)
        {
            state.FormFlags = globals[101];
            state.Control = globals[190];
        }
        ushort specialEncounterFlags = (ushort)(globals[194] | globals[198] << 8);
        World = resources.LoadWorld(map, state.Scenario >= 11090 ? 4 : 1, state.Scenario, state.FormFlags.Value, specialEncounterFlags);
        state.ValidateMotion(World);
        state.ValidateSprites(World);
        state.ValidateTrails();
        state.Storm?.Validate();
        state.ValidateWeather();
        state.ValidateNavigation(World, globals);
        return new FieldResources(map, resources.Catalog.Events[map], World.Script, null, null, null, World.Messages);
    }

    private bool AdvanceWorldClock()
    {
        WorldState state = Progress.World!;
        state.Clock += WorldTicksPerSecond;
        if (state.Clock < FieldTicksPerSecond)
        {
            state.PendingButtons |= input.Buttons;
            return false;
        }
        state.Clock -= FieldTicksPerSecond;
        input = input with { Buttons = input.Buttons | state.PendingButtons };
        state.PendingButtons = 0;
        if (worldSoundController == null)
        {
            if (state.CameraTransition)
            {
                worldSoundController = World!.Controllers[state.Control];
                SelectWorldTrack(World.Controllers[0]);
            }
            else
            {
                StartWorldSounds(World!.Controllers[state.Control]);
            }
        }
        return !NavigateWorld(state);
    }

    private float UpdateWorld(WorldResources world, bool controlled)
    {
        WorldState state = Progress.World!;
        UpdateFlightCycles(world, state.Control);
        UpdateWorldSprites(world, state);
        if (world.Disc == 4)
        {
            state.Storm ??= new WorldStorm(state.AmbientRandom);
            state.Storm.Advance(state.AmbientRandom, State.Frame + 1);
        }
        state.AdvanceWeather(world, WorldPlayer);
        WorldMotionProfile profile = world.Controllers[state.Control];
        // The script reads encounter eligibility from the previous movement sample.
        worldEncounterEnabled = controlled && profile.Encounters && state.Moved && state.TitlePhase(State.Frame) == 3 && WorldPosition?.Terrain.Topography != 52;
        state.Moved = false;
        if (State.Frame < WorldStartupFrames || Machine.ControlId == 0)
        {
            return 0;
        }

        FieldActor actor = Actor(Machine.ControlId);
        float distance = 0;
        int trailSpeed = 0;
        if (controlled && profile.Kind != WorldMotionKind.Script && WorldPosition is WorldLocation start)
        {
            Vector3 position = actor.Position;
            int floor = actor.Floor;
            int triangle = actor.Triangle;
            bool moved = MoveWorld(world, state, profile, actor, start, out float travelled, out float speed);
            if (WorldContact(actor, position))
            {
                actor.Position = position;
                actor.Floor = floor;
                actor.Triangle = triangle;
            }
            else if (moved)
            {
                state.Moved = true;
                trailSpeed = (int)(Math.Abs(speed) * 4096) / profile.Speed;
                Progress.Steps++;
                if (worldEncounterEnabled)
                {
                    distance = travelled;
                }
            }
            UpdateWorldTrails(state, profile, start.Terrain, actor, position, speed);
        }
        else
        {
            state.UpdateBank(profile, 0, 0, 0);
        }
        state.UpdateTrailFade(trailSpeed);
        UpdateWorldLandmarks(world, state, actor, controlled);

        if (WorldPosition is WorldLocation location)
        {
            state.UpdateCameraHeight(world, ConvertWorldAxes(actor.Position) / WorldGrid.FixedPointScale, location.Terrain, input.X != 0 || input.Z < 0);
            location.RequestEvent(Machine);
        }
        return distance;
    }

    public Vector3? WorldPlayer => World != null && Machine.ControlId != 0 && State.Actors.TryGetValue(Machine.ControlId, out FieldActor? actor)
        ? ConvertWorldAxes(actor.Position) / WorldGrid.FixedPointScale
        : null;

    public int WorldRainStrength => WorldPlayer is Vector3 position ? WorldState.RainAt(position, Machine.Globals[102]) : 0;

    private void CheckWorldEncounter(WorldResources world, float distance)
    {
        WorldState state = Progress.World!;
        state.EncounterDistance += distance;
        if (Configuration.NoRandomEncounters || state.EncounterDistance <= 960 || !State.UserControl || WorldPosition is not WorldLocation location)
        {
            return;
        }
        state.EncounterDistance = 0;
        state.EncounterBase += state.EncounterRate;
        if (Progress.Random.Byte() >= state.EncounterBase >> 3)
        {
            return;
        }

        state.EncounterBase = 0;
        bool fog = state.HasMist;
        int scene = world.SelectEncounter(location.Terrain, fog, Progress.Random.Byte());
        if (scene == state.LastEncounter)
        {
            scene = world.SelectEncounter(location.Terrain, fog, Progress.Random.Byte());
        }
        state.LastEncounter = scene;
        if (scene != 0)
        {
            StartFieldBattle(scene, 0, random: true);
        }
    }

    private void SetWorldParameter(int index, int value)
    {
        Dictionary<int, int> parameters = Progress.World!.Parameters;
        switch (index)
        {
            case 1:
            case 31:
                ChangeWorldVehicle(index == 31);
                break;
            case >= 20 and <= 23:
                DispatchWorldSound(index, parameters.GetValueOrDefault(16), parameters.GetValueOrDefault(17), index == 22 ? parameters.GetValueOrDefault(18) : 0);
                break;
            case 24:
                Sound?.Invoke(new FieldSound(0x8601, 0, parameters.GetValueOrDefault(18), (byte)parameters.GetValueOrDefault(17), 0));
                break;
            case 10:
                Progress.World.RegisterSprite(value);
                break;
            case 28:
                ProbeWorldLanding(parameters);
                break;
            case 29:
                RefreshWorldSurfaces();
                break;
            case 30:
                LandWorldVehicle();
                break;
            case 34:
                Progress.World.StartPilot(Progress.World.Destination);
                break;
            case 38:
                Progress.World.StopPilot();
                break;
            case 37:
                Progress.World.ResetSpeed();
                break;
            case >= 6 and <= 9:
                parameters[index + 10] = value;
                break;
            case 0:
                Progress.World.SelectWeather(value);
                break;
            case 15:
                Progress.World.Parameters[0] = value == 1 ? 4 : 5;
                break;
            case 39:
                parameters[39] = 3;
                break;
            case 40:
                parameters.Remove(39);
                SelectWorldTrack(World!.Controllers[Progress.World.CameraTransition ? 0 : Progress.World.Control]);
                break;
            case 2:
            case 4:
            case 5:
            case 11:
            case >= 16 and <= 19:
            case 26:
            case 27:
            case 32:
            case 35:
            case 36:
                parameters[index] = value;
                break;
            case 33:
                Sound?.Invoke(new FieldSound(0x8601, 0, value, 0, 0));
                parameters[index] = value;
                break;
            case 3:
            case 12:
            case 13:
            case 25:
            case 41:
                // Unassigned selectors. The player also clears the smoothing mask
                // unconditionally before testing the request made by selector 25.
                break;
            case 14:
                parameters[16] = value;
                break;
            default:
                throw new NotSupportedException($"Unsupported world parameter {index} = {value}.");
        }
    }

    private void DispatchWorldSound(int command, int selector, int value, int duration)
    {
        if (!World!.Sounds.TryGetValue(selector, out WorldSound? sound))
        {
            return;
        }

        int attributes = command == 23 && duration > 0 ? duration : sound.Attributes;
        foreach (int id in sound.Ids)
        {
            FieldSound request = command switch
            {
                20 => new FieldSound(0xd000, id is 890 or 891 ? 2728 : id, attributes, 127, (byte)value),
                21 => new FieldSound(0x9201, id, attributes, (byte)value, 0),
                22 => new FieldSound(0xd301, id, attributes, (ushort)duration, (byte)value),
                23 => new FieldSound(0x5100, id, attributes, 0, 0),
                _ => throw new ArgumentOutOfRangeException(nameof(command))
            };
            Sound?.Invoke(request);
            attributes >>= 1;
        }
    }

    private int ReadWorldParameter(WorldResources world, int index)
    {
        Dictionary<int, int> parameters = Progress.World!.Parameters;
        switch (index)
        {
            case 192:
                return WorldPosition?.Terrain.AreaId ?? 0;
            case 193:
                return WorldPosition?.Terrain.Topography ?? 0;
            case 194:
            {
                if (WorldPosition is not WorldLocation hit)
                {
                    return -1;
                }
                int offset = Progress.World.Control == 6 ? -300 : world.SurfaceOffset(Actor(Machine.ControlId).Index, hit.Terrain);
                return -(int)(hit.Position.Y * WorldGrid.FixedPointScale + offset);
            }
            case 195:
                return parameters.GetValueOrDefault(16);
            case 196:
                return -parameters.GetValueOrDefault(17);
            case 197:
                return parameters.GetValueOrDefault(18);
            case 198:
                return Progress.Chocograph;
            case 199:
                return Progress.World.CameraYaw >> 4;
            case 200:
                return 0;
            case 201:
                return (int)Actor(Machine.ControlId).Position.X;
            case 202:
                return -(int)Actor(Machine.ControlId).Position.Y;
            case 203:
                return (int)Actor(Machine.ControlId).Position.Z;
            case 204:
                return WorldPosition is WorldLocation position ? (int)world.DistanceToEva(position.Position) : 0;
            case 205:
            {
                if (Configuration.NoRandomEncounters)
                {
                    return 0;
                }
                int roll = Progress.Random.Byte() << 8 | Progress.Random.Byte();
                int rate = (ushort)parameters.GetValueOrDefault(26);
                return State.Frame > 400 && worldEncounterEnabled && WorldPosition?.Terrain.Topography is >= 36 and <= 38 && roll % (rate + 1) == 1 ? 1 : 0;
            }
            case 206:
            case 211:
                return -1;
            case 207:
                return world.Zones[WorldPosition?.Terrain.AreaId ?? 0];
            case 208:
            {
                FieldActor? moogle = State.Actors.Values.FirstOrDefault(actor => actor.Index == 11);
                if (moogle != null && world.TryProject(moogle.Position.X / WorldGrid.FixedPointScale, moogle.Position.Z / WorldGrid.FixedPointScale, out WorldLocation surface))
                {
                    return world.SurfaceOffset(11, surface.Terrain);
                }
                return 0;
            }
            case 209:
                return State.Frame >= WorldStartupFrames ? 1 : 0;
            case 210:
                return Progress.World.TitlePhase(State.Frame);
            default:
                throw new NotSupportedException($"Unsupported world variable {index}.");
        }
    }
}
