using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private WorldTables? worldTables;
    private int[]? encounterThresholds;

    public int SelectEncounter(WorldEncounter row, int roll)
    {
        if (encounterThresholds == null)
        {
            using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
            using PEReader pe = new(assembly);
            encounterThresholds = ReadEncounterThresholds(new PartyTableReader(pe));
        }
        return row.Select(roll, encounterThresholds);
    }

    private static int[] ReadEncounterThresholds(PartyTableReader reader)
    {
        reader.Open("EventEngine", afterField: "testEventIDs");
        int[] thresholds = reader.ByteMatrix(4, 4);
        reader.Field(ILOpCode.Stsfld, "d");
        return thresholds;
    }

    /// <summary>Loads the map index and localized world event. Geometry is resolved on first access per block.</summary>
    public WorldResources LoadWorld(int eventId = 9000, int disc = 1, int scenario = 0, byte formFlags = 0, ushort specialEncounterFlags = 0)
    {
        if (disc is not (1 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(disc), "The world geometry has disc 1 and disc 4 variants.");
        }
        if (!Catalog.Locations.TryGetValue(eventId, out int location))
        {
            throw new InvalidDataException($"No world messages for map {eventId}.");
        }

        UnityArchive embedded = Archive(Path.Combine(data, "resources.assets"));
        byte[] text = ReadBytes(embedded, $"embeddedasset/text/{Language}/field/{location}.mes");
        byte[] areas = ReadBytes(embedded, $"embeddedasset/text/{Language}/etc/worldloc.mes");
        string[] names = Encoding.UTF8.GetString(areas).Split("[ENDN]", StringSplitOptions.None);
        worldTables ??= ReadWorldTables();
        return new WorldResources(Bundle(3), embedded, disc, eventId, ReadEvent("world", eventId), FieldMessages.Parse(text), names, worldTables, scenario, formFlags, specialEncounterFlags);
    }

    private WorldTables ReadWorldTables()
    {
        using FileStream assembly = File.OpenRead(Path.Combine(data, "Managed", "Assembly-CSharp.dll"));
        using PEReader pe = new(assembly);
        PartyTableReader reader = new(pe);
        reader.Open("ff9", afterField: "w_weatherColor");
        int[] zones = reader.Values();
        reader.Field(ILOpCode.Stsfld, "w_worldAreaZone");
        int[] figures = reader.Values();
        reader.Field(ILOpCode.Stsfld, "w_worldZoneFigure");
        if (zones.Length != 64 || figures.Length != 26 || zones.Any(zone => (uint)zone >= figures.Length - 1))
        {
            throw new InvalidDataException("Invalid world zone table.");
        }

        int[] offsets = new int[figures.Length];
        for (int i = 1; i < offsets.Length; i++)
        {
            offsets[i] = offsets[i - 1] + figures[i - 1] * 2;
        }
        if (offsets[^1] != 254 || zones.Any(zone => offsets[zone] == offsets[zone + 1]))
        {
            throw new InvalidDataException("Invalid world encounter zone bounds.");
        }
        int[] thresholds = encounterThresholds ??= ReadEncounterThresholds(reader);
        reader.Open("ff9", afterField: "kPadPush");
        int[] ground = reader.Values("UInt32");
        reader.Field(ILOpCode.Stsfld, "w_movementGroundStatus");
        int[] water = reader.Values("UInt32");
        reader.Field(ILOpCode.Stsfld, "w_movementWaterStatus");
        WorldLiteralReader motion = new(pe);
        WorldScene scene = ReadWorldScene(motion.OceanPrefab());
        WorldWeather[] weather = motion.Weather().Select(scene.ApplyLights).ToArray();
        return new WorldTables(zones, offsets, thresholds, motion.Controllers(), motion.Actors(), motion.Sink(), Mask(ground), Mask(water), motion.Cameras(), motion.Forms(), weather, motion.Sounds(), motion.Destinations(), motion.Landmarks(reader), motion.Placements(), motion.LandingZones(), motion.Rider(), motion.RayStartOffset(), motion.ScrollRates(), scene);

        static ulong Mask(int[] parts)
        {
            return parts.Length == 2 ? (ulong)(uint)parts[0] << 32 | (uint)parts[1] : throw new InvalidDataException("Invalid world movement flags.");
        }
    }
}

public sealed record WorldSound(int Attributes, IReadOnlyList<int> Ids);

internal sealed record WorldTables(int[] Zones, int[] ZoneOffsets, int[] Thresholds, WorldMotionProfile[] Controllers, WorldActorProfile[] Actors, int[] Sink, ulong Ground, ulong Water, WorldCameraTable Cameras, WorldFormTable Forms, WorldWeather[] Weather, Dictionary<int, WorldSound> Sounds, WorldDestination[][] Destinations, WorldLandmarks Landmarks, WorldPlacement[] Placements, WorldLandingZone[] LandingZones, WorldRider Rider, float RayStartOffset, WorldScrollRates ScrollRates, WorldScene Scene);

public sealed record WorldBlock(WorldBlockPlacement Placement, WorldBlockPrefab Prefab, IReadOnlyList<WorldMesh> FirstForm, IReadOnlyList<WorldMesh> SecondForm)
{
    public int Column => Placement.InitialX;
    public int Row => Placement.InitialY;
    public bool IsSea => Placement.Features.IsSea;
    public bool Switchable => Placement.Features.IsSwitchable;
    public Vector3 Origin => new(Column * WorldGrid.BlockSize, 0, -Row * WorldGrid.BlockSize);
}

public sealed partial class WorldResources
{
    private const string Root = "assets/resources/worldmap/";
    private readonly UnityArchive archive;
    private readonly WorldBlock?[] blocks = new WorldBlock[WorldGrid.Columns * WorldGrid.Rows];
    private WorldBlock? ocean;
    private readonly Dictionary<(long Mesh, long Material, bool Visible), WorldMesh> meshes = [];
    private readonly byte[] map;
    private readonly WorldTables tables;
    private readonly WorldEncounter[] encounters;

    public WorldLandmarks Landmarks => tables.Landmarks;
    public IReadOnlyList<WorldLandingZone> LandingZones => tables.LandingZones;
    public WorldRider Rider => tables.Rider;
    public WorldScene Scene => tables.Scene;
    public float CloudSpeed => tables.ScrollRates.Cloud;
    public WorldProjection Projection => new(Scene.Camera.Near, Scene.Camera.Far);
    public int ActiveForms { get; }
    public bool TwisterActive => Disc == 1 && (ActiveForms & (1 << 5)) == 0;
    public IReadOnlySet<int> AlteredBlocks { get; }
    public IReadOnlyList<WorldMotionProfile> Controllers => tables.Controllers;
    public IReadOnlyList<WorldActorProfile> Actors => tables.Actors;
    public IReadOnlyList<WorldWeather> Weather => tables.Weather;
    public WorldCameraTable Cameras => tables.Cameras;
    public IReadOnlyDictionary<int, WorldSound> Sounds => tables.Sounds;
    public int Disc { get; }
    public int EventId { get; }
    public byte[] Script { get; }
    public IReadOnlyDictionary<int, string> Messages { get; }
    public IReadOnlyList<string> AreaNames { get; }
    public IReadOnlyList<int> Zones { get; }
    public IReadOnlyList<byte> Map => map;

    internal WorldResources(UnityArchive archive, UnityArchive embedded, int disc, int eventId, byte[] script, IReadOnlyDictionary<int, string> messages, string[] names, WorldTables tables, int scenario, byte formFlags, ushort specialEncounterFlags)
    {
        this.archive = archive;
        this.embedded = embedded;
        Disc = disc;
        EventId = eventId;
        Script = script;
        Messages = messages;
        this.tables = tables;
        AlteredBlocks = tables.Forms.Select(disc, scenario, formFlags, out int forms);
        ActiveForms = forms;
        ExpandedMap = scenario >= 5990;
        Destinations = Array.AsReadOnly(tables.Destinations[ExpandedMap ? 1 : 0]);
        if (names.Length < tables.Zones.Length)
        {
            throw new InvalidDataException("Incomplete world area names.");
        }
        AreaNames = Array.AsReadOnly(names[..tables.Zones.Length]);
        Zones = Array.AsReadOnly(tables.Zones);
        byte[] image = ReadDiscImage(mirror: true);
        encounters = WorldEncounter.ReadImage(image, specialEncounterFlags);
        Emitters = WorldEmitter.ReadImage(image);
        TextureAnimations = WorldTextureAnimations.ReadImage(image);
        ModelIndex = new WorldModelIndex(ReadDiscFile(WorldDiscFile.HorizontalIndex), vertical: false);
        map = ReadDiscFile(WorldDiscFile.Map);
        if (map.Length != blocks.Length)
        {
            throw new InvalidDataException("Invalid world map dimensions or block table.");
        }
    }

    public IReadOnlyList<WorldMesh> Layers(WorldBlock block)
    {
        return AlteredBlocks.Contains(block.Row * WorldGrid.Columns + block.Column) ? block.SecondForm : block.FirstForm;
    }

    public bool IsWater(WorldTerrain terrain) => (tables.Water & (1UL << terrain.Topography)) != 0;
    public bool IsGround(WorldTerrain terrain) => (tables.Ground & (1UL << terrain.Topography)) != 0;

    public bool Traversable(WorldMotionProfile controller, WorldTerrain current, WorldTerrain target)
    {
        if (!controller.Supports(target))
        {
            return false;
        }
        if (!controller.CheckCoast)
        {
            return true;
        }

        ulong source = 1UL << current.Topography;
        ulong destination = 1UL << target.Topography;
        return !((tables.Ground & source) != 0 && (tables.Water & destination) != 0 || (tables.Water & source) != 0 && (tables.Ground & destination) != 0);
    }

    public int SurfaceOffset(int actorIndex, WorldTerrain terrain)
    {
        if ((uint)actorIndex >= tables.Actors.Length)
        {
            throw new InvalidDataException($"Invalid world actor profile {actorIndex}.");
        }
        WorldActorProfile actor = tables.Actors[actorIndex];
        if (actor.Controller == 7)
        {
            return -180;
        }
        int column = terrain.Topography switch
        {
            >= 36 and <= 38 => 0,
            >= 53 and <= 57 => terrain.Topography - 52,
            51 => 6,
            48 => 7,
            _ => 8
        };
        int offset = tables.Sink[actor.Slice * 9 + column];
        return offset == 0 ? 0 : 100 - offset;
    }

    public int SelectEncounter(WorldTerrain terrain, bool fog, int roll)
    {
        int zone = Zones[terrain.AreaId];
        int end = tables.ZoneOffsets[zone + 1];
        for (int i = tables.ZoneOffsets[zone]; i < end; i++)
        {
            WorldEncounter row = encounters[i];
            if (row.Topography == terrain.Topography && row.Fog == fog)
            {
                int index = Disc == 4 && i < 100 ? tables.ZoneOffsets[^1] + i : i;
                return encounters[index].Select(roll, tables.Thresholds);
            }
        }

        // The game selects the last row in the zone when no terrain and weather pair matches.
        return encounters[end - 1].Select(roll, tables.Thresholds);
    }

    private UnityObject Asset(string key)
    {
        return archive.Assets.TryGetValue(Root + key, out UnityObject? asset) ? asset : throw new FileNotFoundException($"Missing world map asset '{key}'.");
    }

    public WorldBlock Block(int column, int row)
    {
        if ((uint)column >= WorldGrid.Columns || (uint)row >= WorldGrid.Rows)
        {
            throw new ArgumentOutOfRangeException(nameof(column), $"World block ({column}, {row}) is outside the grid.");
        }
        int index = row * WorldGrid.Columns + column;
        return blocks[index] ??= ReadBlock(column, row, index);
    }

    /// <summary>Ordinary motion casts down from the actor's current height plus the installed clearance.
    /// Omit the height for sky probes such as initial placement, air travel or terrain inspection.</summary>
    public bool TryProject(float x, float z, out WorldLocation location, bool? secondForm = null, bool verifyPlacement = false, bool flying = false, float? actorHeight = null)
    {
        if (actorHeight.HasValue && !float.IsFinite(actorHeight.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(actorHeight));
        }
        float rayOrigin = !flying && actorHeight.HasValue ? actorHeight.Value + tables.RayStartOffset : float.PositiveInfinity;
        Vector2 position = WorldGrid.Wrap(x, z);
        int column = (int)(position.X / WorldGrid.BlockSize);
        int row = (int)(-position.Y / WorldGrid.BlockSize);
        WorldBlock block = Block(column, row);
        IReadOnlyList<WorldMesh> layers = secondForm.HasValue ? secondForm.Value ? block.SecondForm : block.FirstForm : Layers(block);
        for (int i = 0; i < layers.Count; i++)
        {
            WorldMesh mesh = layers[i];
            if (mesh.TryProject(position.X - block.Origin.X, position.Y - block.Origin.Z, out int triangle, out float height, verifyPlacement, flying, rayOrigin))
            {
                location = new WorldLocation(new Vector3(position.X, height, position.Y), mesh.Terrain[triangle], row * WorldGrid.Columns + column, i, triangle);
                return true;
            }
        }
        location = default;
        return false;
    }

    private WorldBlock ReadBlock(int column, int row, int index)
    {
        WorldBlockPlacement placement = Scene.Blocks[index];
        bool sharedSea = placement.Features.IsSea;
        if (sharedSea && ocean != null)
        {
            return ocean with { Placement = placement };
        }
        string path = sharedSea ? Scene.OceanPrefab : $"prefabs/worlddisc{Disc}/r{row}/block[{column}][{row}].prefab";
        UnityObject root = Asset(path);
        UnityGameObject block = archive.ReadGameObject(root);
        UnityObject component = Component(block, 114);
        UnityField tree = archive.ReadTree(component);
        if (Local(tree["m_GameObject"].Reference(), 1) != root || archive.ReadMonoScript(Local(tree["m_Script"].Reference(), 115)).ClassName != "WMBlockPrefab")
        {
            throw new InvalidDataException("Invalid world block prefab component.");
        }

        WorldBlockPrefab prefab = WorldBlockPrefab.Read(tree);
        if (!sharedSea && (prefab.InitialX != column || prefab.InitialY != row || prefab.Number != index))
        {
            throw new InvalidDataException($"Mismatched world block coordinates for block {index}.");
        }
        WorldMesh?[] slots = new WorldMesh?[prefab.Transforms.Count];
        for (int i = 0; i < slots.Length; i++)
        {
            UnityReference slot = prefab.Transforms[i];
            if (slot.IsNull)
            {
                continue;
            }

            UnityTransform transform = archive.ReadTransform(Local(slot, 4));
            if (transform.Local != new UnityLocalTransform(Vector3.Zero, Quaternion.Identity, Vector3.One))
            {
                throw new NotSupportedException("Expected block-local world mesh coordinates.");
            }
            UnityGameObject owner = archive.ReadGameObject(Local(transform.Owner, 1));
            UnityMeshFilter filter = archive.ReadMeshFilter(Component(owner, 33));
            UnityRendererSettings renderer = archive.ReadRenderer(Component(owner, 23)).Settings;
            if (filter.Owner != transform.Owner || renderer.Owner != transform.Owner || renderer.Materials.Count != 1)
            {
                throw new InvalidDataException($"Invalid world mesh components on '{owner.Name}'.");
            }

            UnityObject asset = Local(filter.Mesh, 43);
            UnityObject material = Local(renderer.Materials[0], 21);
            var key = (Mesh: asset.PathId, Material: material.PathId, Visible: owner.Active && renderer.Enabled);
            if (!meshes.TryGetValue(key, out WorldMesh? mesh))
            {
                UnityMesh source = UnityMesh.Read(archive, asset);
                if (source.Submeshes.Count != 1)
                {
                    throw new NotSupportedException($"Expected one triangle list in world mesh '{source.Name}'.");
                }
                mesh = new WorldMesh(source.Name, source.Vertices, source.Uvs, source.Submeshes[0], source.Tangents)
                {
                    Normals = source.Normals,
                    Visible = key.Visible
                };
                meshes.Add(key, mesh);
                materialSources.Add(mesh, material);
            }
            slots[i] = mesh;
        }

        IReadOnlyList<WorldMesh> first = Layers(slots, false);
        IReadOnlyList<WorldMesh> second = placement.Features.IsSwitchable ? Layers(slots, true) : first;
        WorldBlock result = new(placement, prefab, first, second);
        if (sharedSea)
        {
            ocean = result;
        }
        return result;
    }

    private static IReadOnlyList<WorldMesh> Layers(WorldMesh?[] slots, bool second)
    {
        // Objects precede terrain. A block with a second sea set uses independent water surfaces.
        List<WorldMesh> layers = [];
        Add(second ? WorldLayerSlot.ObjectForm2 : WorldLayerSlot.ObjectForm1);
        Add(second ? WorldLayerSlot.TerrainForm2 : WorldLayerSlot.TerrainForm1);
        if (slots[(int)WorldLayerSlot.Sea3_2] != null || slots[(int)WorldLayerSlot.Sea4_2] != null || slots[(int)WorldLayerSlot.Sea5_2] != null)
        {
            Add(second ? WorldLayerSlot.Sea3_2 : WorldLayerSlot.Sea3);
            Add(second ? WorldLayerSlot.Sea4_2 : WorldLayerSlot.Sea4);
            Add(second ? WorldLayerSlot.Sea5_2 : WorldLayerSlot.Sea5);
        }
        else
        {
            for (WorldLayerSlot i = WorldLayerSlot.Beach1; i <= WorldLayerSlot.Sea6; i++)
            {
                Add(i);
            }
            Add(second ? WorldLayerSlot.VolcanoCrater2 : WorldLayerSlot.VolcanoCrater1);
            Add(second ? WorldLayerSlot.VolcanoLava2 : WorldLayerSlot.VolcanoLava1);
        }
        if (layers.Count == 0)
        {
            throw new InvalidDataException("A world block has no collision meshes.");
        }
        return layers.AsReadOnly();

        void Add(WorldLayerSlot slot)
        {
            if (slots[(int)slot] is WorldMesh mesh)
            {
                layers.Add(mesh);
            }
        }
    }

    private UnityObject Component(UnityGameObject gameObject, int classId)
    {
        foreach (UnityComponent component in gameObject.Components)
        {
            if (component.ClassId == classId)
            {
                return Local(component.Object, classId);
            }
        }
        throw new InvalidDataException($"Missing world map component of class {classId}.");
    }
}
