using System.Text;

namespace Memoria.FF8.Mods.Tests;

internal static class IrosArchiveFixture
{
    internal static void WriteArchive(string path, int version, params (string Name, int Flags, byte[] Content)[] files)
    {
        using FileStream stream = File.Create(path);
        using BinaryWriter writer = new(stream, Encoding.Unicode);
        writer.Write(0x534f5249);
        writer.Write(version);
        writer.Write(0);
        writer.Write(16);
        writer.Write(files.Length);
        int fixedSize = version == 0x10000 ? 16 : 20;
        long offset = 20 + files.Sum(file => fixedSize + Encoding.Unicode.GetByteCount(file.Name));
        foreach ((string name, int flags, byte[] content) in files)
        {
            byte[] encoded = Encoding.Unicode.GetBytes(name);
            writer.Write((ushort)(fixedSize + encoded.Length));
            writer.Write((ushort)encoded.Length);
            writer.Write(encoded);
            writer.Write(flags);
            if (version == 0x10000)
            {
                writer.Write(checked((int)offset));
            }
            else
            {
                writer.Write(offset);
            }
            writer.Write(content.Length);
            offset += content.Length;
        }
        foreach ((string _, int _, byte[] content) in files)
        {
            writer.Write(content);
        }
    }
}
