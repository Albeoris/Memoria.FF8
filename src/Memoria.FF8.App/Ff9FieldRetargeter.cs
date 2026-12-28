using System.Numerics;
using System.Runtime.CompilerServices;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.Unity.Formats;
using Limb = Memoria.FF8.Ff9FieldAnatomy.Limb;

namespace Memoria.FF8;

/// <summary>Transfers the sampled IX pose in model space. The guest keeps its limb lengths and the host keeps its attachment axes.</summary>
internal sealed class Ff9FieldRetargeter
{
    private readonly Ff9FieldAnatomy target;
    private readonly int[] parents;
    private readonly Matrix4x4[] rest;
    private readonly Matrix4x4[] local;
    private readonly float height;
    private readonly Vector3 leftGrip;
    private readonly Vector3 rightGrip;
    private readonly Vector3[] leftSole;
    private readonly Vector3[] rightSole;
    private readonly ConditionalWeakTable<UnityModel, Binding> bindings = new();

    private sealed record Binding(Ff9FieldAnatomy Source, float Scale, Joint?[] Joints, Vector3[] LeftSole, Vector3[] RightSole);
    private sealed record Joint(int Source, Matrix4x4 SourceRest, Matrix4x4 TargetRest);

    private Ff9FieldRetargeter(Ff9FieldAnatomy target, int[] parents, Matrix4x4[] rest, float height, Func<int, IEnumerable<Vector3>> vertices)
    {
        this.target = target;
        this.parents = parents;
        this.rest = rest;
        this.height = height;
        local = new Matrix4x4[rest.Length];
        for (int i = 0; i < rest.Length; i++)
        {
            int parent = parents[i];
            local[i] = rest[i];
            if (parent >= 0)
            {
                if (parent >= i || !Matrix4x4.Invert(rest[parent], out Matrix4x4 inverse))
                {
                    throw new InvalidDataException("A guest field rig requires invertible parents in hierarchy order.");
                }
                local[i] *= inverse;
            }
        }
        leftGrip = Center(vertices(target.LeftArm.End));
        rightGrip = Center(vertices(target.RightArm.End));
        leftSole = vertices(target.LeftLeg.End).ToArray();
        rightSole = vertices(target.RightLeg.End).ToArray();
    }

    internal static Ff9FieldRetargeter Eighth(FieldModel model, Ff8FieldAnatomy anatomy, Matrix4x4 basis, float height)
    {
        Ff9FieldAnatomy rig = new(0, 2, 1, anatomy.Head, LimbOf(anatomy.LeftArm), LimbOf(anatomy.RightArm), LimbOf(anatomy.LeftLeg), LimbOf(anatomy.RightLeg));
        return new(rig, model.Bones.Select(bone => bone.Parent).ToArray(), model.ReadBoneTransforms(0, 0).Select(transform => transform * basis).ToArray(), height, joint => model.Vertices.Where(vertex => vertex.Bone == joint).Select(vertex => vertex.Position));

        static Limb LimbOf(int[] chain) => new(chain[^3], chain[^2], chain[^1]);
    }

    internal static Ff9FieldRetargeter Seventh(Ff7FieldModelResources model, Ff7FieldPose neutral, float height)
    {
        var names = model.Hierarchy.Bones.ToDictionary(bone => bone.Name, bone => bone.Index, StringComparer.OrdinalIgnoreCase);
        var roles = Ff7FieldAnatomy.Resolve(model.Hierarchy).Joints;
        Ff9FieldAnatomy rig = new(JointOf("hip"), JointOf("hip"), JointOf("chest"), JointOf("head"), Arm("l"), Arm("r"), Leg("l"), Leg("r"));
        int[] parents = model.Hierarchy.Bones.Select(bone => names.GetValueOrDefault(bone.ParentName, -1)).ToArray();
        return new(rig, parents, neutral.Bones.ToArray(), height, joint => model.Geometry.Where(part => part.BoneIndex == joint).SelectMany(part => part.Polygon.Vertices));

        int JointOf(string role) => roles.TryGetValue(role, out string? name) ? names[name] : -1;
        Limb Arm(string side) => new(JointOf(side + "_uparm"), JointOf(side + "_foarm"), JointOf(side + "_hand"));
        Limb Leg(string side) => new(JointOf(side + "_femur"), JointOf(side + "_tibia"), JointOf(side + "_foot"));
    }

    internal Matrix4x4[] Pose(Ff9FieldSource field)
    {
        UnityModel model = field.Pose.Model;
        if (!bindings.TryGetValue(model, out Binding? binding))
        {
            binding = Bind(model, field.Geometry);
            bindings.Add(model, binding);
        }
        Ff9FieldAnatomy source = binding.Source;
        Matrix4x4[] sample = field.Pose.Transforms;
        Matrix4x4[] bones = new Matrix4x4[rest.Length];
        Vector3 root = sample[source.Root].Translation / binding.Scale;
        for (int i = 0; i < bones.Length; i++)
        {
            Matrix4x4 parent = parents[i] < 0 ? Matrix4x4.Identity : bones[parents[i]];
            Matrix4x4 transform = local[i];
            if (binding.Joints[i] is { } joint)
            {
                transform = SemanticJointRotation.Transfer(joint.TargetRest, joint.SourceRest, Rotation(sample[joint.Source]), Rotation(parent), Matrix4x4.Identity, Matrix4x4.Identity);
                transform.Translation = local[i].Translation;
            }
            if (parents[i] < 0)
            {
                transform.Translation += root - rest[target.Root].Translation;
            }
            bones[i] = transform * parent;
        }

        // Match the animated supporting foot, including any height gained in a jump.
        float sourceFloor = Math.Max(Floor(binding.LeftSole, source.LeftLeg.End, sample), Floor(binding.RightSole, source.RightLeg.End, sample));
        float targetFloor = Math.Max(Floor(leftSole, target.LeftLeg.End, bones), Floor(rightSole, target.RightLeg.End, bones));
        if (float.IsFinite(sourceFloor) && float.IsFinite(targetFloor))
        {
            Vector3 correction = Vector3.UnitY * (sourceFloor / binding.Scale - targetFloor);
            for (int i = 0; i < bones.Length; i++)
            {
                bones[i].Translation += correction;
            }
        }

        // Only this renderer owns the sampled array. Keep scripted offsets in the
        // original joint axes and move socket origins to the visible guest.
        foreach (var (index, joint) in binding.Joints.Index())
        {
            if (joint is not null)
            {
                sample[joint.Source].Translation = bones[index].Translation * binding.Scale;
            }
        }
        Grip(source.LeftArm, target.LeftArm, leftGrip);
        Grip(source.RightArm, target.RightArm, rightGrip);
        return bones;

        void Grip(Limb host, Limb guest, Vector3 center)
        {
            if (host.Grip >= 0)
            {
                sample[host.Grip].Translation = Vector3.Transform(center, bones[guest.End]) * binding.Scale;
            }
        }
    }

    private Binding Bind(UnityModel model, string geometry)
    {
        Ff9FieldAnatomy source = Ff9FieldAnatomy.Resolve(geometry, model);
        Matrix4x4[] reference = model.Transforms();
        Joint?[] joints = new Joint?[rest.Length];
        Add(target.Root, source.Root);
        Add(target.Hip, source.Hip);
        Add(target.Chest, source.Chest);
        Add(target.Head, source.Head);
        Chain(target.LeftArm, source.LeftArm, leftGrip);
        Chain(target.RightArm, source.RightArm, rightGrip);
        Chain(target.LeftLeg, source.LeftLeg, Vector3.Zero);
        Chain(target.RightLeg, source.RightLeg, Vector3.Zero);
        return new(source, CrossoverUnityActor.HostHeight(model) / height, joints, Sole(model, source.LeftLeg.End), Sole(model, source.RightLeg.End));

        void Chain(Limb guest, Limb host, Vector3 grip)
        {
            Segment(guest.Upper, host.Upper, guest.Lower < 0 ? guest.End : guest.Lower, host.Lower);
            Segment(guest.Lower, host.Lower, guest.End, host.End);
            if (guest.End >= 0 && host.End >= 0)
            {
                Vector3 targetDirection = Vector3.TransformNormal(grip, rest[guest.End]);
                Vector3 sourceDirection = host.Grip < 0 ? Vector3.Zero : reference[host.Grip].Translation - reference[host.End].Translation;
                Add(guest.End, host.End, targetDirection, sourceDirection);
            }
        }

        void Segment(int guest, int host, int guestChild, int hostChild)
        {
            if (guest >= 0 && host >= 0)
            {
                Vector3 targetDirection = rest[guestChild].Translation - rest[guest].Translation;
                Vector3 sourceDirection = hostChild < 0 ? Vector3.Zero : reference[hostChild].Translation - reference[host].Translation;
                Add(guest, host, targetDirection, sourceDirection);
            }
        }

        void Add(int guest, int host, Vector3 guestDirection = default, Vector3 hostDirection = default)
        {
            Matrix4x4 calibration = Align(guestDirection, hostDirection);
            joints[guest] = new(host, Rotation(reference[host]), Rotation(rest[guest]) * calibration);
        }
    }

    // The guest reference can be a relaxed standing pose, while the host bind
    // pose holds its arms out. Calibrate segment directions before transferring twist.
    internal static Matrix4x4 Align(Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() == 0 || to.LengthSquared() == 0)
        {
            return Matrix4x4.Identity;
        }
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        Vector3 cross = Vector3.Cross(from, to);
        float dot = Vector3.Dot(from, to);
        if (cross.LengthSquared() < 1e-12f)
        {
            if (dot >= 0)
            {
                return Matrix4x4.Identity;
            }
            cross = Vector3.Cross(from, MathF.Abs(from.X) < MathF.Abs(from.Y) ? Vector3.UnitX : Vector3.UnitY);
            return Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(cross), MathF.PI);
        }
        return Matrix4x4.CreateFromAxisAngle(Vector3.Normalize(cross), MathF.Atan2(cross.Length(), dot));
    }

    private static Matrix4x4 Rotation(Matrix4x4 transform)
    {
        if (!Matrix4x4.Decompose(transform, out _, out Quaternion rotation, out _))
        {
            throw new InvalidDataException("Cannot decompose a field joint rotation.");
        }
        return Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation));
    }

    private static Vector3 Center(IEnumerable<Vector3> vertices)
    {
        Vector3 min = new(float.PositiveInfinity);
        Vector3 max = new(float.NegativeInfinity);
        foreach (Vector3 vertex in vertices)
        {
            min = Vector3.Min(min, vertex);
            max = Vector3.Max(max, vertex);
        }
        return float.IsFinite(min.X) ? (min + max) / 2 : Vector3.Zero;
    }

    private static Vector3[] Sole(UnityModel model, int joint)
    {
        List<Vector3> points = [];
        foreach (UnityModelRenderer renderer in model.Renderers)
        {
            UnityMesh mesh = renderer.Mesh;
            for (int i = 0; i < mesh.BoneWeights.Count; i++)
            {
                int index = mesh.BoneWeights[i].A;
                if (renderer.Bones[index] == joint)
                {
                    points.Add(Vector3.Transform(mesh.Vertices[i], mesh.BindPoses[index]));
                }
            }
        }
        return points.ToArray();
    }

    private static float Floor(Vector3[] vertices, int joint, Matrix4x4[] bones)
    {
        float floor = float.NegativeInfinity;
        foreach (Vector3 vertex in vertices)
        {
            floor = Math.Max(floor, Vector3.Transform(vertex, bones[joint]).Y);
        }
        return floor;
    }
}
