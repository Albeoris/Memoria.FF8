using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

public sealed record Ff7BoneGeometry(int BoneIndex, string DescriptorName, RsdDescriptor Descriptor, string PolygonName, PcPolygonModel Polygon, IReadOnlyList<PcTexture> Textures);
public sealed record Ff7FieldModelResources(string HrcName, HrcHierarchy Hierarchy, IReadOnlyList<Ff7BoneGeometry> Geometry, IReadOnlyDictionary<string, PcFieldAnimation> Animations)
{
    public Ff7KnownFieldPoseBinding? KnownPoseBinding { get; init; }
    public Ff7FieldEyeResources? Eyes { get; init; }
    public PcFieldAnimation? AppearanceReference { get; init; }

    public PcFieldAnimation ReadAppearanceReference(PcFieldModelDescriptor model)
    {
        return AppearanceReference ?? Animations[Path.ChangeExtension(Path.GetFileName(model.Animations[0]), ".a")];
    }

    public static Ff7FieldModelResources Load(LgpArchive characters, PcFieldModelDescriptor model, Ff7PcExecutableData? executable = null, LgpArchive? nativeEyeArchive = null, bool advancedBlinking = false)
    {
        return LoadCore(characters, model, executable, nativeEyeArchive, null, advancedBlinking);
    }

    internal static Ff7FieldModelResources LoadCore(LgpArchive characters, PcFieldModelDescriptor model, Ff7PcExecutableData? executable, LgpArchive? nativeEyeArchive, Ff7FieldModelLoader? loader, bool advancedBlinking)
    {
        string hrcName = Path.GetFileNameWithoutExtension(model.Hrc) + ".hrc";
        (HrcHierarchy hierarchy, byte[] hierarchyBytes) = ReadMember(hrcName, static bytes => HrcHierarchy.Read(bytes), keepEncoded: true);
        List<Ff7BoneGeometry> geometry = new();
        foreach (HrcBone bone in hierarchy.Bones)
        {
            foreach (string resource in bone.ResourceDescriptors)
            {
                string rsdName = Path.GetFileNameWithoutExtension(resource) + ".rsd";
                RsdDescriptor rsd = ReadMember(rsdName, static bytes => RsdDescriptor.Read(bytes)).Value;
                string polygonName = Path.GetFileNameWithoutExtension(rsd.Polygon) + ".p";
                PcPolygonModel polygon = ReadMember(polygonName, static bytes => PcPolygonModel.Read(bytes)).Value;
                PcTexture[] textures = rsd.Textures.Select(name =>
                {
                    string member = Path.GetFileNameWithoutExtension(name) + ".tex";
                    return ReadMember(member, bytes => characters.BindTexture(PcTexture.Read(bytes), member)).Value;
                }).ToArray();
                geometry.Add(new Ff7BoneGeometry(bone.Index, rsdName, rsd, polygonName, polygon, Array.AsReadOnly(textures)));
            }
        }
        byte[]? knownMotionBytes = null;
        Dictionary<string, PcFieldAnimation> animations = new(StringComparer.OrdinalIgnoreCase);
        foreach (string descriptor in model.Animations)
        {
            string name = Path.GetFileNameWithoutExtension(descriptor) + ".a";
            var sharedCloudBody = Ff7KnownFieldPoseBinding.FindSharedCloudBodyBinding(hrcName, name);
            (PcFieldAnimation animation, byte[] animationBytes) = ReadMember(name, bytes => PcFieldAnimation.Read(bytes, sourceName: name), keepEncoded: sharedCloudBody is not null || NeedsKnownPoseBytes(name));
            if (name.Equals("bzbc.a", StringComparison.OrdinalIgnoreCase))
            {
                knownMotionBytes = animationBytes;
            }
            if (name.Equals("coab.a", StringComparison.OrdinalIgnoreCase) && hrcName.Equals("cpjf.hrc", StringComparison.OrdinalIgnoreCase))
            {
                animation = Ff7KnownFieldPoseBinding.BindIfalnaIdle(animation, animationBytes, hierarchy, hierarchyBytes, characters);
            }
            if (name.Equals("bocb.a", StringComparison.OrdinalIgnoreCase) && hrcName.Equals("edea.hrc", StringComparison.OrdinalIgnoreCase))
            {
                animation = Ff7KnownFieldPoseBinding.BindShinraWomanIdle(animation, animationBytes, hierarchy, hierarchyBytes, Read(characters, "edjd.hrc"));
            }
            if (name.Equals("avfd.a", StringComparison.OrdinalIgnoreCase) && hrcName.Equals("amcc.hrc", StringComparison.OrdinalIgnoreCase))
            {
                animation = Ff7KnownFieldPoseBinding.BindScarletSeatedMotion(animation, animationBytes, hierarchy, hierarchyBytes, Read(characters, "aaaa.hrc"), Read(characters, "anae.a"));
            }
            if (name.Equals("avfd.a", StringComparison.OrdinalIgnoreCase) && hrcName.Equals("auff.hrc", StringComparison.OrdinalIgnoreCase))
            {
                animation = Ff7KnownFieldPoseBinding.BindAerithCellMotion(animation, animationBytes, hierarchy, hierarchyBytes, Read(characters, "aaaa.hrc"), Read(characters, "avbf.a"));
            }
            if (sharedCloudBody is { } binding)
            {
                animation = binding.Target.Bind(animation, animationBytes, binding.MotionHash, hierarchy, hierarchyBytes, characters);
            }
            animations.TryAdd(name, animation);
        }
        Ff7KnownFieldPoseBinding? poseBinding = null;
        if (knownMotionBytes is not null && Ff7KnownFieldPoseBinding.IsKnownMotion(knownMotionBytes) && Ff7KnownFieldPoseBinding.IsTargetHierarchy(hierarchyBytes))
        {
            poseBinding = Ff7KnownFieldPoseBinding.TryCreate(Read(characters, "acgd.hrc"), Read(characters, "adcb.a"), knownMotionBytes, hierarchyBytes, Read(characters, "abcd.a"));
            if (poseBinding is not null)
            {
                animations["bzbc.a"] = poseBinding.Motion;
            }
        }
        return new Ff7FieldModelResources(hrcName, hierarchy, geometry.AsReadOnly(), new System.Collections.ObjectModel.ReadOnlyDictionary<string, PcFieldAnimation>(animations))
        {
            KnownPoseBinding = poseBinding,
            // An alternate first clip can start in a scripted pose, including Cloud's inverted training animation.
            AppearanceReference = hrcName.Equals("aaaa.hrc", StringComparison.OrdinalIgnoreCase) && model.Animations.Count > 0 && !Path.GetFileNameWithoutExtension(model.Animations[0]).Equals("acfe", StringComparison.OrdinalIgnoreCase) ? Ff7KnownFieldPoseBinding.ReadCloudAppearanceReference(characters, hierarchyBytes) : null,
            Eyes = executable is null ? null : Ff7FieldEyeResources.Load(nativeEyeArchive ?? throw new NotSupportedException("Native model eyes require the selected field texture archive."), model, hierarchy, geometry, executable.NativePresentation, advancedBlinking)
        };

        (T Value, byte[] Bytes) ReadMember<T>(string name, Func<byte[], T> decode, bool keepEncoded = false) where T : class
        {
            LgpEntry entry = Find(characters, name);
            if (loader is not null)
            {
                return loader.Read(entry, decode, keepEncoded);
            }
            byte[] bytes = characters.ReadEntry(entry);
            return (decode(bytes), bytes);
        }

        static bool NeedsKnownPoseBytes(string name) =>
            name.Equals("bzbc.a", StringComparison.OrdinalIgnoreCase) || name.Equals("coab.a", StringComparison.OrdinalIgnoreCase)
            || name.Equals("bocb.a", StringComparison.OrdinalIgnoreCase) || name.Equals("avfd.a", StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] Read(LgpArchive archive, string name) => archive.ReadEntry(Find(archive, name));

    private static LgpEntry Find(LgpArchive archive, string name)
    {
        IReadOnlyList<LgpEntry> entries = archive.Find(name);
        if (entries.Count != 1)
        {
            throw new InvalidDataException($"FF7 model resource '{name}' resolves to {entries.Count} members.");
        }
        return entries[0];
    }
}
