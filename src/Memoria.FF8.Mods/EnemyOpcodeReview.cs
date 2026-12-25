using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Memoria.FF8.Assets;
using Memoria.FF8.Platform;
using Memoria.FF8.Resources;

namespace Memoria.FF8.Mods;

/// <summary>Reviews the effective enemy data once per selection, shared by launcher and game.</summary>
internal sealed class EnemyOpcodeReview(string? gameDirectory, string language, string cacheDirectory)
{
    internal sealed record Match(string File, string? Enemy, int Callback, int Offset);
    private sealed record Entry(string Key, [property: JsonRequired] Match? Hit);
    private readonly string cachePath = Path.Combine(cacheDirectory, "enemy-ai-v1.json");
    private readonly Dictionary<string, (long Length, long Modified, string Digest)> installedFiles = new(StringComparer.Ordinal);
    private Entry[]? entries;

    internal IReadOnlyDictionary<string, string>? Warning(UnusedEnemyOpcode check, IReadOnlyDictionary<string, string> name, ModPackage parent, Lazy<ModCatalogSnapshot> selection)
    {
        string en = name["en"];
        string ru = name.GetValueOrDefault("ru", en);
        string opcode = $"{check.Opcode} (0x{check.Opcode:X2})";
        try
        {
            if (Check(check, parent, selection.Value) is not { } hit)
            {
                return null;
            }
            string enemy = string.IsNullOrWhiteSpace(hit.Enemy) ? hit.File : $"{hit.Enemy} ({hit.File})";
            string[] callbacks = ["initialization", "turn", "counter", "death", "immediate counter"];
            string[] callbacksRu = ["инициализация", "ход", "контратака", "гибель", "немедленная контратака"];
            return new Dictionary<string, string>
            {
                ["en"] = $"{en} is unsupported. Enemy {enemy} can reach opcode {opcode} in AI callback {hit.Callback} ({callbacks[hit.Callback]}), offset +0x{hit.Offset:X}.",
                ["ru"] = $"Патч {ru} не поддерживается. У противника {enemy} достижима команда {opcode} в скрипте ИИ №{hit.Callback} ({callbacksRu[hit.Callback]}), смещение +0x{hit.Offset:X}."
            };
        }
        catch (Exception exception) when (IsInputFailure(exception))
        {
            return new Dictionary<string, string>
            {
                ["en"] = $"{en}: could not check enemy AI for opcode {opcode}. {exception.Message}",
                ["ru"] = $"{ru}. Не удалось проверить скрипты ИИ противников на вызов команды {opcode}. {exception.Message}"
            };
        }
    }

    private Match? Check(UnusedEnemyOpcode check, ModPackage parent, ModCatalogSnapshot selection)
    {
        if (gameDirectory is null)
        {
            throw new InvalidDataException("The selected Classic game directory is unavailable.");
        }
        string key = SelectionKey(gameDirectory, check, parent, selection);
        return GetOrScan(key, () => Scan(gameDirectory, check.Opcode, selection));
    }

    internal string SelectionKey(string directory, UnusedEnemyOpcode check, ModPackage parent, ModCatalogSnapshot selection)
    {
        Dictionary<string, ModPackage> packages = selection.Packages.ToDictionary(package => package.Id, StringComparer.OrdinalIgnoreCase);
        StringBuilder input = new();
        input.Append(check.DocumentSha256).Append('\0').Append(check.Opcode).Append('\0').Append(language).Append('\0');
        input.Append(parent.Id).Append('\0').Append(parent.JunctionMetadata?.Version).Append('\0').Append(parent.JunctionArchiveSha256).Append('\0');
        foreach (string extension in new[] { "fi", "fl", "fs" })
        {
            FileInfo file = new(Path.Combine(directory, "Data", "lang-en", "battle." + extension));
            if (!installedFiles.TryGetValue(file.FullName, out var stamp) || stamp.Length != file.Length || stamp.Modified != file.LastWriteTimeUtc.Ticks)
            {
                // Establish the installed game identity once per runtime. A replacement can preserve size and timestamps.
                using FileStream stream = new(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan);
                stamp = (stream.Length, File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks, Convert.ToHexString(SHA256.HashData(stream)));
                installedFiles[file.FullName] = stamp;
            }
            input.Append(stamp.Digest).Append('\0');
        }
        // Selection order and the actual member matter even when the archive and version stay the same.
        foreach (ModFile file in selection.Files)
        {
            string? archive = file.JunctionMember is null ? null : packages[file.PackageId].JunctionArchiveSha256;
            input.Append(file.PackageId).Append('\0').Append(file.RelativePath).Append('\0').Append(file.JunctionMember).Append('\0').Append(archive ?? file.ContentSha256).Append('\0');
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input.ToString())));
    }

    internal Match? GetOrScan(string key, Func<Match?> scan)
    {
        entries ??= ReadCache();
        if (entries.FirstOrDefault(entry => entry.Key == key) is { } cached)
        {
            return cached.Hit;
        }
        Match? hit = scan();
        entries = [new(key, hit), .. entries.Take(15)];
        try
        {
            AtomicFile.WriteAllBytes(cachePath, JsonSerializer.SerializeToUtf8Bytes(entries));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A read-only catalog still benefits from reuse in this session.
        }
        return hit;
    }

    private Entry[] ReadCache()
    {
        try
        {
            if (new FileInfo(cachePath) is { Exists: true, Length: <= 65536 }
                && JsonSerializer.Deserialize<Entry[]>(File.ReadAllBytes(cachePath)) is { Length: <= 16 } cached
                && cached.All(entry => entry is not null && OfficialModCatalog.IsDigest(entry.Key)
                    && (entry.Hit is null || entry.Hit is { File.Length: 10, Callback: >= 0 and < 5, Offset: >= 0 })))
            {
                return cached;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing or unreadable cache cannot establish the absence of an instruction.
        }
        return [];
    }

    private Match? Scan(string directory, byte opcode, ModCatalogSnapshot selection)
    {
        using ClassicGameDataSource source = new(directory);
        if (!JunctionEncodedResources.TryPrepare(selection, source, language, out IReadOnlyList<EncodedResource> encoded, out IReadOnlyList<ModDiagnostic> diagnostics))
        {
            throw new InvalidDataException(diagnostics.FirstOrDefault()?.Message ?? "Cannot compose enemy DAT resources.");
        }
        ResourceService resources = new(source, language);
        resources.Prepare(null, encodedResources: encoded).Commit();
        using var archive = source.OpenArchive("battle");
        IEnumerable<ResourceKey> originals = archive.Entries.Select(entry => new ResourceKey("battle/" + Path.GetFileName(entry.RelativePath.Replace('\\', '/'))));
        ResourceKey[] enemies = originals.Concat(encoded.Select(item => item.Key)).Where(key => NativeDataResourceFiles.Classify(key) == NativeDataResourceKind.Enemy).Distinct().OrderBy(key => key.Path, StringComparer.Ordinal).ToArray();
        if (enemies.Length == 0)
        {
            throw new InvalidDataException("No enemy data was found in the selected battle archive.");
        }
        string? failure = null;
        foreach (ResourceKey enemy in enemies)
        {
            try
            {
                if (BattleAssets.FindReachableEnemyOpcode(resources.Read(enemy), language, opcode) is { } hit)
                {
                    return new(Path.GetFileName(enemy.Path), hit.EnemyName, hit.Callback, hit.Offset);
                }
            }
            catch (Exception exception) when (IsInputFailure(exception))
            {
                failure ??= $"{enemy.Path}: {exception.Message}";
            }
        }
        if (failure is not null)
        {
            throw new InvalidDataException(failure);
        }
        return null;
    }

    internal static bool IsInputFailure(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException or OverflowException or FormatException;
}
