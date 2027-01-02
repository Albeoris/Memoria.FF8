using System.Globalization;
using System.Xml.Linq;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Mods;

internal static class SeventhHeavenManifestLayout
{
    internal static void Normalize(XElement root, IReadOnlyList<JunctionReplacement> files)
    {
        RemoveDisabledOptions(root);
        foreach (XElement constraints in root.Elements("Compatibility").Elements("OrderConstraints").ToArray())
        {
            constraints.Remove();
            root.Add(constraints);
        }
        ResolveFolderOptionIds(root);
        ExpandPreviewDirectories(root, files);
        ResolveMissingFolders(root, files);
    }

    private static void RemoveDisabledOptions(XElement root)
    {
        // Some manifests comment out just the opening and closing tags of a disabled option.
        // Its ID is an option key. A GUID or a reference from a live condition is never discarded.
        foreach (XComment start in root.Nodes().OfType<XComment>().Where(comment => comment.Value.Trim() == "ConfigOption").ToArray())
        {
            XNode[] body = start.NodesAfterSelf().TakeWhile(node => node is not XComment).ToArray();
            if (body.Length == 0 || body[^1].NextNode is not XComment end || end.Value.Trim() != "/ConfigOption" || body.Any(node => node is not XElement && (node is not XText text || !string.IsNullOrWhiteSpace(text.Value))))
            {
                continue;
            }
            XElement option = new("ConfigOption", body);
            string key = option.Element("ID")?.Value.Trim() ?? "";
            if (key.Length == 0 || !char.IsAsciiLetter(key[0]) || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))
                || Guid.TryParse(key, out _) || option.Element("Name") is null || !option.Elements("Option").Any())
            {
                continue;
            }
            // Validate the entire declaration, including option values, preview paths and unexpected children.
            JunctionModImporter.SelectManifest(new XElement("ModInfo", option), [], null, JunctionModImporter.ManifestMode.SeventhHeaven);
            body.Remove();
            if (root.Descendants().Attributes().Any(attribute => attribute.Name.LocalName.Equals(key, StringComparison.OrdinalIgnoreCase) || attribute.Value.Contains(key, StringComparison.OrdinalIgnoreCase))
                || root.DescendantNodes().OfType<XText>().Any(text => text.Value.Contains(key, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException($"The disabled 7th Heaven option '{key}' is referenced elsewhere in the manifest.");
            }
        }
    }

    private static void ExpandPreviewDirectories(XElement root, IReadOnlyList<JunctionReplacement> files)
    {
        HashSet<string> expanded = new(StringComparer.OrdinalIgnoreCase);
        foreach (XElement preview in root.Elements("PreviewFile").ToArray())
        {
            string path = preview.Value.Trim();
            if (preview.HasAttributes || preview.HasElements || !path.EndsWith('/') && !path.EndsWith('\\'))
            {
                continue;
            }
            // Accept one trailing separator only for artwork directories. Validate all preceding components.
            string directory = JunctionModImporter.NormalizePath(path[..^1]);
            if (!directory.Equals("Preview", StringComparison.OrdinalIgnoreCase) && !directory.Equals("Previews", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (expanded.Add(directory))
            {
                string prefix = directory + "/";
                foreach (JunctionReplacement file in files)
                {
                    if (file.SourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Path.GetExtension(file.SourcePath).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp")
                    {
                        preview.AddBeforeSelf(new XElement("PreviewFile", file.SourcePath));
                    }
                }
            }
            preview.Remove();
        }
    }

    private static void ResolveFolderOptionIds(XElement root)
    {
        // A folder label can use spaces while the corresponding list ID uses hyphens.
        XElement[] settings = root.Elements("ConfigOption").ToArray();
        foreach (XElement folder in root.Elements("ModFolder"))
        {
            if (folder.Attribute("Folder") is not { } name || folder.Attribute("ActiveWhen") is not { } condition || condition.Value.Split('=') is not [string option, string expected])
            {
                continue;
            }
            string key = option.Trim();
            if (!key.Contains(' ') || !key.Equals(name.Value + "ID", StringComparison.OrdinalIgnoreCase) || settings.Any(setting => string.Equals(setting.Element("ID")?.Value.Trim(), key, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            string canonical = key.Replace(' ', '-');
            if (settings.Any(setting => string.Equals(setting.Element("ID")?.Value.Trim(), canonical, StringComparison.OrdinalIgnoreCase) && setting.Elements("Option").Any(choice => choice.Attribute("Value")?.Value == expected.Trim())))
            {
                condition.Value = canonical + "=" + expected;
            }
        }
    }

    private static void ResolveMissingFolders(XElement root, IReadOnlyList<JunctionReplacement> files)
    {
        XElement[] folders = root.Elements("ModFolder").ToArray();
        HashSet<string> declared = folders.Concat(root.Elements("Conditional")).Attributes("Folder")
            .Select(attribute => JunctionModImporter.NormalizePath(attribute.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (XElement folder in folders)
        {
            if (folder.HasElements || folder.Attribute("Folder") is not { } address || folder.Attribute("ActiveWhen")?.Value.Split('=') is not [string option, string literal])
            {
                continue;
            }
            string path = JunctionModImporter.NormalizePath(address.Value);
            int slash = path.IndexOf('/');
            string key = option.Trim();
            if (slash < 1 || !MissingRepeatedLetter(path[..slash], key) || !int.TryParse(literal, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            {
                continue;
            }
            XElement? declaration = root.Elements("ConfigOption").FirstOrDefault(item => string.Equals(item.Element("ID")?.Value.Trim(), key, StringComparison.OrdinalIgnoreCase));
            if (declaration is null || !declaration.Elements("Option").Any(item => int.TryParse(item.Attribute("Value")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int choice) && choice == value))
            {
                continue;
            }
            string candidate = key + path[slash..];
            if (declared.Contains(candidate) || files.Any(file => file.SourcePath.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            string prefix = candidate + "/";
            string[] matches = files.Where(file => file.SourcePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Ff7Installation.SupportsReplacement(file.SourcePath[prefix.Length..]))
                .Select(file => file.SourcePath[..candidate.Length]).Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (matches.Length == 1)
            {
                // A preset and a single-model option can both point to the same misspelled folder.
                foreach (XAttribute alias in folders.Attributes("Folder").Where(item => JunctionModImporter.NormalizePath(item.Value).Equals(path, StringComparison.OrdinalIgnoreCase)).ToArray())
                {
                    alias.Value = matches[0];
                }
            }
        }
    }

    private static bool MissingRepeatedLetter(string segment, string key)
    {
        if (key.Length != segment.Length + 1)
        {
            return false;
        }
        int index = 0;
        while (index < segment.Length && char.ToUpperInvariant(segment[index]) == char.ToUpperInvariant(key[index]))
        {
            index++;
        }
        return index > 0 && char.ToUpperInvariant(key[index - 1]) == char.ToUpperInvariant(key[index])
            && segment.AsSpan(index).Equals(key.AsSpan(index + 1), StringComparison.OrdinalIgnoreCase);
    }
}
