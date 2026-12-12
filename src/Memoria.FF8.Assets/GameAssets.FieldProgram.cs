using System.Security.Cryptography;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private sealed record FieldResourceHash(long Revision, string Format, string Provenance, string Hash);
    private readonly Dictionary<int, FieldResourceHash> fieldProgramHashes = [];
    private readonly Dictionary<int, FieldResourceHash> fieldWalkmeshHashes = [];
    private readonly Dictionary<int, FieldInformation> fieldInformation = [];
    private long fieldResourceHashGeneration = -1;
    private long fieldInformationGeneration = -1;

    public byte[] ReadFieldProgram(int fieldId)
    {
        string name = RequireFieldResourceName(fieldId);
        return Read($"field/{name}", name + ".jsm");
    }

    public string ReadFieldProgramHash(int fieldId)
    {
        return ReadFieldResourceHash(fieldId, ".jsm", fieldProgramHashes);
    }

    public string ReadFieldWalkmeshHash(int fieldId)
    {
        return ReadFieldResourceHash(fieldId, ".id", fieldWalkmeshHashes);
    }

    public FieldInformation ReadFieldInformation(int fieldId)
    {
        RefreshFieldResourceCache();
        if (!fieldInformation.TryGetValue(fieldId, out FieldInformation? information))
        {
            string name = RequireFieldResourceName(fieldId);
            information = FieldInformation.Read(Read($"field/{name}", name + ".inf"));
            fieldInformation.Add(fieldId, information);
        }
        return information;
    }

    private string ReadFieldResourceHash(int fieldId, string extension, Dictionary<int, FieldResourceHash> hashes)
    {
        RefreshFieldResourceCache();
        string name = RequireFieldResourceName(fieldId);
        if (overrides is not null)
        {
            // This seam has no version contract; each request must observe its current bytes.
            return Convert.ToHexString(SHA256.HashData(Read($"field/{name}", name + extension)));
        }
        ResourceContent selected = resources.Get(new ResourceKey("field/" + name + "/" + name + extension));
        if (hashes.TryGetValue(fieldId, out FieldResourceHash? cached) && cached.Revision == selected.Revision && cached.Format == selected.Format && cached.Provenance == selected.Provenance)
        {
            return cached.Hash;
        }
        using Stream stream = selected.OpenRead();
        string hash = Convert.ToHexString(SHA256.HashData(stream));
        hashes[fieldId] = new(selected.Revision, selected.Format, selected.Provenance, hash);
        return hash;
    }

    private void RefreshFieldResourceCache()
    {
        long catalogGeneration = resources.CatalogGeneration;
        if (fieldResourceHashGeneration != catalogGeneration)
        {
            fieldProgramHashes.Clear();
            fieldWalkmeshHashes.Clear();
            fieldResourceHashGeneration = catalogGeneration;
        }
        long generation = resources.Generation;
        if (fieldInformationGeneration != generation)
        {
            fieldInformation.Clear();
            fieldInformationGeneration = generation;
        }
    }

    private string RequireFieldResourceName(int fieldId)
    {
        if ((uint)fieldId >= fieldNames.Length || string.IsNullOrWhiteSpace(fieldNames[fieldId]))
        {
            throw new ArgumentOutOfRangeException(nameof(fieldId));
        }
        return fieldNames[fieldId];
    }
}
