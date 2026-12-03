using System.IO.MemoryMappedFiles;

namespace Memoria.FF8.Platform.FieldEditing;

internal sealed class FieldEditorFrames : IDisposable
{
    private const int HeaderSize = 64;
    private const int MaximumBytes = FieldEditorViewport.MaximumWidth * FieldEditorViewport.MaximumHeight * 4;
    private const int SlotSize = HeaderSize + MaximumBytes;
    private const int FileSize = HeaderSize + 2 * SlotSize;
    private readonly MemoryMappedFile file;
    private readonly MemoryMappedViewAccessor view;

    internal FieldEditorFrames(string sessionDirectory, bool create)
    {
        string path = Path.Combine(sessionDirectory, "frames.bin");
        using FileStream stream = new(path, create ? FileMode.CreateNew : FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
        file = MemoryMappedFile.CreateFromFile(stream, null, FileSize, MemoryMappedFileAccess.ReadWrite, HandleInheritability.None, leaveOpen: true);
        try
        {
            view = file.CreateViewAccessor();
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    internal void Publish(int width, int height, byte[] rgba)
    {
        int length = checked(width * height * 4);
        if (width is < 1 or > FieldEditorViewport.MaximumWidth || height is < 1 or > FieldEditorViewport.MaximumHeight || rgba.Length != length)
        {
            throw new ArgumentException("The editor frame does not fit its transport.");
        }
        long sequence = view.ReadInt64(0) + 1;
        long offset = Slot(sequence);
        // The negative marker invalidates a slot before reuse. Publish the completed slot only after its pixels.
        view.Write(offset, -sequence);
        Thread.MemoryBarrier();
        view.Write(offset + 8, width);
        view.Write(offset + 12, height);
        view.WriteArray(offset + HeaderSize, rgba, 0, length);
        Thread.MemoryBarrier();
        view.Write(offset, sequence);
        Thread.MemoryBarrier();
        view.Write(0, sequence);
    }

    internal FieldEditorFrame? Read(long afterSequence)
    {
        long sequence = view.ReadInt64(0);
        if (sequence <= afterSequence)
        {
            return null;
        }
        Thread.MemoryBarrier();
        long offset = Slot(sequence);
        if (view.ReadInt64(offset) != sequence)
        {
            return null;
        }
        int width = view.ReadInt32(offset + 8);
        int height = view.ReadInt32(offset + 12);
        if (width is < 1 or > FieldEditorViewport.MaximumWidth || height is < 1 or > FieldEditorViewport.MaximumHeight)
        {
            return null;
        }
        byte[] pixels = GC.AllocateUninitializedArray<byte>(width * height * 4);
        view.ReadArray(offset + HeaderSize, pixels, 0, pixels.Length);
        Thread.MemoryBarrier();
        return view.ReadInt64(offset) == sequence ? new(sequence, width, height, pixels) : null;
    }

    private static long Slot(long sequence) => HeaderSize + (sequence & 1) * SlotSize;

    public void Dispose()
    {
        view.Dispose();
        file.Dispose();
    }
}
