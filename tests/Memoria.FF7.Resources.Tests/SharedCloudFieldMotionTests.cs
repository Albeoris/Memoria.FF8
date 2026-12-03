using System.Text;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF7.Resources.Tests;

public sealed class SharedCloudFieldMotionTests
{
    [Theory]
    [InlineData("rootmap", 0, "cmda.a", "aaff.a", "cmdc.a")]
    [InlineData("blackbg3", 2, "avbf.a", "acfe.a", "aaff.a", "aaga.a")]
    [InlineData("sea", 7, "afdf.a", "acfe.a", "aaff.a", "aaga.a")]
    public void InstalledSharedMotionPreservesEveryBodyChannelAndAuthoredRestLocal(string field, int modelIndex, string restName, params string[] clipNames)
    {
        Ff7Installation installation = InstalledGame();
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, field).Models.Models[modelIndex];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources model = new Ff7FieldModelLoader(archive).Load(descriptor);
        HrcHierarchy source = HrcHierarchy.Read(Read(archive, "aaaa.hrc"));
        PcFieldAnimation rest = PcFieldAnimation.Read(Read(archive, restName));
        Dictionary<string, HrcBone> body = source.Bones.ToDictionary(bone => bone.Name, StringComparer.OrdinalIgnoreCase);
        foreach (string clipName in clipNames)
        {
            PcFieldAnimation stock = PcFieldAnimation.Read(Read(archive, clipName));
            PcFieldAnimation bound = model.Animations[clipName];
            Assert.Equal(21, stock.BoneCount);
            Assert.Equal(model.Hierarchy.Bones.Count, bound.BoneCount);
            Assert.Equal(stock.Frames.Count, bound.Frames.Count);
            Assert.Equal(stock.RotationOrder, bound.RotationOrder);
            for (int frame = 0; frame < stock.Frames.Count; frame++)
            {
                Assert.Equal(stock.ReadNativeRootRotation(frame), bound.ReadNativeRootRotation(frame));
                Assert.Equal(stock.ReadNativeRootTranslation(frame), bound.ReadNativeRootTranslation(frame));
                foreach (HrcBone bone in model.Hierarchy.Bones)
                {
                    if (body.TryGetValue(bone.Name, out HrcBone? original))
                    {
                        Assert.Equal(original.ParentName, bone.ParentName);
                        Assert.Equal(stock.Frames[frame].BoneRotations[original.Index], bound.Frames[frame].BoneRotations[bone.Index]);
                    }
                    else
                    {
                        Assert.Equal(rest.Frames[0].BoneRotations[bone.Index], bound.Frames[frame].BoneRotations[bone.Index]);
                    }
                }
            }
            Assert.Equal(model.Hierarchy.Bones.Count, Ff7NativeFieldPoseMath.Sample(model, bound, bound.Frames.Count - 1).Bones.Count);
        }
    }

    [Fact]
    public void InstalledCloseupUsesTheAuthoredRightLegAfterTheInsertedLeftToe()
    {
        Ff7Installation installation = InstalledGame();
        Ff7FieldResources delmin = Ff7FieldResources.Load(installation, "delmin1");
        PcFieldModelDescriptor donor = delmin.Models.Models[3];
        Assert.Equal("cige.hrc", donor.Hrc, ignoreCase: true);
        Assert.Equal("fohc.a", Path.ChangeExtension(donor.Animations[3], ".a"), ignoreCase: true);
        Assert.Equal("man1", delmin.Scripts.Entities[14].Name, ignoreCase: true);
        Assert.True(delmin.Scripts.Data.Span.Slice(0x71F, 3).SequenceEqual(new byte[] { 0xA2, 0x03, 0x01 }));

        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "rootmap").Models.Models[0];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        byte[] sourceBytes = Read(archive, "fohc.a");
        byte[] closeupBytes = Read(archive, "cmdc.a");
        PcFieldAnimation source = PcFieldAnimation.Read(sourceBytes);
        PcFieldAnimation rawCloseup = PcFieldAnimation.Read(closeupBytes);
        HrcHierarchy sourceRig = HrcHierarchy.Read(Read(archive, donor.Hrc));
        Assert.Equal(21, sourceRig.Bones.Count);
        Assert.Equal(sourceRig.Bones.Count, source.BoneCount);
        Assert.Equal(source.BoneCount, rawCloseup.BoneCount);
        int frameSize = (source.BoneCount + 2) * 12;
        ReadOnlySpan<byte> originalPose = sourceBytes.AsSpan(PcFieldAnimation.HeaderSize + 29 * frameSize, frameSize);
        for (int frame = 0; frame < rawCloseup.Frames.Count; frame++)
        {
            Assert.True(closeupBytes.AsSpan(PcFieldAnimation.HeaderSize + frame * frameSize, frameSize).SequenceEqual(originalPose));
        }

        Ff7FieldModelResources model = Ff7FieldModelResources.Load(archive, descriptor);
        PcFieldAnimationFrame bound = model.Animations["cmdc.a"].Frames[^1];
        PcFieldAnimationFrame rest = model.Animations["cmda.a"].Frames[0];
        (string Source, string Target)[] rightLeg = [("r_hip", "r_hip"), ("r_fmr", "r_femur"), ("r_tba", "r_tibia"), ("r_fot", "r_foot")];
        foreach (var (sourceName, targetName) in rightLeg)
        {
            int authoredIndex = sourceRig.Bones.Single(bone => bone.Name == sourceName).Index;
            int selectedIndex = model.Hierarchy.Bones.Single(bone => bone.Name == targetName).Index;
            Assert.Equal(authoredIndex + 1, selectedIndex);
            Assert.Equal(source.Frames[29].BoneRotations[authoredIndex], bound.BoneRotations[selectedIndex]);
        }
        int leftToe = model.Hierarchy.Bones.Single(bone => bone.Name == "l_toes").Index;
        Assert.Equal(17, leftToe);
        Assert.Equal(rest.BoneRotations[leftToe], bound.BoneRotations[leftToe]);
        Assert.NotEqual(rawCloseup.Frames[^1].BoneRotations[leftToe], bound.BoneRotations[leftToe]);
    }

    [Fact]
    public void InstalledBindingRequiresBothRigsTheMotionAndTheRestIdentity()
    {
        Ff7Installation installation = InstalledGame();
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "sea").Models.Models[7] with { Animations = ["aaff.a"] };
        byte[] source = File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        using LgpArchive archive = new(new MemoryStream(source, writable: false));
        Assert.Equal(25, Ff7FieldModelResources.Load(archive, descriptor).Animations["aaff.a"].BoneCount);
        foreach (string changed in new[] { "aaaa.hrc", "aehd.hrc", "aaff.a", "afdf.a" })
        {
            LgpEntry member = Assert.Single(archive.Find(changed));
            int offset = checked((int)member.DataOffset);
            if (changed.EndsWith(".hrc", StringComparison.Ordinal))
            {
                byte[] marker = Encoding.ASCII.GetBytes(":SKELETON ");
                int name = source.AsSpan(offset, member.Length).IndexOf(marker);
                Assert.True(name >= 0);
                offset += name + marker.Length;
            }
            else
            {
                offset += 16;
            }
            source[offset] ^= 1;
            try
            {
                Ff7FieldModelResources model = Ff7FieldModelResources.Load(archive, descriptor);
                PcFieldAnimation raw = model.Animations["aaff.a"];
                Assert.Equal(21, raw.BoneCount);
                float scale = Ff7NativeFieldPoseMath.ModelBasis(descriptor).M11;
                Assert.Throws<NotSupportedException>(() => Ff7NativeFieldPoseMath.Sample(model, raw, raw.Frames.Count - 1, scale));
            }
            finally
            {
                source[offset] ^= 1;
            }
        }
    }

    private static Ff7Installation InstalledGame()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Set MEMORIA_FF7_GAME_DIR for the installed shared field-motion bindings.");
        return Ff7Installation.Discover(root!);
    }

    private static byte[] Read(LgpArchive archive, string member) => archive.ReadEntry(Assert.Single(archive.Find(member)));
}
