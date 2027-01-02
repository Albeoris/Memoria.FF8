using System.Numerics;
using System.Reflection;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF8.Rendering;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff7BattleRenderingTests
{
    [Fact]
    public void FlashSubmitsOneShadedQuadBetweenTwoTrailSamples()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for the FFVII Flash arena.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        SceneCameraPlacement camera = new(new(0, 0, 5000), default);
        Ff7BattleSecondaryState effects = Ff7BattleSecondaryEffects.ScheduleTrail(new(), 0, [0xFF, 0xE8, 3, 0xFE, 0xFE, 0, 8, 8]);
        effects = Sample(effects, -120);
        Capture first = new();
        renderer.Render(first, 320, 240, new(camera, []) { SecondaryEffects = effects });
        effects = Sample(effects, 120);
        List<Vector4> colors = [];
        Capture second = new((vertex, material) =>
        {
            if (material.Texture is null && material.Blend == TriangleBlend.Add && !material.DepthWrite)
            {
                colors.Add(vertex.Color);
            }
        });
        renderer.Render(second, 320, 240, new(camera, []) { SecondaryEffects = effects });
        Assert.Equal(first.Triangles + 2, second.Triangles);
        Assert.Equal(first.Textured, second.Textured);
        Assert.True(colors.Count >= 2);
        Assert.All(colors.TakeLast(2), color => Assert.True(Vector4.Distance(color, new Vector4(168, 224, 3, 255) / 255f) < 0.00001f));

        static Ff7BattleSecondaryState Sample(Ff7BattleSecondaryState state, int y)
        {
            return Ff7BattleSecondaryEffects.Advance(state, (_, _, local) => new(500 + local.Z, y, 0), _ => throw new InvalidOperationException(), () => throw new InvalidOperationException());
        }
    }

    [Fact]
    public void OriginalArmedActorBoundsUseTheCapturedPoseForEachCamera()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII posed actor bounds.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        SceneBattleData scene = SceneBattleData.Read(formation);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        Ff7BattleActorVisual actor = new(Ff7BattleRenderer.PartyModelPrefix(0), new(0, 0, 1700), 0, 0, 0, 0) { Slot = 0 };
        Ff7BattleActorGeometry originalPose = renderer.CaptureActorGeometry(actor);
        Assert.True(originalPose.Vertices.Length > renderer.CaptureActorGeometry(actor with { WeaponIndex = null }).Vertices.Length);
        object resource = typeof(Ff7BattleRenderer).GetMethod("LoadActor", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(renderer, [actor.ModelPrefix])!;
        PcPolygonModel?[] parts = Assert.IsType<PcPolygonModel[]>(resource.GetType().GetProperty("Parts")!.GetValue(resource));
        int firstPart = Array.FindIndex(parts, part => part is not null);
        PcPolygonModel originalPart = parts[firstPart]!;
        int isolatedVertex = originalPart.Vertices.Count;
        BattleCameraBasis cameraBasis = BattleCameraBasis.Create(scene.Cameras[0]);
        Vector3 outside = cameraBasis.Position + cameraBasis.Forward * 100 + cameraBasis.Right * 10000;
        Assert.True(Matrix4x4.Invert(originalPose.BoneTransforms[firstPart], out Matrix4x4 inverse));
        parts[firstPart] = originalPart with { Vertices = [.. originalPart.Vertices, Vector3.Transform(outside, inverse)] };
        Ff7BattleActorGeometry posed = renderer.CaptureActorGeometry(actor);
        Assert.Equal(originalPose.Vertices.Length + 1, posed.Vertices.Length);
        Assert.DoesNotContain(isolatedVertex, posed.Faces.SelectMany(face => face.VertexIndices));
        Vector2 projected = Ff7BattleRenderer.ProjectWorldPoint(scene.Cameras[0], 320, 240, posed.Vertices[isolatedVertex])!.Value;
        Assert.All(originalPose.Vertices.Select(vertex => Ff7BattleRenderer.ProjectWorldPoint(scene.Cameras[0], 320, 240, vertex)).OfType<Vector2>(), point => Assert.True(point.X < projected.X));
        Assert.All(posed.Faces, face =>
        {
            Assert.Equal(face.A, posed.Vertices[face.VertexIndices[0]]);
            Assert.Equal(face.B, posed.Vertices[face.VertexIndices[1]]);
            Assert.Equal(face.C, posed.Vertices[face.VertexIndices[2]]);
        });
        SceneCameraPlacement close = new(actor.Position + new Vector3(0, 0, -20), actor.Position) { FocalLength = 256 };
        Assert.Contains(posed.Vertices, vertex => Ff7BattleRenderer.ProjectWorldPoint(close, 320, 240, vertex) is null);
        foreach (SceneCameraPlacement camera in new[] { scene.Cameras[0], close })
        {
            Vector2[] positions = posed.Vertices.Select(vertex => Ff7BattleRenderer.ProjectWorldPoint(camera, 320, 240, vertex))
                .OfType<Vector2>().ToArray();
            Assert.NotEmpty(positions);
            Vector4 expected = new(positions.Min(point => point.X), positions.Min(point => point.Y), positions.Max(point => point.X), positions.Max(point => point.Y));
            renderer.Render(new Capture(), 320, 240, new(camera, [actor]) { CaptureActorBounds = true });
            Assert.True(renderer.TryGetActorBounds(0, out Vector4 bounds));
            Assert.Equal(expected, bounds);
        }
        int laterPart = Array.FindIndex(parts, firstPart + 1, part => part?.Groups.Any(group => group.PolygonCount > 0) == true);
        PcPolygonModel malformed = parts[laterPart]!;
        PcModelGroup[] groups = malformed.Groups.ToArray();
        int selected = Array.FindIndex(groups, group => group.PolygonCount > 0);
        groups[selected] = groups[selected] with { VertexStart = -1 - malformed.Polygons[groups[selected].PolygonStart].A };
        parts[laterPart] = malformed with { Groups = groups };
        Assert.Throws<InvalidDataException>(() => renderer.CaptureActorGeometry(actor));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void OriginalPartyOpaquePartsDoNotInheritDeferredHairAndWeaponBlending(int character)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII party materials.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        SceneBattleData scene = SceneBattleData.Read(formation);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        Ff7BattleActorVisual actor = new(Ff7BattleRenderer.PartyModelPrefix(character), new(0, 0, -1000), 0, 0, 0, 0);
        Ff7BattleActorGeometry geometry = renderer.CaptureActorGeometry(actor);
        Assert.NotEmpty(geometry.Faces);
        Assert.Contains(geometry.Faces, face => (face.Material.Options & 0x400) != 0);
        foreach (Ff7BattleActorFace face in geometry.Faces)
        {
            TriangleMaterial material = Assert.IsType<NativeBattleForeignRenderMaterial>(face.Surface!.Material).Material;
            Assert.Equal((face.Material.Options & 0x400) == 0 ? TriangleBlend.Replace : TriangleBlend.HalfAdd, material.Blend);
        }

        Capture stage = new();
        renderer.Render(stage, 320, 240, new(scene.Cameras[0], []));
        List<TriangleMaterial> submitted = [];
        Capture capture = new((_, material) => submitted.Add(material));
        renderer.Render(capture, 320, 240, new(scene.Cameras[0], [actor]));
        TriangleMaterial[] body = submitted.Skip(stage.Triangles).ToArray();
        int firstDeferred = Array.FindIndex(body, material => material.Blend != TriangleBlend.Replace);
        Assert.NotEmpty(body);
        if (firstDeferred < 0)
        {
            firstDeferred = body.Length;
        }
        Assert.True(firstDeferred > 0, "Opaque body and weapon groups must precede the deferred details.");
        Assert.All(body.Take(firstDeferred), material => Assert.True(material.DepthWrite));
        Assert.All(body.Skip(firstDeferred), material => Assert.Equal(TriangleBlend.HalfAdd, material.Blend));
    }

    [Fact]
    public void OpeningGuardsUseOpaqueMaterialsUntilTheDeathCallbackFadesThem()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII battle rendering.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path))[300];
        SceneBattleData scene = SceneBattleData.Read(formation);
        Ff7BattleRenderer renderer = new(archive, formation.LocationId);
        Ff7BattleActorVisual[] actors = scene.Enemies.Select(enemy => new Ff7BattleActorVisual(Ff7BattleRenderer.EnemyModelPrefix(enemy.Placement.EnemyId), enemy.Placement.Position, MathF.PI, 0, 0, 0)).ToArray();
        SceneCameraPlacement camera = scene.Cameras[0];
        Capture stage = new();
        renderer.Render(stage, 320, 240, new(camera, []));
        Assert.Equal(TriangleBlend.HalfAdd, stage.LastBlend);

        List<(TriangleMaterial Material, float Alpha)> submitted = [];
        Capture capture = new((triangle, material) => submitted.Add((material, triangle.Color.W)));
        renderer.Render(capture, 320, 240, new(camera, actors));
        var opaque = submitted.Skip(stage.Triangles).ToArray();
        Assert.NotEmpty(opaque);
        Assert.All(opaque, draw =>
        {
            Assert.Equal(TriangleBlend.Replace, draw.Material.Blend);
            Assert.True(draw.Material.DepthWrite);
            Assert.Equal(1f, draw.Alpha);
        });

        Ff7BattleActorDeathUpdate death = Ff7BattleActorDeath.Advance(new(4, 0), new());
        Ff7BattleActorModelModifiers fading = death.Write.Modifiers!;
        submitted.Clear();
        renderer.Render(capture, 320, 240, new(camera, [actors[0] with { ModelModifiers = fading }]));
        var faded = submitted.Skip(stage.Triangles).ToArray();
        Assert.NotEmpty(faded);
        Assert.All(faded, draw =>
        {
            Assert.Equal(TriangleBlend.Alpha, draw.Material.Blend);
            Assert.False(draw.Material.DepthWrite);
            Assert.Equal(fading.Alpha / 255f, draw.Alpha, 5);
        });

        while (death.State is { } callback)
        {
            death = Ff7BattleActorDeath.Advance(callback, death.Write.Modifiers!);
        }
        submitted.Clear();
        renderer.Render(capture, 320, 240, new(camera, [actors[0] with { ModelModifiers = death.Write.Modifiers }]));
        Assert.Equal(stage.Triangles, submitted.Count);
    }

    [Fact]
    public void InstalledOpeningBattlesSubmitArenaAndAnimatedActorGeometry()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII battle rendering.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        IEnumerable<int> selection = Enumerable.Range(300, 25).Concat([328, 329, 330]).Concat(Enumerable.Range(332, 28)).Concat([364, 367, 392, 393, 394, 395]);
        Dictionary<int, Ff7BattleRenderer> arenas = [];
        foreach (int id in selection)
        {
            SceneFormation formation = formations[id];
            if (!arenas.TryGetValue(formation.LocationId, out Ff7BattleRenderer? renderer))
            {
                renderer = new(archive, formation.LocationId);
                arenas.Add(formation.LocationId, renderer);
            }
            SceneBattleData scene = SceneBattleData.Read(formation);
            SceneCameraPlacement camera = scene.Cameras[0];
            Capture background = new();
            renderer.Render(background, 320, 240, new(camera, []));
            Assert.True(background.Textured > 0, $"Formation {id} has no original arena triangles.");
            Ff7BattleActorVisual[] actors = scene.Enemies.Select(enemy => new Ff7BattleActorVisual(
                Ff7BattleRenderer.EnemyModelPrefix(enemy.Placement.EnemyId),
                enemy.Placement.Position,
                enemy.Placement.Position.Z < 0 ? MathF.PI : 0,
                0, 0, enemy.Placement.EnemyId == 16 ? 0 : null)).ToArray();
            Capture posed = new();
            renderer.Render(posed, 320, 240, new(camera, actors));
            Assert.True(posed.Triangles > background.Triangles, $"Formation {id} has no original actor triangles.");
        }
        Assert.Equal(11, arenas.Count);

        Ff7BattleRenderer opening = arenas[9];
        SceneCameraPlacement openingCamera = SceneBattleData.Read(formations[300]).Cameras[0];
        for (int character = 0; character < 3; character++)
        {
            string prefix = Ff7BattleRenderer.PartyModelPrefix(character);
            Ff7BattleActorVisual actor = new(prefix, new(0, 0, 1700), 0, 0, 0, 0);
            Capture first = new();
            Capture next = new();
            opening.Render(first, 320, 240, new(openingCamera, [actor]));
            int later = opening.GetClipFrameCount(prefix, 0) / 2;
            opening.Render(next, 320, 240, new(openingCamera, [actor with { ClipFrame = later }]));
            Assert.NotEqual(first.PositionSum, next.PositionSum);
            Capture bodyOnly = new();
            opening.Render(bodyOnly, 320, 240, new(openingCamera, [actor with { WeaponIndex = null }]));
            Assert.True(first.Triangles > bodyOnly.Triangles, $"Character {character} has no linked weapon geometry.");
        }
    }

    [Theory]
    [InlineData("aq", 3, 0xF7, 8)]
    [InlineData("aq", 4, 0xF7, 4)]
    [InlineData("rt", 0x14, 0xF7, 1)]
    [InlineData("sb", 0x14, 0xF7, 3)]
    [InlineData("ru", 0x14, 0xC2, 8)]
    [InlineData("rt", 0x1D, 0xEC, -1)]
    [InlineData("rt", 0x20, 0xEB, -1)]
    public void InstalledActionCallbacksShareClipAndImpactTimeline(string prefix, int action, byte impactOpcode, int delay)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII battle action timing.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        byte[] Read(string suffix) => archive.ReadEntry(Assert.Single(archive.Find(prefix + suffix)));
        BattleModelData model = BattleModelData.Read(Read("aa"), Read("da"));
        BattleActionSequence sequence = BattleActionSequence.Read(BattleActionBank.Read(Read("ab")), model, action);
        BattleActionPoseState state = new();
        List<BattleActionInstruction> events = [];
        int frames = 0;
        bool waited = false;
        for (int callback = 0; callback < 300 && !state.Completed; callback++)
        {
            BattleActionPoseUpdate next = sequence.Advance(state);
            BattleActionPoseState restored = JsonSerializer.Deserialize<BattleActionPoseState>(JsonSerializer.Serialize(state))!;
            Assert.Equal(next.State, sequence.Advance(restored).State);
            if (!next.State.Completed && next.State == state && next.Events.Count == 0)
            {
                waited = true;
                next = sequence.Advance(state, effectReady: true);
            }
            if (next.State.ClipIndex >= 0 && next.State != state)
            {
                frames++;
            }
            events.AddRange(next.Events);
            state = next.State;
        }

        Assert.True(state.Completed);
        Assert.True(frames > 1);
        BattleActionInstruction impact = Assert.Single(events, instruction => instruction.Opcode == impactOpcode);
        if (delay >= 0)
        {
            Assert.Equal(delay, impact.Operands.Span[0]);
        }
        Assert.Equal(delay < 0, waited);
        Assert.Equal(0xEE, events[^1].Opcode);
    }

    [Theory]
    [InlineData("rt", 0x80, 3, 0xEE)]
    [InlineData("sb", 0x87, 30, 0xEE)]
    [InlineData("ru", 0x95, 20, 0x9E)]
    public void InstalledFirstLimitsOverlayOriginalBodyAndWeaponFrames(string prefix, ushort attack, int firstClipFrames, byte transfer)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(root), "Select original resources for FFVII Limit animation.");
        Ff7Installation installation = Ff7Installation.Discover(root!);
        using LgpArchive battle = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        byte[] Read(string suffix) => battle.ReadEntry(Assert.Single(battle.Find(prefix + suffix)));
        BattleModelData baseModel = BattleModelData.Read(Read("aa"), Read("da"));
        BattleLimitAnimation limit = Ff7PcExecutableData.LoadBattleLimitAnimations(installation).Load(magic, attack);
        BattleModelData model = limit.ApplyTo(baseModel);
        Assert.Equal(firstClipFrames, BattleClipDecoder.Decode(model.BodyClips[0x2C]).Count);
        Assert.Equal(firstClipFrames, BattleClipDecoder.Decode(model.WeaponClips[0x2C]).Count);
        BattleActionSequence sequence = BattleActionSequence.Read(BattleActionBank.Read(Read("ab")), model, 0x3C);
        BattleActionPoseState state = new();
        List<BattleActionInstruction> events = [];
        for (int tick = 0; tick < 200 && !state.Completed; tick++)
        {
            BattleActionPoseUpdate update = sequence.Advance(state, effectReady: true);
            state = update.State;
            events.AddRange(update.Events);
        }
        Assert.True(state.Completed);
        Assert.Equal(transfer, events[^1].Opcode);
    }

    private sealed class Capture(Action<TriangleVertex, TriangleMaterial>? inspect = null) : ITriangleRenderer
    {
        public int Triangles { get; private set; }
        public int Textured { get; private set; }
        public Vector2 PositionSum { get; private set; }
        public TriangleBlend LastBlend { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles++;
            LastBlend = material.Blend;
            inspect?.Invoke(a, material);
            if (material.Texture is not null)
            {
                Textured++;
            }
            Assert.True(a.ReciprocalW > 0 && b.ReciprocalW > 0 && c.ReciprocalW > 0);
            PositionSum += a.Position + b.Position + c.Position;
        }

        public void End()
        {
        }
    }
}
