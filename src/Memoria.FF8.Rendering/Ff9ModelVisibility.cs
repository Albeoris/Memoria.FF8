using System.Globalization;
using Memoria.FF9.Runtime;
using Memoria.Unity.Formats;

namespace Memoria.FF8.Rendering;

internal static class Ff9ModelVisibility
{
    private static ReadOnlySpan<char> Root(string path)
    {
        ReadOnlySpan<char> root = path;
        int slash = root.IndexOf('/');
        return slash < 0 ? root : root[..slash];
    }

    internal static int MeshIndex(ReadOnlySpan<char> name)
    {
        return name.StartsWith("mesh", StringComparison.Ordinal) && int.TryParse(name[4..], NumberStyles.None, CultureInfo.InvariantCulture, out int index) ? index : -1;
    }

    internal static bool FieldVisible(string path, FieldActor actor)
    {
        // A field command selects a direct child of the model. Its whole subtree shares the switch.
        ReadOnlySpan<char> root = Root(path);
        if (actor.HiddenMeshes.Count != 0)
        {
            // A model with alternate hairstyles uses the selected hair group in place of mesh1.
            int index = root switch
            {
                "short_hair" or "long_hair" when actor.ShortHair.HasValue => 1,
                "mesh1" when actor.ShortHair.HasValue => -1,
                _ => MeshIndex(root)
            };
            if (index is >= 0 and < 16 && actor.HiddenMeshes.Contains(index))
            {
                return false;
            }
        }
        return VariantVisible(root, false, actor.ShortHair, false);
    }

    internal static bool BattleVisible(string path, bool? shortHair, bool battleEquipment = true)
    {
        return VariantVisible(Root(path), true, shortHair, battleEquipment);
    }

    internal static bool ActorVisible(UnityModel model, int index, bool field, bool? shortHair, bool battleEquipment, int hiddenMeshes = 0)
    {
        return VariantVisible(Root(model.Nodes[index].Path), !field, shortHair, battleEquipment) && GroupVisible(model, index, hiddenMeshes);
    }

    internal static bool GroupVisible(UnityModel model, int index, int hiddenMeshes)
    {
        while (index >= 0)
        {
            UnityModelNode node = model.Nodes[index];
            if (!node.Active)
            {
                return false;
            }
            int mesh = MeshIndex(node.Name);
            if (mesh is >= 0 and < 32 && (hiddenMeshes & (1 << mesh)) != 0)
            {
                return false;
            }
            index = node.ParentIndex;
        }
        return true;
    }

    private static bool VariantVisible(ReadOnlySpan<char> root, bool battle, bool? shortHair, bool battleEquipment)
    {
        return root switch
        {
            "field_model" => !battle,
            "battle_model" => battleEquipment,
            "long_hair" => shortHair != true,
            "short_hair" => shortHair != false,
            _ => true
        };
    }
}
