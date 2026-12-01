using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed class Ff7ChocoboResources : IDisposable
{
    private readonly LgpArchive archive;
    private readonly Ff7Installation installation;
    private readonly Ff7FieldModelLoader models;

    private Ff7ChocoboResources(Ff7Installation installation, LgpArchive archive, PcChocoboCourse course, Ff7ChocoboNativeData native, bool shortCourse)
    {
        this.installation = installation;
        this.archive = archive;
        models = new(archive);
        Course = course;
        Native = native;
        ShortCourse = shortCourse;
    }

    public PcChocoboCourse Course { get; }
    public Ff7ChocoboNativeData Native { get; }
    public bool ShortCourse { get; }

    public static Ff7ChocoboResources Load(Ff7Installation installation, bool shortCourse)
    {
        LgpArchive archive = Open(installation);
        try
        {
            PcChocoboCourse course = LoadCourse(archive, shortCourse);
            return new(installation, archive, course, Ff7PcExecutableData.LoadChocoboData(installation, archive), shortCourse);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    public static PcChocoboCourse LoadCourse(Ff7Installation installation, bool shortCourse)
    {
        using LgpArchive archive = Open(installation);
        return LoadCourse(archive, shortCourse);
    }

    private static PcChocoboCourse LoadCourse(LgpArchive archive, bool shortCourse)
    {
        IReadOnlyList<LgpEntry> entries = archive.Find("chocobo.wat");
        if (entries.Count != 1)
        {
            throw new InvalidDataException("The FFVII Chocobo course requires one unambiguous chocobo.wat member.");
        }
        return PcChocoboCourse.Read(archive.ReadEntry(entries[0]), shortCourse);
    }

    public Ff7ChocoboHudData ReadHud() => Ff7PcExecutableData.LoadChocoboHudData(installation);

    public PcTexture ReadTexture(string name) => PcTexture.Read(archive.ReadEntry(archive.Find(name).Single()));

    public Ff7FieldModelResources ReadModel(PcFieldModelDescriptor descriptor) => models.Load(descriptor);

    public void Dispose() => archive.Dispose();

    public static LgpArchive Open(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string name = installation.Language switch
        {
            "en" => "chocobo.lgp",
            "de" => "gchocobo.lgp",
            "fr" => "fchocobo.lgp",
            "es" => "schocobo.lgp",
            _ => throw new NotSupportedException($"FFVII Chocobo archive for language '{installation.Language}' is unsupported.")
        };
        return LgpArchive.Open(Path.Combine(installation.DataDirectory, "minigame", name));
    }
}
