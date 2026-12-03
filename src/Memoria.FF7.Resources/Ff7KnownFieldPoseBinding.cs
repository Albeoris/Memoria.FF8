using System.Security.Cryptography;
using System.Numerics;
using Memoria.FF7.Formats;

namespace Memoria.FF7.Resources;

/// <summary>An explicit authenticated cross-rig motion repair, separate from native ordinal channel access.</summary>
public sealed class Ff7KnownFieldPoseBinding
{
    private const string MotionHash = "1288B388E6B2FFD008BA439655B440A37842628C6DE70A4320D8124D074FB8F6";
    private const string TargetHierarchyHash = "6F8E8CF73E22634CC1A01D2EF57C563013FA231CFB535F78A4470F2589DF5FF1";
    private const string CloudBodyHierarchyHash = "0D68FC022A40BFE2B05775FC1CEC8A7B5FE1EFCF7D0EEFAE02889AC7B97A1452";
    private const string CloudIdleHash = "E08D6AC9B64C42A18DF8D1AE506B1FAD8FAE82D30D442A4E14924FF46A683778";
    private const string CloudWalkHash = "452A1354A1205CB5658C6D7550AFDF124368BABC5675A0B3C72C66CD086366B8";
    private const string CloudRunHash = "395B035D66594525B30AB031FFFD8A8CD82C11B14966A57CE2CE12579B989976";
    private const string CloudCloseupHash = "F05E23A381B17A652C842E24B19C88ECE3CB4F09E5E1941D22EF82B8A571BF9E";

    private static readonly SharedCloudBodyTarget RootmapCloudBody = new("5783FD4AD202CDE8318BF9746C232299F781BCD870B9D1DDAFA5833C470FD3DC", "cmda.a", "23F32A7AA2664B9C01068A147A9B857EA9EBCDF5C2DAB7843C174B28DFA1A399", ["l_toes", "r_toes"]);
    private static readonly SharedCloudBodyTarget AerithBody = new("DF90A7FE366557A35E0E3C7595F60867E4F4519819831B5EE81E3A6ECC5B5DBA", "avbf.a", "7BAE11718B10CB74307FA73F3B182D7151E9C702448E03619E92AA1168B99E32", ["non_1", "kami"]);
    private static readonly SharedCloudBodyTarget VincentBody = new("42D7542F154B4F270BFD529DFF856EBD9D01BA0D21019D65ED44B05ABEE4DDE9", "afdf.a", "560C0A2207BE5E35159B938199392D5B421E31AC4AD2AEAC29A7AD4B498C8EF5", ["non1", "kami", "non2", "mant"]);

    internal sealed record SharedCloudBodyTarget(string HierarchyHash, string RestName, string RestHash, string[] ExtraBones)
    {
        internal PcFieldAnimation Bind(PcFieldAnimation motion, ReadOnlySpan<byte> motionBytes, string motionHash, HrcHierarchy target, ReadOnlySpan<byte> hierarchyBytes, LgpArchive characters)
        {
            // TODO(TD-041): These authored bindings preserve the defined shared body and the target's rest locals.
            if (!Matches(motionBytes, motionHash) || !Matches(hierarchyBytes, HierarchyHash))
            {
                return motion;
            }
            byte[] sourceBytes = characters.ReadEntry(characters.Find("aaaa.hrc").Single());
            byte[] restBytes = characters.ReadEntry(characters.Find(RestName).Single());
            if (!Matches(sourceBytes, CloudBodyHierarchyHash) || !Matches(restBytes, RestHash))
            {
                return motion;
            }
            PcFieldAnimation rest = PcFieldAnimation.Read(restBytes);
            if (rest.BoneCount != target.Bones.Count || rest.RotationOrder != motion.RotationOrder)
            {
                throw new InvalidDataException("The original target rest pose does not match its field rig.");
            }
            return BindBodyChannels(motion, HrcHierarchy.Read(sourceBytes), target, ExtraBones, rest.Frames[0].BoneRotations);
        }
    }

    internal static (SharedCloudBodyTarget Target, string MotionHash)? FindSharedCloudBodyBinding(string hrc, string clip) => (hrc.ToLowerInvariant(), clip.ToLowerInvariant()) switch
    {
        ("clgd.hrc", "aaff.a") => (RootmapCloudBody, CloudWalkHash),
        ("clgd.hrc", "cmdc.a") => (RootmapCloudBody, CloudCloseupHash),
        ("auff.hrc", "acfe.a") => (AerithBody, CloudIdleHash),
        ("auff.hrc", "aaff.a") => (AerithBody, CloudWalkHash),
        ("auff.hrc", "aaga.a") => (AerithBody, CloudRunHash),
        ("aehd.hrc", "acfe.a") => (VincentBody, CloudIdleHash),
        ("aehd.hrc", "aaff.a") => (VincentBody, CloudWalkHash),
        ("aehd.hrc", "aaga.a") => (VincentBody, CloudRunHash),
        _ => null
    };

    internal static PcFieldAnimation? ReadCloudAppearanceReference(LgpArchive characters, ReadOnlySpan<byte> hierarchyBytes)
    {
        if (!Matches(hierarchyBytes, CloudBodyHierarchyHash) || characters.Find("acfe.a") is not [LgpEntry entry])
        {
            return null;
        }
        byte[] bytes = characters.ReadEntry(entry);
        return Matches(bytes, CloudIdleHash) ? PcFieldAnimation.Read(bytes, sourceName: "acfe.a") : null;
    }

    private Ff7KnownFieldPoseBinding(HrcHierarchy sourceHierarchy, PcFieldAnimation sourceBind, PcFieldAnimation motion, HrcHierarchy targetHierarchy, PcFieldAnimation targetBind, int[] targetToSource)
    {
        SourceHierarchy = sourceHierarchy;
        SourceBind = sourceBind;
        Motion = motion;
        TargetHierarchy = targetHierarchy;
        TargetBind = targetBind;
        TargetToSource = Array.AsReadOnly(targetToSource);
    }

    public string ProfileId => "ff7-acgd21-bzbc-to-aagb24-v1";
    public HrcHierarchy SourceHierarchy { get; }
    public PcFieldAnimation SourceBind { get; }
    public PcFieldAnimation Motion { get; }
    public HrcHierarchy TargetHierarchy { get; }
    public PcFieldAnimation TargetBind { get; }
    public IReadOnlyList<int> TargetToSource { get; }

    public static bool IsKnownMotion(ReadOnlySpan<byte> bytes) => Matches(bytes, MotionHash);

    public static bool IsTargetHierarchy(ReadOnlySpan<byte> bytes) => Matches(bytes, TargetHierarchyHash);

    public static Ff7KnownFieldPoseBinding? TryCreate(ReadOnlySpan<byte> sourceHierarchyBytes, ReadOnlySpan<byte> sourceBindBytes, ReadOnlySpan<byte> motionBytes, ReadOnlySpan<byte> targetHierarchyBytes, ReadOnlySpan<byte> targetBindBytes)
    {
        // TODO(TD-023): The authenticated original motion has fewer channels than its selected target rig.
        if (!Matches(sourceHierarchyBytes, "2C6A3319EE4B8508D7EE9A4F96928AFF6E3E7FCF03CA7E5ED293F8A3BBED20C3") || !Matches(sourceBindBytes, "6057907E474F677FD10C4D091446494AE9D96444872F2B8BA802F456F373C764") || !IsKnownMotion(motionBytes) || !IsTargetHierarchy(targetHierarchyBytes) || !Matches(targetBindBytes, "DB732B0AD3D078C75685039D545BA51555CD15EF86C5D481E3E679C76EEB5D92"))
        {
            return null;
        }
        HrcHierarchy source = HrcHierarchy.Read(sourceHierarchyBytes);
        HrcHierarchy target = HrcHierarchy.Read(targetHierarchyBytes);
        PcFieldAnimation sourceBind = PcFieldAnimation.Read(sourceBindBytes);
        PcFieldAnimation targetBind = PcFieldAnimation.Read(targetBindBytes);
        PcFieldAnimation motion = PcFieldAnimation.Read(motionBytes);
        if (source.Bones.Count != 21 || target.Bones.Count != 24 || sourceBind.BoneCount != 21 || sourceBind.Frames.Count != 1 || targetBind.BoneCount != 24 || targetBind.Frames.Count != 1 || motion.BoneCount != 21 || motion.Frames.Count != 8)
        {
            throw new InvalidDataException("Authenticated field pose binding has inconsistent rig dimensions.");
        }
        Dictionary<string, HrcBone> targetNames = target.Bones.ToDictionary(bone => bone.Name, StringComparer.OrdinalIgnoreCase);
        int[] mapping = Enumerable.Repeat(-1, target.Bones.Count).ToArray();
        foreach (HrcBone bone in source.Bones)
        {
            if (!targetNames.TryGetValue(bone.Name, out HrcBone? counterpart) || !counterpart.ParentName.Equals(bone.ParentName, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Authenticated field pose binding requires complete matching body ancestry.");
            }
            mapping[counterpart.Index] = bone.Index;
        }
        string[] extras = target.Bones.Where(bone => mapping[bone.Index] < 0).Select(bone => bone.Name).ToArray();
        if (!extras.SequenceEqual(new[] { "non_1", "kami", "armer" }, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Authenticated field pose binding has unknown nonbody joints.");
        }
        return new(source, sourceBind, motion, target, targetBind, mapping);
    }

    internal static PcFieldAnimation BindIfalnaIdle(PcFieldAnimation idle, ReadOnlySpan<byte> idleBytes, HrcHierarchy target, ReadOnlySpan<byte> hierarchyBytes, LgpArchive characters)
    {
        // TODO(TD-026): The original idle has no Ifalna hair channels or matching channel order.
        if (!Matches(idleBytes, "DE37B1BA4E67D6B4CAF7F1DE1B8A9C0446D8D2DBC3893F6606260FB5E5235EFA") || !Matches(hierarchyBytes, "C1D53FB79FCF90B11B2A8B31F5169160FE6E1B38E46D5EAAB27BE7F8E9AADA82"))
        {
            return idle;
        }
        byte[] sourceBytes = characters.ReadEntry(characters.Find("cogb.hrc").Single());
        byte[] hairBytes = characters.ReadEntry(characters.Find("cqff.a").Single());
        if (!Matches(sourceBytes, "B93DE0DB740F1104AC8753B75C6E854BAF392B676F33A4729A1FA0920B0B8911") || !Matches(hairBytes, "7CE8314EB361FB7DBC3B43E6DB078994CE9739795E42C51C43E6527FC54EACE7"))
        {
            return idle;
        }
        HrcHierarchy source = HrcHierarchy.Read(sourceBytes);
        PcFieldAnimation hair = PcFieldAnimation.Read(hairBytes);
        if (idle.RotationOrder != hair.RotationOrder || source.Bones.Count != idle.BoneCount || target.Bones.Count != hair.BoneCount)
        {
            throw new InvalidDataException("The authenticated field idle and hair poses do not match their animation contracts.");
        }
        Dictionary<string, HrcBone> sourceBones = source.Bones.ToDictionary(bone => bone.Name, StringComparer.OrdinalIgnoreCase);
        System.Numerics.Vector3[] rotations = new System.Numerics.Vector3[target.Bones.Count];
        foreach (HrcBone bone in target.Bones)
        {
            if (sourceBones.TryGetValue(bone.Name, out HrcBone? counterpart) && counterpart.ParentName == bone.ParentName && counterpart.Length == bone.Length)
            {
                rotations[bone.Index] = idle.Frames[0].BoneRotations[counterpart.Index];
            }
            else if (bone.Name is "non_1" or "kami")
            {
                rotations[bone.Index] = hair.Frames[0].BoneRotations[bone.Index];
            }
            else
            {
                throw new InvalidDataException("The authenticated field idle has an unknown joint binding.");
            }
        }
        return idle.BindSingleFrame(rotations);
    }

    internal static PcFieldAnimation BindShinraWomanIdle(PcFieldAnimation motion, ReadOnlySpan<byte> motionBytes, HrcHierarchy target, ReadOnlySpan<byte> hierarchyBytes, ReadOnlySpan<byte> sourceBytes)
    {
        // TODO(TD-029): BOCB has body rotations only. Keep EDEA's extra hair joints in their HRC rest orientation.
        if (!Matches(motionBytes, "2260E9DD8496C1E97649A5461DA69659B4CD52F3806A4C85277CDAF742803AF3") || !Matches(hierarchyBytes, "5D09B317F02691EC6057A5E66EAE833F94140FEB95FFE38F8786BB60DC5FA917") || !Matches(sourceBytes, "69638FA2B50F534ACF82D0C45C9B9BB074916F6DB20DB3998412C951F054EE8A"))
        {
            return motion;
        }
        return BindBodyChannels(motion, HrcHierarchy.Read(sourceBytes), target, ["none1", "hair"], null);
    }

    internal static PcFieldAnimation BindScarletSeatedMotion(PcFieldAnimation motion, ReadOnlySpan<byte> motionBytes, HrcHierarchy target, ReadOnlySpan<byte> hierarchyBytes, ReadOnlySpan<byte> sourceBytes, ReadOnlySpan<byte> idleBytes)
    {
        // TODO(TD-030): Preserve original Scarlet skirt locals where the shared body clip has no channels.
        if (!Matches(motionBytes, "F849D21B15B0C4BC3F2DB28F4160814C99BB4E470CD87F2C5AA621A2830A19D9") || !Matches(hierarchyBytes, "99DD7CCA96CCE1FB4A65023422A94EE2AE3CE7BB1D2414FD122E63D8F43E8C3E") || !Matches(sourceBytes, CloudBodyHierarchyHash) || !Matches(idleBytes, "AFAF602685706026DA7CA67220E997BDC90684824D962639545DFFF6EBC12D74"))
        {
            return motion;
        }
        PcFieldAnimation idle = PcFieldAnimation.Read(idleBytes);
        if (idle.BoneCount != target.Bones.Count || idle.Frames.Count != 1 || idle.RotationOrder != motion.RotationOrder)
        {
            throw new InvalidDataException("The original Scarlet idle does not match its rig.");
        }
        return BindBodyChannels(motion, HrcHierarchy.Read(sourceBytes), target, ["l_f_s1", "l_f_s2", "l_r_s1", "l_r_s2", "r_f_s1", "r_f_s2", "r_r_s1", "r_r_s2"], idle.Frames[0].BoneRotations);
    }

    private static PcFieldAnimation BindBodyChannels(PcFieldAnimation motion, HrcHierarchy source, HrcHierarchy target, string[] extras, IReadOnlyList<Vector3>? rest)
    {
        if (source.Bones.Count != motion.BoneCount || target.Bones.Count != source.Bones.Count + extras.Length)
        {
            throw new InvalidDataException("The original field pose has inconsistent rig dimensions.");
        }
        Dictionary<string, HrcBone> body = source.Bones.ToDictionary(bone => bone.Name, StringComparer.OrdinalIgnoreCase);
        int[] channels = new int[target.Bones.Count];
        foreach (HrcBone bone in target.Bones)
        {
            if (body.TryGetValue(bone.Name, out HrcBone? original) && original.ParentName == bone.ParentName)
            {
                channels[bone.Index] = original.Index;
            }
            else if (extras.Contains(bone.Name))
            {
                channels[bone.Index] = -1;
            }
            else
            {
                throw new InvalidDataException("The original field pose has an unknown joint binding.");
            }
        }
        return motion.BindBoneRotations(motion.Frames.Select(frame => (IReadOnlyList<Vector3>)channels.Select((channel, targetIndex) => channel < 0 ? rest?[targetIndex] ?? Vector3.Zero : frame.BoneRotations[channel]).ToArray()).ToArray());
    }

    internal static PcFieldAnimation BindAerithCellMotion(PcFieldAnimation motion, ReadOnlySpan<byte> motionBytes, HrcHierarchy target, ReadOnlySpan<byte> hierarchyBytes, ReadOnlySpan<byte> sourceBytes, ReadOnlySpan<byte> idleBytes)
    {
        // TODO(TD-031): Preserve Aerith's hair joints from her original idle while using the shared body motion.
        if (!Matches(motionBytes, "F849D21B15B0C4BC3F2DB28F4160814C99BB4E470CD87F2C5AA621A2830A19D9") || !Matches(hierarchyBytes, AerithBody.HierarchyHash) || !Matches(sourceBytes, CloudBodyHierarchyHash) || !Matches(idleBytes, AerithBody.RestHash))
        {
            return motion;
        }
        PcFieldAnimation idle = PcFieldAnimation.Read(idleBytes);
        if (idle.BoneCount != target.Bones.Count || idle.RotationOrder != motion.RotationOrder)
        {
            throw new InvalidDataException("The original Aerith idle does not match its rig.");
        }
        return BindBodyChannels(motion, HrcHierarchy.Read(sourceBytes), target, AerithBody.ExtraBones, idle.Frames[0].BoneRotations);
    }

    private static bool Matches(ReadOnlySpan<byte> bytes, string expected) => Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected, StringComparison.Ordinal);
}
