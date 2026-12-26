using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Memoria.FF9.Formats;
using Memoria.Unity.Formats;

namespace Memoria.FF9.Resources;

public sealed partial class Ff9Resources
{
    private IReadOnlyDictionary<int, string>? locationNames;

    public IReadOnlyDictionary<int, string> LocationNames => locationNames ??= ReadLocationNames();

    private IReadOnlyDictionary<int, string> ReadLocationNames()
    {
        UnityArchive file = Archive(Path.Combine(data, "resources.assets"));
        string path = $"embeddedasset/text/{Language}/location/loc_name.mes";
        string text = Encoding.UTF8.GetString(ReadBytes(file, path)).TrimStart('\ufeff').TrimEnd('\0');
        Dictionary<int, string> names = [];
        foreach (ReadOnlySpan<char> line in text.AsSpan().EnumerateLines())
        {
            if (line.IsWhiteSpace())
            {
                continue;
            }

            int delimiter = line.IndexOf(':');
            if (delimiter <= 0 || !int.TryParse(line[..delimiter], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id))
            {
                throw new InvalidDataException($"Invalid location identifier in {path}.");
            }

            names[id] = FieldMessages.PlainText(line[(delimiter + 1)..].ToString());
        }
        return new ReadOnlyDictionary<int, string>(names);
    }
}
