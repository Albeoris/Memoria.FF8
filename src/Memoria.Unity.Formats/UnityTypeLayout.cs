namespace Memoria.Unity.Formats;

internal static class UnityTypeLayout
{
    public static UnityTypeNode Leaf(string type, string name, int size, bool aligned = false)
    {
        return new UnityTypeNode(type, name, size, -1, 1, aligned ? 0x4000 : 0, false, []);
    }

    public static UnityTypeNode Pointer(string type, string name)
    {
        return new UnityTypeNode($"PPtr<{type}>", name, 12, -1, 1, 0, false, [Leaf("int", "m_FileID", 4), Leaf("SInt64", "m_PathID", 8)]);
    }

    public static UnityTypeNode Group(string type, string name, IReadOnlyList<UnityTypeNode> children)
    {
        return new UnityTypeNode(type, name, -1, -1, 1, 0x8000, false, children);
    }

    public static UnityTypeNode Collection(string type, string name, UnityTypeNode element)
    {
        UnityTypeNode array = new("Array", "Array", -1, -1, 1, 0x4000, true, [Leaf("int", "size", 4), element]);
        return Group(type, name, [array]);
    }

    public static UnityTypeNode StringNode(string name)
    {
        return Collection("string", name, Leaf("char", "data", 1));
    }
}
