using System.Collections.Frozen;

namespace Memoria.FF8.Mods;

public sealed record JunctionHextOwner(string PackageId, JunctionHextDocument Document, JunctionHextSection Section);
public sealed record JunctionHextIntersection(uint StartRva, ulong EndRva, JunctionHextSource First, JunctionHextSource Second);
public sealed record JunctionHextConflict(JunctionHextOwner First, JunctionHextOwner Second, IReadOnlyList<JunctionHextIntersection> Intersections);
public sealed record JunctionHextAnalysis(IReadOnlyList<JunctionHextConflict> Conflicts, IReadOnlySet<string> IndeterminateProfiles);

public static class JunctionHextOverlap
{
    private const int MaximumIntervals = 65536;
    private const int MaximumIntersections = 65536;

    public static JunctionHextAnalysis Analyze(IEnumerable<(string PackageId, JunctionHextDocument Document)> documents)
    {
        List<JunctionHextConflict> conflicts = [];
        HashSet<string> indeterminate = new(StringComparer.Ordinal);
        foreach (var profile in documents.GroupBy(input => input.Document.TargetProfile, StringComparer.Ordinal))
        {
            if (profile.Any(input => !input.Document.IsComplete))
            {
                indeterminate.Add(profile.Key);
            }
            if (!Sweep(profile, conflicts))
            {
                indeterminate.Add(profile.Key);
            }
        }
        return new(conflicts.AsReadOnly(), indeterminate.ToFrozenSet(StringComparer.Ordinal));
    }

    private static bool Sweep(IEnumerable<(string PackageId, JunctionHextDocument Document)> profile, List<JunctionHextConflict> results)
    {
        List<JunctionHextOwner> owners = [];
        List<IndexedWrite> writes = [];
        foreach ((string packageId, JunctionHextDocument document) in profile)
        {
            foreach (JunctionHextSection section in document.Sections.Where(section => section.Writes.Count != 0))
            {
                if (section.Writes.Count > MaximumIntervals - writes.Count)
                {
                    return false;
                }
                int owner = owners.Count;
                owners.Add(new(packageId, document, section));
                foreach (JunctionHextWrite write in section.Writes)
                {
                    writes.Add(new(writes.Count, owner, write));
                }
            }
        }
        Dictionary<(int First, int Second), List<JunctionHextIntersection>> intersections = [];
        PriorityQueue<IndexedWrite, ulong> ending = new();
        Dictionary<int, IndexedWrite> active = [];
        int intersectionCount = 0;
        bool complete = true;
        foreach (IndexedWrite current in writes.OrderBy(write => write.Write.Rva).ThenBy(write => write.Index))
        {
            while (ending.TryPeek(out IndexedWrite expired, out ulong end) && end <= current.Write.Rva)
            {
                ending.Dequeue();
                active.Remove(expired.Index);
            }
            foreach (IndexedWrite previous in active.Values)
            {
                if (intersectionCount == MaximumIntersections)
                {
                    complete = false;
                    break;
                }
                (IndexedWrite first, IndexedWrite second) = previous.Owner <= current.Owner ? (previous, current) : (current, previous);
                var key = (first.Owner, second.Owner);
                if (!intersections.TryGetValue(key, out List<JunctionHextIntersection>? spans))
                {
                    spans = [];
                    intersections.Add(key, spans);
                }
                spans.Add(new(current.Write.Rva, Math.Min(previous.Write.EndRva, current.Write.EndRva), first.Write.Source, second.Write.Source));
                intersectionCount++;
            }
            if (!complete)
            {
                break;
            }
            ending.Enqueue(current, current.Write.EndRva);
            active.Add(current.Index, current);
        }
        foreach (var pair in intersections.OrderBy(pair => pair.Key.First).ThenBy(pair => pair.Key.Second))
        {
            results.Add(new(owners[pair.Key.First], owners[pair.Key.Second], pair.Value.AsReadOnly()));
        }
        return complete;
    }

    private readonly record struct IndexedWrite(int Index, int Owner, JunctionHextWrite Write);
}
