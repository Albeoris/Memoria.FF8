using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7WorldResources : IDisposable
{
    private readonly LgpArchive archive;

    private Ff7WorldResources(int world, PcWorldMap map, LgpArchive archive)
    {
        World = world;
        Map = map;
        this.archive = archive;
    }

    public int World { get; }
    public PcWorldMap Map { get; }
    public IReadOnlyList<LgpEntry> Entries => archive.Entries;
    internal LgpArchive Archive => archive;

    public PcWorldEvents ReadEvents()
    {
        return PcWorldEvents.Read(ReadRequired($"wm{World}.ev"));
    }

    public PcWorldFieldTable ReadFieldTable()
    {
        return PcWorldFieldTable.Read(ReadRequired("field.tbl"));
    }

    public static Ff7WorldResources Load(Ff7Installation installation, int world = 0)
    {
        ArgumentNullException.ThrowIfNull(installation);
        Ff7ResourceRole mapRole = world switch
        {
            0 => Ff7ResourceRole.WorldMap0,
            2 => Ff7ResourceRole.WorldMap2,
            3 => Ff7ResourceRole.WorldMap3,
            _ => throw new NotSupportedException("FF7 world resources require an original supported world number.")
        };
        string mapPath = installation.GetRequired(mapRole).Path;
        PcWorldMap map = PcWorldMap.Read(File.ReadAllBytes(mapPath));
        return new(world, map, installation.OpenArchive(Ff7ResourceRole.WorldArchive));
    }

    public Ff7WorldResources ForkReader()
    {
        return new(World, Map, archive.ForkReader());
    }

    public byte[] ReadRequired(string name)
    {
        return archive.ReadEntry(FindRequired(name));
    }

    public PcTexture ReadTexture(string name)
    {
        return archive.ReadTexture(FindRequired(name), name);
    }

    private LgpEntry FindRequired(string name)
    {
        IReadOnlyList<LgpEntry> entries = archive.Find(name);
        if (entries.Count != 1)
        {
            throw new InvalidDataException($"FF7 world resource '{name}' requires exactly one archive member.");
        }
        return entries[0];
    }

    public void Dispose()
    {
        archive.Dispose();
    }
}
