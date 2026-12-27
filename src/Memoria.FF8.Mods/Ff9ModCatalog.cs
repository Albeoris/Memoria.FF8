using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Memoria.FF8.Mods;

/// <summary>Adapter for the original Memoria subscription. Presentation names are not package identities.</summary>
public static class Ff9ModCatalog
{
    public const string SourceId = "memoria-ffix";
    public static readonly Uri Feed = new("https://raw.githubusercontent.com/Albeoris/Memoria/mod-catalog/MemoriaCatalog.xml");

    internal static XDocument ReadXml(Stream stream)
    {
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 16 * 1024 * 1024
        });
        return XDocument.Load(reader);
    }

    internal static Guid Identity(string path)
    {
        string key = path.Normalize().ToUpperInvariant();
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(SourceId + "\0" + key)).AsSpan(0, 16));
    }

    public static IReadOnlyList<RemoteModEntry> Parse(byte[] bytes, out int rejected)
    {
        using MemoryStream stream = new(bytes, false);
        XElement? root = ReadXml(stream).Root;
        if (root?.Name != "ModCatalog")
        {
            throw new InvalidDataException("Expected a Memoria mod catalog.");
        }
        List<RemoteModEntry> result = [];
        HashSet<Guid> identities = [];
        rejected = 0;
        foreach (XElement mod in root.Elements("Mod"))
        {
            string Read(string field) => mod.Element(field)?.Value.Trim() ?? "";
            string folder = Read("InstallationPath");
            string name = Read("Name");
            Guid id = Identity(folder);
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(folder) || folder is "." or ".." || folder.IndexOfAny(['/', '\\', ':', '\0']) >= 0 || !identities.Add(id))
            {
                rejected++;
                continue;
            }
            string format = Read("DownloadFormat");
            const string single = "SingleFileWithPath:";
            string? path = format.StartsWith(single, StringComparison.OrdinalIgnoreCase) ? format[single.Length..] : null;
            List<string> links = [];
            foreach (XElement element in mod.Elements("DownloadUrl"))
            {
                if (Uri.TryCreate(element.Value.Trim(), UriKind.Absolute, out Uri? address) && address.Scheme == "https" && address.UserInfo.Length == 0)
                {
                    links.Add("Url/" + address.AbsoluteUri);
                }
            }
            result.Add(new RemoteModEntry(SourceId, id, name, Read("Version") is { Length: > 0 } version ? version : "0")
            {
                Edition = ModLibraryProfile.Ff9Edition,
                Language = "",
                Category = Read("Category"),
                Author = Read("Author"),
                Description = Read("Description"),
                ReleaseNotes = Read("PatchNotes"),
                PreviewUrl = Read("PreviewFileUrl"),
                Links = links,
                SingleFileDestination = path,
                InstallationName = folder,
                Priority = int.TryParse(Read("Priority"), out int priority) ? priority : 0,
                CompatibilityError = links.Count == 0 ? $"Manual download required. {Read("Website")}" : null,
                UnsupportedMetadata = path == null && format.Length != 0 && !format.Equals("Zip", StringComparison.OrdinalIgnoreCase) ? format : ""
            });
        }
        if (result.Count == 0)
        {
            throw new InvalidDataException("The Memoria mod catalog has no valid entries.");
        }
        return result;
    }
}
