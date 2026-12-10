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
        Presentation = new(this, course, native.LongPresentation, native.ShortPresentation, shortCourse);
    }

    public PcChocoboCourse Course { get; }
    public Ff7ChocoboPresentationResources Presentation { get; }

    public static Ff7ChocoboResources Load(Ff7Installation installation, bool shortCourse, out Ff7ChocoboNativeData native)
    {
        LgpArchive archive = Open(installation);
        try
        {
            PcChocoboCourse course = LoadCourse(archive, shortCourse);
            native = Ff7PcExecutableData.LoadChocoboData(installation, archive);
            return new(installation, archive, course, native, shortCourse);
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

    internal Ff7ChocoboHudData ReadHud()
    {
        ObjectDisposedException.ThrowIf(archive.IsDisposed, this);
        return Ff7PcExecutableData.LoadChocoboHudData(installation);
    }

    internal PcTexture ReadTexture(string name) => PcTexture.Read(archive.ReadEntry(archive.Find(name).Single()));

    internal Ff7FieldModelResources ReadModel(PcFieldModelDescriptor descriptor) => models.Load(descriptor);

    public void Dispose()
    {
        archive.Dispose();
        models.Clear();
    }

    public static LgpArchive Open(Ff7Installation installation)
    {
        ArgumentNullException.ThrowIfNull(installation);
        string name = installation.Language switch
        {
            "en" or "ja" => "chocobo.lgp",
            "de" => "gchocobo.lgp",
            "fr" => "fchocobo.lgp",
            "es" => "schocobo.lgp",
            _ => throw new NotSupportedException($"FFVII Chocobo archive for language '{installation.Language}' is unsupported.")
        };
        return LgpArchive.Open(Path.Combine(installation.DataDirectory, "minigame", name));
    }
}

/// <summary>Read-only access to the original resources of one active race.</summary>
public sealed class Ff7ChocoboPresentationResources
{
    private readonly Ff7ChocoboResources owner;

    internal Ff7ChocoboPresentationResources(Ff7ChocoboResources owner, PcChocoboCourse course, Ff7ChocoboPresentationData longPresentation, Ff7ChocoboPresentationData shortPresentation, bool shortCourse)
    {
        this.owner = owner;
        Course = course;
        LongPresentation = longPresentation;
        ShortPresentation = shortPresentation;
        ShortCourse = shortCourse;
    }

    public PcChocoboCourse Course { get; }
    public Ff7ChocoboPresentationData LongPresentation { get; }
    public Ff7ChocoboPresentationData ShortPresentation { get; }
    public bool ShortCourse { get; }
    public Ff7ChocoboHudData ReadHud() => owner.ReadHud();
    public PcTexture ReadTexture(string name) => owner.ReadTexture(name);
    public Ff7FieldModelResources ReadModel(PcFieldModelDescriptor descriptor) => owner.ReadModel(descriptor);
}
