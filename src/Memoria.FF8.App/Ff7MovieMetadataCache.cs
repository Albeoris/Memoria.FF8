using Memoria.FF8.Media;

namespace Memoria.FF8;

/// <summary>Exact immutable probe facts across FFVII requests; native camera cursors stay with each request.</summary>
internal sealed class Ff7MovieMetadataCache(string toolsDirectory, Func<string, string, MovieInformation>? probe = null)
{
    private const int Capacity = 16;
    private readonly LinkedList<Entry> recent = [];
    private readonly Func<string, string, MovieInformation> read = probe ?? FfmpegMovieDecoder.Probe;

    internal MovieInformation Read(byte disc, int id, string path)
    {
        using MovieFileRead selected = new(path);
        return Read(disc, id, selected);
    }

    internal MovieInformation Read(byte disc, int id, MovieFileRead selected)
    {
        MovieFileVersion revision = selected.Version;
        LinkedListNode<Entry>? current = recent.First;
        while (current is not null)
        {
            Entry candidate = current.Value;
            if (candidate.Disc == disc && candidate.Id == id && candidate.Revision.Path == revision.Path)
            {
                recent.Remove(current);
                if (candidate.Revision == revision)
                {
                    recent.AddFirst(current);
                    return candidate.Information;
                }
                break;
            }
            current = current.Next;
        }
        MovieInformation information = read(toolsDirectory, revision.Path);
        selected.Validate(revision.Path, revision);
        information = information with { SourceVersion = revision };
        recent.AddFirst(new Entry(disc, id, revision, information));
        if (recent.Count > Capacity)
        {
            recent.RemoveLast();
        }
        return information;
    }

    private sealed record Entry(byte Disc, int Id, MovieFileVersion Revision, MovieInformation Information);
}
