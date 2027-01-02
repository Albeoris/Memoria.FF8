using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

internal static class SeventhHeavenManifest
{
    internal static void Normalize(XElement root, IReadOnlyList<JunctionReplacement> files)
    {
        SeventhHeavenManifestLayout.Normalize(root, files);
        SeventhHeavenMusic.Normalize(root);
        foreach (XElement setting in root.Elements("Setting").ToArray())
        {
            setting.Remove();
            root.Add(new XElement("Compatibility", setting));
        }
        // The 7th Heaven expression registry compares element names case-insensitively.
        foreach (XElement element in root.Elements().Where(node => node.Name == "ModFolder" || node.Name == "Conditional").Descendants())
        {
            if (element.Name.Namespace == XNamespace.None)
            {
                element.Name = element.Name.LocalName.ToLowerInvariant() switch
                {
                    "and" => "And",
                    "or" => "Or",
                    "not" => "Not",
                    "option" => "Option",
                    "gamelanguage" => "GameLanguage",
                    "runtimevar" => "RuntimeVar",
                    _ => element.Name
                };
            }
        }
        CollapseRepeatedSectionLabels(root);
        ResolveMissingParentFolder(root, files);
    }

    private static void CollapseRepeatedSectionLabels(XElement root)
    {
        // 7th Heaven initializes a setting only once. Some authors reuse its ID for
        // headings with a single blank choice. Keep the first, including its value.
        HashSet<(string Id, string Value)> labels = [];
        foreach (XElement option in root.Elements("ConfigOption").ToArray())
        {
            if (option.HasAttributes || option.Element("Type")?.Value != "List" || option.Element("ID")?.Value is not { Length: > 0 } id || option.Element("Default")?.Value is not { } value)
            {
                continue;
            }
            if (option.Elements().Any(child => child.HasElements || child.Name.Namespace != XNamespace.None || child.Name.LocalName is not ("Type" or "ID" or "Name" or "Description" or "Default" or "Option") || child.Name != "Option" && child.HasAttributes)
                || option.Elements().GroupBy(child => child.Name).Any(group => group.Count() > 1))
            {
                continue;
            }
            XElement? choice = option.Element("Option");
            if (choice is null || choice.Attributes().Count() != 2 || choice.Attribute("Value")?.Value != value || choice.Attribute("Name")?.Value != "" || !string.IsNullOrWhiteSpace(choice.Value))
            {
                continue;
            }
            if (!labels.Add((id, value)))
            {
                option.Remove();
            }
        }
    }

    private static void ResolveMissingParentFolder(XElement root, IReadOnlyList<JunctionReplacement> files)
    {
        // An unpacked set of variants can be one directory shallower than mod.xml.
        // Require independent matches for every sibling and no competing layout.
        XAttribute[] folders = root.Elements("ModFolder").Attributes("Folder").ToArray();
        if (folders.Length < 2 || root.Elements("Conditional").Any())
        {
            return;
        }
        string? parent = null;
        HashSet<string> missing = new(StringComparer.OrdinalIgnoreCase);
        foreach (XAttribute folder in folders)
        {
            if (JunctionModImporter.NormalizePath(folder.Value).Split('/') is not [string prefix, string child])
            {
                return;
            }
            parent ??= prefix;
            if (!parent.Equals(prefix, StringComparison.OrdinalIgnoreCase) || !missing.Add(child))
            {
                return;
            }
        }
        foreach (JunctionReplacement file in files)
        {
            string path = file.SourcePath;
            int slash = path.IndexOf('/');
            if (slash < 0)
            {
                continue;
            }
            string directory = path[..slash];
            if (directory.Equals(parent, StringComparison.OrdinalIgnoreCase) || Ff7Installation.SupportsReplacement(path))
            {
                return;
            }
            if (missing.Contains(directory) && Ff7Installation.SupportsReplacement(path[(slash + 1)..]))
            {
                missing.Remove(directory);
            }
        }
        if (missing.Count == 0)
        {
            foreach (XAttribute folder in folders)
            {
                folder.Value = folder.Value[(parent!.Length + 1)..];
            }
        }
    }
}
