using System.Buffers.Binary;
using System.Numerics;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime;

public sealed partial class GameProgress
{
    public WorldState? World { get; set; }
}

public sealed class WorldState
{
    public ushort Scenario { get; set; }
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

    public int TitlePhase(int frame)
    {
        if (Title < 0)
        {
            return 3;
        }

        int fade = Parameters.TryGetValue(11, out int time) ? time + 5 : 20;
        int age = frame - fade;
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
    private const int WorldStartupFrames = 5;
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
            return World.TryProject(position.X, position.Z, out WorldLocation location) ? location : null;
        }
    }

    private FieldResources LoadScene(int map, byte[] globals)
    {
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
        World = resources.LoadWorld(map, state.Scenario >= 11090 ? 4 : 1);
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
        return true;
    }

    private float UpdateWorld(WorldResources world, bool controlled)
    {
        WorldState state = Progress.World!;
        // The script reads encounter eligibility from the previous movement sample.
        worldEncounterEnabled = controlled && state.Moved && state.TitlePhase(State.Frame) == 3 && WorldPosition?.Terrain.Topography != 52;
        state.Moved = false;
        if (State.Frame < WorldStartupFrames || Machine.ControlId == 0)
        {
            return 0;
        }

        FieldActor actor = Actor(Machine.ControlId);
        float distance = 0;
        if (controlled && (input.X != 0 || input.Z != 0))
        {
            if (actor.Index != 1)
            {
                throw new NotSupportedException($"Unsupported world movement controller {actor.Index}.");
            }

            Vector2 direction = Vector2.Normalize(new Vector2(input.X, input.Z));
            int facing = actor.Direction * 16 + actor.WalkRemainder;
            int turn = SignedAngle(Angle(direction.X, direction.Y) - facing);
            SetFacing(actor, facing + (int)Math.Round(turn / 3.0));
            if (TryWorldStep(world, actor, direction, out float travelled))
            {
                state.Moved = true;
                Progress.Steps++;
                if (worldEncounterEnabled)
                {
                    distance = travelled;
                }
            }
        }

        if (WorldPosition is WorldLocation location)
        {
            location.RequestEvent(Machine);
        }
        return distance;
    }

    private static bool TryWorldStep(WorldResources world, FieldActor actor, Vector2 direction, out float travelled)
    {
        // Probe straight ahead, then alternate left and right in 1/32-turn increments.
        const float step = 112f / WorldGrid.FixedPointScale;
        Vector3 start = actor.Position / WorldGrid.FixedPointScale;
        for (int probe = 0; probe < 15; probe++)
        {
            int offset = (probe + 1) / 2 * (probe % 2 == 0 ? -1 : 1);
            float angle = offset * MathF.Tau / 32;
            float dx = direction.X * MathF.Cos(angle) + direction.Y * MathF.Sin(angle);
            float dz = direction.Y * MathF.Cos(angle) - direction.X * MathF.Sin(angle);
            if (!world.TryProject(start.X + step * dx, start.Z + step * dz, out WorldLocation probeHit) || !probeHit.Terrain.Walkable)
            {
                continue;
            }

            // Repeat the probe with the horizontal component shortened on slopes.
            float dy = probeHit.Position.Y + start.Y;
            float stride = step * step / MathF.Sqrt(step * step + dy * dy);
            if (world.TryProject(start.X + stride * dx, start.Z + stride * dz, out WorldLocation hit) && hit.Terrain.Walkable)
            {
                dy = hit.Position.Y + start.Y;
                travelled = MathF.Sqrt(stride * stride + dy * dy) * WorldGrid.FixedPointScale;
                actor.Position = new Vector3(hit.Position.X, -hit.Position.Y, hit.Position.Z) * WorldGrid.FixedPointScale;
                actor.Triangle = hit.Triangle;
                actor.Floor = hit.Layer;
                return true;
            }
        }
        travelled = 0;
        return false;
    }

    private void CheckWorldEncounter(WorldResources world, float distance)
    {
        WorldState state = Progress.World!;
        state.EncounterDistance += distance;
        if (state.EncounterDistance <= 960 || !State.UserControl || WorldPosition is not WorldLocation location)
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
        bool fog = state.Scenario is < 5990 or > 11090;
        int scene = world.SelectEncounter(location.Terrain, fog, Progress.Random.Byte());
        if (scene == state.LastEncounter)
        {
            scene = world.SelectEncounter(location.Terrain, fog, Progress.Random.Byte());
        }
        state.LastEncounter = scene;
        if (scene != 0)
        {
            Progress.LastBattle = scene;
            Progress.BattleFlags = 0;
            Progress.BattleOptions = 0;
            Battle = new Ff9Battle(resources.LoadBattle(scene), Progress, resources.Party, Machine.Globals);
        }
    }

    private void SetWorldParameter(int index, int value)
    {
        Dictionary<int, int> parameters = Progress.World!.Parameters;
        switch (index)
        {
            case 0:
            case 2:
            case 4:
            case 11:
            case >= 15 and <= 19:
            case 26:
            case 32:
            case 33:
                parameters[index] = value;
                break;
            case 41:
                // This selector is sent during transitions but lies outside the player's dispatch table.
                break;
            case 14:
                parameters[16] = value;
                break;
            default:
                throw new NotSupportedException($"Unsupported world parameter {index} = {value}.");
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
                return WorldPosition is WorldLocation hit ? -(int)(hit.Position.Y * WorldGrid.FixedPointScale) : -1;
            case 195:
                return parameters.GetValueOrDefault(16);
            case 196:
                return -parameters.GetValueOrDefault(17);
            case 197:
                return parameters.GetValueOrDefault(18);
            case 200:
                return 0;
            case 201:
                return (int)Actor(Machine.ControlId).Position.X;
            case 202:
                return -(int)Actor(Machine.ControlId).Position.Y;
            case 203:
                return (int)Actor(Machine.ControlId).Position.Z;
            case 205:
            {
                int roll = Progress.Random.Byte() << 8 | Progress.Random.Byte();
                int rate = (ushort)parameters.GetValueOrDefault(26);
                return State.Frame > 400 && worldEncounterEnabled && WorldPosition?.Terrain.Topography is >= 36 and <= 38 && roll % (rate + 1) == 1 ? 1 : 0;
            }
            case 207:
                return world.Zones[WorldPosition?.Terrain.AreaId ?? 0];
            case 209:
                return State.Frame >= WorldStartupFrames ? 1 : 0;
            case 210:
                return Progress.World.TitlePhase(State.Frame);
            default:
                throw new NotSupportedException($"Unsupported world variable {index}.");
        }
    }
}
