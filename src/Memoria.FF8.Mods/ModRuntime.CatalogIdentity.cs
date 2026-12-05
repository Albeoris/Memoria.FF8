using System.Runtime.InteropServices;

namespace Memoria.FF8.Mods;

public sealed partial class ModRuntime
{
    private sealed class CatalogIdentity
    {
        private readonly record struct Entry(string? Metadata, long FileRevision);

        private readonly List<Entry> entries = [];

        public CatalogIdentity(params string[] settings)
        {
            foreach (string value in settings)
            {
                Add(value);
            }
        }

        public void Add(string metadata)
        {
            entries.Add(new(metadata, 0));
        }

        public void AddFile(long revision)
        {
            // A discovery reuses a file revision only for the same key and read contract.
            entries.Add(new(null, revision));
        }

        public bool Matches(CatalogIdentity? other)
        {
            return other is not null && CollectionsMarshal.AsSpan(entries).SequenceEqual(CollectionsMarshal.AsSpan(other.entries));
        }
    }
}
