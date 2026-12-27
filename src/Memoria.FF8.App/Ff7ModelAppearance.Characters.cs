using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;
using Memoria.FF8.Runtime;
using FieldCharacterCatalog = Memoria.FF8.Assets.FieldCharacterCatalog;

namespace Memoria.FF8;

internal sealed partial class Ff7ModelAppearance
{
    internal const string GeneralFieldProfileVersion = "ff7-native-humanoid-to-ff8-field-v1";

    internal System.Numerics.Vector3[] PoseNativeClip(Ff7FieldModelResources original, PcFieldAnimation clip, int frame16) => (retargeter ?? throw new NotSupportedException("No semantic retarget profile is bound.")).Pose(original, clip, frame16);

    internal void ValidateNativeClip(Ff7FieldModelResources original, PcFieldAnimation clip, string? nativeName = null)
    {
        if (ExpectedSourceRig is string expected && expected != Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy))
        {
            throw new InvalidDataException("The original ordered named rig does not match the selected appearance profile.");
        }
        if (MappingGap is { } gap)
        {
            for (int frame = 0; frame < clip.Frames.Count; frame++)
            {
                _ = Ff7FieldPoseSampler.Sample(original, clip, new(frame * 16), calibrationSourceScale ?? float.NaN);
            }
            throw gap;
        }
        if (retargeter is null)
        {
            throw new NotSupportedException("Native clip coverage requires an explicit semantic retarget profile.");
        }
        retargeter.ValidateSource(original);
        if (nativeName is not null && clips.TryGetValue(nativeName, out int slot))
        {
            ModelAnimation animation = animatedGeometry.Animations[slot];
            bool loop = loopingClips.Contains(nativeName);
            for (int frame = 0; frame < clip.Frames.Count; frame++)
            {
                float phase = MapAnimationPhase(frame, clip.Frames.Count, animation.Frames.Count, loop);
                _ = animatedGeometry.PoseInterpolated(slot, phase, phase, 0, loop: loop);
            }
            if (!nativeFieldLocomotion.Contains(nativeName))
            {
                return;
            }
        }
        for (int frame = 0; frame < clip.Frames.Count; frame++)
        {
            _ = retargeter.Pose(original, clip, frame * 16);
        }
    }

    internal static (Ff8FieldAnatomy Anatomy, ModelCatalogEntry Entry, FieldModel Target) LoadFieldCharacter(GameAssets assets, int character, GameplaySaveFieldActors? actors = null)
    {
        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(profile => profile.Character == (CharacterId)character);
        if (actors is not null)
        {
            // Model indices belong to the saved field. Only a visible, explicitly bound actor can supply its costume.
            GameplaySaveFieldActor? actor = actors.Actors.FirstOrDefault(actor => actor.Identity.Active && actor.Identity.CharacterId == character && actor.Appearance.Visible && actor.Identity.ModelId is >= 0 and < ushort.MaxValue);
            if (actor is not null)
            {
                string field = assets.ReadFieldCatalog().Single(field => field.Id == actors.FieldId).Name;
                ModelCatalogEntry selected = assets.GetFieldModelSource(field, actor.Identity.ModelId);
                if (selected.ModelLibraryResource is not null)
                {
                    FieldModel candidate = assets.LoadFieldModelSource(selected);
                    FieldHumanoidRigProfile profile = FieldHumanoidRigProfile.Profiles.Single(item => item.Character == anatomy.Character);
                    bool packageCompatible = anatomy.RequiredSpringPackage is null || anatomy.Library.Equals(candidate.MainCharacterSourceId, StringComparison.OrdinalIgnoreCase);
                    if (packageCompatible && candidate.Animations.Count >= 3 && profile.Matches(candidate.Bones))
                    {
                        return (anatomy, selected, candidate);
                    }
                }
            }
        }
        string[] address = anatomy.Source.Split('/');
        ModelCatalogEntry entry = assets.GetFieldModelSource(address[1], int.Parse(address[2], System.Globalization.CultureInfo.InvariantCulture));
        if (entry.ModelLibraryResource != $"field/main_chr/{anatomy.Library}.mch")
        {
            throw new NotSupportedException("Selected target source does not contain its named native character geometry.");
        }
        FieldModel target = assets.LoadFieldModelSource(entry);
        return (anatomy, entry, target);
    }

    internal static Ff7ModelAppearance CreateFieldCharacter(GameAssets assets, int character, PcFieldModelDescriptor descriptor, Ff7FieldModelResources original, bool worldModel = false, GameplaySaveFieldActors? actors = null)
    {
        var (anatomy, entry, target) = LoadFieldCharacter(assets, character, actors);
        if (!worldModel)
        {
            target = CrossWorldSpringPackages.Apply(anatomy, entry, target);
        }
        FieldCharacterCatalog catalog = FieldCharacterCatalog.Create([entry], _ => target);
        Ff7FieldAnatomy sourceAnatomy;
        IReadOnlyList<Ff7SemanticJointBinding> bindings;
        try
        {
            bindings = anatomy.Bindings(target, original.Hierarchy);
            sourceAnatomy = Ff7FieldAnatomy.Resolve(original.Hierarchy);
        }
        catch (Ff7AppearanceMappingException gap)
        {
            System.Numerics.Matrix4x4 neutralCalibration = MatchOriginalNeutralBounds(target, descriptor, original, System.Numerics.Matrix4x4.Identity);
            return new(target, Path.GetFileName(descriptor.Hrc), neutralCalibration, new Dictionary<string, int>(), holdUnmappedAnimations: true)
            {
                MappingGap = gap,
                eyeHeadBone = anatomy.Head,
                ExpectedSourceRig = Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy),
                calibrationSourceScale = Ff7FieldRenderer.ModelBasis(descriptor).M11,
                ProfileId = GeneralFieldProfileVersion + "/" + character + "/" + catalog.GetSource(entry.Id).RigId
            };
        }
        bool hasFootMeshes = sourceAnatomy.Feet.All(name => original.Hierarchy.Bones.Where(bone => bone.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Any(bone => original.Geometry.Any(part => part.BoneIndex == bone.Index && part.Polygon.Vertices.Count > 0)));
        Ff7AppearanceCalibration calibration = CalibrateNeutralGeometry(target, descriptor, original, anatomy.LeftArm[^1], anatomy.RightArm[^1], sourceAnatomy.Feet, sourceAnatomy.Hands, alignHandSides: !hasFootMeshes);
        if (!calibration.FirstHandIsLeft)
        {
            anatomy = anatomy with { LeftArm = anatomy.RightArm, RightArm = anatomy.LeftArm, LeftLeg = anatomy.RightLeg, RightLeg = anatomy.LeftLeg };
            bindings = anatomy.Bindings(target, original.Hierarchy);
        }
        Ff7FootContactBinding feet = new(sourceAnatomy.FootGeometryOwners(original), [anatomy.LeftLeg[^1], anatomy.RightLeg[^1]]);
        Ff7SemanticRetargeter retarget = new(target, descriptor, original, calibration.Transform, bindings, feet);
        Dictionary<string, int> native = new(StringComparer.OrdinalIgnoreCase);
        List<string> loops = ["aaff.a", "aaga.a"];
        HashSet<string> fieldLocomotion = new(StringComparer.OrdinalIgnoreCase);
        if (character == 0 && target.Animations.Count >= 3)
        {
            native["acfe.a"] = 0;
            native["aaff.a"] = 1;
            native["aaga.a"] = 2;
            if (worldModel)
            {
                native[Path.GetFileNameWithoutExtension(descriptor.Animations[0]) + ".a"] = 0;
                string walk = Path.GetFileNameWithoutExtension(descriptor.Animations[1]) + ".a";
                native[walk] = 1;
                loops.Add(walk);
            }
        }
        if (!worldModel && Ff7FieldAnatomy.Locomotion.TryGetValue(Path.GetFileName(descriptor.Hrc), out var locomotion))
        {
            BindLocomotion(locomotion.Walk, 1);
            BindLocomotion(locomotion.Run, 2);
        }
        bool fieldGaits = !worldModel && target.Animations.Count >= 3;
        return new(target, Path.GetFileName(descriptor.Hrc), calibration.Transform, native, retarget, loops, holdUnmappedAnimations: true, selectedClips: fieldGaits || native.Count > 0 ? assets.ResolveNativeFieldClips(entry, target) : null)
        {
            ExpectedSourceRig = Ff7SemanticRetargeter.HierarchyIdentity(original.Hierarchy),
            eyeHeadBone = anatomy.Head,
            calibrationSourceScale = Ff7FieldRenderer.ModelBasis(descriptor).M11,
            nativeFieldLocomotion = fieldLocomotion,
            useFieldGaits = fieldGaits,
            ProfileId = GeneralFieldProfileVersion + "/" + character + "/" + catalog.GetSource(entry.Id).RigId
        };

        void BindLocomotion(string[] clips, int targetSlot)
        {
            foreach (string clip in clips)
            {
                native[clip] = targetSlot;
            }
            fieldLocomotion.UnionWith(clips);
            loops.AddRange(clips);
        }
    }
}
