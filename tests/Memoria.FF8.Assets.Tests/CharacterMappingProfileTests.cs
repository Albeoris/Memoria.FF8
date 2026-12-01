using System.Numerics;
using Albeoris.Games.FF8.Jsm.Core;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;
namespace Memoria.FF8.Assets.Tests;
public sealed class CharacterMappingProfileTests
{
    [Fact]
    public void InstalledCatalogEnumeratesEveryCandidateAndMissingNativeAction()
    {
        string? reportPath = Environment.GetEnvironmentVariable("MEMORIA_MAPPING_COVERAGE");
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(reportPath) || string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Optional full mapping coverage output was not selected.");
        using GameAssets assets = new(ff8!);
        CrossoverCharacterCatalog catalog = new(Ff7Installation.Discover(ff7!), assets);
        List<object> reports = [];
        int? selectedStory = int.TryParse(Environment.GetEnvironmentVariable("MEMORIA_MAPPING_COVERAGE_STORY"), out int requestedStory) ? requestedStory : null;
        for (int story = selectedStory ?? 0; story < (selectedStory is null ? 9 : selectedStory.Value + 1); story++)
        {
            int? selectedAppearance = int.TryParse(Environment.GetEnvironmentVariable("MEMORIA_MAPPING_COVERAGE_APPEARANCE"), out int requestedAppearance) ? requestedAppearance : null;
            for (int appearance = selectedAppearance ?? 0; appearance < (selectedAppearance is null ? 11 : selectedAppearance.Value + 1); appearance++)
            {
                CharacterCompatibility report = catalog.GetCompatibility(story, appearance);
                Assert.Equal(report.TotalClips - report.SupportedClips, report.TotalClips == 0 ? 0 : report.Missing.Count);
                reports.Add(new { Story = story, Appearance = appearance, Report = report, report.Percentage });
                File.WriteAllText(reportPath!, System.Text.Json.JsonSerializer.Serialize(reports, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void InstalledNativeTargetRetainsAnatomyAndFiniteOpeningAction(int target)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        var descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models[0];
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        var source = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance profile = Ff7ModelAppearance.CreateFieldCharacter(assets, target, descriptor, source);
        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(profile => profile.Character == (CharacterId)target);
        string[] address = anatomy.Source.Split('/');
        var entry = assets.GetFieldModelSource(address[1], int.Parse(address[2], System.Globalization.CultureInfo.InvariantCulture));
        var targetModel = assets.LoadFieldModelSource(entry);
        byte[] scriptBytes = assets.ReadResource(new Memoria.FF8.Resources.ResourceKey($"field/{address[1]}/{address[1]}.jsm"));
        var inventory = Memoria.FF8.Assets.Localization.FieldCompatibilityAudit.Inspect(new(address[1], "en", address[1], scriptBytes, []));
        Assert.Contains(inventory.Instructions.GroupBy(operation => (operation.Position.ObjectIndex, operation.Position.ScriptId)), script =>
        {
            var operations = script.ToArray();
            bool model = operations.Any(operation => operation.Opcode == "SETMODEL" && operation.Parameter == entry.ModelIndex);
            return model && operations.Select((operation, index) => (operation, index)).Any(item => item.index > 0 && item.operation.Opcode == "SETPC" && operations[item.index - 1].Opcode == "PSHN_L" && operations[item.index - 1].Parameter == target);
        });
        var calibration = Ff7ModelAppearance.CalibrateNeutralGeometry(targetModel, descriptor, source, [anatomy.LeftLeg[^1], anatomy.RightLeg[^1]], anatomy.LeftArm[^1], anatomy.RightArm[^1], targetForward: anatomy.Forward);
        int leftHand = calibration.FirstHandIsLeft ? anatomy.LeftArm[^1] : anatomy.RightArm[^1];
        int rightHand = calibration.FirstHandIsLeft ? anatomy.RightArm[^1] : anatomy.LeftArm[^1];
        var neutral = profile.PoseNativeClip(source, source.Animations["acfe.a"], 0);
        var moved = profile.PoseNativeClip(source, Ff7ModelAppearanceTests.ControlledAnimation(source, "l_uparm"), 0);
        Assert.Contains(targetModel.Vertices.Select((vertex, index) => (vertex, index)), item => item.vertex.Bone == leftHand && System.Numerics.Vector3.Distance(neutral[item.index], moved[item.index]) > 1);
        Assert.All(targetModel.Vertices.Select((vertex, index) => (vertex, index)).Where(item => item.vertex.Bone == rightHand), item => Assert.True(System.Numerics.Vector3.Distance(neutral[item.index], moved[item.index]) < 0.01f));
        Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, 3, 0) { PartyCharacter = 0 };
        Assert.True(profile.SupportsPartVisibility);
        Assert.True(profile.TryCreate(actor with { ModelEffects = new(_ => true, null, false) }, descriptor, source, out var allVisible));
        Assert.NotEmpty(allVisible);
        Assert.True(profile.TryCreate(actor with { ModelEffects = new(_ => false, null, false) }, descriptor, source, out var allHidden));
        Assert.Empty(allHidden);
        Assert.Throws<NotSupportedException>(() => profile.TryCreate(actor with { ModelEffects = new(_ => true, (_, _, color) => color, false) }, descriptor, source, out _));
        int headBone = source.Hierarchy.Bones.Single(bone => bone.Name == "head").Index;
        Ff7ActorVisual headMask = actor with { ModelEffects = new(part => source.Geometry[part].BoneIndex != headBone, null, false) };
        if (anatomy.Character is CharacterId.Squall or CharacterId.Irvine or CharacterId.Quistis or CharacterId.Rinoa or CharacterId.Selphie or CharacterId.Laguna)
        {
            Assert.True(profile.TryCreate(headMask, descriptor, source, out var hiddenHead));
            Assert.InRange(hiddenHead.Count, 1, allVisible.Count - 1);
        }
        else
        {
            NotSupportedException unsupported = Assert.Throws<NotSupportedException>(() => profile.TryCreate(headMask, descriptor, source, out _));
            Assert.Contains("part visibility", unsupported.Message);
        }
        foreach (int frame in new[] { 0, 20, 40, 79 })
        {
            Assert.True(profile.TryCreate(actor with { AnimationFrame16 = frame * 16 }, descriptor, source, out var triangles));
            Assert.NotEmpty(triangles);
            Assert.All(triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }), vertex => Assert.True(float.IsFinite(vertex.Position.X) && float.IsFinite(vertex.Position.Y) && float.IsFinite(vertex.Position.Z)));
        }
    }

    [Theory]
    [InlineData(CharacterId.Seifer)]
    [InlineData(CharacterId.Edea)]
    [InlineData(CharacterId.Laguna)]
    [InlineData(CharacterId.Kiros)]
    [InlineData(CharacterId.Ward)]
    public void BarretPlatformClipsKeepNativeFacingAndAnimateTheSelectedBody(CharacterId character)
    {
        string? ff7 = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        string? ff8 = Environment.GetEnvironmentVariable("MEMORIA_FF8_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(ff7) || string.IsNullOrWhiteSpace(ff8), "Selected installed resources are required.");
        using GameAssets assets = new(ff8!);
        Ff7Installation installation = Ff7Installation.Discover(ff7!);
        PcFieldModelDescriptor descriptor = Ff7FieldResources.Load(installation, "md1stin").Models.Models.Single(model => CrossoverCharacterCatalog.IdentifyStoryCharacter(model) == 1);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.CharacterArchive).Path);
        Ff7FieldModelResources original = Ff7FieldModelResources.Load(archive, descriptor);
        Ff7ModelAppearance profile = Ff7ModelAppearance.CreateFieldCharacter(assets, (int)character, descriptor, original);
        Assert.Null(profile.MappingGap);

        Ff8FieldAnatomy anatomy = Ff8FieldAnatomy.Profiles.Single(profile => profile.Character == character);
        string[] address = anatomy.Source.Split('/');
        FieldModel target = assets.LoadFieldModelSource(assets.GetFieldModelSource(address[1], int.Parse(address[2], System.Globalization.CultureInfo.InvariantCulture)));
        Vector3[] neutral = target.Pose(0, 0);
        int front = Enumerable.Range(0, neutral.Length).MinBy(index => neutral[index].X);
        int back = Enumerable.Range(0, neutral.Length).MaxBy(index => neutral[index].X);
        Ff7ActorVisual actor = new(0, 0, 0, 0, 0, 0, 0, 0) { PartyCharacter = 1 };
        Assert.True(profile.TrySampleVertices(actor, descriptor, original, out var standing));
        Vector3 expected = Vector3.TransformNormal(neutral[front] - neutral[back], Matrix4x4.CreateRotationZ(MathF.PI / 2));
        Vector3 submitted = standing[front] - standing[back];
        expected.Z = 0;
        submitted.Z = 0;
        Assert.True(Vector3.Dot(Vector3.Normalize(expected), Vector3.Normalize(submitted)) > 0.9f, $"{character} must face the same direction as Barret.");

        // The platform script plays BWAA in two held ranges with a wait at frame 39.
        (int Animation, int First, int Last)[] ranges = [(1, 0, 29), (2, 0, 14), (3, 0, 39), (3, 39, 48)];
        foreach (var (animation, firstFrame, lastFrame) in ranges)
        {
            string name = Path.ChangeExtension(descriptor.Animations[animation], ".a");
            PcFieldAnimation clip = original.Animations[name];
            Assert.InRange(lastFrame, firstFrame + 1, clip.Frames.Count - 1);
            Ff7ActorVisual start = actor with { AnimationIndex = animation, FirstAnimationFrame = firstFrame, LastAnimationFrame = lastFrame, AnimationFrame16 = firstFrame * 16 };
            Ff7ActorVisual mid = start with { AnimationFrame16 = (firstFrame + lastFrame) * 8 };
            Assert.True(profile.TrySampleVertices(start, descriptor, original, out var first));
            Assert.True(profile.TrySampleVertices(mid, descriptor, original, out var moved));
            // Compare relative geometry so movement of the whole model cannot satisfy the pose check.
            Vector3 firstAnchor = first[0];
            Vector3 movedAnchor = moved[0];
            Assert.Contains(Enumerable.Range(1, first.Count), index => Vector3.DistanceSquared(first[index] - firstAnchor, moved[index] - movedAnchor) > 0.01f);
            Assert.True(profile.TryCreate(mid, descriptor, original, out var triangles));
            Assert.NotEmpty(triangles);
            Ff7ActorVisual endpoint = start with { AnimationFrame16 = lastFrame * 16 };
            Assert.True(profile.TrySampleVertices(endpoint, descriptor, original, out var final));
            Assert.True(profile.TrySampleVertices(endpoint with { AnimationFrame16 = endpoint.AnimationFrame16 + 8 }, descriptor, original, out var held));
            Assert.Equal(final, held);
        }
    }

    [Theory]
    [InlineData(100, "Cyan")]
    [InlineData(99.9, "Green")]
    [InlineData(75.1, "Green")]
    [InlineData(75, "Yellow")]
    [InlineData(50, "Yellow")]
    [InlineData(49.9, "Orange")]
    [InlineData(25, "Orange")]
    [InlineData(24.9, "Red")]
    [InlineData(0, "Red")]
    public void CoverageColorUsesExactSharedBoundaries(double percentage, string color)
    {
        Assert.Equal(color, CharacterCompatibility.ColorName(percentage));
    }
}
