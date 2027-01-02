using System.Security.Cryptography;
using Memoria.FF8.Resources;
using Memoria.FF8.Runtime;

namespace Memoria.FF8.Assets;

public sealed partial class ClassicGameDataSource : IGameRuntimeSource
{
    private const string MissingExecutableMessage = "FF8_EN.exe is missing from the selected Final Fantasy VIII folder. Select the English Steam 2013 folder containing FF8_EN.exe or the English Remastered folder containing main.zzz.";
    private const string UnsupportedExecutableMessage = "The selected Final Fantasy VIII folder contains an unsupported FF8_EN.exe. Select an installation with the original English Steam 2013 executable.";

    private sealed class ClassicExecutableGeneration(string path)
    {
        private readonly object gate = new();
        private bool hashRead;
        private string? hash;
        private NativeExecutableMemory? image;

        internal string? Hash
        {
            get
            {
                lock (gate)
                {
                    if (!hashRead)
                    {
                        using FileStream? stream = Open();
                        hash = stream is null ? null : Convert.ToHexString(SHA256.HashData(stream));
                        hashRead = true;
                    }
                    return hash;
                }
            }
        }

        internal NativeExecutableMemory Read()
        {
            lock (gate)
            {
                if (image is not null)
                {
                    return image;
                }
                if (hashRead && hash != NativeFieldRuntimeProfile.FF8EnExecutableHash)
                {
                    if (hash is null)
                    {
                        throw new FileNotFoundException(MissingExecutableMessage, path);
                    }
                    throw new NotSupportedException(UnsupportedExecutableMessage);
                }
                using FileStream? stream = Open();
                if (stream is null)
                {
                    hashRead = true;
                    throw new FileNotFoundException(MissingExecutableMessage, path);
                }
                var selected = NativeExecutableMemory.OpenClassic(stream);
                if (hashRead && selected.Hash != hash)
                {
                    throw new NotSupportedException("The Classic executable changed after source verification. Select the installation again.");
                }
                hash = selected.Hash;
                hashRead = true;
                image = selected.Image;
                return image ?? throw new NotSupportedException(UnsupportedExecutableMessage);
            }
        }

        private FileStream? Open()
        {
            try
            {
                return File.OpenRead(path);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
        }
    }

    public string? NativeExecutableHash
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return executable.Hash;
        }
    }

    public NativeFieldRuntimeProfile? NativeRuntimeProfile => NativeExecutableHash == NativeFieldRuntimeProfile.FF8EnExecutableHash ? NativeFieldRuntimeProfile.FF8En : null;

    public NativeFieldRuntimeProfile RequireNativeRuntimeProfile()
    {
        return NativeRuntimeProfile ?? throw new NotSupportedException(NativeExecutableHash is null ? MissingExecutableMessage : UnsupportedExecutableMessage);
    }

    private ResourceContent? FindRuntimeResource(ResourceKey key)
    {
        if (!key.Path.StartsWith("runtime/", StringComparison.Ordinal))
        {
            return null;
        }
        if (key.Path == "runtime/disc-wrapper")
        {
            return new ResourceContent(key, "bin", 1, $"{Descriptor.Id}:{key}", () =>
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                return File.OpenRead(Path.Combine(gameDirectory, "AF3DN.P"));
            });
        }
        if (key.Path != "runtime/native-executable")
        {
            throw new NotImplementedException($"Classic runtime resource '{key}' is not implemented.");
        }
        return new ResourceContent(key, "exe", 1, $"{Descriptor.Id}:{key}", () => ReadAuthenticatedImage().OpenImage());
    }

    private NativeExecutableMemory ReadAuthenticatedImage()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return executable.Read();
    }
}
