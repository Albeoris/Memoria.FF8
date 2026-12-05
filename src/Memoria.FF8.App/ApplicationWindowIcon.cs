using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Xna.Framework;

namespace Memoria.FF8;

internal sealed class ApplicationWindowIcon : IDisposable
{
    internal const string SilverCrest = "Memoria.Application.ico";
    internal const string Meteor = "Memoria.Application.Meteor.ico";

    private string? currentResource;
    private nint window;
    private nint largeIcon;
    private nint smallIcon;
    private nint previousLargeIcon;
    private nint previousSmallIcon;

    internal void Apply(GameWindow gameWindow, string resource)
    {
        if (currentResource == resource)
        {
            return;
        }
        if (OperatingSystem.IsWindows())
        {
            ApplyWindows(gameWindow, resource);
        }
        // MonoGame Native loads the embedded Icon.bmp through its own SDL runtime when creating the window.
        currentResource = resource;
    }

    [SupportedOSPlatform("windows")]
    private void ApplyWindows(GameWindow gameWindow, string resource)
    {
        using Stream stream = typeof(ApplicationWindowIcon).Assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException($"The application icon resource '{resource}' is missing.");
        using MemoryStream contents = new();
        stream.CopyTo(contents);
        byte[] bytes = contents.ToArray();
        if (window == 0)
        {
            window = NativeWindowsGameWindow.ResolveHandle(gameWindow.Title);
        }
        nint replacementLargeIcon = CreateIcon(bytes, GetSystemMetrics(11), GetSystemMetrics(12));
        nint replacementSmallIcon;
        try
        {
            replacementSmallIcon = CreateIcon(bytes, GetSystemMetrics(49), GetSystemMetrics(50));
        }
        catch
        {
            DestroyIcon(replacementLargeIcon);
            throw;
        }
        SetWindowsIcon(1, replacementLargeIcon, ref largeIcon, ref previousLargeIcon);
        SetWindowsIcon(0, replacementSmallIcon, ref smallIcon, ref previousSmallIcon);
    }

    [SupportedOSPlatform("windows")]
    private void SetWindowsIcon(nuint slot, nint replacement, ref nint current, ref nint original)
    {
        nint previous = SendMessage(window, 0x0080, slot, replacement);
        if (current == 0)
        {
            original = previous;
        }
        else
        {
            DestroyIcon(current);
        }
        current = replacement;
    }

    [SupportedOSPlatform("windows")]
    private static nint CreateIcon(byte[] bytes, int width, int height)
    {
        ReadOnlySpan<byte> directory = bytes;
        if (directory.Length < 6 || BinaryPrimitives.ReadUInt16LittleEndian(directory) != 0 || BinaryPrimitives.ReadUInt16LittleEndian(directory[2..]) != 1)
        {
            throw new InvalidDataException("The application icon directory is invalid.");
        }
        int count = BinaryPrimitives.ReadUInt16LittleEndian(directory[4..]);
        int selectedOffset = 0;
        int selectedLength = 0;
        int bestDistance = int.MaxValue;
        for (int index = 0; index < count; index++)
        {
            ReadOnlySpan<byte> entry = directory.Slice(6 + index * 16, 16);
            int entryWidth = entry[0] == 0 ? 256 : entry[0];
            int entryHeight = entry[1] == 0 ? 256 : entry[1];
            int distance = Math.Abs(entryWidth - width) + Math.Abs(entryHeight - height);
            if (distance < bestDistance)
            {
                selectedLength = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..]));
                selectedOffset = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(entry[12..]));
                bestDistance = distance;
            }
        }
        if (selectedLength <= 0)
        {
            throw new InvalidDataException("The application icon has no images.");
        }
        byte[] image = directory.Slice(selectedOffset, selectedLength).ToArray();
        nint result = CreateIconFromResourceEx(image, checked((uint)image.Length), true, 0x00030000, width, height, 0);
        if (result == 0)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not create the application window icon.");
        }
        return result;
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            if (largeIcon != 0)
            {
                SendMessage(window, 0x0080, 1, previousLargeIcon);
                DestroyIcon(largeIcon);
                largeIcon = 0;
            }
            if (smallIcon != 0)
            {
                SendMessage(window, 0x0080, 0, previousSmallIcon);
                DestroyIcon(smallIcon);
                smallIcon = 0;
            }
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint CreateIconFromResourceEx(byte[] bits, uint size, [MarshalAs(UnmanagedType.Bool)] bool icon, uint version, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, uint message, nuint parameter, nint value);
}
