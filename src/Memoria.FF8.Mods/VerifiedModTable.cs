using System.Security.Cryptography;

namespace Memoria.FF8.Mods;

internal static class VerifiedModTable
{
    internal static void ValidateCsvReference(string path, string digest)
    {
        if (!CompatibilityPackages.IsLogicalPath(path) || !path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || !OfficialModCatalog.IsDigest(digest))
        {
            throw new InvalidDataException("The selected table requires a relative CSV path and its SHA-256.");
        }
    }

    internal static byte[] ReadCsv(ModCatalogSnapshot catalog, ModFile owner, string path, string digest, int maximumBytes)
    {
        ValidateCsvReference(path, digest);
        return ReadSource(catalog, owner, path, digest, maximumBytes);
    }

    internal static byte[] ReadSource(ModCatalogSnapshot catalog, ModFile owner, string path, string digest, int maximumBytes)
    {
        if (!CompatibilityPackages.IsLogicalPath(path) || !OfficialModCatalog.IsDigest(digest))
        {
            throw new InvalidDataException("The selected source requires a package-relative path and its SHA-256.");
        }
        ModFormat format = owner.CompatibilityDescriptor is null ? ModFormat.Memoria : ModFormat.Junction;
        ModFile? source = catalog.FindAll(format, path).FirstOrDefault(candidate => candidate.PackageId.Equals(owner.PackageId, StringComparison.OrdinalIgnoreCase));
        if (source is null)
        {
            throw new InvalidDataException($"Table '{path}' is missing from the selected package.");
        }
        byte[] data = ReadBounded(source, maximumBytes);
        if (!Convert.ToHexString(SHA256.HashData(data)).Equals(digest, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Table '{path}' differs from its declared input.");
        }
        return data;
    }

    internal static byte[] ReadBounded(ModFile file, int maximumBytes)
    {
        if (file.ContentStamp is { } stamp && stamp.Length > maximumBytes)
        {
            throw new InvalidDataException($"Table '{file.RelativePath}' exceeds its size limit.");
        }
        using MemoryStream data = new(new byte[maximumBytes]);
        data.SetLength(0);
        try
        {
            file.CopyTo(data);
        }
        catch (NotSupportedException exception)
        {
            throw new InvalidDataException($"Could not read '{file.RelativePath}' within its size limit.", exception);
        }
        return data.ToArray();
    }
}
