using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Memoria.FF8;
using Memoria.FF8.Mods;
using Memoria.FF8.Platform;
using Memoria.FF8.Platform.FieldEditing;
using Memoria.Launcher;

namespace Memoria.FieldEditor;

internal sealed record EditorTestProfile(Guid Id, string Name, int? FieldId = null, string? SnapshotPath = null, FieldEditorTestState? State = null, bool FreshEntry = false)
{
    public override string ToString() => Name;

    public static IReadOnlyList<EditorDependency> Unspecified(IReadOnlyList<EditorDependency> dependencies, EditorTestProfile? profile)
    {
        if (profile?.SnapshotPath is not null)
        {
            return dependencies.Where(dependency => dependency.Source is "dynamic-request" or "dynamic-party").ToArray();
        }
        FieldEditorTestState? state = profile?.State;
        return dependencies.Where(dependency => dependency.Source switch
        {
            "party" or "dynamic-party" => state?.Party is null,
            "memory" => !Enumerable.Range(dependency.Address, dependency.Width).All(HasByte),
            _ => true
        }).ToArray();

        bool HasByte(int address)
        {
            return address is 256 or 257 && state?.Story is not null || state?.Bytes?.ContainsKey(address) == true || state?.Words?.ContainsKey(address) == true || state?.Words?.ContainsKey(address - 1) == true || state?.Dwords is { } dwords && Enumerable.Range(address - 3, 4).Any(dwords.ContainsKey);
        }
    }
}

internal sealed class EditorProfiles
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private readonly string path;

    public EditorProfiles(string root)
    {
        path = DistributionPaths.GetFullPath(Path.Combine(root, "field-editor", "test-profiles.json"));
        RecentFields = new(root);
    }

    public EditorRecentFields RecentFields { get; }

    public IReadOnlyList<EditorTestProfile> Load()
    {
        try
        {
            EditorFile.RequireRegularAncestors(Path.GetDirectoryName(path)!);
            EditorFile.RequireRegularFile(path);
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            EditorTestProfile[] profiles = JsonSerializer.Deserialize<EditorTestProfile[]>(stream, JsonOptions) ?? throw new InvalidDataException("The field editor profiles file is empty.");
            Validate(profiles);
            return profiles;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidDataException($"Unable to read test profiles at '{path}'. {exception.Message}", exception);
        }
    }

    public IReadOnlyList<EditorTestProfile> Save(EditorTestProfile profile, EditorTestProfile? expected = null)
    {
        Validate([profile]);
        using FileStream lease = LockProfiles();
        IReadOnlyList<EditorTestProfile> current = Load();
        EditorTestProfile? previous = current.SingleOrDefault(item => item.Id == profile.Id);
        if (!JsonSerializer.SerializeToUtf8Bytes(previous, JsonOptions).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(expected, JsonOptions)))
        {
            throw new IOException($"Test profile '{expected?.Name ?? profile.Name}' changed on disk. Reopen the editor before editing this profile. No changes were written to '{path}'.");
        }
        EditorTestProfile[] updated = current.Where(item => item.Id != profile.Id).Append(profile).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        EditorFile.Write(path, JsonSerializer.SerializeToUtf8Bytes(updated, JsonOptions), overwrite: true);
        return updated;
    }

    private FileStream LockProfiles()
    {
        string directory = Path.GetDirectoryName(path)!;
        EditorFile.RequireRegularAncestors(directory);
        Directory.CreateDirectory(directory);
        string lockPath = path + ".lock";
        if (File.Exists(lockPath))
        {
            EditorFile.RequireRegularFile(lockPath);
        }
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (elapsed.Elapsed < TimeSpan.FromSeconds(2))
            {
                Thread.Sleep(20);
            }
        }
    }

    private static void Validate(IReadOnlyList<EditorTestProfile> profiles)
    {
        if (profiles.Any(profile => profile is null || profile.Id == Guid.Empty || string.IsNullOrWhiteSpace(profile.Name)) || profiles.Select(profile => profile.Id).Distinct().Count() != profiles.Count)
        {
            throw new InvalidDataException("Field editor profiles must have unique identities and nonempty names.");
        }
    }
}

internal sealed record EditorMod(string Directory, string Id, string Name)
{
    private static readonly JsonSerializerOptions DescriptorOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static EditorMod Open(string directory)
    {
        string fullDirectory = DistributionPaths.GetFullPath(directory);
        EditorFile.RequireRegularDirectory(fullDirectory);
        NativeModDescriptor descriptor = NativeModDescriptor.Read(Path.Combine(fullDirectory, NativeModDescriptor.FileName));
        return new(fullDirectory, descriptor.Id, descriptor.Name);
    }

    public static EditorMod Create(string root, string id, string name)
    {
        if (id.Length is 0 or > 80 || !Regex.IsMatch(id, @"\A[a-z0-9]+(-[a-z0-9]+)*\z", RegexOptions.CultureInvariant) || string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Supply a name and a lowercase package ID containing letters, digits or hyphens.");
        }
        string directory = Path.Combine(DistributionPaths.GetFullPath(root), "Memoria", id);
        if (System.IO.Directory.Exists(directory))
        {
            throw new IOException($"A package already exists at {directory}.");
        }
        byte[] descriptor = Descriptor(id, name);
        EditorFile.Write(Path.Combine(directory, NativeModDescriptor.FileName), descriptor, overwrite: false);
        return Open(directory);
    }

    public string DocumentPath(string fieldName)
    {
        if (!Regex.IsMatch(fieldName, @"\A[a-zA-Z0-9_]+\z", RegexOptions.CultureInvariant))
        {
            throw new InvalidDataException($"Invalid field resource name: {fieldName}");
        }
        return Path.Combine(Directory, "field-scripts", fieldName + ".json");
    }

    public ModDirectoryResourceLease Acquire(bool writer)
    {
        DirectoryInfo package = new(DistributionPaths.GetFullPath(Directory));
        EditorFile.RequireRegularAncestors(package.FullName);
        if (!package.Exists)
        {
            throw new IOException($"The mod package is missing at '{package.FullName}'. Restore it or reopen the package.");
        }
        string mods = package.Parent is { } source && source.Name.Equals("Memoria", StringComparison.OrdinalIgnoreCase) && source.Parent is { } root ? root.FullName : package.FullName;
        ModDirectoryResourceLease lease = ModDirectoryResourceLease.Acquire(mods, requestWriter: writer);
        try
        {
            if (writer && !lease.IsWriter)
            {
                throw new IOException("The mod directory is in use. Close the active game before saving this package.");
            }
            RequireIdentity();
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    private void RequireIdentity()
    {
        EditorFile.RequireRegularAncestors(Directory);
        EditorMod current;
        try
        {
            current = Open(Directory);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            throw new IOException($"Cannot verify package '{Id}' at '{Directory}'. Restore its descriptor or reopen the package.", exception);
        }
        if (current.Id != Id || current.Directory != Directory)
        {
            throw new IOException($"Expected package '{Id}' at '{Directory}', found '{current.Id}' at '{current.Directory}'. Restore the original package or reopen it.");
        }
    }

    public EditorMod CopyTreeTo(string staging)
    {
        CheckDestination(staging);
        using ModDirectoryResourceLease lease = Acquire(writer: false);
        EditorFile.CopyTree(Directory, staging);
        EditorMod staged = Open(staging);
        if (staged.Id != Id)
        {
            throw new IOException($"The package ID changed while copying '{Directory}'. Reopen the package.");
        }
        return staged;
    }

    public string CopyDestination(string modsRoot) => DistributionPaths.GetFullPath(Path.Combine(modsRoot, "Memoria", Id));

    private void CheckDestination(string destination)
    {
        string source = DistributionPaths.GetFullPath(Directory);
        string relative = Path.GetRelativePath(source, destination);
        bool outsidePackage = Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        if (!outsidePackage)
        {
            throw new IOException("Choose a mods directory outside the package being copied.");
        }
        string parent = Path.GetDirectoryName(destination)!;
        EditorFile.RequireRegularAncestors(source);
        EditorFile.RequireRegularAncestors(parent);
        if (System.IO.Directory.Exists(destination) || File.Exists(destination))
        {
            throw new IOException($"A package already exists at {destination}.");
        }
    }

    public EditorMod CopyTo(string modsRoot, Action<EditorMod>? prepare = null)
    {
        string destination = CopyDestination(modsRoot);
        CheckDestination(destination);
        string parent = Path.GetDirectoryName(destination)!;
        System.IO.Directory.CreateDirectory(parent);
        string staging = Path.Combine(parent, $".field-editor-copy-{Guid.NewGuid():N}");
        try
        {
            EditorMod staged = CopyTreeTo(staging);
            prepare?.Invoke(staged);
            System.IO.Directory.Move(staging, destination);
            return staged with { Directory = destination };
        }
        finally
        {
            if (System.IO.Directory.Exists(staging))
            {
                System.IO.Directory.Delete(staging, recursive: true);
            }
        }
    }

    public static byte[] Descriptor(string id, string name) => JsonSerializer.SerializeToUtf8Bytes(new { Id = id, Name = name, Package = "Memoria", Description = new { En = name } }, DescriptorOptions);
}

internal sealed record EditorFileUpdate(string Path, string? Revision, byte[]? Content);

internal static class EditorFile
{
    public static string? ReadRevision(string path)
    {
        RequireRegularAncestors(Path.GetDirectoryName(path)!);
        return Revision(ReadContent(path));
    }

    public static string? Revision(byte[]? bytes) => bytes is null ? null : Convert.ToHexString(SHA256.HashData(bytes));

    public static void Commit(EditorMod target, params EditorFileUpdate[] updates) => Commit(target, updates, null);

    public static void Commit(EditorMod target, IReadOnlyList<EditorFileUpdate> updates, Action? check)
    {
        using ModDirectoryResourceLease lease = target.Acquire(writer: true);
        DirectoryInfo package = new(target.Directory);
        check?.Invoke();
        List<PreparedUpdate> prepared = [];
        int published = 0;
        try
        {
            foreach (EditorFileUpdate update in updates)
            {
                string path = DistributionPaths.GetFullPath(update.Path);
                string relative = Path.GetRelativePath(package.FullName, path);
                if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) || relative == ".")
                {
                    throw new IOException($"A field change must stay inside its package: {path}");
                }
                string directory = Path.GetDirectoryName(path)!;
                RequireRegularAncestors(directory);
                byte[]? previous = ReadContent(path);
                RequireRevision(update, Revision(previous));
                Directory.CreateDirectory(directory);
                string? backup = WriteTemporary(directory, previous);
                try
                {
                    prepared.Add(new(update with { Path = path }, WriteTemporary(directory, update.Content), backup));
                }
                catch
                {
                    RemoveTemporary(backup);
                    throw;
                }
            }
            foreach (PreparedUpdate item in prepared)
            {
                RequireRevision(item.Update, ReadRevision(item.Update.Path));
                Publish(item.Preview, item.Update.Path, overwrite: item.Backup is not null);
                published++;
            }
        }
        catch (Exception failure) when (published > 0)
        {
            List<Exception> rollbackErrors = [];
            for (int index = published - 1; index >= 0; index--)
            {
                PreparedUpdate item = prepared[index];
                try
                {
                    RequireRevision(item.Update with { Revision = Revision(item.Update.Content) }, ReadRevision(item.Update.Path));
                    Publish(item.Backup, item.Update.Path, overwrite: item.Preview is not null);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    rollbackErrors.Add(error);
                }
            }
            if (rollbackErrors.Count != 0)
            {
                throw new IOException("The package changed again while restoring the previous field documents.", new AggregateException([failure, .. rollbackErrors]));
            }
            throw;
        }
        finally
        {
            foreach (PreparedUpdate item in prepared)
            {
                RemoveTemporary(item.Preview);
                RemoveTemporary(item.Backup);
            }
        }
    }

    public static void Write(string path, byte[] bytes, bool overwrite)
    {
        path = DistributionPaths.GetFullPath(path);
        string directory = Path.GetDirectoryName(path)!;
        RequireRegularAncestors(directory);
        Directory.CreateDirectory(directory);
        RequireRegularDirectory(directory);
        if (File.Exists(path))
        {
            RequireRegularFile(path);
        }
        string temporary = WriteTemporary(directory, bytes)!;
        try
        {
            File.Move(temporary, path, overwrite);
        }
        finally
        {
            RemoveTemporary(temporary);
        }
    }

    private static byte[]? ReadContent(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
        {
            RequireRegularFile(path);
            return File.ReadAllBytes(path);
        }
        return null;
    }

    private static void RequireRevision(EditorFileUpdate update, string? revision)
    {
        if (!StringComparer.Ordinal.Equals(update.Revision, revision))
        {
            throw new IOException($"The field document '{Path.GetFileName(update.Path)}' changed on disk. Reopen the package before saving.");
        }
    }

    private static void Publish(string? temporary, string path, bool overwrite)
    {
        if (temporary is null)
        {
            File.Delete(path);
        }
        else
        {
            File.Move(temporary, path, overwrite);
        }
    }

    private static string? WriteTemporary(string directory, byte[]? bytes)
    {
        if (bytes is null)
        {
            return null;
        }
        string temporary = Path.Combine(directory, $".field-editor-{Guid.NewGuid():N}.tmp");
        try
        {
            using FileStream stream = new(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            stream.Write(bytes);
            stream.Flush(flushToDisk: true);
            return temporary;
        }
        catch
        {
            RemoveTemporary(temporary);
            throw;
        }
    }

    private static void RemoveTemporary(string? temporary)
    {
        if (temporary is not null)
        {
            File.Delete(temporary);
        }
    }

    private sealed record PreparedUpdate(EditorFileUpdate Update, string? Preview, string? Backup);

    public static void RequireRegularFile(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
        {
            throw new IOException($"Expected a regular file: {path}");
        }
    }

    public static void RequireRegularDirectory(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
        {
            throw new IOException($"Expected a regular directory: {path}");
        }
    }

    public static void RequireRegularAncestors(string path)
    {
        for (DirectoryInfo? directory = new(DistributionPaths.GetFullPath(path)); directory is not null; directory = directory.Parent)
        {
            if (directory.Exists)
            {
                RequireRegularDirectory(directory.FullName);
            }
        }
    }

    public static void CopyTree(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string entry in Directory.EnumerateFileSystemEntries(source))
        {
            string target = Path.Combine(destination, Path.GetFileName(entry));
            FileAttributes attributes = File.GetAttributes(entry);
            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"A mod package copy cannot follow links: {entry}");
            }
            if (attributes.HasFlag(FileAttributes.Directory))
            {
                CopyTree(entry, target);
            }
            else
            {
                File.Copy(entry, target);
            }
        }
    }
}
