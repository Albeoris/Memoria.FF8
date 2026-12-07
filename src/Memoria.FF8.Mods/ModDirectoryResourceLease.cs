using System.Diagnostics;
using Memoria.FF8.Mods;

namespace Memoria.FF8;

/// <summary>Serializes package discovery and maintenance, retaining compatibility with older readers.</summary>
public sealed class ModDirectoryResourceLease : IDisposable
{
    private readonly object gate = new();
    private readonly string runtimePath;
    private FileStream? startup;
    private FileStream? runtime;
    private FileStream? otherRuntime;
    private bool disposed;

    private ModDirectoryResourceLease(string stateDirectory, bool generationReader)
    {
        runtimePath = Path.Combine(stateDirectory, generationReader ? "runtime-generations.lock" : "runtime.lock");
    }

    public bool IsWriter { get; private set; }

    public static string StateDirectory(string modsRoot) => ModPackageInstaller.StateDirectoryFor(modsRoot);

    public static ModDirectoryResourceLease Acquire(string modsRoot, bool requestWriter, bool retainStartupForReader = false, bool generationReader = false)
    {
        return AcquireCore(modsRoot, requestWriter, retainStartupForReader, generationReader, waitForStartup: true)!;
    }

    public static ModDirectoryResourceLease? TryAcquire(string modsRoot, bool requestWriter, bool retainStartupForReader = false, bool generationReader = false)
    {
        return AcquireCore(modsRoot, requestWriter, retainStartupForReader, generationReader, waitForStartup: false);
    }

    private static ModDirectoryResourceLease? AcquireCore(string modsRoot, bool requestWriter, bool retainStartupForReader, bool generationReader, bool waitForStartup)
    {
        string state = StateDirectory(modsRoot);
        Directory.CreateDirectory(state);
        RejectLinks(state);
        ModDirectoryResourceLease lease = new(state, generationReader);
        try
        {
            string startupPath = Path.Combine(state, "startup.lock");
            lease.startup = waitForStartup ? AcquireExclusiveFile(startupPath) : TryAcquireExclusiveFile(startupPath);
            if (lease.startup is null)
            {
                lease.Dispose();
                return null;
            }
            Initialize(lease.runtimePath);
            if (requestWriter)
            {
                string otherPath = Path.Combine(state, generationReader ? "runtime.lock" : "runtime-generations.lock");
                Initialize(otherPath);
                try
                {
                    lease.runtime = new FileStream(lease.runtimePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    lease.otherRuntime = new FileStream(otherPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                    lease.IsWriter = true;
                    return lease;
                }
                catch (IOException exception) when (IsSharingViolation(exception))
                {
                    lease.runtime?.Dispose();
                    lease.runtime = null;
                }
            }
            lease.runtime = OpenReader(lease.runtimePath);
            if (!retainStartupForReader)
            {
                lease.startup.Dispose();
                lease.startup = null;
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary>Downgrades an exclusive startup lease without opening a gap for another writer.</summary>
    public void FinishStartup()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (!IsWriter)
            {
                startup?.Dispose();
                startup = null;
                return;
            }
            try
            {
                runtime!.Dispose();
                runtime = null;
                runtime = OpenReader(runtimePath);
                otherRuntime!.Dispose();
                otherRuntime = null;
                IsWriter = false;
                startup!.Dispose();
                startup = null;
            }
            catch
            {
                DisposeHandles();
                disposed = true;
                throw;
            }
        }
    }

    private static FileStream OpenReader(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    public static IDisposable? TryAcquireGenerationCapture(string modsRoot)
    {
        string state = StateDirectory(modsRoot);
        Directory.CreateDirectory(state);
        return TryAcquireExclusiveFile(Path.Combine(state, "startup.lock"));
    }

    internal static FileStream? TryAcquireExclusiveFile(string path, FileMode mode = FileMode.OpenOrCreate)
    {
        RejectLinks(path);
        try
        {
            return new(path, mode, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException exception) when (IsSharingViolation(exception))
        {
            return null;
        }
    }

    private static void Initialize(string path)
    {
        RejectLinks(path);
        if (!File.Exists(path))
        {
            using FileStream initialize = new(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            initialize.Flush(true);
        }
    }

    internal static FileStream AcquireExclusiveFile(string path)
    {
        RejectLinks(path);
        Stopwatch elapsed = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (elapsed.Elapsed < TimeSpan.FromSeconds(15))
            {
                Thread.Sleep(25);
            }
        }
    }

    private static bool IsSharingViolation(IOException exception)
    {
        int code = exception.HResult & 0xffff;
        return code is 32 or 33 || !OperatingSystem.IsWindows() && code is 11 or 13;
    }

    private static void RejectLinks(string path)
    {
        for (string? current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Mod resource lease paths must not contain links or reparse points.");
            }
        }
    }

    private void DisposeHandles()
    {
        runtime?.Dispose();
        runtime = null;
        otherRuntime?.Dispose();
        otherRuntime = null;
        startup?.Dispose();
        startup = null;
        IsWriter = false;
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (!disposed)
            {
                DisposeHandles();
                disposed = true;
            }
        }
    }
}
