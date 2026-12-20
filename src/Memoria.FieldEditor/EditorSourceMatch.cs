namespace Memoria.FieldEditor;

internal readonly record struct EditorSourceMatch(int Offset, int Number, int Count, bool Wrapped)
{
    public static EditorSourceMatch? Find(string source, string query, int from, bool backwards)
    {
        if (query.Length == 0)
        {
            return null;
        }
        int count = 0;
        int selected = 0;
        int offset = 0;
        int boundary = 0;
        for (int start = 0; start < source.Length;)
        {
            int hit = source.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
            if (hit < 0)
            {
                break;
            }
            count++;
            start = hit + query.Length;
            if (backwards || count == 1)
            {
                boundary = hit;
            }
            if (backwards ? start <= from : selected == 0 && hit >= from)
            {
                selected = count;
                offset = hit;
            }
        }
        if (count == 0)
        {
            return null;
        }
        return selected == 0 ? new(boundary, backwards ? count : 1, count, true) : new(offset, selected, count, false);
    }
}
