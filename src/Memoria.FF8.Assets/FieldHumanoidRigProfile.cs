using Albeoris.Games.FF8.Jsm.Core;

namespace Memoria.FF8.Assets;

/// <summary>Verified attachment chains for the original party field models.</summary>
internal sealed record FieldHumanoidRigProfile(CharacterId Character, string Library, string Source, int Head, int[] LeftArm, int[] RightArm, int[] LeftLeg, int[] RightLeg)
{
    internal static IReadOnlyList<FieldHumanoidRigProfile> Profiles { get; } =
    [
        new(CharacterId.Squall, "d000", "field/bghall_1/0", 9, [3, 8, 13, 17, 21], [5, 10, 14, 18, 22], [6, 11, 15, 19], [7, 12, 16, 20]),
        new(CharacterId.Zell, "d009", "field/test3/4", 9, [3, 8, 13, 17, 21], [5, 10, 14, 18, 22], [6, 11, 15, 19], [7, 12, 16, 20]),
        new(CharacterId.Irvine, "d015", "field/bchtl1a/5", 10, [3, 9, 17, 24, 31], [6, 14, 21, 28, 33], [7, 15, 22, 29], [8, 16, 23, 30]),
        new(CharacterId.Quistis, "d018", "field/test1/2", 9, [3, 8, 13, 19, 25], [5, 10, 16, 22, 26], [6, 11, 17, 23], [7, 12, 18, 24]),
        new(CharacterId.Rinoa, "d024", "field/test/2", 10, [3, 9, 15, 21, 26], [5, 11, 17, 23, 28], [7, 13, 19, 24], [8, 14, 20, 25]),
        new(CharacterId.Selphie, "d027", "field/test/1", 9, [3, 8, 13, 18, 23], [5, 10, 15, 20, 24], [6, 11, 16, 21], [7, 12, 17, 22]),
        new(CharacterId.Seifer, "d032", "field/test3/2", 18, [4, 16, 27, 35, 39], [7, 19, 28, 36, 40], [9, 21, 29, 37], [10, 22, 30, 38]),
        new(CharacterId.Edea, "d041", "field/test3/11", 10, [3, 8, 15, 19, 23], [5, 11, 16, 20, 24], [6, 13, 17, 21], [7, 14, 18, 22]),
        new(CharacterId.Laguna, "d043", "field/test5/8", 10, [3, 8, 15, 22, 27], [5, 11, 18, 24, 28], [6, 13, 20, 25], [7, 14, 21, 26]),
        new(CharacterId.Kiros, "d045", "field/test7/8", 9, [3, 8, 13, 18, 25], [5, 10, 15, 22, 29], [6, 11, 16, 23], [7, 12, 17, 24]),
        new(CharacterId.Ward, "d047", "field/test7/9", 9, [3, 8, 15, 25, 29], [5, 10, 16, 26, 30], [6, 11, 17, 27], [7, 13, 21, 28])
    ];

    internal bool Matches(IReadOnlyList<ModelBone> bones)
    {
        if (bones.Count < 3 || bones[0].Parent != -1 || bones[1].Parent != 0 || bones[2].Parent != 0)
        {
            return false;
        }
        int ancestor = Head;
        for (int depth = 0; depth < bones.Count && (uint)ancestor < bones.Count && ancestor != 1; depth++)
        {
            ancestor = bones[ancestor].Parent;
        }
        return ancestor == 1 && Chain(LeftArm, 1) && Chain(RightArm, 1) && Chain(LeftLeg, 2) && Chain(RightLeg, 2);

        bool Chain(int[] joints, int parent)
        {
            foreach (int joint in joints)
            {
                if ((uint)joint >= bones.Count || bones[joint].Parent != parent)
                {
                    return false;
                }
                parent = joint;
            }
            return true;
        }
    }

    internal static void Identify(FieldModel native, EditableBone[] bones)
    {
        FieldHumanoidRigProfile? profile = Profiles.FirstOrDefault(item => item.Library.Equals(native.MainCharacterSourceId, StringComparison.OrdinalIgnoreCase));
        if (profile is null || !profile.Matches(native.Bones))
        {
            return;
        }
        Set(2, "hips");
        Set(1, "chest");
        Set(profile.Head, "head");
        Side("left", profile.LeftArm, profile.LeftLeg);
        Side("right", profile.RightArm, profile.RightLeg);

        void Side(string side, int[] arm, int[] leg)
        {
            Set(arm[1], side + "Shoulder");
            Set(arm[2], side + "UpperArm");
            Set(arm[3], side + "LowerArm");
            Set(arm[4], side + "Hand");
            Set(leg[1], side + "UpperLeg");
            Set(leg[2], side + "LowerLeg");
            Set(leg[3], side + "Foot");
        }

        void Set(int index, string role)
        {
            bones[index] = bones[index] with { SemanticId = role };
        }
    }
}
