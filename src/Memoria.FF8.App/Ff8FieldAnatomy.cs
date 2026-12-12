using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF8.Assets;

namespace Memoria.FF8;

/// <summary>Ordered anatomical attachment chains, independently checked against each selected native field model.</summary>
internal sealed record Ff8FieldAnatomy(CharacterId Character, string Library, string Source, int Head, int[] LeftArm, int[] RightArm, int[] LeftLeg, int[] RightLeg)
{
    internal string? RequiredSpringPackage { get; init; }

    internal static IReadOnlyList<Ff8FieldAnatomy> Profiles { get; } = FieldHumanoidRigProfile.Profiles.Select(profile => new Ff8FieldAnatomy(profile.Character, profile.Library, profile.Source, profile.Head, profile.LeftArm, profile.RightArm, profile.LeftLeg, profile.RightLeg)
    {
        RequiredSpringPackage = profile.Character == CharacterId.Seifer ? "Seifer Coat Physics" : null
    }).ToArray();

    internal IReadOnlyList<Ff7SemanticJointBinding> Bindings(FieldModel target, HrcHierarchy source)
    {
        if (target.Bones.Count < 3 || target.Bones[0].Parent != -1 || target.Bones[1].Parent != 0 || target.Bones[2].Parent != 0 || !Descends(target, Head, 1))
        {
            throw new NotSupportedException($"Target {Library} does not retain its anatomical torso/head contract.");
        }
        List<Ff7SemanticJointBinding> bindings = [new("hip", 2), new("chest", 1), new("head", Head)];
        AddChain(LeftArm, 1, ["l_chest", "l_collar", "l_uparm", "l_foarm", "l_hand"]);
        AddChain(RightArm, 1, ["r_chest", "r_collar", "r_uparm", "r_foarm", "r_hand"]);
        AddChain(LeftLeg, 2, ["l_hip", "l_femur", "l_tibia", "l_foot"]);
        AddChain(RightLeg, 2, ["r_hip", "r_femur", "r_tibia", "r_foot"]);
        Ff7FieldAnatomy sourceAnatomy = Ff7FieldAnatomy.Resolve(source);
        bindings = bindings.Where(binding => sourceAnatomy.Joints.ContainsKey(binding.SourceJoint)).Select(binding => binding with { SourceJoint = sourceAnatomy.Joints[binding.SourceJoint] }).ToList();
        return bindings;

        void AddChain(int[] chain, int parent, string[] names)
        {
            for (int index = 0; index < chain.Length; index++)
            {
                int bone = chain[index];
                if ((uint)bone >= target.Bones.Count || target.Bones[bone].Parent != parent)
                {
                    throw new NotSupportedException($"Target {Library} anatomical attachment {bone} has an unsupported parent.");
                }
                bindings.Add(new(names[index], bone));
                parent = bone;
            }
        }
    }

    private static bool Descends(FieldModel model, int bone, int ancestor)
    {
        while ((uint)bone < model.Bones.Count)
        {
            if (bone == ancestor)
            {
                return true;
            }
            bone = model.Bones[bone].Parent;
        }
        return false;
    }
}
