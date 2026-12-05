using Albeoris.Games.FF8.FlArchives.Abstractions;
using Albeoris.Games.FF8.NamedicBin;
using Memoria.FF8.Assets.Localization;

namespace Memoria.FF8.Assets;

public sealed record FieldCatalogEntry(int Id, string Name)
{
    public string? EnglishDisplayName { get; init; }
}

public sealed partial class GameAssets
{
    /// <summary>Returns the installed edition's numbered field map without allocating any scenes.</summary>
    public IReadOnlyList<FieldCatalogEntry> ReadFieldCatalog()
    {
        List<FieldCatalogEntry> catalog = [];
        for (int id = 0; id < fieldNames.Length; id++)
        {
            if (!string.IsNullOrWhiteSpace(fieldNames[id]))
            {
                catalog.Add(new(id, fieldNames[id]));
            }
        }
        return catalog.AsReadOnly();
    }

    /// <summary>Returns installed fields with authoring resources and any English area names assigned by their scripts.</summary>
    public IReadOnlyList<FieldCatalogEntry> ReadEditableFieldCatalog(IProgress<(int Read, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        // The operation offset and instruction pointer are native WORDs.
        const int maximumProgramSize = ushort.MaxValue + (ushort.MaxValue + 1) * sizeof(int);
        cancellationToken.ThrowIfCancellationRequested();
        string[] placeNames = ReadEnglishPlaceNames();
        using IFlArchive outer = archiveSource.OpenArchive("field");
        Dictionary<string, IFlArchiveEntry> members = outer.Entries.ToDictionary(entry => ActorInfoBasename(entry.RelativePath), StringComparer.OrdinalIgnoreCase);
        List<FieldCatalogEntry> catalog = [];
        for (int id = 0; id < fieldNames.Length; id++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (id % 16 == 0)
            {
                progress?.Report((id, fieldNames.Length));
            }
            string name = fieldNames[id];
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }
            using IFlArchive? field = GameArchiveCache.OpenFieldHeader(name, basename => members.GetValueOrDefault(basename));
            if (field is null || GameArchiveCache.FindEntry(field, name + ".jsm") is not { } program || GameArchiveCache.FindEntry(field, name + ".msd") is null || GameArchiveCache.FindEntry(field, name + ".inf") is null || GameArchiveCache.FindEntry(field, name + ".rat") is null || GameArchiveCache.FindEntry(field, name + ".mrt") is null)
            {
                continue;
            }
            string? displayName = placeNames.Length > 0 && program.Size is >= 8 and <= maximumProgramSize ? FieldLocationGraph.ReadDirectDisplayName(GameArchiveCache.ReadEntry(program), placeNames) : null;
            catalog.Add(new(id, name) { EnglishDisplayName = displayName });
        }
        progress?.Report((fieldNames.Length, fieldNames.Length));
        return catalog.AsReadOnly();
    }

    private string[] ReadEnglishPlaceNames()
    {
        if (resources.Source.Language != "en")
        {
            return [];
        }
        try
        {
            return NamedicBin.ReadStrings(Read("menu", "areames.dc1"), NativeTextEncoding.Create("en"));
        }
        catch (FileNotFoundException)
        {
            return [];
        }
    }
}
