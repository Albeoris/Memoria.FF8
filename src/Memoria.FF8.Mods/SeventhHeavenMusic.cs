using System.Globalization;
using System.Xml.Linq;
using Memoria.FF7.Resources;
using Memoria.FF8.Audio;

namespace Memoria.FF8.Mods;

internal static class SeventhHeavenMusic
{
    private static readonly string[] Extensions = ["psf", "minipsf", "ogg"];

    internal static void Normalize(XElement root)
    {
        if (!root.Elements("FFNxConfig").Elements("he_bios_path").Any())
        {
            return;
        }
        // A bare Or in a music folder declares the same option gate as ActiveWhen.
        foreach (XElement folder in root.Elements("ModFolder"))
        {
            if (folder.Attribute("ActiveWhen") is null && folder.Elements().ToArray() is [XElement choice] && choice.Name == "Or" && choice.Elements().All(child => child.Name == "Option"))
            {
                choice.ReplaceWith(new XElement("ActiveWhen", choice));
            }
        }
    }

    internal static bool TryReadConfiguration(XElement root, IReadOnlyDictionary<string, int> options, ref JunctionManifestMetadata metadata)
    {
        XElement[] settings = root.Elements("FFNxConfig").Elements().ToArray();
        if (!settings.Any(setting => setting.Name == "he_bios_path"))
        {
            return false;
        }
        bool opening = false;
        HashSet<string> required = ["use_external_music", "external_music_path", "external_music_ext", "he_bios_path"];
        foreach (XElement setting in settings)
        {
            string key = setting.Name.LocalName;
            if (setting.Name == "ff7_external_opening_music")
            {
                if (setting.HasElements || !bool.TryParse(setting.Value.Trim(), out bool enabled))
                {
                    throw new InvalidDataException("Invalid 7th Heaven external opening music flag.");
                }
                bool selected = true;
                foreach (XAttribute attribute in setting.Attributes())
                {
                    if (attribute.Name.Namespace != XNamespace.None || !options.Keys.Contains(attribute.Name.LocalName, StringComparer.Ordinal) || !int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int expected))
                    {
                        throw new InvalidDataException("Invalid 7th Heaven external opening music selector.");
                    }
                    selected &= options[attribute.Name.LocalName] == expected;
                }
                opening |= selected && enabled;
                continue;
            }
            if (setting.Name.Namespace != XNamespace.None || setting.HasAttributes || !required.Remove(key) || key != "external_music_ext" && setting.HasElements)
            {
                throw new NotSupportedException($"Unsupported 7th Heaven PSF setting: {setting.Name}.");
            }
            string value = setting.Value.Trim().Replace('\\', '/');
            bool supported = key switch
            {
                "use_external_music" => bool.TryParse(value, out bool useMusic) && useMusic,
                "external_music_path" => value.Equals("music/psf", StringComparison.OrdinalIgnoreCase),
                "he_bios_path" => value.Equals("music/hebios.bin", StringComparison.OrdinalIgnoreCase),
                "external_music_ext" => setting.Nodes().OfType<XText>().All(text => string.IsNullOrWhiteSpace(text.Value))
                    && setting.Elements().All(element => element.Name == "ext" && !element.HasAttributes && !element.HasElements)
                    && setting.Elements().Select(element => element.Value.Trim()).SequenceEqual(Extensions, StringComparer.OrdinalIgnoreCase),
                _ => false
            };
            if (!supported)
            {
                throw new NotSupportedException($"Unsupported 7th Heaven PSF setting: {key}.");
            }
        }
        if (required.Count != 0)
        {
            throw new InvalidDataException("Incomplete 7th Heaven PSF configuration.");
        }
        metadata = metadata with { UseExternalMusic = true, ExternalMusicPath = "music/psf", ExternalMusicExtension = Extensions[0], PsfBiosPath = "music/hebios.bin", ExternalOpeningMusic = opening };
        return true;
    }

    internal static string? MapPath(string relativePath, JunctionManifestMetadata metadata)
    {
        if (metadata.PsfBiosPath is null)
        {
            if (Path.GetExtension(relativePath).ToLowerInvariant() is ".psf" or ".minipsf" or ".psflib" || relativePath.Equals("music/hebios.bin", StringComparison.OrdinalIgnoreCase) || relativePath.Equals("music/psf/config.toml", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException($"7th Heaven PSF resource '{relativePath}' requires an explicit music and BIOS configuration.");
            }
            return relativePath;
        }
        if (relativePath.StartsWith("psf/", StringComparison.OrdinalIgnoreCase) || relativePath.Equals("hebios.bin", StringComparison.OrdinalIgnoreCase))
        {
            return "music/" + relativePath;
        }
        return relativePath;
    }

    internal static void ValidateAndSelect(JunctionManifestMetadata metadata, Dictionary<string, JunctionReplacement> replacements)
    {
        if (metadata.PsfBiosPath is null)
        {
            return;
        }
        if (!replacements.TryGetValue(metadata.PsfBiosPath, out JunctionReplacement? bios))
        {
            throw new InvalidDataException("7th Heaven PSF music requires the selected BIOS file.");
        }
        using (Stream stream = bios.OpenRead())
        {
            byte[] data = new byte[524289];
            if (stream.ReadAtLeast(data, data.Length, throwOnEndOfStream: false) != 524288 || !data.AsSpan(0x80, 19).SequenceEqual("Highly Experimental"u8))
            {
                throw new InvalidDataException("Invalid Highly Experimental BIOS for 7th Heaven PSF music.");
            }
        }
        if (replacements.TryGetValue("music/psf/config.toml", out JunctionReplacement? config))
        {
            using Stream stream = config.OpenRead();
            _ = Ff7MusicResources.ReadRelativeSpeeds(stream);
        }
        // FFNx probes extensions in order for each track. Folder order resolves duplicates of one extension.
        var tracks = replacements.Keys.Where(path => path.StartsWith("music/psf/", StringComparison.OrdinalIgnoreCase) && Extensions.Contains(Path.GetExtension(path)[1..], StringComparer.OrdinalIgnoreCase))
            .GroupBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var track in tracks)
        {
            string selected = track.MinBy(path => Array.IndexOf(Extensions, Path.GetExtension(path)[1..].ToLowerInvariant()))!;
            foreach (string path in track.Where(path => path != selected))
            {
                replacements.Remove(path);
            }
        }
        if (tracks.Length == 0 || metadata.ExternalOpeningMusic && (!tracks.Any(track => track.Key.Equals("oa", StringComparison.OrdinalIgnoreCase)) || !replacements.ContainsKey("movies/opening.ogg")))
        {
            throw new InvalidDataException("7th Heaven PSF music requires playable tracks and a matching opening soundtrack when enabled.");
        }
        foreach (JunctionReplacement file in replacements.Values.Where(file => Path.GetExtension(file.RelativePath).ToLowerInvariant() is ".psf" or ".minipsf" or ".psflib"))
        {
            using Stream stream = file.OpenRead();
            byte[] bytes = Ff7MusicResources.ReadPsfBytes(stream);
            foreach (string library in PsfDocument.Read(bytes).Libraries)
            {
                string path = Ff7MusicResources.LibraryPath(library);
                if (!replacements.ContainsKey(path))
                {
                    throw new InvalidDataException($"Missing 7th Heaven PSF library: {path}.");
                }
            }
        }
    }
}
