namespace Memoria.FF8.Rendering;

internal static class Ff9ModelVisibility
{
    internal static bool Visible(string path, bool battle, bool? shortHair, bool battleEquipment = true)
    {
        ReadOnlySpan<char> root = path;
        int slash = root.IndexOf('/');
        if (slash >= 0)
        {
            root = root[..slash];
        }
        return root switch
        {
            "field_model" => !battle,
            "battle_model" => battle && battleEquipment,
            "long_hair" => shortHair != true,
            "short_hair" => shortHair != false,
            _ => true
        };
    }
}
