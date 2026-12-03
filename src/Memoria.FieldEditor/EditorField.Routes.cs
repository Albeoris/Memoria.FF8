namespace Memoria.FieldEditor;

internal sealed partial class EditorField
{
    public EditorSite? RouteNeighbor(EditorSite point, int direction)
    {
        if (point.Kind != EditorSiteKind.Move || direction is not (-1 or 1))
        {
            return null;
        }
        EditorSite? neighbor = Sites.FirstOrDefault(candidate => candidate.ScriptPointer == point.ScriptPointer && candidate.Kind == EditorSiteKind.Move && (direction < 0 ? candidate.Operation + 1 == point.Start : candidate.Start == point.Operation + 1));
        return neighbor is not null && CanInsertAfter(direction < 0 ? neighbor : point) ? neighbor : null;
    }
}
