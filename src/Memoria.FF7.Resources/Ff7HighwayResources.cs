using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7HighwayResources : IDisposable
{
    private readonly LgpArchive archive;

    private Ff7HighwayResources(LgpArchive archive) => this.archive = archive;

    public static Ff7HighwayResources OpenSelection(Ff7Installation installation) => new(Open(installation));

    public PcHighwayCourse ReadCourse(bool arcade) => PcHighwayCourse.Read(ReadMember(archive, "aaaa.adr"), ReadMember(archive, "baaa.bin"), arcade);

    public PcTexture ReadTexture(string name) => PcTexture.Read(archive.ReadEntry(archive.Find(name).Single()));

    public Ff7FieldModelResources ReadModel(PcFieldModelDescriptor descriptor) => Ff7FieldModelResources.Load(archive, descriptor);

    public void Dispose() => archive.Dispose();

    public static PcHighwayCourse Load(Ff7Installation installation, bool arcade)
    {
        using Ff7HighwayResources resources = OpenSelection(installation);
        return resources.ReadCourse(arcade);
    }

    public static LgpArchive Open(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string archiveName = installation.Language switch
        {
            "en" or "ja" => "high-us.lgp",
            "de" => "high-ge.lgp",
            "fr" => "high-fr.lgp",
            "es" => "high-sp.lgp",
            _ => throw new NotSupportedException($"FFVII highway archive for language '{installation.Language}' is unsupported.")
        };
        return LgpArchive.Open(Path.Combine(installation.DataDirectory, "minigame", archiveName));
    }

    private static byte[] ReadMember(LgpArchive archive, string name)
    {
        IReadOnlyList<LgpEntry> members = archive.Find(name);
        if (members.Count != 1)
        {
            throw new InvalidDataException($"The FFVII highway member '{name}' resolves to {members.Count} entries.");
        }
        return archive.ReadEntry(members[0]);
    }
}
