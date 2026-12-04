using Memoria.FF8.Assets;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

/// <summary>Loads the shipped spring dependencies declared by Cross-world appearance profiles.</summary>
internal static class CrossWorldSpringPackages
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string Package, string Path), FieldSpringBoneMods> Packages = new();

    internal static FieldModel Apply(Ff8FieldAnatomy anatomy, ModelCatalogEntry entry, FieldModel model)
    {
        if (anatomy.RequiredSpringPackage is not { } package)
        {
            return model;
        }
        string path = $"models/field/main_chr/{anatomy.Library}.springs.glb";
        FieldSpringBoneMods springs = Packages.GetOrAdd((package, path), key => Load(key.Package, key.Path));
        FieldModel result = springs.Apply(entry.Id, model, model);
        if (result.SpringBones.Count == 0)
        {
            throw new InvalidDataException($"Cross-world requires '{package}' to provide springs for '{entry.Id}'.");
        }
        return result;
    }

    private static FieldSpringBoneMods Load(string package, string path)
    {
        byte[] Read()
        {
            using Stream resource = typeof(CrossWorldSpringPackages).Assembly.GetManifestResourceStream($"Memoria.CrossWorld.{package}.{path}")
                ?? throw new InvalidDataException($"Cross-world requires the bundled '{package}' package ({path}).");
            using MemoryStream data = new();
            resource.CopyTo(data);
            return data.ToArray();
        }

        ModFile file = new($"Memoria/{package}", ModFormat.Memoria, path, 0, Read);
        ModCatalogSnapshot catalog = new(0, [], [file]);
        if (!FieldSpringBoneMods.TryPrepare(catalog, out FieldSpringBoneMods springs, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            throw new InvalidDataException($"Cross-world could not load '{package}' ({path}). {diagnostics[0].Message}");
        }
        return springs;
    }
}
