using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Memoria.FF8.Platform;

/// <summary>Local file identity that distinguishes equal-length edits with restored write timestamps.</summary>
public sealed record VerifiedFileRevision
{
    private VerifiedFileRevision(long length, long modifiedTicks)
    {
        Length = length;
        ModifiedTicks = modifiedTicks;
    }

    public long Length { get; }
    public long ModifiedTicks { get; }

    private FileIdentity? Identity { get; init; }
    private string? ContentHash { get; init; }

    public bool UsesContentHash => ContentHash is not null;

    /// <summary>Verifies the content of an already selected file without changing its stream position.</summary>
    public static VerifiedFileRevision Capture(FileStream stream) => CaptureContent(stream);

    // This stamp can identify a handle protected by an existing write-excluding lease. It cannot
    // verify contents across closed handles: timestamp-preserving writes can retain ChangeTime.
    internal static VerifiedFileRevision? CaptureMetadata(FileStream stream)
    {
        if (OperatingSystem.IsWindows() && TryReadWindowsIdentity(stream.SafeFileHandle, out FileIdentity identity, out long modified))
        {
            return new(stream.Length, modified) { Identity = identity };
        }
        return null;
    }

    internal static VerifiedFileRevision FromCopiedContent(ReadOnlySpan<byte> content, long modifiedTicks, VerifiedFileRevision? metadata)
    {
        return new(content.Length, modifiedTicks) { Identity = metadata?.Identity, ContentHash = Convert.ToHexString(SHA256.HashData(content)) };
    }

    private static VerifiedFileRevision CaptureContent(FileStream stream)
    {
        // A timestamp and length alone cannot establish equality after a same-size edit.
        VerifiedFileRevision? metadata = CaptureMetadata(stream);
        long length = metadata?.Length ?? stream.Length;
        long modifiedTicks = metadata?.ModifiedTicks ?? File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks;
        long savedPosition = stream.Position;
        string digest;
        try
        {
            stream.Position = 0;
            digest = Convert.ToHexString(SHA256.HashData(stream));
        }
        finally
        {
            stream.Position = savedPosition;
        }
        VerifiedFileRevision? after = CaptureMetadata(stream);
        if (after != metadata || (after?.Length ?? stream.Length) != length || (after?.ModifiedTicks ?? File.GetLastWriteTimeUtc(stream.SafeFileHandle).Ticks) != modifiedTicks)
        {
            throw new IOException("The selected file changed while its revision was being verified.");
        }
        return new(length, modifiedTicks) { Identity = metadata?.Identity, ContentHash = digest };
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool TryReadWindowsIdentity(SafeFileHandle file, out FileIdentity identity, out long modified)
    {
        identity = default;
        modified = 0;
        if (!GetFileInformationByHandleEx(file, 18, out FileIdInformation id, (uint)Marshal.SizeOf<FileIdInformation>()) ||
            !GetFileInformationByHandleEx(file, 0, out FileBasicInformation basic, (uint)Marshal.SizeOf<FileBasicInformation>()))
        {
            return false;
        }
        identity = new(id.Volume, id.Low, id.High, basic.ChangeTime);
        modified = DateTime.FromFileTimeUtc(basic.LastWriteTime).Ticks;
        return basic.ChangeTime != 0 && (id.Low != 0 || id.High != 0);
    }

    private readonly record struct FileIdentity(ulong Volume, ulong Low, ulong High, long ChangeTime);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInformation
    {
        internal ulong Volume;
        internal ulong Low;
        internal ulong High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileBasicInformation
    {
        internal long CreationTime;
        internal long LastAccessTime;
        internal long LastWriteTime;
        internal long ChangeTime;
        internal uint FileAttributes;
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out FileIdInformation information, uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int informationClass, out FileBasicInformation information, uint size);
}
