using System.Security.Cryptography;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Assets;

public sealed partial class GameAssets
{
    private readonly Dictionary<int, string> fieldProgramHashes = [];
    private readonly Dictionary<int, string> fieldWalkmeshHashes = [];
    private readonly Dictionary<int, FieldInformation> fieldInformation = [];
    private long fieldResourceHashGeneration = -1;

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

    private string ReadFieldResourceHash(int fieldId, string extension, Dictionary<int, string> hashes)
    {
        RefreshFieldResourceCache();
        if (overrides is null && hashes.TryGetValue(fieldId, out string? cached))
        {
            return cached;
        }
        string name = RequireFieldResourceName(fieldId);
        string hash;
        if (overrides is null)
        {
            using Stream stream = resources.Get(new ResourceKey("field/" + name + "/" + name + extension)).OpenRead();
            hash = Convert.ToHexString(SHA256.HashData(stream));
        }
        else
        {
            hash = Convert.ToHexString(SHA256.HashData(Read($"field/{name}", name + extension)));
        }
        if (overrides is null)
        {
            hashes[fieldId] = hash;
        }
        return hash;
    }

    private void RefreshFieldResourceCache()
    {
        long generation = resources.Generation;
        if (fieldResourceHashGeneration != generation)
        {
            fieldProgramHashes.Clear();
            fieldWalkmeshHashes.Clear();
            fieldInformation.Clear();
            fieldResourceHashGeneration = generation;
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
