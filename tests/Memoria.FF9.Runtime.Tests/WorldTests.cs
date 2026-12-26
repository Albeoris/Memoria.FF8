using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF9.Events;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;

namespace Memoria.FF9.Runtime.Tests;

public static class WorldTests
{
    public static void Run(string? gameRoot)
    {
        TestTerrain();
        if (gameRoot is not null)
        {
            using Ff9Resources resources = new(gameRoot);
            WorldResources world = resources.LoadWorld();
            TestGrid(world, 268975);
            TestEntry(world);
            TestGrid(resources.LoadWorld(9000, 4), 270119);
            TestSession(resources);
        }
    }

    private static void TestTerrain()
    {
        WorldTerrain code = new(0xC52B);
        Require(code is { EventId: 3, AreaId: 5, Topography: 10, Flags: 3, Walkable: true }, "polygon components");
        Require(!new WorldTerrain(0x00E4).Walkable, "sea topography");
        Require(WorldGrid.Wrap(-1, 1) == new Vector2(1535, -1279) && WorldGrid.Wrap(1536, -1280) == Vector2.Zero, "seam wrapping");

        Vector3[] vertices = [new(0, 1, 0), new(4, 5, 0), new(0, 1, -4)];
        Vector4[] tangents = [new(4078, 0, 0, 0), new(0xC52B, 0, 0, 0), Vector4.Zero];
        WorldMesh mesh = new("plane", vertices, new Vector2[3], [0, 1, 2, 1, 2, 0], tangents);
        Require(mesh.Terrain[1] == code && mesh.TryProject(1, -1, out int index, out float y) && index == 1 && y == 2, "first indexed tangent, collision mask and interpolation");
        Require(mesh.TryProject(1, -1, out index, out y, verifyPlacement: true) && index == 0 && y == 2, "placement mask");
        Require(!mesh.TryProject(3, -3, out _, out _), "triangle boundary");
        WorldMesh underside = new("underside", vertices, new Vector2[3], [1, 0, 2], tangents);
        Require(!underside.TryProject(1, -1, out _, out _) && underside.TryProject(1, -1, out _, out _, verifyPlacement: true), "surface orientation");
        tangents[0].X = 0.5f;
        try
        {
            _ = new WorldMesh("malformed", vertices, new Vector2[3], [0, 1, 2], tangents);
            throw new InvalidOperationException("Accepted a fractional terrain code.");
        }
        catch (InvalidDataException)
        {
        }

        byte[] globals = new byte[2048];
        globals[64] = 7;
        globals[66] = 1;
        globals[67] = 255;
        globals[68] = 255;
        globals[71] = 255;
        globals[72] = 201;
        Require(WorldEntry.FromGlobals(globals) == new WorldEntry(65543, -1, -65536, 201), "signed world entry globals");
    }

    private static void TestGrid(WorldResources world, int expectedTriangles)
    {
        int triangles = 0;
        int sea = 0;
        int switchable = 0;
        HashSet<int> areas = [];
        for (int row = 0; row < WorldGrid.Rows; row++)
        {
            for (int column = 0; column < WorldGrid.Columns; column++)
            {
                WorldBlock block = world.Block(column, row);
                if (block.IsSea)
                {
                    sea++;
                }
                if (block.Switchable)
                {
                    switchable++;
                }
                foreach (WorldMesh layer in block.FirstForm)
                {
                    triangles += layer.Terrain.Length;
                    foreach (WorldTerrain surface in layer.Terrain)
                    {
                        areas.Add(surface.AreaId);
                    }
                }
                Require(world.TryProject(block.Origin.X + 32, block.Origin.Z - 32, out WorldLocation hit) && hit.BlockIndex == row * WorldGrid.Columns + column, "block center projection");
            }
        }
        Require(triangles == expectedTriangles && areas.Count == 64 && switchable == 26 && sea == 205 && world.Map.Count == 480, $"disc {world.Disc} world geometry");
    }

    private static void TestEntry(WorldResources world)
    {
        Require(world.Zones.Count == 64 && world.AreaNames.Count == 64 && world.Zones[0] == 0 && world.Zones[2] == 1, "zone and area tables");
        Require(world.SelectEncounter(new WorldTerrain(0), true, 0) == 358 && world.SelectEncounter(new WorldTerrain(0), true, 255) == 362 && world.SelectEncounter(new WorldTerrain(0), false, 0) == 360, "terrain, fog and weighted encounter tables");
        Require(world.TryProject(453, -75, out WorldLocation first) && first.Terrain.Code == 0x00E8, "default form");
        Require(world.TryProject(453, -75, out WorldLocation second, secondForm: true) && second.Terrain.Code == 0x386C, "alternate form");
        Require(!world.TryLand(new WorldEntry(0, 0, 0, 0), out _), "on-foot landing at sea");

        WorldEntry forest = new(311341, -864, -191812, 28);
        Require(world.TryLand(forest, out WorldLocation landing) && landing is { BlockIndex: 283, CellX: 38, CellY: 23, EventTag: 0 } && Math.Abs(landing.Position.Y * WorldGrid.FixedPointScale + forest.Y) < 1, "Evil Forest landing");
        Require(world.TryLand(new WorldEntry(306800, -737, -203454, 132), out WorldLocation cave) && cave is { BlockIndex: 306, CellX: 37, CellY: 24, EventTag: 0 }, "Ice Cavern landing");
        Require(world.TryProject(1215, -747, out WorldLocation west) && west.EventTag == 0x9795, "west entrance cell");
        Require(world.TryProject(1219, -749, out WorldLocation east) && east.EventTag == 0x9799, "east entrance cell");
        Require(world.TryProject(1198, -795, out WorldLocation ice) && ice.EventTag == 0x9895, "Ice Cavern entrance");

        EventMachine machine = new(EventProgram.Parse(world.Script), new InitializationHost(), new byte[2048]);
        machine.Tick();
        EventObject root = machine.Find(0)!;
        Require(root.HasTag(west.EventTag) && root.HasTag(ice.EventTag), "installed world transfer functions");
        Require(!landing.RequestEvent(machine) && east.RequestEvent(machine) && root.Tag == east.EventTag && root.Level == 1, "cell event dispatch");
        Require(!ice.RequestEvent(machine), "running transfer priority");
    }

    private static void TestSession(Ff9Resources resources)
    {
        // Start an isolated field initializer with the scenario active immediately before the first crossing.
        byte[] globals = new byte[2048];
        BinaryPrimitives.WriteUInt16LittleEndian(globals, 2400);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Random.State = 8638558553614062452UL;
        FieldState field = new() { Map = 262 };
        EventMachine machine = new(EventProgram.Parse(resources.ReadEvent("field", field.Map)), new InitializationHost(), globals);
        machine.BindParty(progress.Party.Slots);
        var snapshot = new { Version = 1, resources.Language, Progress = progress, Field = field, Machine = machine.Capture() };
        Ff9Session session = Ff9Session.Restore(resources, JsonSerializer.SerializeToUtf8Bytes(snapshot, new JsonSerializerOptions { IncludeFields = true }));
        for (int i = 0; i < 180 && session.World == null; i++)
        {
            session.Tick(Aim(session, 1130, 2900));
        }

        Require(session.World?.EventId == 9000 && session.State.Frame == 0, "walk out of the field into the installed world event");
        Require(WorldEntry.FromGlobals(session.Machine.Globals) == new WorldEntry(311341, -864, -191812, 28), "script-authored landing coordinates");
        session = Ff9Session.Restore(resources, session.Capture());
        Advance(session, game => game.State.Dialogs.ContainsKey(3), 24);
        Require(session.State.Dialogs[3].TextId == 70 && !session.State.UserControl && session.Machine.ControlId == 11, "first-visit navigation guide");
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Advance(session, game => game.State.UserControl && game.State.Dialogs.Count == 0, 12);
        Require(BinaryPrimitives.ReadUInt16LittleEndian(session.Machine.Globals) == 2411 && session.WorldPosition?.BlockIndex == 283, "continuation after the guide");
        byte[] ready = session.Capture();

        // The script checks the title phase before reporting the blocked forest entrance.
        Ff9Session forest = Ff9Session.Restore(resources, ready);
        Advance(forest, game => game.State.Frame >= 210, 330);
        byte[] afterTitle = forest.Capture();
        for (int i = 0; i < 16 && !forest.State.Dialogs.ContainsKey(6); i++)
        {
            forest.Tick(new FieldInput(0, 0, 1));
        }
        Require(forest.State.Dialogs.GetValueOrDefault(6)?.TextId == 82 && forest.State.UserControl, "petrified forest entrance");

        for (int i = 0; i < 230 && !session.State.Dialogs.ContainsKey(7); i++)
        {
            if (i == 47)
            {
                Ff9Session resumed = Ff9Session.Restore(resources, session.Capture());
                FieldInput step = Aim(session, 306700, -203720);
                session.Tick(step);
                resumed.Tick(step);
                Require(resumed.Capture().AsSpan().SequenceEqual(session.Capture()), "movement and script clock after restore");
                session = resumed;
                continue;
            }
            session.Tick(Aim(session, 306700, -203720));
        }
        Require(session.WorldPosition?.EventTag == 0x9895 && session.State.Dialogs.GetValueOrDefault(7)?.TextId == 40, "walk to the Ice Cavern prompt");
        session = Ff9Session.Restore(resources, session.Capture());
        session.Tick(new FieldInput(Ff9Session.ConfirmButton));
        Advance(session, game => game.World == null, 64);
        Require(session.State.Map == 300 && session.Progress.World == null && session.State.Frame == 0, "world script chose the Ice Cavern field");
        Advance(session, game => game.Machine.ControlId != 0, 8);
        Require(session.State.Actors[session.Machine.ControlId].Model >= 0, "destination field initialized the player");

        // A separate continuation after the title exercises the distance counter and a seeded encounter.
        Ff9Session walk = Ff9Session.Restore(resources, afterTitle);
        for (int i = 0; i < 64 && walk.Battle == null; i++)
        {
            walk.Tick(Aim(walk, 306700, -203720));
        }
        Require(walk.Battle?.Resources.Id == 358 && walk.Progress.World?.LastEncounter == 358, "world encounter selected from the current terrain");
        walk.Tick();
        Require(walk.Battle?.Resources.Scene.Monsters.Count > 0, "installed encounter initialized");
    }

    private static FieldInput Aim(Ff9Session game, int x, int z)
    {
        Vector3 position = game.State.Actors[game.Machine.ControlId].Position;
        return new FieldInput(0, x - (int)position.X, z - (int)position.Z);
    }

    private static void Advance(Ff9Session game, Func<Ff9Session, bool> condition, int limit)
    {
        for (int i = 0; i < limit && !condition(game); i++)
        {
            game.Tick();
        }
        Require(condition(game), $"event progression on map {game.State.Map}, frame {game.State.Frame}");
    }

    private sealed class InitializationHost : IEventHost
    {
        public EventResult Execute(EventObject actor, int opcode, EventArguments args)
        {
            if (opcode != 0xC4)
            {
                throw new NotSupportedException($"Unexpected world initializer opcode {opcode:X}.");
            }

            _ = args.Byte();
            _ = args.Int16();
            return EventResult.Continue;
        }

        public int Evaluate(EventObject actor, int operation, int[] operands) => throw new NotSupportedException();
        public int ReadSystem(int index) => throw new NotSupportedException();
        public int ReadObject(int id, int property) => throw new NotSupportedException();
    }

    private static void Require(bool condition, string name)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"World check failed for {name}.");
        }
    }
}
