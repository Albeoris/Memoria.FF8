using System.Numerics;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Part = Memoria.FF7.Runtime.Ff7SnowboardRiderPart;
using Limb = Memoria.FF8.Ff9FieldAnatomy.Limb;

namespace Memoria.FF8;

internal interface IFf7SnowboardAppearance
{
    Ff7SnowboardRig? BindSnowboardRider(int story);
}

internal sealed record Ff7SnowboardRig(Ff9FieldAnatomy Anatomy, int[] Parents, Matrix4x4[] Rest, Func<Matrix4x4[], IReadOnlyList<CrossoverActorPart>> Skin)
{
    internal static Ff7SnowboardRig Eighth(Ff8FieldAnatomy anatomy, FieldModel model)
    {
        var surfaces = CrossoverAppearance.FieldSurfaces(model);
        CrossoverActorPart[] parts = surfaces.Select(surface => surface.Part).ToArray();
        Matrix4x4 basis = CrossoverAppearance.Ff8FieldBasis;
        return new(Ff9FieldAnatomy.Eighth(anatomy), model.Bones.Select(bone => bone.Parent).ToArray(), model.ReadBoneTransforms(0, 0).Select(transform => transform * basis).ToArray(), SkinBody);

        IReadOnlyList<CrossoverActorPart> SkinBody(Matrix4x4[] transforms)
        {
            Vector3[] posed = model.PosePresentationBones(transforms, null);
            foreach ((CrossoverActorPart part, int[] vertices) in surfaces)
            {
                for (int i = 0; i < vertices.Length; i++)
                {
                    part.Positions[i] = posed[vertices[i]];
                }
            }
            return parts;
        }
    }

    internal static Ff7SnowboardRig Ninth(CrossoverUnityActor actor)
    {
        return new(Ff9FieldAnatomy.Resolve(actor.Geometry, actor.Model), actor.Model.Nodes.Select(node => node.ParentIndex).ToArray(), actor.ReferencePose(), actor.Body);
    }
}

/// <summary>Transfers native rider rotations in Y-down model space. The board and both bindings stay in the original course frame.</summary>
internal sealed class Ff7SnowboardRider
{
    private readonly Ff7SnowboardRig rig;
    private readonly Matrix4x4[] local;
    private readonly Matrix4x4[] bones;
    private readonly Matrix4x4[] source = new Matrix4x4[Enum.GetValues<Part>().Length];
    private readonly Binding?[] bindings;
    private readonly float scale;
    private readonly Foot left;
    private readonly Foot right;
    private sealed record Binding(Part Part, Matrix4x4 Calibration);
    private sealed record Foot(Limb Leg, int Pivot, Part Boot, Vector3 Contact);

    internal Ff7SnowboardRider(Ff7SnowboardRig rig, Ff7SnowboardAssets assets, Ff7SnowboardPresentationData data)
    {
        this.rig = rig;
        var neutral = new Ff7SnowboardPose(data).Sample(Matrix4x4.Identity);
        ReadSource(neutral);
        Vector3[] original = neutral.Where(draw => draw.RiderPart != Part.Board).SelectMany(draw => assets.Model.Objects[draw.ModelIndex].Vertices.Select(vertex => Vector3.Transform(new Vector3(vertex.X, vertex.Y, vertex.Z), draw.Transform))).ToArray();
        Vector3[] guest = rig.Skin(rig.Rest).SelectMany(part => part.Positions).ToArray();
        scale = CrossoverActorMesh.Measure(original) / CrossoverActorMesh.Measure(guest);
        if (!(scale > 0) || !float.IsFinite(scale))
        {
            throw new InvalidDataException("A snowboard rider needs positive native and visiting model heights.");
        }
        float floor = original.Max(point => point.Y);
        float guestFloor = guest.Max(point => point.Y);
        local = rig.Rest.ToArray();
        bones = new Matrix4x4[local.Length];
        bindings = new Binding?[local.Length];
        for (int i = 0; i < local.Length; i++)
        {
            int parent = rig.Parents[i];
            if (parent >= 0)
            {
                if (parent >= i || !Matrix4x4.Invert(rig.Rest[parent], out Matrix4x4 inverse))
                {
                    throw new InvalidDataException("A snowboard rider needs invertible parents in hierarchy order.");
                }
                local[i] *= inverse;
            }
        }
        Ff9FieldAnatomy anatomy = rig.Anatomy;
        Bind(anatomy.Root, Part.Hip);
        Bind(anatomy.Hip, Part.Hip);
        Bind(anatomy.Chest, Part.Chest);
        Bind(anatomy.Head, Part.Head);
        BindLimb(anatomy.LeftArm, Part.LeftArm, Part.LeftHand);
        BindLimb(anatomy.RightArm, Part.RightArm, Part.RightHand);
        BindLimb(anatomy.LeftLeg, Part.LeftThigh, Part.LeftShin);
        BindLimb(anatomy.RightLeg, Part.RightThigh, Part.RightShin);
        Bind(anatomy.LeftLeg.End, Part.LeftBoot);
        Bind(anatomy.RightLeg.End, Part.RightBoot);
        left = BindFoot(anatomy.LeftLeg, Part.LeftBoot);
        right = BindFoot(anatomy.RightLeg, Part.RightBoot);

        Foot BindFoot(Limb leg, Part part)
        {
            int pivot = leg.End >= 0 ? leg.End : leg.Lower;
            Matrix4x4 boot = source[(int)part];
            if (!Matrix4x4.Invert(boot, out Matrix4x4 inverse))
            {
                throw new InvalidDataException("A native snowboard boot has a singular reference pose.");
            }
            float difference = floor - boot.Translation.Y - (guestFloor - rig.Rest[pivot].Translation.Y) * scale;
            return new(leg, pivot, part, Vector3.TransformNormal(Vector3.UnitY * difference, inverse));
        }

        void BindLimb(Limb limb, Part upper, Part lower)
        {
            Bind(limb.Upper, upper, limb.Lower);
            Bind(limb.Lower, lower, limb.End);
        }

        void Bind(int joint, Part part, int child = -1)
        {
            if (joint < 0)
            {
                return;
            }
            if (!Matrix4x4.Invert(source[(int)part], out Matrix4x4 inverse))
            {
                throw new InvalidDataException("The native snowboard reference pose is singular.");
            }
            // The unanimated rider hangs both arms and both legs straight down.
            Matrix4x4 align = child < 0 ? Matrix4x4.Identity : Ff9FieldRetargeter.Align(rig.Rest[child].Translation - rig.Rest[joint].Translation, Vector3.UnitY);
            bindings[joint] = new(part, rig.Rest[joint] * align * inverse);
        }
    }

    private void ReadSource(IReadOnlyList<Ff7SnowboardModelInstance> instances)
    {
        uint seen = 0;
        foreach (Ff7SnowboardModelInstance draw in instances)
        {
            if (draw.RiderPart is { } part)
            {
                if ((uint)part >= source.Length || (seen & (1u << (int)part)) != 0)
                {
                    throw new InvalidDataException("The snowboard frame has an invalid or repeated rider part.");
                }
                source[(int)part] = draw.Transform;
                seen |= 1u << (int)part;
            }
        }
        if (seen != (1u << source.Length) - 1)
        {
            throw new InvalidDataException("The snowboard frame does not contain a complete rider pose.");
        }
    }

    internal IReadOnlyList<CrossoverActorPart> Sample(IReadOnlyList<Ff7SnowboardModelInstance> instances)
    {
        ReadSource(instances);
        for (int i = 0; i < bones.Length; i++)
        {
            int parent = rig.Parents[i];
            Matrix4x4 inherited = parent < 0 ? local[i] : local[i] * bones[parent];
            bones[i] = bindings[i] is { } binding ? (binding.Calibration * source[(int)binding.Part]) with { Translation = inherited.Translation } : inherited;
        }
        Vector3 offset = (BootOffset(left) + BootOffset(right)) * 0.5f;
        Matrix4x4 placement = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(offset);
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i] *= placement;
        }
        PlaceFoot(left);
        PlaceFoot(right);
        // Costume and accessory joints inherit their corrected parent transforms.
        for (int i = 0; i < bones.Length; i++)
        {
            int parent = rig.Parents[i];
            if (parent >= 0 && bindings[i] is null)
            {
                bones[i] = local[i] * bones[parent];
            }
        }
        return rig.Skin(bones);
    }

    private Vector3 BootOffset(Foot foot)
    {
        return Vector3.Transform(foot.Contact, source[(int)foot.Boot]) - bones[foot.Pivot].Translation * scale;
    }

    // Different leg proportions separate the boots during turns. Solve the knee in the
    // animated bend plane, retaining both segment lengths and the native boot rotation.
    private void PlaceFoot(Foot foot)
    {
        Limb leg = foot.Leg;
        if (leg.End < 0)
        {
            return;
        }
        Vector3 hip = bones[leg.Upper].Translation;
        Vector3 knee = bones[leg.Lower].Translation;
        Vector3 ankle = bones[leg.End].Translation;
        Vector3 target = Vector3.Transform(foot.Contact, source[(int)foot.Boot]) - hip;
        float thigh = Vector3.Distance(knee, hip);
        float shin = Vector3.Distance(ankle, knee);
        float length = target.Length();
        if (length == 0 || thigh == 0 || shin == 0)
        {
            return;
        }
        Vector3 axis = target / length;
        float reach = Math.Clamp(length, MathF.Abs(thigh - shin), thigh + shin);
        float along = (thigh * thigh - shin * shin + reach * reach) / (2 * reach);
        Vector3 bend = knee - hip - Vector3.Dot(knee - hip, axis) * axis;
        if (bend.LengthSquared() == 0)
        {
            bend = Vector3.Cross(axis, MathF.Abs(axis.X) < MathF.Abs(axis.Y) ? Vector3.UnitX : Vector3.UnitY);
        }
        Vector3 newKnee = hip + axis * along + Vector3.Normalize(bend) * MathF.Sqrt(Math.Max(0, thigh * thigh - along * along));
        Vector3 newAnkle = hip + axis * reach;
        bones[leg.Upper] = (bones[leg.Upper] * Ff9FieldRetargeter.Align(knee - hip, newKnee - hip)) with { Translation = hip };
        bones[leg.Lower] = (bones[leg.Lower] * Ff9FieldRetargeter.Align(ankle - knee, newAnkle - newKnee)) with { Translation = newKnee };
        bones[leg.End].Translation = newAnkle;
    }
}
