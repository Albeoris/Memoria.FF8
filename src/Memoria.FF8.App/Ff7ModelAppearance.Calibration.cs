using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed record Ff7AppearanceCalibration(Matrix4x4 Transform, float FacingRadians, Vector3 SourceForward, Vector3 TargetForward, bool FirstHandIsLeft, float HandSideAlignment);

internal sealed partial class Ff7ModelAppearance
{
    public const string StandardFieldSquallProfileVersion = "ff7-cloud-field-to-ff8-field-d000-v2";
    public const string LegacyStandardFieldSquallProfileVersion = "ff7-cloud-aaaa-to-ff8-field-d000-v1";
    private const string ParachuteCloudRig = "C01436A1B849BD234117870AC2F239F1A29D02D84875A1839FEA8CB24BE8D8C3";
    private const string CloseupCloudRig = "A057CEA5A410EEB03236E35337E04A8D056B959A0797EE22A169FBC3A93D8F6F";

    private const string StandardFieldSquallRig = "ff8/field/rig/EC6C2019C6DCE78C9139054606A84422C426A40840EDE4D2B0EBA63E16893FE1";
    private const string OpeningCloudRig = "0F96ADB43ECEDBBC0375FBA00AE29DB330F725A049F2F04915FAA339D71E3EED";

    public string ProfileId { get; private init; } = "explicit-field-appearance";

    /// <summary>Creates the explicit opening Cloud-to-standard-field-Squall profile from caller-selected installations.</summary>
    public static Ff7ModelAppearance CreateStandardFieldSquall(Ff7Installation installation, GameAssets assets)
    {
        Ff7FieldResources field = Ff7FieldResources.Load(installation, "md1stin");
        using LgpArchive characters = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(characters, field.Models.Models[0]);
        ModelCatalogEntry entry = assets.GetFieldModelSource("bghall_1", 0);
        var catalog = Memoria.FF8.Assets.FieldCharacterCatalog.Create([entry], assets.LoadFieldModelSource);
        FieldModel target = assets.LoadFieldModelSource(entry);
        if (entry.ModelLibraryResource != "field/main_chr/d000.mch" || catalog.GetSource(entry.Id).RigId != StandardFieldSquallRig || Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy) != OpeningCloudRig)
        {
            throw new NotSupportedException("The selected field source does not implement the standard field Squall rig profile.");
        }
        Ff7AppearanceCalibration measured = CalibrateNeutralGeometry(target, field.Models.Models[0], original, [19, 20], 21, 22);
        if (!measured.FirstHandIsLeft)
        {
            throw new NotSupportedException("The selected standard field geometry does not retain the calibrated anatomical sides.");
        }
        Ff7SemanticRetargeter retargeter = new(target, field.Models.Models[0], original, measured.Transform, StandardFieldSquallJoints, StandardFieldSquallFeet);
        Dictionary<string, string> motions = new(StringComparer.OrdinalIgnoreCase)
        {
            ["acfe.a"] = catalog.GetAnimation(entry.Id, 0).Id,
            ["aaff.a"] = catalog.GetAnimation(entry.Id, 1).Id,
            ["aaga.a"] = catalog.GetAnimation(entry.Id, 2).Id
        };
        Ff7ModelAppearance appearance = new(assets, catalog, entry.Id, "aaaa.hrc", measured.Transform, motions, retargeter, ["aaff.a", "aaga.a"], holdUnmappedAnimations: true)
        {
            ExpectedSourceRig = Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy),
            calibrationDescriptorScale = float.Parse(field.Models.Models[0].Scale, System.Globalization.CultureInfo.InvariantCulture),
            ProfileId = StandardFieldSquallProfileVersion + "/" + catalog.GetSource(entry.Id).RigId
        };
        Ff7FieldResources closeupField = Ff7FieldResources.Load(installation, "rootmap");
        PcFieldModelDescriptor closeupDescriptor = closeupField.Models.Models.Single(model => Path.GetFileName(model.Hrc).Equals("clgd.hrc", StringComparison.OrdinalIgnoreCase));
        Ff7FieldModelResources closeup = Ff7FieldModelResources.Load(characters, closeupDescriptor);
        if (Ff7SemanticRetargeter.HierarchyIdentity(closeup.Hierarchy) != CloseupCloudRig)
        {
            throw new NotSupportedException("The selected closeup Cloud source does not implement its ordered anatomical rig profile.");
        }
        Ff7AppearanceCalibration closeupCalibration = CalibrateNeutralGeometry(target, closeupDescriptor, closeup, [19, 20], 21, 22);
        if (!closeupCalibration.FirstHandIsLeft)
        {
            throw new NotSupportedException("The closeup Cloud source does not retain the calibrated anatomical sides.");
        }
        Ff7FootContactBinding closeupFeet = new(["l_foot", "l_toes", "r_foot", "r_toes"], [19, 20]);
        Ff7SemanticRetargeter closeupRetargeter = new(target, closeupDescriptor, closeup, closeupCalibration.Transform, StandardFieldSquallJoints, closeupFeet);
        appearance.variants.Add("clgd.hrc", new(assets, catalog, entry.Id, "clgd.hrc", closeupCalibration.Transform, new Dictionary<string, string>(), closeupRetargeter, holdUnmappedAnimations: true)
        {
            ExpectedSourceRig = Ff7SemanticRetargeter.HierarchyIdentity(closeup.Hierarchy),
            calibrationDescriptorScale = float.Parse(closeupDescriptor.Scale, System.Globalization.CultureInfo.InvariantCulture),
            ProfileId = appearance.ProfileId
        });
        Ff7FieldResources wallMarket = Ff7FieldResources.Load(installation, "mrkt2");
        PcFieldModelDescriptor dressedDescriptor = wallMarket.Models.Models.Single(model => Path.GetFileName(model.Hrc).Equals("dlfb.hrc", StringComparison.OrdinalIgnoreCase));
        Ff7FieldModelResources dressed = Ff7FieldModelResources.Load(characters, dressedDescriptor);
        appearance.variants.Add("dlfb.hrc", CreateFieldCharacter(assets, 0, dressedDescriptor, dressed));
        Ff7FieldResources parachuteField = Ff7FieldResources.Load(installation, "fship_12");
        PcFieldModelDescriptor parachuteDescriptor = parachuteField.Models.Models.Single(model => Path.GetFileName(model.Hrc).Equals("afie.hrc", StringComparison.OrdinalIgnoreCase));
        Ff7FieldModelResources parachute = Ff7FieldModelResources.Load(characters, parachuteDescriptor);
        if (Ff7SemanticRetargeter.HierarchyIdentity(parachute.Hierarchy) != ParachuteCloudRig)
        {
            throw new NotSupportedException("The selected parachute Cloud source does not implement its ordered anatomical rig profile.");
        }
        appearance.variants.Add("afie.hrc", CreateFieldCharacter(assets, 0, parachuteDescriptor, parachute));
        return appearance;
    }

    internal static Ff7FootContactBinding StandardFieldSquallFeet { get; } = new(["l_foot", "r_foot"], [19, 20]);

    internal static IReadOnlyList<Ff7SemanticJointBinding> StandardFieldSquallJoints { get; } = Array.AsReadOnly<Ff7SemanticJointBinding>(
    [
        new("hip", 2), new("chest", 1), new("head", 9),
        new("l_chest", 3), new("l_collar", 8), new("l_uparm", 13), new("l_foarm", 17), new("l_hand", 21),
        new("r_chest", 5), new("r_collar", 10), new("r_uparm", 14), new("r_foarm", 18), new("r_hand", 22),
        new("l_hip", 6), new("l_femur", 11), new("l_tibia", 15), new("l_foot", 19),
        new("r_hip", 7), new("r_femur", 12), new("r_tibia", 16), new("r_foot", 20)
    ]);
    /// <summary>Aligns the neutral facing axes, then matches height and foot anchor.</summary>
    public static Ff7AppearanceCalibration CalibrateNeutralGeometry(FieldModel target, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, IReadOnlyList<int> targetFeet, int firstHand, int secondHand, IReadOnlyList<string>? sourceFeet = null, IReadOnlyList<string>? sourceHands = null, bool alignHandSides = false, Vector3? targetForward = null)
    {
        sourceFeet ??= ["l_foot", "r_foot"];
        sourceHands ??= ["l_hand", "r_hand"];
        if (sourceFeet.Count != 2 || sourceHands.Count != 2 || targetFeet.Count != 2 || targetFeet.Any(bone => (uint)bone >= target.Bones.Count) || (uint)firstHand >= target.Bones.Count || (uint)secondHand >= target.Bones.Count)
        {
            throw new InvalidDataException("Geometry calibration requires explicit valid target foot/hand attachment owners.");
        }
        string idle = Path.GetFileNameWithoutExtension(descriptor.Animations[0]) + ".a";
        IReadOnlyList<Matrix4x4> sourcePose = Ff7FieldRenderer.Pose(original, original.Animations[idle], 0);
        Matrix4x4 sourceBasis = Ff7FieldRenderer.ModelBasis(descriptor);
        Vector3 SourceCentre(string name)
        {
            int bone = original.Hierarchy.Bones.Single(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Index;
            Vector3[] vertices = original.Geometry.Where(part => part.BoneIndex == bone).SelectMany(part => part.Polygon.Vertices.Select(vertex => Vector3.Transform(vertex, sourcePose[bone] * sourceBasis))).ToArray();
            return vertices.Length == 0 && sourceHands.Contains(name, StringComparer.OrdinalIgnoreCase) ? SourcePivot(name) : Centre(vertices);
        }
        Vector3 SourcePivot(string name)
        {
            int bone = original.Hierarchy.Bones.Single(item => item.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Index;
            return (sourcePose[bone] * sourceBasis).Translation;
        }
        Vector3[] targetPose = target.Pose(0, 0);
        IReadOnlyList<Matrix4x4> targetBones = target.ReadBoneTransforms(0, 0);
        Vector3 TargetCentre(int bone) => Centre(target.Vertices.Select((vertex, index) => (vertex.Bone, Position: targetPose[index])).Where(item => item.Bone == bone).Select(item => item.Position).ToArray());
        Vector3 sourceHandSide = Horizontal(SourceCentre(sourceHands[0]) - SourceCentre(sourceHands[1]));
        Vector3 targetHandSide = Horizontal(TargetCentre(firstHand) - TargetCentre(secondHand));
        Vector3 sourceForward = alignHandSides ? Vector3.Cross(sourceHandSide, Vector3.UnitZ) : Horizontal((SourceCentre(sourceFeet[0]) - SourcePivot(sourceFeet[0]) + SourceCentre(sourceFeet[1]) - SourcePivot(sourceFeet[1])) / 2);
        Vector3 targetFacing = targetForward is Vector3 forward ? Horizontal(forward)
            : alignHandSides ? Vector3.Cross(targetHandSide, Vector3.UnitZ)
            : Horizontal(targetFeet.Select(bone => TargetCentre(bone) - targetBones[bone].Translation).Aggregate(Vector3.Zero, (sum, vector) => sum + vector) / 2);
        float yaw = MathF.Atan2(sourceForward.Y, sourceForward.X) - MathF.Atan2(targetFacing.Y, targetFacing.X);
        Matrix4x4 basis = Matrix4x4.CreateRotationZ(yaw);
        Matrix4x4 calibration = MatchOriginalNeutralBounds(target, descriptor, original, basis);
        Vector3 sourceSide = Horizontal(SourceCentre(sourceHands[0]) - SourceCentre(sourceHands[1]));
        Vector3 targetSide = Horizontal(Vector3.TransformNormal(TargetCentre(firstHand) - TargetCentre(secondHand), basis));
        float alignment = Vector3.Dot(sourceSide, targetSide);
        return new(calibration, yaw, sourceForward, targetFacing, alignment > 0, alignment);
    }

    private static Vector3 Centre(Vector3[] vertices)
    {
        if (vertices.Length == 0)
        {
            throw new InvalidDataException("A named calibration attachment has no original mesh vertices.");
        }
        return vertices.Aggregate(Vector3.Zero, (sum, vector) => sum + vector) / vertices.Length;
    }

    private static Vector3 Horizontal(Vector3 vector)
    {
        vector.Z = 0;
        if (!float.IsFinite(vector.X) || !float.IsFinite(vector.Y) || vector.LengthSquared() == 0)
        {
            throw new InvalidDataException("Neutral geometry does not establish a finite horizontal anatomical direction.");
        }
        return Vector3.Normalize(vector);
    }
}
