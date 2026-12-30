using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Memoria.FF9.Runtime;

/// <summary>Releases the native work buffers whose lifetime normally matches the player process.</summary>
internal static class Ff9BattleEffectModule
{
    private const uint FromAddress = 4;
    private const uint UnchangedRefCount = 2;
    private const int CameraBuffer = 0x211E60;
    private const int SystemBuffer = 0x3678E0;
    private const int FreeImport = 0x4A140;
    private const int DeleteImport = 0x4A150;
    private static readonly byte[] SupportedImage = Convert.FromHexString("5E01F899E9090FC720F4FD563648F216F5F1F088C902D0F80AA04D34F31D43CD");

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Release(nint pointer);

    internal static void Unload(nint module)
    {
        nint runtime = 0;
        try
        {
            nint camera;
            nint system;
            Release free;
            Release delete;
            try
            {
                // Only this module layout is known to omit teardown. Other builds
                // keep ownership of all native allocations.
                if (!OwnsBuffers(module))
                {
                    return;
                }
                camera = Marshal.ReadIntPtr(module, CameraBuffer);
                system = Marshal.ReadIntPtr(module, SystemBuffer);
                nint releaseCamera = Marshal.ReadIntPtr(module, FreeImport);
                nint releaseSystem = Marshal.ReadIntPtr(module, DeleteImport);
                if (!GetModuleHandleExW(FromAddress, releaseCamera, out runtime) ||
                    !GetModuleHandleExW(FromAddress | UnchangedRefCount, releaseSystem, out nint allocator) || runtime != allocator)
                {
                    throw new InvalidDataException("Unable to retain the battle effect allocator.");
                }
                free = Marshal.GetDelegateForFunctionPointer<Release>(releaseCamera);
                delete = Marshal.GetDelegateForFunctionPointer<Release>(releaseSystem);
            }
            finally
            {
                NativeLibrary.Free(module);
            }

            // Another consumer may still hold the module. Never release storage
            // reachable from a live instance.
            if (GetModuleHandleExW(FromAddress | UnchangedRefCount, module, out _))
            {
                return;
            }
            if (camera != 0)
            {
                free(camera);
            }
            if (system != 0)
            {
                delete(system);
            }
        }
        finally
        {
            if (runtime != 0)
            {
                NativeLibrary.Free(runtime);
            }
        }
    }

    private static bool OwnsBuffers(nint module)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return false;
        }
        char[] path = new char[512];
        int length = GetModuleFileNameW(module, path, path.Length);
        if (length <= 0 || length >= path.Length)
        {
            return false;
        }
        using FileStream image = File.OpenRead(new string(path, 0, length));
        return SHA256.HashData(image).AsSpan().SequenceEqual(SupportedImage);
    }

    [DllImport("kernel32", ExactSpelling = true)]
    private static extern bool GetModuleHandleExW(uint flags, nint address, out nint module);

    [DllImport("kernel32", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetModuleFileNameW(nint module, [Out] char[] path, int capacity);
}
