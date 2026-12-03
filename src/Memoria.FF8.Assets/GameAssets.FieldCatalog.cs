namespace Memoria.FF8.Assets;

public sealed record FieldCatalogEntry(int Id, string Name);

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
}
