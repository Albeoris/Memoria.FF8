using System.Buffers.Binary;
using System.Numerics;
using System.Text.Json;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9FieldRendererTests
{
    [Fact]
    public void FieldMirrorUsesTheCharacterRotationAndIndependentPointAndScale()
    {
        FieldActor actor = new() { Position = new Vector3(1, 2, 3), Scale = new Vector3(96), Direction = 64 };
        actor.Effects[9] = new ModelEffect(9, 17, 7, -4);
        actor.Effects[10] = new ModelEffect(10, 4096, 0, 0);
        Matrix4x4 reflected = Ff9FieldRenderer.Mirror(actor);
        Assert.Equal(new Vector3(35, 12, -5), reflected.Translation);
        Assert.Equal(-Vector3.UnitY, Vector3.TransformNormal(Vector3.UnitY, reflected));
        Assert.InRange(Vector3.Distance(Vector3.UnitZ, Vector3.TransformNormal(Vector3.UnitX, reflected)), 0, 0.00001f);
    }

    [Fact]
    public void FieldAndWorldRenderersDropInactiveScenesAndCanDrawThemAgain()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer field = new(resources);
        Ff9WorldRenderer world = new(resources);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Capture capture = new();
        EnterField();
        var original = capture.Triangles.First(item => item.Material.Texture?.Width == 2048);
        var pixel = original.Material.Texture![0, 0];
        field.Unload();
        field.Unload();
        field.Draw(capture, session);
        var reloaded = capture.Triangles.First(item => item.Material.Texture?.Width == 2048);
        Assert.NotSame(original.Material.Texture, reloaded.Material.Texture);
        Assert.Equal(pixel, reloaded.Material.Texture![0, 0]);
        Assert.Equal(original.Vertex, reloaded.Vertex);

        field.Unload();
        EnterWorldOnFoot(session);
        world.Draw(capture, session);
        var first = capture.Triangles.First(item => item.Material.Texture != null);
        TriangleMaterial water = capture.Triangles.First(item => item.Material is { Texture.Width: 128, Texture.Height: 64, Detail: not null }).Material;
        Assert.Equal(TriangleSampler.BilinearWrap, water.Sampler);
        Assert.Equal(7, TextureMipmaps.Get(water.Texture!).Count);
        Assert.Equal(TriangleSampler.BilinearWrap, water.Detail!.Sampler);
        Assert.Equal(9, TextureMipmaps.Get(water.Detail.Texture).Count);
        int count = capture.Triangles.Count;
        Assert.NotNull(world.PlayerPosition);
        world.Unload();
        world.Unload();
        Assert.Null(world.PlayerPosition);
        world.Draw(capture, session);
        var second = capture.Triangles.First(item => item.Material.Texture != null);
        Assert.Equal(count, capture.Triangles.Count);
        Assert.NotSame(first.Material.Texture, second.Material.Texture);
        Assert.Equal(first.Vertex, second.Vertex);
        world.Unload();
        EnterField();
        Assert.Contains(capture.Triangles, item => item.Material.Texture?.Width == 2048);

        void EnterField()
        {
            BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, 1200);
            session.ChangeField(52);
            for (int tick = 0; tick < 5; tick++)
            {
                session.Tick();
            }
            field.Draw(capture, session);
        }
    }

    [Fact]
    public void WorldProjectionClearsBothAnchorsWhileCameraIsUnavailable()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        EnterWorldOnFoot(session);
        Ff9WorldRenderer world = new(resources);
        Capture capture = new();
        world.Draw(capture, session);
        Vector2? player = world.PlayerPosition;
        Vector2? prompt = world.PromptAnchor;
        Assert.NotNull(player);
        Assert.NotNull(prompt);

        Dictionary<int, FieldActor> actors = session.State.Actors;
        session.State.Actors = [];
        Assert.False(session.TryWorldCamera(out _));
        world.Draw(capture, session);
        Assert.Empty(capture.Triangles);
        Assert.Null(world.PlayerPosition);
        Assert.Null(world.PromptAnchor);

        session.State.Actors = actors;
        world.Draw(capture, session);
        Assert.Equal(player, world.PlayerPosition);
        Assert.Equal(prompt, world.PromptAnchor);
    }

    internal static void EnterWorldOnFoot(Ff9Session session)
    {
        // Start on foot at the landing coordinates written by the field exit.
        byte[] globals = session.Machine.Globals;
        BinaryPrimitives.WriteUInt16LittleEndian(globals, 2540);
        globals[92] = 4;
        globals[100] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(globals.AsSpan(64), 311341);
        BinaryPrimitives.WriteInt16LittleEndian(globals.AsSpan(67), -864);
        BinaryPrimitives.WriteInt32LittleEndian(globals.AsSpan(69), -191812);
        globals[72] = 28;
        session.ChangeField(9002);
        for (int tick = 0; tick < 16; tick++)
        {
            session.Tick();
        }
    }

    [Fact]
    public void MovieAnchorsFollowTheDecodedCameraAcrossHeldFramesAndReturnToTheField()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Capture capture = new();
        session.ChangeField(100);
        for (int tick = 0; tick < 260 && session.State.Movie is not { Playing: true, Frame: 120 }; tick++)
        {
            session.Tick();
        }

        MovieState movie = Assert.IsType<MovieState>(session.State.Movie);
        Assert.Equal(120, movie.Frame);
        MovieBackground background = Assert.IsType<MovieBackground>(session.PlayingMovieBackground);
        byte[] image = new byte[48];
        int frame = session.State.Frame;
        Vector2 anchor = RenderMovie(movie.Frame);
        Assert.Contains(capture.Triangles, triangle => triangle.Material.ClipRectangle != null);
        var original = capture.Triangles.ToArray();
        session.Tick();
        Assert.Equal(frame, session.State.Frame);
        Assert.Equal(anchor, RenderMovie(movie.Frame));
        Assert.Equal(original, capture.Triangles.ToArray());

        // The decoder can present a different camera between two event passes.
        Vector2 next = RenderMovie(movie.Frame + 1);
        Assert.NotEqual(anchor, next);
        session.Tick();
        Assert.Equal(frame + 1, session.State.Frame);
        Assert.Equal(121, movie.Frame);
        RenderMovie(movie.Frame);

        for (int tick = 0; tick < movie.TotalTicks && !movie.Ended; tick++)
        {
            session.Tick();
        }
        Assert.True(movie.Ended);
        CheckField(19);
        renderer.ReleaseMovie();
        foreach ((int field, int actor) in new[] { (102, 12), (1208, 11) })
        {
            session.ChangeField(field);
            for (int tick = 0; tick < 6; tick++)
            {
                session.Tick();
            }
            Assert.Equal(6, session.State.Frame);
            CheckField(actor);
        }

        Vector2 RenderMovie(int decoded)
        {
            renderer.DrawMovie(capture, session.Field, session.State, background, decoded, image, 4, 3, new MovieFrameRevision(movie, decoded), 800, 480);
            Memoria.FF9.Formats.FieldCamera camera = Assert.IsType<Memoria.FF9.Formats.FieldCamera>(background.Track.CameraAt(decoded));
            Assert.True(camera.TryProject(Eye(19), out Vector3 projected));
            Vector2 expected = new(80 + 2 * projected.X, 2 * projected.Y);
            Vector2 actual = Assert.IsType<Vector2>(renderer.ActorAnchor(session, 19, 800, 480));
            Assert.InRange(Vector2.Distance(actual, expected), 0, 0.001f);
            return actual;
        }

        void CheckField(int owner)
        {
            Assert.Null(session.PlayingMovieBackground);
            renderer.Draw(capture, session, 800, 480);
            Assert.NotEmpty(capture.Triangles);
            var camera = session.Field.Background!.Cameras[session.State.Camera];
            Assert.True(camera.TryProject(Eye(owner), out Vector3 projected));
            Vector2 center = session.CurrentView().Center;
            // Keep the speaker over the same point on the visible field when a movie ends near an image edge.
            CameraBounds limits = session.State.Viewports.GetValueOrDefault(session.State.Camera, new CameraBounds(camera.MinX, camera.MaxX, camera.MinY, camera.MaxY));
            float left = Math.Max(0, limits.MinX - 160);
            float right = Math.Min(camera.Width, limits.MaxX + 160);
            float half = 400 * 224f / 480;
            center.X = right - left < half * 2 ? (left + right) / 2 : Math.Clamp(center.X, left + half, right - half);
            Vector2 expected = new Vector2(400, 240) + (new Vector2(projected.X, projected.Y) - center) * (480f / 224);
            Vector2 actual = Assert.IsType<Vector2>(renderer.ActorAnchor(session, owner, 800, 480));
            Assert.InRange(Vector2.Distance(actual, expected), 0, 0.001f);
        }

        Vector3 Eye(int owner)
        {
            FieldActor actor = session.State.Actors[owner];
            return actor.Position - Vector3.UnitY * (actor.EyeHeight > 0 ? actor.EyeHeight : session.State.AimHeight);
        }
    }

    [Fact]
    public void MovieCameraHidesTheDistantActorUntilTheNextEventPass()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Capture capture = new();
        session.ChangeField(2007);
        for (int tick = 0; tick < 310 && session.State.Movie is not { Playing: true, Frame: 146 }; tick++)
        {
            session.Tick();
        }
        MovieState movie = Assert.IsType<MovieState>(session.State.Movie);
        MovieBackground background = Assert.IsType<MovieBackground>(session.PlayingMovieBackground);
        FieldActor actor = session.State.Actors[10];
        Assert.Equal(1, actor.Flags & 1);
        Check(146, false, false);
        session.Tick();
        Check(146, false, false);
        session.Tick();
        Check(147, true, false);
        session.Tick();
        session.Tick();
        Check(148, true, true);

        void Check(int frame, bool inFront, bool visible)
        {
            Assert.Equal(frame, movie.Frame);
            Assert.Equal(inFront, actor.FrontCamera);
            Assert.Equal(visible, actor.CameraVisible);
            renderer.DrawMovie(capture, session.Field, session.State, background, frame, new byte[48], 4, 3, new MovieFrameRevision(movie, frame), 640, 480);
            // The shadow plate has its own enable flags and may remain visible.
            Assert.Equal(visible, capture.Triangles.Any(item => item.Material.ClipRectangle != null && item.Material.Blend != TriangleBlend.Subtract));
        }
    }

    [Fact]
    public void EndingMovieKeepsTheActorMaskAndViewOnTheirOwnCuts()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Capture capture = new();
        byte[] image = new byte[48];
        session.ChangeField(2933);
        for (int tick = 0; tick < 2000 && session.State.Movie is not { Id: 0x409, Playing: true }; tick++)
        {
            bool confirm = session.State.Movie is not { Playing: true, Ended: false } && tick % 4 < 2;
            session.Tick(new FieldInput(confirm ? Ff9Session.ConfirmButton : 0));
        }

        Check(42, false);
        Check(88, false);
        Check(89, true);
        Check(391, false);
        Check(392, false);
        Check(393, true);
        Check(980, false);
        Check(1151, true);
        Vector2? anchor = renderer.ActorAnchor(session, 1, 640, 480);
        Assert.NotNull(anchor);
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        Check(1153, true);
        Assert.Equal(anchor, renderer.ActorAnchor(session, 1, 640, 480));
        Check(1154, false);
        Check(1155, false);
        Check(1156, true);
        Assert.NotEqual(anchor, renderer.ActorAnchor(session, 1, 640, 480));

        void Check(int frame, bool visible)
        {
            MovieState movie = Assert.IsType<MovieState>(session.State.Movie);
            Assert.Equal(0x409, movie.Id);
            for (int tick = 0; tick < movie.TotalTicks && movie.Frame < frame; tick++)
            {
                session.Tick();
            }
            Assert.Equal(frame, movie.Frame);
            MovieBackground background = Assert.IsType<MovieBackground>(session.PlayingMovieBackground);
            renderer.DrawMovie(capture, session.Field, session.State, background, frame, image, 4, 3, new MovieFrameRevision(movie, frame), 640, 480);
            Assert.Equal(visible, capture.Triangles.Any(item => item.Material.ClipRectangle != null));
            MovieMask expected = background.Masks[frame is >= 1150 and <= 1154 ? 1148 : frame - 1];
            Vector4 rectangle = capture.Triangles.First(item => !item.Material.ColorWrite).Vertex.TextureTexelRectangle;
            Assert.Equal(new Vector4(expected.AtlasX, expected.AtlasY, expected.Width, expected.Height), rectangle);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpeningMovieKeepsTheFirstRoomBlackUntilTheScriptRevealsIt(bool skip)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        if (skip)
        {
            session.SkipMovie();
        }
        for (int tick = 0; tick < 5000 && session.State.Map == 70; tick++)
        {
            session.Tick();
        }
        Assert.Equal(50, session.State.Map);
        Assert.Equal(0, session.State.Frame);
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        CheckFade(1);
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        for (int frame = 1; frame <= 20; frame++)
        {
            session.Tick();
            Assert.Equal(frame, session.State.Frame);
            if (frame is 1 or 4 or 5 or 12)
            {
                CheckFade(1 - Math.Max(0, frame - 4) / 16f);
            }
        }
        Assert.Equal(Vector3.Zero, session.State.Fade?.Sample(session.State.Frame));

        void CheckFade(float intensity)
        {
            renderer.Draw(capture, session, 640, 448);
            Assert.Equal(TriangleBlend.Subtract, capture.Triangles[^1].Material.Blend);
            Assert.Equal(new Vector4(intensity, intensity, intensity, 1), capture.Triangles[^1].Vertex.Color);
        }
    }

    [Fact]
    public void EndingFieldsKeepTheFadeWhileSelectingTheNextCamera()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        Capture capture = new();
        session.ChangeField(3012);
        for (int tick = 0; tick < 3000 && session.State.Map == 3012; tick++)
        {
            session.Tick(new FieldInput(tick % 4 < 2 ? Ff9Session.ConfirmButton : 0));
        }

        Assert.Equal(3009, session.State.Map);
        Assert.Equal(0, session.State.Frame);
        Assert.Equal(0, session.State.Camera);
        CheckFade(1);
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        session.Tick();
        Assert.Equal(2, session.State.Camera);
        CheckFade(1);
        for (int tick = 1; tick < 36; tick++)
        {
            session.Tick();
        }
        CheckFade(0.5f);

        // The last camera cut is still a field scene. It must survive a save,
        // render its actors and finish the fade before the full-screen movie.
        for (int tick = 0; tick < 11000 && (session.State.Map != 3011 || session.State.Camera != 1); tick++)
        {
            session.Tick(new FieldInput(tick % 4 < 2 ? Ff9Session.ConfirmButton : 0));
        }
        Assert.Equal(3011, session.State.Map);
        Assert.Equal(1, session.State.Camera);
        Assert.Null(session.State.Ending);
        renderer.Draw(capture, session, 640, 448);
        Assert.Contains(capture.Triangles, triangle => triangle.Material.ClipRectangle != null);
        var original = capture.Triangles.Select(triangle => triangle.Vertex).ToArray();
        session = Ff9Session.Restore(resources, session.Capture(), retainEffectGraphics: false);
        renderer.Draw(capture, session, 640, 448);
        Assert.Equal(original, capture.Triangles.Select(triangle => triangle.Vertex).ToArray());
        for (int tick = 0; tick < 600 && session.State.Ending == null; tick++)
        {
            session.Tick(new FieldInput(tick % 4 < 2 ? Ff9Session.ConfirmButton : 0));
        }
        Assert.Equal(EndingPhase.Movie, session.State.Ending?.Phase);
        Assert.Equal(1, session.State.Camera);
        Assert.Null(session.PlayingMovieBackground);
        int frame = session.State.Frame;
        session.Tick();
        Assert.Equal(frame, session.State.Frame);
        Assert.Equal(1, session.State.Movie?.Ticks);

        void CheckFade(float intensity)
        {
            renderer.Draw(capture, session, 640, 448);
            Assert.Equal(TriangleBlend.Subtract, capture.Triangles[^1].Material.Blend);
            Assert.Equal(new Vector4(intensity, intensity, intensity, 1), capture.Triangles[^1].Vertex.Color);
        }
    }

    [Theory]
    [InlineData(3012, 4, 341, 342)]
    [InlineData(59, 4, 57, 58)]
    public void EventScaleKeepsTheInstalledHeightIndependentOfDepth(int map, int id, int minimum, int maximum)
    {
        ActorFaces probe = CaptureScaledActor(map, id);
        Assert.InRange(probe.Height, minimum, maximum);
        Assert.True(probe.Clockwise > 0);
        Assert.Equal(0, probe.Counterclockwise);
    }

    [Theory]
    [InlineData(1818)]
    [InlineData(2401)]
    public void InvertedFieldModelsKeepTheirOutwardFaces(int map)
    {
        ActorFaces probe = CaptureScaledActor(map, 8);
        Assert.True(probe.Counterclockwise > 0);
        Assert.Equal(0, probe.Clockwise);
    }

    private static ActorFaces CaptureScaledActor(int map, int id)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
        session.ChangeField(map);
        for (int i = 0; i < 8; i++)
        {
            session.Tick();
        }

        // Isolate the installed model from layers which have their own winding.
        FieldState state = session.State;
        for (int i = 0; i < session.Field.Background!.Overlays.Count; i++)
        {
            state.OverlayVisibility[i] = false;
        }
        foreach ((int actorId, FieldActor actor) in state.Actors)
        {
            if (actorId != id)
            {
                actor.Flags &= ~1;
            }
        }
        state.Sprites.Clear();
        state.Actors[id].ShadowDisabled = true;
        ActorFaces probe = new();
        new Ff9FieldRenderer(resources).Draw(probe, session, 640, 448);
        return probe;
    }

    private sealed class ActorFaces : ITriangleRenderer
    {
        private float top = float.PositiveInfinity;
        private float bottom = float.NegativeInfinity;
        public float Height => bottom - top;
        public int Clockwise { get; private set; }
        public int Counterclockwise { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (material.ClipRectangle == null)
            {
                return;
            }
            top = Math.Min(top, Math.Min(a.Position.Y, Math.Min(b.Position.Y, c.Position.Y)));
            bottom = Math.Max(bottom, Math.Max(a.Position.Y, Math.Max(b.Position.Y, c.Position.Y)));
            Vector2 ab = b.Position - a.Position;
            Vector2 ac = c.Position - a.Position;
            float area = ab.X * ac.Y - ab.Y * ac.X;
            if (area > 0)
            {
                Clockwise++;
            }
            else if (area < 0)
            {
                Counterclockwise++;
            }
        }

        public void End()
        {
        }
    }

    [Fact]
    public void WorldCameraProjectsWaterAndTerrainAtTheInstalledClipPlanes()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        WorldResources world = resources.LoadWorld();
        Memoria.FF9.Runtime.WorldCamera camera = new(Vector3.Zero, Vector3.UnitZ, 45, 50, 140, world.Weather[0]) { HasMist = true, Projection = world.Projection };
        Ff9WorldRenderer.View view = new(camera, 640, 448);
        Assert.Equal(new WorldProjection(0.3f, 1000), world.Projection);
        Assert.Equal(0, Depth(0.3f));
        Assert.InRange(Depth(1), 0.7002f, 0.7003f);
        Assert.InRange(Depth(1000), 0.99999f, 1);
        Assert.Equal(new Vector2(26.7f, 80), view.TerrainFog.RadialRange);
        Assert.Equal(new Vector2(50, 140), view.ActorFog.RadialRange);
        Assert.Equal(Vector2.Zero, view.GlobalFog!.RadialRange);

        float Depth(float z) => view.Project(new CameraSpaceVertex(new Vector3(0, 0, z), Vector2.Zero)).Depth;
    }

    [Fact]
    public void WorldBackFaceTestUsesTheEyeAndTheMeshHandedness()
    {
        Vector3 a = new(-1, -1, 4);
        Vector3 b = new(0, 1, 5);
        Vector3 c = new(1, -1, 4);
        Assert.True(Ff9WorldRenderer.FacesCamera(a, b, c, false));
        Assert.False(Ff9WorldRenderer.FacesCamera(a, c, b, false));
        Assert.True(Ff9WorldRenderer.FacesCamera(a, c, b, true));
        Assert.False(Ff9WorldRenderer.FacesCamera(a, a, c, true));
        Vector3 behind = new(0, 0, 8);
        Assert.False(Ff9WorldRenderer.FacesCamera(a - behind, b - behind, c - behind, false));
    }

    [Fact]
    public void WorldModelsUseInstalledCullingDepthAndSamplerState()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        Ff9WorldRenderer renderer = new(resources);
        WorldResources world = resources.LoadWorld();
        Assert.True(renderer.Pass("WorldMap/Actor").Cull);
        Assert.True(renderer.Pass("WorldMap/Terrain").Cull);
        Assert.True(renderer.Pass("WorldMap/ScrollTexture").Cull);
        UnityRenderState actor = renderer.Pass("WorldMap/ShadowActor");
        Assert.False(actor.Cull);
        Assert.Equal(TriangleBlend.Subtract, actor.Material.Blend);
        Assert.True(actor.Material.DepthWrite);
        UnityRenderState shadow = renderer.Pass("WorldMap/Shadow");
        Assert.True(shadow.Cull);
        Assert.Equal(TriangleBlend.Alpha, shadow.Material.Blend);
        Assert.False(shadow.Material.DepthWrite);
        Assert.Equal(TriangleSampler.LinearClamp, world.Shadow.Sampler());
        Assert.Equal(TriangleSampler.BilinearWrap, world.Clouds.Sampler());
    }

    [Fact]
    public void WorldLandmarksUseTheFogRangeBoundByTheirOwnVertexShader()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX world effects.");
        using Ff9Resources resources = new(path);
        Ff9WorldRenderer renderer = new(resources);
        WorldState state = new() { Scenario = 2540 };
        WorldResources world = resources.LoadWorld(9002, 1, state.Scenario);
        Assert.True(world.TwisterActive);
        Capture capture = new();

        Ff9WorldRenderer.View twister = View(world.Landmarks.Twister);
        renderer.DrawLandmarks(capture, world, state, 16, twister, lateTwister: false);
        var ranges = capture.Triangles.ToLookup(item => item.Material.Blend, item => item.Material.FogProfile);
        Assert.Same(twister.TerrainFog, Assert.Single(ranges[TriangleBlend.Replace].Distinct()));
        Assert.Same(twister.ActorFog, Assert.Single(ranges[TriangleBlend.OneSourceAlpha].Distinct()));

        capture.Triangles.Clear();
        Ff9WorldRenderer.View windmill = View(world.Landmarks.Windmill);
        renderer.DrawLandmarks(capture, world, state, 16, windmill, lateTwister: true);
        Assert.Same(windmill.TerrainFog, Assert.Single(capture.Triangles.Select(item => item.Material.FogProfile).Distinct()));

        Ff9WorldRenderer.View View(Vector3 center)
        {
            Vector3 eye = center + new Vector3(0, 38, 60);
            Memoria.FF9.Runtime.WorldCamera camera = new(eye, center + Vector3.UnitY * 15, 43.75f, 64, 102, world.Weather[0]) { HasMist = true, Projection = world.Projection };
            return new Ff9WorldRenderer.View(camera, 640, 448);
        }
    }

    [Fact]
    public void FinalWorldArcsRiseAboveTheSphereOnTheirTiltedOrbits()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX world effects.");
        using Ff9Resources resources = new(path);
        Ff9WorldRenderer renderer = new(resources);
        WorldResources world = resources.LoadWorld(9008, 4, 11100);
        Vector3 core = world.Landmarks.Core;
        Memoria.FF9.Runtime.WorldCamera camera = new(core - 24 * Vector3.UnitZ, core, 45, 50, 140, world.Weather[3]) { HasMist = true, Projection = world.Projection };
        Ff9WorldRenderer.View view = new(camera, 640, 448);
        WorldStorm storm = new();
        storm.Arcs[8] = 1536;
        Capture capture = new();
        renderer.DrawStorm(capture, world, storm, 0, view);
        Assert.Same(view.GlobalFog, Assert.Single(capture.Triangles.Select(item => item.Material.FogProfile).Distinct()));
        var texture = capture.Triangles[^1].Material.Texture;
        TriangleVertex[] arcs = capture.Triangles.Where(item => item.Material.Texture == texture).Select(item => item.Vertex).ToArray();
        Assert.Equal(WorldStorm.Count * world.EffectModel(WorldEffect.Arch).Mesh.Indices.Length / 3, arcs.Length);
        Assert.Contains(arcs, vertex => vertex.Position.Y < 90);
        Assert.Contains(arcs, vertex => vertex.Position.Y > 210);
    }

    [Fact]
    public void WorldTreeHidesOnlyObjectLayersAroundAVehicleCamera()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX world geometry.");
        using Ff9Resources resources = new(path);
        Ff9WorldRenderer renderer = new(resources);
        WorldResources world = resources.LoadWorld(9002, 4, 11100);
        Vector3 eye = world.Landmarks.Tree.Center + Vector3.UnitY * 10;
        Memoria.FF9.Runtime.WorldCamera camera = new(eye, eye - Vector3.UnitY, 60, 50, 140, world.Weather[2]) { Projection = world.Projection };
        Ff9WorldRenderer.View view = new(camera, 640, 448);
        FieldActor player = new() { Model = 1, Index = 1 };
        FieldActor aircraft = new() { Model = 2, Index = 9 };
        Capture outside = new();
        renderer.DrawTerrain(outside, world, 10, view, [player]);
        var groups = outside.Triangles.GroupBy(t => t.Material.Texture).OrderBy(g => g.Min(t => t.Vertex.Depth)).ToArray();
        Assert.Equal(2, groups.Length);
        Assert.Equal(78, groups[0].Count());
        Assert.Equal(244, groups[1].Count());

        Capture startup = new();
        renderer.DrawTerrain(startup, world, 9, view, [player, aircraft]);
        Assert.Equal(outside.Triangles.Count, startup.Triangles.Count);
        Capture inside = new();
        renderer.DrawTerrain(inside, world, 10, view, [player, aircraft]);
        Assert.Equal(groups[1].ToArray(), inside.Triangles.ToArray());
        Capture restored = new();
        renderer.DrawTerrain(restored, world, 10, view, [player]);
        Assert.Equal(outside.Triangles, restored.Triangles);
    }

    [Fact]
    public void WorldShadowFollowsTheActorSurfaceAcrossTheBridgeAndUnderpass()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX world geometry.");
        using Ff9Resources resources = new(path);
        Ff9WorldRenderer renderer = new(resources);
        WorldResources world = resources.LoadWorld(9003, 1, 5990);
        Vector3 position = new Vector3(229500, 749, -90846) / 256;
        Assert.True(world.TryProject(position.X, position.Z, out var road, actorHeight: position.Y));
        Assert.True(world.TryProject(position.X, position.Z, out var bridge));
        Assert.Equal(0x1b44, road.Terrain.Code);
        Assert.Equal(0x1bee, bridge.Terrain.Code);
        Memoria.FF9.Runtime.WorldCamera camera = new(position + Vector3.UnitY * 30, position, 45, 50, 140, world.Weather[2]) { Projection = world.Projection };
        Ff9WorldRenderer.View view = new(camera, 640, 448);
        FieldActor actor = new() { Index = 1, Position = new Vector3(229500, -749, -90846) };
        Capture capture = new();
        Draw();
        Assert.Equal(2, capture.Triangles.Count);
        float depth = Depth(road.Position.Y + 0.1f);
        Assert.All(capture.Triangles, triangle => Assert.Equal(depth, triangle.Vertex.Depth, 6));
        actor.Position += Vector3.UnitY * 3;
        Draw();
        Assert.Empty(capture.Triangles);

        actor.Index = 9;
        actor.Position = actor.Position with { Y = -(int)(bridge.Position.Y * 256) - 4096 };
        Draw();
        Assert.Equal(2, capture.Triangles.Count);
        Assert.All(capture.Triangles, triangle =>
        {
            Assert.Equal(Depth(bridge.Position.Y + 0.6f), triangle.Vertex.Depth, 6);
            Assert.Equal(0.74f, triangle.Vertex.Color.X, 6);
        });

        void Draw()
        {
            capture.Triangles.Clear();
            renderer.DrawShadow(capture, world, view, actor, position with { Y = -actor.Position.Y / 256 }, 0);
        }

        float Depth(float y) => view.Project(new CameraSpaceVertex(new Vector3(0, 0, camera.Eye.Y - y), Vector2.Zero)).Depth;
    }

    [Fact]
    public void WorldHorizonFogsTheOpaqueSkyAndCloudsWithoutASecondRadialFade()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        WorldResources world = resources.LoadWorld();
        Ff9WorldRenderer renderer = new(resources);
        foreach (bool mist in new[] { false, true })
        {
            Memoria.FF9.Runtime.WorldCamera camera = new(new Vector3(0, 12, 26), new Vector3(0, 7, 0), 40, 90, 160, world.Weather[0]) { HasMist = mist, Projection = world.Projection };
            Ff9WorldRenderer.View view = new(camera, 640, 448);
            Capture capture = new();
            renderer.DrawSky(capture, world, new Vector3(0, 20, 0), Vector2.Zero, view);
            Assert.Null(capture.Triangles[0].Material.Texture);
            Assert.Contains(capture.Triangles, t => t.Material.Texture != null && t.Material.DepthWrite && t.Material.Blend == TriangleBlend.Replace);
            Assert.Contains(capture.Triangles, t => t.Material.Texture != null && !t.Material.DepthWrite && t.Material.Blend == TriangleBlend.Alpha);
            Assert.All(capture.Triangles.Skip(1), t =>
            {
                Assert.Equal(view.FogStart, t.Material.FogStart);
                Assert.Equal(view.FogEnd, t.Material.FogEnd);
                Assert.Equal(view.Weather.Fog, t.Material.FogColor);
                Assert.Same(view.GlobalFog, t.Material.FogProfile);
            });
        }
    }

    [Fact]
    public void RainInALocalVolumeRespawnsAtTheLowerBoundaryAndHoldsItsPhase()
    {
        FieldRainVolume volume = new("test", new Vector3(20, 1500, 40), new Vector3(21, 1501, 41), 1, 1, 16, 16);
        FieldRain rain = new(1, 1, 37);
        Assert.Equal(new Vector3(0, 2000, 0), Point(62));
        Assert.Equal(new Vector3(20, -1500, 40), Point(63));
        Assert.Equal(new Vector3(20, -1468, 40), Point(64));
        Assert.Equal(new Vector3(20, 1988, 40), Point(172));
        Assert.Equal(Point(63), Point(173));
        FieldRain held = rain with { HoldFrame = rain.StartFrame + 64 };
        Assert.Equal(Point(64), Ff9FieldRenderer.RainPosition(0, held, 500, volume.Step, volume));

        Vector3 Point(int elapsed)
        {
            return Ff9FieldRenderer.RainPosition(0, rain, rain.StartFrame + elapsed, volume.Step, volume);
        }
    }

    [Fact]
    public void IifaRainUsesTheInstalledSceneVolumeAndParameterPair()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(1755);
        Assert.Null(resources.LoadField(50).RainVolume);
        FieldRainVolume volume = Assert.IsType<FieldRainVolume>(field.RainVolume);
        Assert.Equal(new Vector3(-1000, 1500, 1800), volume.Minimum);
        Assert.Equal(new Vector3(5000, 2000, 3200), volume.Maximum);
        Assert.Equal((1, 1, 16, 16), (volume.InputStrength, volume.InputSpeed, volume.Count, volume.Step));

        Ff9FieldRenderer renderer = new(resources);
        FieldState state = new() { Map = field.Id, Frame = 170, Rain = new FieldRain(1, 1, 0) };
        var first = Draw();
        Assert.Equal(64, first.Length);
        Vector2 span = (first[1].Position - first[0].Position) / new Vector2(640, 448);
        Assert.InRange(span.Length(), 0.003124f, 0.003126f);
        Assert.Contains(first, vertex => vertex.Position.X is >= 0 and < 640 && vertex.Position.Y is >= 0 and < 448);
        state.Frame++;
        Assert.NotEqual(first, Draw());
        state.Frame--;
        Assert.Equal(first, Draw());
        state.Rain = new FieldRain(2, 1, 0);
        Assert.InRange(Draw().Length, 1, 32);

        TriangleVertex[] Draw()
        {
            Capture capture = new();
            renderer.DrawScene(capture, field, state, FieldCameraView.Resolve(field.Background!.Cameras[0], state, null));
            return capture.Triangles.Where(t => t.Material.Texture == null && t.Material.PremultiplyAlpha && t.Material.Blend == TriangleBlend.Add).Select(t => t.Vertex).ToArray();
        }
    }

    [Fact]
    public void WorldRainKeepsTheCameraAndFrameStableAndPremultipliesAfterInterpolation()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        Vector3 player = new Vector3(30986, 101, -23243) / 32;
        Memoria.FF9.Runtime.WorldCamera camera = new(player + new Vector3(0, 7, 12), player, 45, 50, 140, resources.LoadWorld().Weather[0]);
        Ff9WorldRenderer.View view = new(camera, 640, 448);
        Ff9WorldRenderer renderer = new(resources);
        Capture capture = new();
        int strength = WorldState.RainAt(player, 0);
        renderer.DrawRain(capture, view, player, strength, 10);
        var first = capture.Triangles.ToArray();
        Assert.NotEmpty(first);
        Assert.Contains(first, vertex => vertex.Vertex.Color.W == 0);
        Assert.Contains(first, vertex => vertex.Vertex.Color.X is > 0 and < 0.25f);
        Assert.All(first, vertex =>
        {
            Assert.True(vertex.Material.PremultiplyAlpha);
            Assert.Equal(TriangleBlend.Add, vertex.Material.Blend);
            Assert.Equal(TriangleDepthComparison.Always, vertex.Material.DepthComparison);
        });
        capture.Triangles.Clear();
        renderer.DrawRain(capture, view, player, strength, 10);
        Assert.Equal(first, capture.Triangles);
        capture.Triangles.Clear();
        renderer.DrawRain(capture, view, player, strength, 11);
        Assert.NotEqual(first, capture.Triangles);
    }

    [Fact]
    public void WorldSpritesUsePremultipliedSamplesIncludingTheNonAbrPass()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        WorldResources world = resources.LoadWorld();
        TriangleMaterial[] modes = Enumerable.Range(0, 5).Select(index => Ff9WorldRenderer.SpriteMaterial(world.SpritePass(index))).ToArray();
        Assert.All(modes, mode =>
        {
            Assert.True(mode.PremultiplyAlpha);
            Assert.Equal(TriangleSampler.LinearClamp, mode.Sampler);
            Assert.False(mode.DepthWrite);
            Assert.Equal(0, mode.MinimumAlpha);
        });
        Assert.Equal([TriangleBlend.Alpha, TriangleBlend.Add, TriangleBlend.Subtract, TriangleBlend.Add, TriangleBlend.PremultipliedAlpha], modes.Select(mode => mode.Blend));
        Assert.All(modes[..4], mode => Assert.Equal(TriangleDepthComparison.LessEqual, mode.DepthComparison));
        Assert.Equal(TriangleDepthComparison.Always, modes[4].DepthComparison);
    }

    [Fact]
    public void InstalledLayerPassesKeepTheirOwnQueueBlendAndDepthState()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(50);
        FieldSprite[] tiles = Enum.GetValues<FieldBlend>().Select((blend, index) => new FieldSprite(index, index * 16, 0, index, blend, 0, 0)).ToArray();
        FieldOverlay overlay = new(0, 2, 80, 16, 0, 0, 0, 0, 0, 0, tiles);
        field = field with { Background = new FieldBackground(0, 0, 0, 2, [field.Background!.Cameras[0]], [overlay], [], []) };
        Capture capture = new();
        Ff9FieldRenderer renderer = new(resources);
        FieldCameraView view = new(new Vector2(160, 112), Vector2.Zero, Vector2.Zero);
        renderer.DrawScene(capture, field, new FieldState { Map = field.Id }, view);
        TriangleMaterial[] passes = capture.Triangles.Where((_, index) => index % 2 == 0).Select(t => t.Material).ToArray();
        Assert.Equal(5, passes.Length);
        Assert.All(passes, pass => Assert.True(pass.PremultiplyAlpha));
        Assert.All(passes, pass => Assert.Equal(TriangleSampler.LinearClamp, pass.Sampler));
        Assert.Equal(new Vector2(1.5f) / 2048, capture.Triangles[0].Vertex.Uv);
        Assert.Equal(Vector4.Zero, capture.Triangles[0].Vertex.TextureScreenRectangle);
        Assert.Equal(TriangleBlend.PremultipliedAlpha, passes[0].Blend);
        Assert.Equal(TriangleBlend.Alpha, passes[1].Blend);
        Assert.Equal(TriangleBlend.Add, passes[2].Blend);
        Assert.Equal(TriangleBlend.Subtract, passes[3].Blend);
        Assert.Equal(TriangleBlend.Add, passes[4].Blend);
        Assert.All(passes[..4], pass => Assert.True(pass.DepthWrite));
        Assert.False(passes[4].DepthWrite);
        Assert.Equal(0.01f, passes[4].MinimumAlpha);
    }

    [Fact]
    public void PandemoniumDepthOverrideReachesOnlyIndependentlyPositionedTiles()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(2714);
        FieldBackground scene = field.Background!;
        foreach (int i in new[] { 64, 65, 66, 80, 81 })
        {
            Assert.Equal(400, scene.Overlays[18].Sprites[i].Depth);
            Assert.Equal(400, scene.Overlays[20].Sprites[i].Depth);
        }
        Assert.Equal(0, scene.Overlays[13].Sprites[64].Depth);
        Assert.Equal(1107, scene.Overlays[20].Sprites[67].Depth);
        FieldState state = new() { Map = field.Id };
        for (int i = 0; i < scene.Overlays.Count; i++)
        {
            state.OverlayVisibility[i] = i == 20;
        }
        FieldCameraView view = new(new Vector2(448, 112), Vector2.Zero, Vector2.Zero);
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        renderer.DrawScene(capture, field, state, view);
        Assert.Contains(capture.Triangles, t => t.Vertex.Position == new Vector2(256, 32) && t.Vertex.Depth == 0.5f + 3381f / 65536);
        Assert.Contains(capture.Triangles, t => t.Vertex.Position == new Vector2(352, 32) && t.Vertex.Depth == 0.5f + 4088f / 65536);

        state.OverlayVisibility[20] = false;
        state.OverlayVisibility[13] = true;
        view = new FieldCameraView(new Vector2(464, 320), Vector2.Zero, Vector2.Zero);
        OverlayMotion original = OverlayMotion.Initial(scene.Overlays[13]);
        OverlayMotion split = original.WithScroll(false, true, 0, 0, 2);
        Check(original, 229);
        Check(split, 629);
        Check(split.WithScroll(false, false, 0, 0, 5), 629);
        Check(original, 229);

        void Check(OverlayMotion motion, int depth)
        {
            state.OverlayMotions[13] = motion;
            capture.Triangles.Clear();
            renderer.DrawScene(capture, field, state, view);
            Assert.Contains(capture.Triangles, t => t.Vertex.Position == new Vector2(320, 224) && t.Vertex.Depth == 0.5f + depth / 65536f);
        }
    }

    [Fact]
    public void TitleHighlightIsCloserThanItsShadowAcrossTheDepthWrap()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(1000);
        FieldState state = new() { Map = field.Id };
        for (int i = 0; i < field.Background!.Overlays.Count; i++)
        {
            state.OverlayVisibility[i] = i is 12 or 13;
        }
        FieldCameraView view = new(new Vector2(168, 291), Vector2.Zero, Vector2.Zero);
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        renderer.DrawScene(capture, field, state, view);
        float highlight = capture.Triangles.Where(t => t.Material.Blend == TriangleBlend.Add).Min(t => t.Vertex.Depth);
        float shadow = capture.Triangles.Where(t => t.Material.Blend == TriangleBlend.Subtract).Min(t => t.Vertex.Depth);
        Assert.True(highlight < shadow, $"Title {highlight} must precede shadow {shadow} in depth.");
    }

    [Fact]
    public void LightingUsesActiveRecordsAndWrapsTheSignedColorSumToBytes()
    {
        byte[] configuration =
        [
            0, 0, 3, 0, 22, 1, 5, 4, 3, 2, 1, 1,
            1, 0, 0, 1, 2, 1, 0, 0, 255, 255, 255, 255,
            1, 1, 0, 1, 7, 7, 7, 0, 255, 255, 255, 255,
            0, 2, 0, 2, 2, 2, 2, 0, 4, 255, 255, 255,
            0, 3, 0, 2, 253, 0, 4, 0, 4, 255, 255, 255,
            0, 4, 0, 2, 3, 3, 3, 0, 4, 255, 255, 255,
            45, 0, 4, 8, 15, 14, 13, 0,
            45, 0, 4, 8, 2, 14, 31, 255,
            45, 0, 4, 8, 2, 14, 4, 0,
            45, 0
        ];
        FieldLighting lights = FieldLighting.Parse(configuration);
        Assert.Equal(278, lights.Background);
        Assert.Equal(-1, lights.Models[1].ShadowZ);
        Assert.Equal(45, lights.Events[0]);
        Assert.Equal(new FieldActorLight(new Vector3(248, 112, 24), 32, 10), lights.Sample(45, 4, false));
        Assert.Equal(new FieldActorLight(new Vector3(32, 120, 248), 32, 9), lights.Sample(45 + 65536, 255, false));
        foreach (int count in new[] { 7, 9, 11 })
        {
            byte[] invalid = (byte[])configuration.Clone();
            invalid[count] = 255;
            Assert.Throws<InvalidDataException>(() => FieldLighting.Parse(invalid));
        }
    }

    [Fact]
    public void InstalledFloorAndLadderColorsReachTheVertexShaderAsNormalizedBytes()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Check(202, 98, 4, false, new Vector3(72, 72, 80));
        Check(767, 204, 1, false, new Vector3(104, 168, 24));
        Check(2606, 91, 0, true, new Vector3(24));

        void Check(int id, int model, int floor, bool ladder, Vector3 color)
        {
            FieldResources field = resources.LoadField(id);
            FieldState state = new() { Map = id };
            Memoria.FF9.Formats.FieldCamera camera = field.Background!.Cameras[0];
            Assert.True(Matrix4x4.Invert(camera.WorldToCamera, out Matrix4x4 inverse));
            FieldActor actor = new() { Flags = 1, Model = model, Floor = floor, Attributes = ladder ? 4 : 0, Position = Vector3.Transform(new Vector3(0, 0, 4000), inverse) };
            state.Actors[1] = actor;
            Capture capture = new();
            renderer.DrawScene(capture, field, state, FieldCameraView.Resolve(camera, state, actor));
            Assert.Equal(color, resources.ReadLighting(field).Sample(model, floor, ladder).Color);
            Assert.Equal(new Vector4(color * 2 / 255, 1), capture.Triangles.First(t => t.Material.Sampler == TriangleSampler.LinearWrap).Vertex.Color);
        }
    }

    [Fact]
    public void FloorAndLadderColorsUseTheModelProfileWithSignedLightAdjustments()
    {
        byte[] configuration =
        [
            0, 0, 3, 0, 0, 0, 3, 3, 2, 2, 0, 0,
            1, 0, 0, 1, 2, 1, 0, 0, 255, 255, 255, 255,
            2, 0, 0, 1, 0, 0, 3, 0, 255, 255, 255, 255,
            0, 0, 255, 2, 254, 0, 0, 0, 1, 4, 255, 255,
            255, 255, 7, 9, 16, 16, 16, 0,
            45, 0, 4, 8, 15, 14, 13, 0
        ];
        FieldLighting lights = FieldLighting.Parse(configuration);
        Assert.Equal(new FieldActorLight(new Vector3(144, 136, 128), 56, 10), lights.Sample(0, -1, false));
        Assert.Equal(new FieldActorLight(new Vector3(104, 112, 104), 24, 10), lights.Sample(45, 4, false));
        Assert.Equal(new FieldActorLight(new Vector3(120, 112, 128), 24, 10), lights.Sample(45, 1, true));
        Assert.Throws<InvalidDataException>(() => FieldLighting.Parse(configuration.AsSpan(0, configuration.Length - 1)));
    }

    [Fact]
    public void IndexedSpritesFollowBothTextureUploadTablesAndRejectMissingFrames()
    {
        byte[] bank = new byte[70];
        BinaryPrimitives.WriteInt32LittleEndian(bank, 52);
        BinaryPrimitives.WriteInt32LittleEndian(bank.AsSpan(4), 12);
        bank[8] = 1;
        bank[14] = 1;
        bank[16] = 16;
        bank[18] = 1;
        bank[22] = 31;
        bank[25] = 124;
        bank[52] = 68;
        bank[56] = 1;
        bank[64] = 1;
        bank[66] = 1;
        bank[68] = 0x21;
        byte[] page = FieldTextureBank.Parse(bank).DecodeRgba32(0, 64);
        Assert.Equal(new byte[] { 248, 0, 0, 255, 0, 0, 248, 255, 0, 0, 0, 0 }, page[..12]);
        Assert.Throws<InvalidDataException>(() => FieldTextureBank.Parse(bank.AsSpan(0, 69)));

        byte[] effect =
        [
            1, 128, 0, 0, 64, 0, 9, 17, 20, 0,
            1, 0, 4, 7, 1, 0, 30, 50, 80, 0,
            1, 255, 1, 0
        ];
        FieldSps animation = FieldSps.Parse(effect);
        Assert.Equal(new Vector2(16, 8), animation.Size);
        Assert.Equal(new SpsSprite(new Vector2(-4, 4), new Vector2(4, 7), new Vector3(30, 50, 80)), Assert.Single(Assert.Single(animation.Frames)));
        effect[8] = 99;
        Assert.Throws<InvalidDataException>(() => FieldSps.Parse(effect));
    }

    [Fact]
    public void TextureAnimationReadsIndependentSourceAndDestinationAndUsesFixedPointTime()
    {
        byte[] table =
        [
            1, 0, 0, 0,
            0, 2, 0, 8, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 24, 0, 0, 0,
            2, 0, 3, 0, 5, 0, 6, 0, 36, 0, 0, 0,
            1, 0, 2, 0, 7, 0, 4, 0
        ];
        FieldTextureTrack track = Assert.Single(FieldTextureTrack.Parse(table, "target,source\n1,0\n"));
        Assert.Equal(1, track.Destination);
        Assert.Equal(0, track.Source);
        Assert.Equal(new Vector2(4, 3), track.Target);
        Assert.Equal(new Vector2(10, 6), track.Size);
        Assert.Equal(4, track.Duration);
        Assert.Equal(new Vector2(2, 2), track.Frames[track.Sample(1)]);
        Assert.Equal(new Vector2(14, 4), track.Frames[track.Sample(2)]);
        table[32] = 255;
        Assert.Throws<InvalidDataException>(() => FieldTextureTrack.Parse(table, null));
    }

    [Fact]
    public void PausedSpriteAndInterruptedFadeResumeAtTheRecordedPhase()
    {
        FieldState state = new();
        state.SetSprite(0, new ModelEffect(130, 10, 0, 0));
        state.SetSprite(0, new ModelEffect(160, 8, 0, 0));
        state.Frame = 3;
        Assert.Equal(16, state.SpritePhase(0));
        state.SetSprite(0, new ModelEffect(131, 1, 0, 0));
        state.Frame = 9;
        Assert.Equal(24, state.SpritePhase(0));
        state.SetSprite(0, new ModelEffect(131, 1, 1, 0));
        state.SetSprite(0, new ModelEffect(160, -4, 0, 0));
        state.Fade = new ScreenFade(2, 4, 255, 128, 64, 0).Begin(9, null);
        state.Frame = 11;
        JsonSerializerOptions options = new() { IncludeFields = true };
        FieldState restored = JsonSerializer.Deserialize<FieldState>(JsonSerializer.Serialize(state, options), options)!;
        Assert.Equal(20, restored.SpritePhase(0));
        ScreenFade fade = new ScreenFade(2, 2, 255, 0, 0, 0).Begin(restored.Frame, restored.Fade);
        Assert.Equal(new Vector3(32, 16, 0), fade.Sample(12));
        Assert.Equal(Vector3.Zero, fade.Sample(13));
        restored.SetSprite(0, new ModelEffect(130, -1, 0, 0));
        Assert.False(restored.Sprites.ContainsKey(130));
        Assert.Equal(-4, restored.SpriteValue(0, 160).A);
        Assert.Empty(restored.SpriteClocks);

        restored.Sprites[131] = new ModelEffect(131, 1, 0, 0);
        Assert.False(restored.SpriteVisible(0));
        restored.SetSprite(0, new ModelEffect(131, 1, 1, 0));
        restored.SetSprite(0, new ModelEffect(131, 2, 0, 0));
        restored.SetSprite(0, new ModelEffect(131, 4, 1, 0));
        restored.SetSprite(0, new ModelEffect(130, 10, 0, 0), frameCount: 4);
        restored.Frame++;
        Assert.True(restored.SpriteVisible(0));
        restored.Frame++;
        Assert.True(restored.SpriteVisible(0));
        Assert.Equal(48, restored.SpritePhase(0));
    }

    [Fact]
    public void InstalledSpriteCornersUseTheFieldProjectionAndSampleTexelCenters()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        foreach (var (map, reference, frame) in new[] { (50, 43, 0), (2929, 980, 2), (2553, 464, 0), (2553, 992, 0) })
        {
            FieldResources field = resources.LoadField(map);
            var camera = field.Background!.Cameras[0];
            Assert.True(Matrix4x4.Invert(camera.WorldToCamera, out Matrix4x4 inverse));
            Vector3 position = Vector3.Transform(new Vector3(0, 0, 4000), inverse);
            FieldState state = new() { Map = map };
            state.SetSprite(0, new ModelEffect(130, reference, 0, 0));
            state.SetSprite(0, new ModelEffect(135, (int)position.X, (int)position.Y, (int)position.Z));
            state.SetSprite(0, new ModelEffect(140, 0, 0, 2048));
            state.SetSprite(0, new ModelEffect(161, frame, 0, 0));
            state.SetSprite(0, new ModelEffect(165, 100, -30, 0));
            state.SetSprite(0, new ModelEffect(170, 400, 0, 0));
            FieldCameraView view = FieldCameraView.Resolve(camera, state, null);
            Capture capture = new();
            renderer.DrawScene(capture, field, state, view);
            var triangles = capture.Triangles.Where(t => t.Material.Texture?.Width == 256).ToArray();
            if (reference == 464)
            {
                Assert.Empty(triangles);
                continue;
            }

            FieldSps animation = resources.ReadFieldSps(field.BackgroundId!, reference);
            SpsSprite[] primitives = animation.Frames[frame];
            Assert.Equal(2 * primitives.Length, triangles.Length);
            Assert.All(triangles, t => Assert.Equal(TriangleSampler.LinearClamp, t.Material.Sampler));
            SpsSprite sprite = primitives[0];
            TriangleVertex a = triangles[0].Vertex;
            TriangleVertex b = triangles[1].Vertex;
            Assert.Equal((sprite.Uv + new Vector2(0.5f)) / 256, a.Uv);
            Assert.Equal(a.Uv + new Vector2((animation.Size.X - 1) / 256, 0), b.Uv);
            Assert.True(triangles[2].Vertex.Depth < a.Depth);

            Vector3 origin = state.SpriteVector(0, 135);
            Vector2 start = sprite.Center - animation.Size * 2;
            if (map == 2929)
            {
                // A half turn becomes a negative quarter turn in the Y-down plane.
                Assert.True(camera.TryProject(origin * 0.9925f + new Vector3(start.Y, -start.X, 0), out Vector3 corner));
                Vector2 expected = new Vector2(320, 224) + (new Vector2(corner.X, corner.Y) - view.Center) * 2;
                Assert.InRange(Vector2.Distance(a.Position, expected), 0, 0.001f);
                Assert.Equal(a.Depth, b.Depth);
                Assert.True(b.Position.Y < a.Position.Y);
            }
            else
            {
                Assert.True(camera.TryProject(origin, out Vector3 center));
                Vector2 expected = new Vector2(320, 224) + (new Vector2(center.X, center.Y) - view.Center - start * camera.FocalLength / center.Z) * 2;
                Assert.InRange(Vector2.Distance(a.Position, expected), 0, 0.001f);
                float ordering = center.Z / 4 + camera.DepthOffset + field.SpriteDepth(0) + primitives.Length / 100f;
                Assert.Equal(0.5f + ordering / 65536, a.Depth);
                Assert.True(b.Position.X < a.Position.X);
            }
        }
    }

    [Fact]
    public void InstalledShadowTracksItsAssignedAnchorWithoutFollowingActorYaw()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldActorDisplay profile = resources.FieldActors;
        Assert.Equal(new Vector3(-39, 9, 80), profile.Shadow(661, 3).Offset);
        Assert.Equal(new Vector3(0, 61, 0), profile.Shadow(1659, 128).Offset);
        Assert.Equal(new Vector3(0, 16, 0), profile.Shadow(1659, 129).Offset);
        foreach (int id in new[] { 15, 16, 32, 33 })
        {
            Assert.Equal(new Vector3(0, 10, 0), profile.Shadow(2363, id).Offset);
        }
        Assert.Equal(new FieldShadowDisplay(new Vector3(0, -5, 0), false, false), profile.Shadow(2363, 17));
        Assert.True(profile.Shadow(2107, 5).AtActorOrigin);
        Assert.False(profile.Shadow(2107, 4).AtActorOrigin);
        Assert.True(profile.Shadow(2913, 6).ScaleWithActor);
        Assert.False(profile.Shadow(2913, 5).ScaleWithActor);

        FieldResources field = resources.LoadField(2102);
        Memoria.FF9.Formats.FieldCamera camera = field.Background!.Cameras[0];
        FieldActor actor = new() { Model = 277, Idle = 10643, Direction = 139, Position = new Vector3(-891, 0, 3525), Floor = 0, Flags = 7 };
        FieldState state = new() { Map = field.Id, Frame = 2 };
        state.Actors[4] = actor;
        FieldCameraView view = FieldCameraView.Resolve(camera, state, actor);
        Ff9FieldRenderer renderer = new(resources);
        Assert.True(camera.TryProject(new Vector3(-961, -5, 3465), out Vector3 corner));
        Vector2 expected = new Vector2(320, 224) + (new Vector2(corner.X, corner.Y) - view.Center) * 2;
        Vector2 before = Draw();
        Assert.InRange(Vector2.Distance(before, expected), 0, 0.001f);
        actor.Direction = 0;
        actor.ShadowDirection = 64;
        Assert.Equal(before, Draw());

        Vector2 Draw()
        {
            Capture capture = new();
            renderer.DrawScene(capture, field, state, view);
            var vertices = capture.Triangles.Where(t => t.Material.Texture?.Width == 64 && t.Material.Blend == TriangleBlend.Subtract).ToArray();
            Assert.Equal(2, vertices.Length);
            Assert.Equal(TriangleSampler.LinearWrap, vertices[0].Material.Sampler);
            return vertices[0].Vertex.Position;
        }
    }

    [Fact]
    public void FieldShadowConvertsSignedIntensityToTheMaterialByteBeforeVisibility()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(1463);
        FieldActorLight lighting = resources.ReadLighting(field).Sample(69, 2, false);
        Assert.Equal((-24, 2), (lighting.Intensity, lighting.Radius));
        Memoria.FF9.Formats.FieldCamera camera = field.Background!.Cameras[0];
        Assert.True(Matrix4x4.Invert(camera.WorldToCamera, out Matrix4x4 inverse));
        FieldActor actor = new() { Model = 69, Flags = 1, Floor = 2, Position = Vector3.Transform(new Vector3(0, 0, 3000), inverse) };
        FieldState state = new() { Map = field.Id };
        state.Actors[3] = actor;
        FieldCameraView view = FieldCameraView.Resolve(camera, state, actor) with { Center = new Vector2(camera.Width * 0.5f + camera.CenterX, camera.Height * 0.5f + camera.CenterY) };
        Ff9FieldRenderer renderer = new(resources);
        var visible = Draw();
        Assert.Equal(2, visible.Length);
        Assert.Equal(208 * (1.2f / 255), visible[0].Color.X);
        actor.ShadowIntensity = 128;
        Assert.Empty(Draw());

        TriangleVertex[] Draw()
        {
            Capture capture = new();
            renderer.DrawScene(capture, field, state, view);
            return capture.Triangles.Where(t => t.Material.Texture?.Width == 64 && t.Material.Blend == TriangleBlend.Subtract).Select(t => t.Vertex).ToArray();
        }
    }

    [Fact]
    public void InstalledFieldSubmitsTintedSkinShadowAttachedFlameAndCameraRelativeOverlay()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(50);
        FieldState state = new() { Map = field.Id, Frame = 8 };
        FieldActor actor = new() { Flags = 1, Model = 98, Idle = 2715, Floor = 0 };
        state.Actors[1] = actor;
        state.SetSprite(0, new ModelEffect(130, 43, 0, 0));
        state.SetSprite(0, new ModelEffect(150, 1, 12, 0));
        state.SetSprite(0, new ModelEffect(156, 1, 0, 0));
        state.SetSprite(0, new ModelEffect(155, 255, 0, 0));
        actor.TextureAnimations[0] = new TexturePlayback(0, true);
        FieldCameraView view = FieldCameraView.Resolve(field.Background!.Cameras[0], state, actor);
        Ff9FieldRenderer renderer = new(resources);
        Capture first = new();
        renderer.DrawScene(first, field, state, view);
        Assert.Contains(first.Triangles, t => t.Material.Sampler == TriangleSampler.LinearClamp && t.Material.DepthWrite && t.Material.Texture?.Width == 2048);
        Assert.Contains(first.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap && t.Vertex.Color == new Vector4(208, 192, 192, 255) / 255);
        Assert.All(first.Triangles.Where(t => t.Material.Sampler == TriangleSampler.LinearWrap), t => Assert.Equal(1, t.Vertex.ReciprocalW));
        Assert.Contains(first.Triangles, t => t.Material.Blend == TriangleBlend.Subtract && t.Material.Texture?.Width == 64 && !t.Material.DepthWrite);
        Assert.Contains(first.Triangles, t => t.Material.Blend == TriangleBlend.Add && t.Material.Texture?.Width == 256 && !t.Material.DepthWrite);

        actor.ShadowDisabled = true;
        actor.Attributes |= FieldActor.ColorActive;
        actor.Color = [64, 128, 64];
        actor.TextureAnimations[0] = new TexturePlayback(0, false);
        state.SetSprite(0, new ModelEffect(131, 1, 0, 0));
        state.Fade = new ScreenFade(2, 4, 255, 128, 64, 0).Begin(6, null);
        Capture second = new();
        renderer.DrawScene(second, field, state, view with { Center = view.Center + Vector2.UnitX });
        Assert.DoesNotContain(second.Triangles, t => t.Material.Texture?.Width is 64 or 256);
        Assert.Contains(second.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap && t.Vertex.Color == new Vector4(128, 256, 128, 255) / 255);
        Assert.Contains(second.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap && first.Triangles.All(other => other.Material.Texture != t.Material.Texture));
        Assert.Equal(new Vector4(64 / 255f, 32 / 255f, 0, 1), second.Triangles[^1].Vertex.Color);
        Assert.Equal(TriangleBlend.Subtract, second.Triangles[^1].Material.Blend);

        float before = first.Triangles.First(t => t.Material.Sampler == TriangleSampler.LinearWrap).Vertex.Position.X;
        float after = second.Triangles.First(t => t.Material.Sampler == TriangleSampler.LinearWrap).Vertex.Position.X;
        Assert.InRange(Math.Abs(after - before + 2), 0, 0.001f);

        actor.Effects[4] = new ModelEffect(4, 1, short.MinValue, 0);
        Capture sliced = new();
        renderer.DrawScene(sliced, field, state, view);
        Assert.DoesNotContain(sliced.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap);
        actor.Effects[8] = new ModelEffect(8, 1, 0, 0);
        actor.Effects[11] = new ModelEffect(11, 64, 64, 64);
        Capture mirror = new();
        renderer.DrawScene(mirror, field, state, view);
        Assert.Contains(mirror.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap && t.Vertex.Color == new Vector4(128, 128, 128, 255) / 255);
        Assert.Equal(2000, resources.MirrorQueue.Queue);
        Assert.True(resources.MirrorQueue.Fields.SetEquals([2653, 2654]));
        state.Map = 2653;
        Capture beforeWater = new();
        renderer.DrawScene(beforeWater, field, state, view);
        Assert.Equal(TriangleSampler.LinearWrap, beforeWater.Triangles[0].Material.Sampler);
        Assert.Equal(new Vector4(128, 128, 128, 255) / 255, beforeWater.Triangles[0].Vertex.Color);
    }

    [Fact]
    public void ParallaxRetainsFractionsOnlyForTheSelectedFields()
    {
        FieldOverlay sample = new(0, 10, 320, 224, 0, 0, 0, 100, 100, 0, []);
        OverlayMotion motion = OverlayMotion.Initial(sample);
        Vector2 tiny = new(-0.005f, 0.005f);
        Assert.Equal(Vector2.Zero, motion.Offset(sample, tiny, 0));
        Assert.Equal(-Vector2.UnitX, motion.Offset(sample, tiny, 0, position: new OverlayPosition(1, 0, 0)));
        Assert.Equal(new Vector2(-18.75f, 18.75f), motion.Offset(sample, new Vector2(-48, 48), 0, subpixelParallax: true));
    }

    [Fact]
    public void SouthGateSkyTracksHalfTheVerticalCameraDisplacement()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(805);
        Assert.True(field.SubpixelParallax);
        Assert.False(resources.LoadField(2916).SubpixelParallax);
        FieldBackground scene = field.Background!;
        FieldState state = new() { Map = field.Id, Frame = 3 };
        for (int i = 0; i < scene.Overlays.Count; i++)
        {
            state.OverlayVisibility[i] = i == 3;
        }
        state.OverlayMotions[3] = new OverlayMotion(scene.Overlays[3].Flags | 8, 256, 128, 3);
        FieldCameraView view = FieldCameraView.Resolve(scene.Cameras[0], state, null) with { Center = new Vector2(160, 129.075f) };
        Ff9FieldRenderer renderer = new(resources);
        float start = FirstY(view);
        float moved = FirstY(view with { Center = view.Center + new Vector2(0, 0.5f) });
        Assert.InRange(start - moved, 0.4999f, 0.5001f);

        float FirstY(FieldCameraView camera)
        {
            Capture capture = new();
            renderer.DrawScene(capture, field, state, camera);
            return capture.Triangles.Min(t => t.Vertex.Position.Y);
        }
    }

    [Fact]
    public void ClockRoomParallaxUsesTheAuthoredOriginToCoverBothCameraEdges()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX shader resources.");
        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(2916);
        FieldBackground scene = field.Background!;
        FieldOverlay layer = scene.Overlays[53];
        Assert.Equal((21, -29, 0, 0), (layer.X, layer.Y, layer.Origin.X, layer.Origin.Y));
        FieldState state = new() { Map = field.Id, Frame = 3 };
        for (int i = 0; i < scene.Overlays.Count; i++)
        {
            state.OverlayVisibility[i] = i == 53;
        }
        FieldCameraView view = FieldCameraView.Resolve(scene.Cameras[0], state, null) with { Center = new Vector2(160, 208) };
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        renderer.DrawScene(capture, field, state, view);
        Assert.NotEmpty(capture.Triangles);
        Assert.True(capture.Triangles.Min(t => t.Vertex.Position.X) <= 0);
        Assert.True(capture.Triangles.Max(t => t.Vertex.Position.Y) + 32 >= 448);
        Assert.Contains(capture.Triangles, t => t.Vertex.Position == new Vector2(-6, -28));
    }

    [Fact]
    public void DiagonalFieldStripsUseTheWindowSeamWithoutClippingTheCrossAxis()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field backgrounds.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        Ff9Session tree = Scene(1655, 6970);
        Assert.Equal(608, tree.State.ScrollWindows[0].Y);
        Assert.Equal(212, Strip(tree, 6).Length);
        Assert.Equal(68, Strip(tree, 7).Length);
        Assert.Equal(72, Strip(tree, 8).Length);

        Ff9Session ship = Scene(1150, 4800);
        TriangleVertex[] clouds = Strip(ship, 15);
        Assert.Equal(492, clouds.Length);
        Assert.Contains(clouds, vertex => vertex.Position.Y < 46);
        Assert.Equal(540, Strip(Scene(1151, 4800), 12).Length);
        Assert.Equal(404, Strip(Scene(814, 3900), 0).Length);
        Assert.Equal(210, Strip(Scene(816, 3900), 1).Length);
        Assert.Equal(558, Strip(Scene(2904, 11090), 34).Length);

        Ff9Session Scene(int map, ushort scenario)
        {
            Ff9Session session = Ff9Session.NewGame(resources, retainEffectGraphics: false);
            BinaryPrimitives.WriteUInt16LittleEndian(session.Machine.Globals, scenario);
            session.ChangeField(map);
            for (int tick = 0; tick < 10; tick++)
            {
                session.Tick();
            }
            session.State.Fade = default;
            return session;
        }

        TriangleVertex[] Strip(Ff9Session session, int layer)
        {
            FieldState state = session.State;
            for (int i = 0; i < session.Field.Background!.Overlays.Count; i++)
            {
                state.OverlayVisibility[i] = i == layer;
            }
            Capture capture = new();
            renderer.DrawScene(capture, session);
            return capture.Triangles.Where(item => item.Material.Texture?.Width == 2048).Select(item => item.Vertex).ToArray();
        }
    }

    [Fact]
    public void ScrollingStripWrapsAtBothViewportEdgesAndCanBeHidden()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        if (string.IsNullOrEmpty(path))
        {
            return;
        }

        using Ff9Resources resources = new(path);
        FieldResources field = resources.LoadField(50);
        FieldState state = new() { Map = field.Id, Frame = 8 };
        FieldSprite tile = new(0, 0, 0, 1, FieldBlend.Normal, 0, 0);
        FieldOverlay strip = new(0, 6, 16, 16, 0, 0, 0, 256, 0, 0, [tile]);
        var camera = field.Background!.Cameras[0];
        field = field with { Background = new FieldBackground(0, 0, 0, 2, [camera], [strip], [], []) };
        FieldCameraView view = new(new Vector2(160, 112), Vector2.Zero, Vector2.Zero);
        Ff9FieldRenderer renderer = new(resources);
        Capture visible = new();
        renderer.DrawScene(visible, field, state, view);
        Assert.Equal(42, visible.Triangles.Count);
        Assert.Equal(-16, visible.Triangles.Min(t => t.Vertex.Position.X));
        Assert.Contains(visible.Triangles, triangle => triangle.Vertex.Position.X >= 624);

        state.OverlayVisibility[0] = false;
        Capture hidden = new();
        renderer.DrawScene(hidden, field, state, view);
        Assert.Empty(hidden.Triangles);
    }

    [Fact]
    public void FieldOverlayOverridesAffectTheSelectedMaterialAndTheLoopingPathOnly()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field resources.");
        using Ff9Resources resources = new(path);
        FieldOverlay layer = resources.LoadField(2259).Background!.Overlays[14];
        Assert.Equal(153, layer.Sprites.Count);
        Assert.All(layer.Sprites, sprite =>
        {
            Assert.NotEqual(0u, sprite.TextureRegion & (1u << 28));
            Assert.Equal(FieldBlend.Normal, sprite.Blend);
        });

        FieldResources field = resources.LoadField(1000);
        FieldSprite tile = new(0, 0, 0, 0, FieldBlend.Add, 0, 0);
        FieldOverlay strip = new(0, 6, 336, 496, 0, 0, 0, 256, 0, 0, [tile]);
        field = field with { Background = new FieldBackground(0, 0, 0, 2, [field.Background!.Cameras[0]], [strip], [], []) };
        FieldState state = new() { Map = field.Id };
        FieldCameraView view = new(new Vector2(160, 112), Vector2.Zero, Vector2.Zero);
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        renderer.DrawScene(capture, field, state, view);
        Assert.Equal(16, capture.Triangles[0].Vertex.Position.X);
        capture.Triangles.Clear();
        state.OverlayMotions[0] = new OverlayMotion(2, 0, 0, 0);
        renderer.DrawScene(capture, field, state, view);
        Assert.Equal(0, capture.Triangles[0].Vertex.Position.X);
    }

    [Fact]
    public void FieldSliceInterpolatesProjectedPositionsWithTheSameWeightAsHeightAndUv()
    {
        Ff9FieldRenderer.FieldVertex a = new(new Vector2(10, 4), 0.25f, Vector2.Zero, -2);
        Ff9FieldRenderer.FieldVertex b = new(new Vector2(90, 4), 0.75f, Vector2.UnitX, 6);
        Ff9FieldRenderer.FieldVertex c = new(new Vector2(10, 24), 0.25f, Vector2.UnitY, -2);
        Span<Ff9FieldRenderer.FieldVertex> result = stackalloc Ff9FieldRenderer.FieldVertex[4];
        int size = Ff9FieldRenderer.ClipSlice([a, b, c], result, 0);
        Assert.Equal(4, size);
        Assert.Equal(a, result[0]);
        Assert.Equal(new Vector2(30, 4), result[1].Position);
        Assert.Equal(new Vector2(0.25f, 0), result[1].Uv);
        Assert.Equal(0.375f, result[1].Depth);
        Assert.Equal(new Vector2(30, 19), result[2].Position);
        Assert.Equal(c, result[3]);
    }

    [Fact]
    public void ActorOrderingAndAdditiveMaterialsUseTheInstalledFieldProfile()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX field resources.");
        using Ff9Resources resources = new(path);
        FieldActorDisplay profile = resources.FieldActors;
        Assert.Equal(2000, profile.InitialQueue(2924, 8));
        Assert.Null(profile.InitialQueue(2924, 7));
        Assert.Equal(2000, profile.PositionQueue(1606, 9, new Vector3(-171, -641, 1042)));
        Assert.Null(profile.PositionQueue(1606, 9, new Vector3(-171, 641, 1042)));
        Assert.Equal(20, profile.DepthOffset(2510, 8));
        Assert.Equal(20, profile.DepthOffset(2363, 33));
        Assert.Equal(0, profile.DepthOffset(2363, 32));
        Assert.True(profile.InFront(50, 1, 100, false));
        Assert.True(profile.InFront(50, 1, 3996, false));
        Assert.False(profile.InFront(50, 1, 99, true));
        Assert.False(profile.InFront(50, 1, 3997, true));
        Assert.True(profile.InFront(1413, 12, 5000, false));
        Assert.False(profile.InFront(1413, 13, 5000, true));
        Assert.True(profile.InFront(1707, 7, 99, true));

        FieldResources field = resources.LoadField(50);
        FieldState state = new() { Map = field.Id };
        FieldActor actor = new() { Flags = 1, Model = 395, ShadowDisabled = true };
        state.Actors[8] = actor;
        FieldCameraView view = FieldCameraView.Resolve(field.Background!.Cameras[0], state, actor);
        Ff9FieldRenderer renderer = new(resources);
        Capture capture = new();
        renderer.DrawScene(capture, field, state, view);
        Assert.Contains(capture.Triangles, t => t.Material is { Sampler: TriangleSampler.LinearWrap, Blend: TriangleBlend.Add, DepthWrite: false });
        actor.Effects[0] = new ModelEffect(0, 255, 0, 0);
        actor.RenderQueue = profile.InitialQueue(2924, 8);
        capture.Triangles.Clear();
        renderer.DrawScene(capture, field, state, view);
        Assert.Equal(TriangleSampler.LinearWrap, capture.Triangles[0].Material.Sampler);
        Assert.True(capture.Triangles[0].Material.DepthWrite);
        float depth = capture.Triangles[0].Vertex.Depth;
        state.Map = 2510;
        capture.Triangles.Clear();
        renderer.DrawScene(capture, field, state, view);
        Assert.Equal(depth + 20 / 65536f, capture.Triangles[0].Vertex.Depth);
        actor.CameraVisible = false;
        capture.Triangles.Clear();
        renderer.DrawScene(capture, field, state, view);
        Assert.DoesNotContain(capture.Triangles, t => t.Material.Sampler == TriangleSampler.LinearWrap);
    }

    [Fact]
    public void AlexandriaStreetWidensToTheDisplayAndTheCameraStopsAtBothImageEdges()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        FieldResources field = resources.LoadField(101);
        FieldState state = new() { Map = field.Id, Frame = 1 };
        Capture capture = new();
        state.Actors[1] = new FieldActor { Flags = 1, Model = 98, Idle = 2715 };
        var camera = field.Background!.Cameras[0];
        Assert.True(Matrix4x4.Invert(camera.WorldToCamera, out Matrix4x4 toWorld));
        Assert.True(resources.Catalog.Geometry.TryPartyField(1, out int model, out _));
        FieldActor player = new() { Model = model };
        float left = Draw(0);
        Assert.Equal(0, renderer.ContentBounds.X);
        Assert.Equal(3440, renderer.ContentBounds.Width);
        Assert.Equal(left, Draw(240), 2);
        float middle = Draw(320);
        float right = Draw(640);
        Assert.Equal(right, Draw(400), 2);
        Assert.InRange(left - middle, 337f, 338f);
        Assert.InRange(middle - right, 337f, 338f);
        state.Viewports[0] = new CameraBounds(160, 160, 112, 112);
        Draw(160);
        Assert.Equal(691, renderer.ContentBounds.X);
        Assert.Equal(2058, renderer.ContentBounds.Width);

        float Draw(float x)
        {
            capture.Triangles.Clear();
            Vector3 eye = new(x - camera.Width / 2f - camera.CenterX, 112 - camera.Height / 2f - camera.CenterY, camera.FocalLength);
            player.Position = Vector3.Transform(eye, toWorld) + Vector3.UnitY * state.AimHeight;
            FieldCameraView view = FieldCameraView.Resolve(camera, state, player);
            Assert.InRange(Math.Abs(view.Focus.X - x), 0, 0.01f);
            Assert.Equal(Math.Clamp(view.Focus.X, 160, state.Viewports.Count == 0 ? 480 : 160), view.Center.X);
            renderer.DrawScene(capture, field, state, view, 3440, 1440);
            // The first visible tile changes as the camera scrolls. Track one fixed vertex of a stationary actor.
            return capture.Triangles.First(t => t.Material.Sampler == TriangleSampler.LinearWrap).Vertex.Position.X;
        }
    }

    [Theory]
    [InlineData(0, 177, 3086)]
    [InlineData(1, 691, 2058)]
    public void NarrowCameraClipsActorsToExactlyTheVisibleFieldOnUltrawide(int camera, int x, int width)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX scene resources.");
        using Ff9Resources resources = new(path);
        Ff9FieldRenderer renderer = new(resources);
        FieldResources field = resources.LoadField(50);
        FieldState state = new() { Map = field.Id, Frame = 8, Camera = camera };
        FieldActor actor = new() { Flags = 1, Model = 98, Idle = 2715 };
        state.Actors[1] = actor;
        Capture capture = new();
        renderer.DrawScene(capture, field, state, FieldCameraView.Resolve(field.Background!.Cameras[camera], state, actor), 3440, 1440);
        Assert.Equal(x, renderer.ContentBounds.X);
        Assert.Equal(width, renderer.ContentBounds.Width);
        var actors = capture.Triangles.Where(item => item.Material.Sampler == TriangleSampler.LinearWrap).ToArray();
        Assert.NotEmpty(actors);
        Assert.All(actors, item =>
        {
            Vector4 clip = Assert.IsType<Vector4>(item.Material.ClipRectangle);
            Assert.InRange(clip.X, x - 0.5f, x + 0.5f);
            Assert.InRange(clip.Z, x + width - 0.5f, x + width + 0.5f);
        });
    }

    private sealed class Capture : ITriangleRenderer
    {
        public List<(TriangleVertex Vertex, TriangleMaterial Material)> Triangles { get; } = [];

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Triangles.Clear();
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Triangles.Add((a, material));
        }

        public void End()
        {
        }
    }
}
