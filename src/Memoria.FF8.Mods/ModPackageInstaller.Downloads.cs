using SharpCompress.Archives;

namespace Memoria.FF8.Mods;

public sealed partial class ModPackageInstaller
{
    // Reviewing a download must not create an installation tree. The installer reopens
    // the archive and validates its actual contents when the user requests installation.
    internal Task<ModPackageInstallPlan> ReviewDownloadAsync(string path, RemoteModEntry entry, CancellationToken token)
    {
        return Task.Run(() =>
        {
            ModFormat format = ValidateCatalogEntry(entry);
            DownloadIndex index = ReadDownloadIndex(path, entry, format, token);
            JunctionModPackage? package = null;
            if (format is ModFormat.Junction or ModFormat.SeventhHeaven && !index.NestedArchive)
            {
                package = ReadDownloadManifest(path, entry, format, index.Files);
            }
            else if (format == ModFormat.MemoriaIX)
            {
                Ff9PackageImporter.ValidatePaths(index.Files!.Select(file => file.SourcePath));
            }
            string destination = format == ModFormat.Memoria
                ? NativeDestination(entry)
                : Destination(entry.SourceId, ManagedName(entry) + (index.Files is null ? format.ArchiveExtension() : ""));
            return CreatePlan(Guid.Empty, entry, format, destination, index.Bytes, package, path, !index.NestedArchive);
        }, token);
    }

    private ModPackageInstallPlan CreatePlan(Guid token, RemoteModEntry entry, ModFormat format, string destination, long bytes, JunctionModPackage? package, string? downloadPath = null, bool canPreview = true)
    {
        string version = package?.Manifest.Version ?? entry.Version;
        string packageId = entry.Official?.RuntimePackageId ?? format + "/" + Path.GetFileName(destination);
        return new(this, token, entry, targetProfile, packageId, version, destination, bytes)
        {
            DownloadPath = downloadPath,
            CanPreview = canPreview,
            RequiredMods = package?.Manifest.RequiredMods ?? [],
            RequiresProfileAdmission = package?.Manifest.RequiresProfileAdmission ?? false,
            RequiresConfiguration = format is ModFormat.SeventhHeaven or ModFormat.MemoriaIX && package?.Files.Count == 0,
            VersionWarning = entry.CompareVersion(version) == 0 ? null : $"The catalog lists version {entry.Version}, but the downloaded package contains version {version}."
        };
    }

    private ModPreviewDocument OpenDownloadPreview(string path, ModPackageInstallPlan plan, CancellationToken token)
    {
        ModFormat format = plan.Entry.Official is null ? CatalogPackageFormat.FormatFor(plan.Entry.SourceId) : ModFormat.Memoria;
        DownloadIndex index = ReadDownloadIndex(path, plan.Entry, format, token);
        ModPackage package = new(plan.PackageId, plan.Entry.Name, format, null, true, ModEffectiveStatus.Active, path);
        if (format == ModFormat.Memoria)
        {
            return ModPreviewDocument.Open(package, token, useInstalledOptions: false, nativeDownload: index.Files);
        }
        JunctionModPackage imported = ReadDownloadManifest(path, plan.Entry, format, index.Files);
        return ModPreviewDocument.Open(package, token, useInstalledOptions: false, catalogDownload: imported);
    }

    private JunctionModPackage ReadDownloadManifest(string path, RemoteModEntry entry, ModFormat format, IReadOnlyList<JunctionReplacement>? files)
    {
        JunctionModPackage package = format switch
        {
            ModFormat.MemoriaIX => Ff9PackageImporter.OpenDownload(path, entry, files!),
            ModFormat.SeventhHeaven => SeventhHeavenModImporter.OpenDownload(path, files),
            ModFormat.Junction => JunctionModImporter.OpenDownload(path, files),
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
        return ValidateManifest(package, entry, allowVersionMismatch: true);
    }

    private sealed record DownloadIndex(long Bytes, IReadOnlyList<JunctionReplacement>? Files, bool NestedArchive = false);

    private DownloadIndex ReadDownloadIndex(string path, RemoteModEntry entry, ModFormat format, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        FileInfo source = new(path);
        long length = source.Length;
        long modified = source.LastWriteTimeUtc.Ticks;
        string? single = format == ModFormat.MemoriaIX && entry.SingleFileDestination is { } target ? SafeRelative(target) : null;
        if (!IsPackageArchive(path))
        {
            if (single is not null)
            {
                return new(length, [new(single, single, length, () => File.OpenRead(path), new(path, 0, length))]);
            }
            if (format is ModFormat.MemoriaIX or ModFormat.Memoria)
            {
                throw new InvalidDataException("Expected a mod archive.");
            }
            return new(length, null);
        }

        using IArchive archive = ArchiveFactory.OpenArchive(path);
        var index = IndexWrapper(archive, path, token, format == ModFormat.MemoriaIX, entry.Official?.Latest?.Artifact.UnpackedSize);
        string[] names = index.Where(pair => !pair.Value.IsDirectory).Select(pair => pair.Key).ToArray();
        string prefix = format == ModFormat.Memoria ? "payload/" : "";
        if (single is not null && (names.Length != 1 || !Path.GetFileName(names[0]).Equals(Path.GetFileName(single), StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("A single-file package must contain only the declared asset.");
        }
        if (format is ModFormat.Junction or ModFormat.SeventhHeaven)
        {
            var component = ResolveWrappedPayload(names, format.ArchiveExtension());
            if (component.IsArchive)
            {
                // A compressed inner IRO requires random access. Defer opening it until installation.
                return new(index[component.Path].Size, null, NestedArchive: true);
            }
            prefix = component.Path;
        }

        List<JunctionReplacement> files = [];
        long bytes = 0;
        foreach (string name in names)
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }
            string relative = single ?? name[prefix.Length..];
            long size = index[name].Size;
            bytes += size;
            files.Add(new(relative, relative, size, () => OpenMember(path, name, size, length, modified)));
        }
        return new(bytes, files);
    }

    private static Stream OpenMember(string path, string name, long size, long length, long modified)
    {
        FileInfo source = new(path);
        if (source.Length != length || source.LastWriteTimeUtc.Ticks != modified)
        {
            throw new IOException("The download changed. Reopen its preview.");
        }
        IArchive archive = ArchiveFactory.OpenArchive(path);
        try
        {
            IArchiveEntry member = archive.Entries.First(entry => !entry.IsDirectory && entry.Key?.Replace('\\', '/') == name && entry.Size == size);
            return new DownloadMemberStream(archive, member.OpenEntryStream(), size);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private sealed class DownloadMemberStream(IArchive archive, Stream input, long size) : JunctionReadStream
    {
        private long position;
        public override long Length => size;
        public override long Position
        {
            get => position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int read = input.Read(buffer);
            position += read;
            if (position > size || read == 0 && !buffer.IsEmpty && position != size)
            {
                throw new InvalidDataException("Archive entry size does not match its contents.");
            }
            return read;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    input.Dispose();
                }
                finally
                {
                    archive.Dispose();
                }
            }
            base.Dispose(disposing);
        }
    }
}
