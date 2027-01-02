using System.Text;
using System.Text.Json;

namespace Memoria.FF8.Mods;

public sealed record GuardianRosterPackage(ModPackage Package, GuardianRosterDocument Document, string Revision);

/// <summary>Publishes a disabled project or edits just its roster after verifying the loaded revision.</summary>
public static class GuardianRosterPackageStore
{
    public static string PlannedPackageDirectory(string modsRoot, Guid key)
    {
        return Path.Combine(Path.GetFullPath(modsRoot), "Memoria", "guardians-" + key.ToString("N")[..12]);
    }

    public static GuardianRosterPackage Open(ModPackage package)
    {
        if (package.Format != ModFormat.Memoria)
        {
            throw new InvalidDataException("A Guardian Force roster requires a Memoria package.");
        }
        string path = Path.Combine(package.RootDirectory, GuardianRosterDocument.PayloadPath);
        FieldLightingPackageStore.RejectLinks(path);
        if (new FileInfo(path).Length > GuardianRosterDocument.MaximumSize)
        {
            throw new InvalidDataException("Guardian Force definitions exceed the document size limit.");
        }
        byte[] bytes = File.ReadAllBytes(path);
        return new(package, GuardianRosterDocument.Parse(new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF')), GuardianForceAbilityPackageStore.Revision(bytes));
    }

    public static GuardianRosterPackage Create(string modsRoot, string name, Guid key, GuardianRosterDocument document)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 128 || name.Any(char.IsControl))
        {
            throw new InvalidDataException("Enter a readable mod name of 1–128 characters.");
        }
        byte[] bytes = Encode(document);
        string destination = PlannedPackageDirectory(modsRoot, key);
        string id = Path.GetFileName(destination);
        string staging = Path.Combine(Path.GetFullPath(modsRoot), "." + id + "-" + Guid.NewGuid().ToString("N") + ".tmp");
        FieldLightingPackageStore.RejectLinks(destination);
        try
        {
            string path = Path.Combine(staging, GuardianRosterDocument.PayloadPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            File.WriteAllText(Path.Combine(staging, "mod.ini"), "[Mod]\nenabled=0\n");
            string descriptorPath = Path.Combine(staging, NativeModDescriptor.FileName);
            File.WriteAllBytes(descriptorPath, JsonSerializer.SerializeToUtf8Bytes(new { id, name, package = "Guardian Forces", description = new Dictionary<string, string> { ["en"] = "Custom Guardian Forces, summon effects and abilities." } }));
            NativeModDescriptor descriptor = NativeModDescriptor.Read(descriptorPath);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(staging, destination);
            ModPackage package = new(descriptor.RuntimePackageId, name, ModFormat.Memoria, false, false, ModEffectiveStatus.Disabled, destination) { Descriptor = descriptor };
            return new(package, document, GuardianForceAbilityPackageStore.Revision(bytes));
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    public static GuardianRosterPackage Save(string modsRoot, GuardianRosterPackage original, GuardianRosterDocument document, IReadOnlyList<ModPackage> installed)
    {
        ModPackage package = original.Package;
        if (package.IsBundled || package.Official is not null || package.Format != ModFormat.Memoria)
        {
            throw new InvalidOperationException("Make a custom package to edit these Guardian Forces.");
        }
        byte[] bytes = Encode(document);
        GuardianForceAbilityPackageStore.WritePayload(modsRoot, package.RootDirectory, GuardianRosterDocument.PayloadPath, bytes, original.Revision, installed);
        return original with { Document = document, Revision = GuardianForceAbilityPackageStore.Revision(bytes) };
    }

    private static byte[] Encode(GuardianRosterDocument document)
    {
        string json = document.ToJson();
        GuardianRosterDocument.Parse(json);
        return Encoding.UTF8.GetBytes(json);
    }
}
