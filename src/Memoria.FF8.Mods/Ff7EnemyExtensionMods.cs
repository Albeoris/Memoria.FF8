using Memoria.FF7.Runtime;

namespace Memoria.FF8.Mods;

public static class Ff7EnemyExtensionMods
{
    public const string PayloadDirectory = "ff7/gameplay/enemy-extensions/";
    public const string GuestBalancePath = "ff7/gameplay/guest-balance.json";

    public static bool TryPrepare(ModCatalogSnapshot catalog, out Ff7EnemyExtensionCatalog result, out Ff7GuestBalance? balance, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        balance = null;
        if (!TryPrepare(catalog, out result, out diagnostics))
        {
            return false;
        }
        IReadOnlyList<ModFile> files = catalog.FindAll(ModFormat.Memoria, GuestBalancePath);
        if (files.Count == 0)
        {
            return true;
        }
        ModFile source = files[0];
        try
        {
            List<Ff7GuestBalanceDocument> documents = [];
            foreach (ModFile file in files)
            {
                source = file;
                documents.Add(Ff7GuestBalanceDocument.Read(file));
            }
            source = files[0];
            balance = Ff7GuestBalanceDocument.Compose(documents);
            return true;
        }
        catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            diagnostics = [new("Memoria.InvalidFf7GuestBalance", exception.Message, source.PackageId, source.RelativePath)];
            result = Ff7EnemyExtensionCatalog.Empty;
            return false;
        }
    }

    public static bool TryPrepare(ModCatalogSnapshot catalog, out Ff7EnemyExtensionCatalog result, out IReadOnlyList<ModDiagnostic> diagnostics)
    {
        List<Ff7EnemyExtensionDocument> documents = [];
        Dictionary<string, Dictionary<short, string>> guestApWriters = new(StringComparer.OrdinalIgnoreCase);
        List<ModDiagnostic> errors = [];
        foreach (ModFile file in catalog.Files.Where(f => f.Format == ModFormat.Memoria && f.RelativePath.StartsWith(PayloadDirectory, StringComparison.OrdinalIgnoreCase) && f.RelativePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                Ff7EnemyExtensionDocument document = Ff7EnemyExtensionDocument.Parse(new System.Text.UTF8Encoding(false, true).GetString(file.ReadBytes()).TrimStart('\uFEFF'));
                // Guest AP follows package priority, but files in one package have equal priority.
                if (!guestApWriters.TryGetValue(file.PackageId, out var writers))
                {
                    writers = [];
                    guestApWriters.Add(file.PackageId, writers);
                }
                foreach (Ff7EnemyExtensionDelta enemy in document.Enemies)
                {
                    if (enemy.Ff8AbilityPoints is not null && !writers.TryAdd(enemy.EnemyId, document.DocumentId))
                    {
                        errors.Add(new("Memoria.ConflictingFf7EnemyExtension", $"Conflicting ff8AbilityPoints for enemy {enemy.EnemyId}: {writers[enemy.EnemyId]} and {document.DocumentId}.", file.PackageId, file.RelativePath));
                    }
                }
                documents.Add(document);
            }
            catch (Exception exception) when (exception is System.Text.Json.JsonException or InvalidDataException or IOException or ArgumentException)
            {
                errors.Add(new("Memoria.InvalidFf7EnemyExtension", exception.Message, file.PackageId, file.RelativePath));
            }
        }
        try
        {
            result = errors.Count == 0 ? new(documents) : Ff7EnemyExtensionCatalog.Empty;
        }
        catch (InvalidDataException exception)
        {
            errors.Add(new("Memoria.ConflictingFf7EnemyExtension", exception.Message));
            result = Ff7EnemyExtensionCatalog.Empty;
        }
        diagnostics = errors.AsReadOnly();
        return errors.Count == 0;
    }
}
