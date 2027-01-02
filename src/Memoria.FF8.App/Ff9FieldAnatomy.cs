using System.Globalization;
using Memoria.Unity.Formats;
using Limb = Memoria.FF8.Ff9FieldAnatomy.Limb;

namespace Memoria.FF8;

/// <summary>Field skeletons share anatomical roles across costumes, but their numbered Unity joints change.</summary>
internal sealed record Ff9FieldAnatomy(int Root, int Hip, int Chest, int Head, Limb LeftArm, Limb RightArm, Limb LeftLeg, Limb RightLeg)
{
    internal readonly record struct Limb(int Upper, int Lower, int End, int Grip = -1);

    internal static Ff9FieldAnatomy Eighth(Ff8FieldAnatomy anatomy)
    {
        return new(0, 2, 1, anatomy.Head, LimbOf(anatomy.LeftArm), LimbOf(anatomy.RightArm), LimbOf(anatomy.LeftLeg), LimbOf(anatomy.RightLeg));

        static Limb LimbOf(int[] chain) => new(chain[^3], chain[^2], chain[^1]);
    }

    internal static Ff9FieldAnatomy Resolve(string geometry, UnityModel model)
    {
        // Use the resolved model file. Positive local X matches the left chains of the guest rigs.
        return geometry switch
        {
            "GEO_MAIN_F0_ZDN" => Rig(14, 1, 8, new(10, 11, 12, 13), new(3, 4, 5, 6), new(20, 21, 22), new(16, 17, 18)),
            "GEO_MAIN_F1_ZDN" => Rig(1, 14, 21, new(16, 17, 18, 19), new(23, 24, 25, 26), new(7, 8, 9), new(11, 12, 13)),
            "GEO_MAIN_F2_ZDN" => Rig(1, 12, 18, new(14, 15, 16), new(20, 21, 22), new(7, 8, -1), new(10, 11, -1)),
            "GEO_MAIN_F0_VIV" => Rig(1, 12, 19, new(14, 15, 16, 17), new(25, 26, 27), new(5, 6, 7), new(9, 10, 11)),
            "GEO_MAIN_F0_GRN" => Rig(1, 10, 19, new(12, 13, 14, 15), new(24, 25, 26, 27), new(3, 4, 5), new(7, 8, 9)),
            "GEO_MAIN_F3_GRN" => Rig(1, 13, 22, new(15, 16, 17, 18), new(28, 29, 30, 31), new(5, 6, 7), new(10, 11, 12)),
            "GEO_MAIN_F5_GRN" => Rig(1, 10, 16, new(12, 13, 14), new(21, 22, 23), new(5, 6, -1), new(8, 9, -1)),
            "GEO_MAIN_F8_GRN" => Rig(1, 12, 26, new(14, 15, 16), new(28, 29, 30), new(7, 8, -1), new(10, 11, -1)),
            "GEO_MAIN_F9_GRN" => Rig(14, 1, 7, new(11, 12, 13), new(3, 4, 5), new(22, 23, 24), new(16, 17, 18)),
            "GEO_MAIN_F0_STN" or "GEO_MAIN_F1_STN" => Rig(1, 10, 20, new(13, 14, 15, 16), new(23, 24, 25), new(3, 4, 5), new(7, 8, 9)),
            "GEO_MAIN_F0_FRJ" => Rig(0, 1, 8, new(10, 11, 12), new(3, 4, 5, 6), new(21, 22, 23), new(15, 16, 17)),
            "GEO_MAIN_F0_KUI" => Rig(15, 1, 7, new(11, 12, 13, 14), new(3, 4, 5), new(21, 22, 23), new(17, 18, 19)),
            "GEO_MAIN_F0_EIK" => Rig(1, 10, 19, new(12, 13, 14, 15), new(21, 22, 23), new(3, 4, 5), new(7, 8, 9)),
            "GEO_MAIN_F0_SLM" => Rig(1, 11, 18, new(14, 15, 16), new(21, 22, 23), new(3, 4, 5), new(7, 8, 9)),
            "GEO_SUB_F0_CNA" => Rig(1, 10, 12, new(22, 23, 24, 25), new(18, 19, 20), new(7, 8, 9), new(3, 4, 5)),
            "GEO_SUB_F0_MRC" => Rig(17, 1, 8, new(3, 4, 5, 6), new(14, 15, 16), new(23, 24, 25), new(19, 20, 21)),
            "GEO_SUB_F0_BLN" or "GEO_SUB_F1_BLN" => Rig(15, 1, 3, new(11, 12, 13, 14), new(6, 7, 8, 9), new(21, 22, 23), new(17, 18, 19)),
            "GEO_SUB_F0_BTX" => Rig(1, 11, 18, new(13, 14, 15, 16), new(23, 24, 25, 26), new(4, 5, 6), new(8, 9, 10)),
            _ => throw new NotSupportedException($"No field skeleton binding for {geometry}.")
        };

        Ff9FieldAnatomy Rig(int hip, int chest, int head, Limb leftArm, Limb rightArm, Limb leftLeg, Limb rightLeg)
        {
            return new(Node(0), Node(hip), Node(chest), Node(head), Chain(leftArm), Chain(rightArm), Chain(leftLeg), Chain(rightLeg));
        }

        Limb Chain(Limb limb)
        {
            Limb result = new(Node(limb.Upper), Node(limb.Lower), Node(limb.End), Node(limb.Grip));
            if (model.Nodes[result.Lower].ParentIndex != result.Upper || result.End >= 0 && model.Nodes[result.End].ParentIndex != result.Lower || result.Grip >= 0 && model.Nodes[result.Grip].ParentIndex != result.End)
            {
                throw new InvalidDataException($"The field skeleton of {geometry} has an incompatible limb hierarchy.");
            }
            return result;
        }

        int Node(int number)
        {
            if (number < 0)
            {
                return -1;
            }
            string name = "bone" + number.ToString("D3", CultureInfo.InvariantCulture);
            int index = model.FindNode(name);
            return index >= 0 ? index : throw new InvalidDataException($"Missing {name} on field skeleton {geometry}.");
        }
    }
}
