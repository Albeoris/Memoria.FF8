using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public static class Ff7DialogueExport
{
    public static IEnumerable<KeyValuePair<string, string>> Fields(string path, bool japanese = false, CancellationToken cancellation = default)
    {
        using LgpArchive archive = LgpArchive.Open(path);
        IReadOnlyList<string> maps = PcFieldMapList.Read(archive.ReadEntry(archive.Find("maplist").Single()));
        HashSet<string> names = new(maps, StringComparer.OrdinalIgnoreCase);
        foreach (LgpEntry entry in archive.Entries.Where(entry => names.Contains(entry.Name) || (entry.Name.EndsWith(".NX", StringComparison.OrdinalIgnoreCase) || entry.Name.EndsWith(".XOne", StringComparison.OrdinalIgnoreCase)) && names.Contains(Path.GetFileNameWithoutExtension(entry.Name))))
        {
            cancellation.ThrowIfCancellationRequested();
            PcFieldFile field = PcFieldFile.ReadCompressed(archive.ReadEntry(entry));
            PcFieldScripts scripts = PcFieldScripts.Read(field.GetSection(PcFieldSectionKind.ScriptAndText).Span, japanese);
            for (int index = 0; index < scripts.Texts.Count; index++)
            {
                if (scripts.IsAudioPointer(index))
                {
                    continue;
                }
                string source;
                try
                {
                    source = Ff7DialogueText.Export(Ff7DialogueText.ReadSource(scripts.Texts[index].Span, japanese));
                }
                catch (InvalidDataException error)
                {
                    // Some original directories point into binary data. Keep the ordinal and the diagnostic visible.
                    source = $"[Invalid FFVII text: {error.Message}]";
                }
                yield return new(Ff7TextKeys.Field(entry.Name, index), source);
            }
        }
    }

    public static IEnumerable<KeyValuePair<string, string>> World(string path, bool japanese = false, Func<byte, string>? glyph = null)
    {
        using LgpArchive archive = LgpArchive.Open(path);
        IReadOnlyList<ReadOnlyMemory<byte>> texts = PcWorldText.Read(archive.ReadEntry(archive.Find("mes").Single()), japanese);
        for (int index = 0; index < texts.Count; index++)
        {
            yield return new(Ff7TextKeys.World(index), Ff7DialogueText.Export(FieldText.Read(texts[index].Span, japanese), glyph));
        }
    }
}
