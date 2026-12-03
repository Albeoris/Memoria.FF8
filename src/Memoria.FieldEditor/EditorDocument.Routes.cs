using Memoria.FF8.Mods;

namespace Memoria.FieldEditor;

internal readonly record struct EditorWaypoint(int X, int Y, int Z, int StopDistance);

internal sealed partial class EditorDocument
{
    private const string WaypointTitle = "Route waypoints";
    private const string RemovedWaypointTitle = "Removed route point";

    public IReadOnlyList<EditorWaypoint> Waypoints(EditorSite site)
    {
        FieldScriptEdit? edit = RouteEdit(site);
        if (edit is null)
        {
            return [];
        }
        return edit.Actions.Chunk(5)
            .Select(words => new EditorWaypoint(words[0].Parameter!.Value, words[1].Parameter!.Value, words[2].Parameter!.Value, words[3].Parameter!.Value))
            .ToArray();
    }

    public void SetWaypoints(EditorSite site, IReadOnlyList<EditorWaypoint> points)
    {
        if (site.Kind != EditorSiteKind.Move || points.Any(point => point.X is < short.MinValue or > short.MaxValue || point.Y is < short.MinValue or > short.MaxValue || point.Z is < short.MinValue or > short.MaxValue || point.StopDistance is < 0 or > short.MaxValue))
        {
            throw new InvalidDataException("Route points require a native movement anchor and signed field coordinates.");
        }
        FieldScriptEdit? previous = RouteEdit(site);
        List<FieldScriptEdit> edits = ActiveEdits.Where(edit => edit != previous).ToList();
        if (points.Count > 0)
        {
            string opcode = FieldScriptCompiler.ReadInstructions(Field.Program)[site.Operation].Opcode;
            FieldScriptAction[] actions = points.SelectMany(point => new FieldScriptAction[] { Push(point.X), Push(point.Y), Push(point.Z), Push(point.StopDistance), new() { Opcode = opcode } }).ToArray();
            edits.Add(Field.Insert(site.ScriptPointer, site.Start, actions) with { Title = WaypointTitle });
        }
        FieldScriptPatch candidate = WithEdits(edits.OrderBy(edit => edit.Operation).ToArray());
        if (points.Count > 0)
        {
            _ = Compile(candidate);
        }
        Change(candidate);
    }

    private FieldScriptEdit? RouteEdit(EditorSite site)
    {
        return ActiveEdits.FirstOrDefault(edit => edit.Title == WaypointTitle && edit.ScriptPointer == site.ScriptPointer && edit.Operation == site.Start && edit.Expect.Count == 0 && edit.Actions.Count > 0 && edit.Actions.Count % 5 == 0 && edit.Actions.Chunk(5).All(words => words.Take(4).All(word => word.Opcode == "PSHN_L" && word.Parameter is not null) && words[4].Opcode is "MOVE" or "RMOVE" or "FMOVE" or "RFMOVE"));
    }

    public bool IsRoutePointRemoved(EditorSite site) => ActiveEdits.Any(edit => edit.ScriptPointer == site.ScriptPointer && edit.Operation == site.Start && edit.Title == RemovedWaypointTitle && edit.Actions.Count == 0);

    public void RemoveRoutePoint(EditorSite site)
    {
        if (site.Kind != EditorSiteKind.Move || IsRoutePointRemoved(site))
        {
            return;
        }
        FieldScriptEdit removal = Field.Replace(site.ScriptPointer, site.Start, site.Operation - site.Start + 1, []) with { Title = RemovedWaypointTitle };
        FieldScriptPatch candidate = WithEdits(ActiveEdits.Where(edit => edit.ScriptPointer != site.ScriptPointer || edit.Expect.Count == 0 || edit.Operation < site.Start || edit.Operation > site.Operation).Append(removal).OrderBy(edit => edit.Operation).ToArray());
        _ = Compile(candidate);
        Change(candidate);
    }

    public void ReorderRoutePoints(EditorSite point, EditorSite peer)
    {
        if (Field.RouteNeighbor(point, -1) != peer && Field.RouteNeighbor(point, 1) != peer || IsRoutePointRemoved(point) || IsRoutePointRemoved(peer) || Waypoints(point).Count != 0 || Waypoints(peer).Count != 0)
        {
            throw new InvalidDataException("Choose consecutive native points with no intervening branch, condition or authored waypoint.");
        }
        int[] first = point.Arguments.Select((_, index) => Value(point, index)).ToArray();
        int[] second = peer.Arguments.Select((_, index) => Value(peer, index)).ToArray();
        HashSet<int> peerWords = peer.Arguments.Select(argument => argument.Operation).ToHashSet();
        List<FieldScriptEdit> firstChanged = ValueEdits(point, second);
        List<FieldScriptEdit> secondChanged = ValueEdits(peer, first);
        bool IsPeerOperand(FieldScriptEdit edit) => edit.ScriptPointer == peer.ScriptPointer && edit.Expect.Count == 1 && peerWords.Contains(edit.Operation);
        FieldScriptPatch candidate = WithEdits(firstChanged.Where(edit => !IsPeerOperand(edit)).Concat(secondChanged.Where(IsPeerOperand)).OrderBy(edit => edit.Operation).ToArray());
        _ = Compile(candidate);
        Change(candidate);
    }
}
