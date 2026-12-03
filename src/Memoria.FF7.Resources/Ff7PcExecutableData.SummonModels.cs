using System.Buffers.Binary;
using System.Text;

namespace Memoria.FF7.Resources;

public sealed class Ff7BattleSummonModelResources(IReadOnlyList<IReadOnlyList<string>> selectors)
{
    public IReadOnlyList<string> Banks(byte attack)
    {
        int selector = attack switch
        {
            >= 0x38 and < 0x48 => attack - 0x38,
            0x60 => 16,
            0x61 => 17,
            _ => -1
        };
        return (uint)selector < (uint)selectors.Count ? selectors[selector] : [];
    }
}

public sealed partial class Ff7PcExecutableData
{
    public static Ff7BattleSummonModelResources LoadSummonModels(Ff7Installation installation)
    {
        Ff7PcExecutableImage image = GetNativeImage(installation);
        byte[] directory = image.ReadVirtual(0x8FEBA0, 18 * 8);
        IReadOnlyList<string>[] selectors = new IReadOnlyList<string>[18];
        for (int selector = 0; selector < selectors.Length; selector++)
        {
            uint pointer = BinaryPrimitives.ReadUInt32LittleEndian(directory.AsSpan(selector * 8));
            if (pointer != 0)
            {
                selectors[selector] = Array.AsReadOnly(new[] { SummonBank(ReadSummonPath(image, pointer)) });
                continue;
            }
            if (selector != 15)
            {
                throw new InvalidDataException("A native FFVII summon model path is absent.");
            }
            string knights = ReadSummonPath(image, 0x7F6070);
            if (!knights.Contains("%s/", StringComparison.Ordinal) || !knights.Contains("%02d", StringComparison.Ordinal))
            {
                throw new InvalidDataException("The native FFVII Knights summon model pattern is invalid.");
            }
            selectors[selector] = Array.AsReadOnly(Enumerable.Range(1, 13).Select(index => SummonBank(knights.Replace("%02d", index.ToString("D2", System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal))).ToArray());
        }
        return new(Array.AsReadOnly(selectors));
    }

    private static string ReadSummonPath(Ff7PcExecutableImage image, uint address)
    {
        byte[] entry = image.ReadVirtual(address, 32);
        int length = Array.IndexOf(entry, (byte)0);
        return length > 0 ? Encoding.ASCII.GetString(entry, 0, length) : throw new InvalidDataException("The native FFVII summon model path is unterminated.");
    }

    private static string SummonBank(string path)
    {
        int start = path.LastIndexOf('/') + 1;
        if (path.Length <= start + 4 || !path.EndsWith(".DAT", StringComparison.Ordinal) || !path.AsSpan(start, path.Length - start - 4).ToString().All(character => char.IsAsciiLetterOrDigit(character) || character == '_'))
        {
            throw new InvalidDataException("The native FFVII summon model path is invalid.");
        }
        return path[start..^4].ToLowerInvariant();
    }
}
