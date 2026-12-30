using System.Numerics;
using System.Runtime.InteropServices;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Events;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.FF9.Runtime.Tests;

namespace Memoria.FF8.App.Tests;

[Collection("GPU rendering")]
public sealed class Ff9BattleTargetTests
{
    [Fact]
    public void SharedModelsSelectOnlyTheCurrentCharacterVariant()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GeometryCatalog geometry = resources.Catalog.Geometry;
        CharacterAppearance profile = resources.Party.Appearance;
        Assert.Equal(10300, profile.ShortHairScenario);
        Assert.Equal(12, profile.HairModels.Count);
        int field = geometry.LogicalId("GEO_MAIN_F0_GRN");
        int battle = resources.Catalog.BattleModels.PlayerGeometry(3, false);
        bool? before = profile.ShortHair(geometry, field, 10299);
        bool? after = profile.ShortHair(geometry, field, 10300);
        Assert.False(before);
        Assert.True(after);
        Assert.Equal(before, profile.BattleHair(geometry, battle, 3));
        Assert.Equal(after, profile.BattleHair(geometry, resources.Catalog.BattleModels.PlayerGeometry(5, false), 5));
        Assert.Equal(after, profile.BattleHair(geometry, 671, null));
        foreach (bool combat in new[] { false, true })
        {
            var model = resources.ReadModel(geometry.Resolve(combat ? battle : field));
            string[] nodes = model.Renderers.Select(renderer => model.Nodes[renderer.NodeIndex].Path).ToArray();
            Assert.Contains("long_hair", nodes);
            Assert.Contains("short_hair", nodes);
            Assert.True(Visible("long_hair/rubber_band", before));
            Assert.False(Visible("short_hair", before));
            Assert.False(Visible("long_hair/rubber_band", after));
            Assert.True(Visible("short_hair", after));
            Assert.Equal(combat, Visible("battle_model/battle_model0", null));
            Assert.Equal(!combat, Visible("field_model", null));

            bool Visible(string node, bool? shortHair)
            {
                return combat ? Ff9ModelVisibility.BattleVisible(node, shortHair) : Ff9ModelVisibility.FieldVisible(node, new FieldActor { ShortHair = shortHair });
            }
        }
        Assert.False(Ff9ModelVisibility.BattleVisible("battle_model/battle_model1", null, battleEquipment: false));
    }

    [Theory]
    [InlineData(118, 168)]
    [InlineData(119, 296)]
    [InlineData(120, 83)]
    [InlineData(121, 61)]
    [InlineData(122, 491)]
    [InlineData(123, 387)]
    [InlineData(124, 490)]
    public void InstalledDragoonEffectsSwitchBetweenTheTwoSelectedClips(int ability, int effect)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1", "Select the corresponding installed FFIX technique.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        BattleEffectActorRules motions = resources.Catalog.BattleModels.EffectActorRules;
        Assert.Equal(7, motions.Selectors.Count);
        Assert.Equal(5, resources.ReadAnimation(motions.First).FrameCount);
        Assert.Equal(26, resources.ReadAnimation(motions.Second).FrameCount);
        Assert.Equal(effect, resources.Party.Abilities[ability].VisualId);
        Ff9Battle battle = Cast(resources, 4, ability, out _, mp: 240);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources, () => new GpuTriangleRenderer(device.Device));
        int first = effect is 168 or 491 ? 40 : 49;
        Ff9BattleEffectPose initial = Present(first + 1);
        Assert.Equal(motions.First, initial.AnimationId);
        Assert.Equal(1, initial.MotionFrame);
        Assert.Equal(initial.MotionFrame, Present(first + 6).MotionFrame);
        Assert.Equal(motions.Second, Present(first + 26).AnimationId);
        Assert.Null(Present(first + 52).AnimationId);
        while (battle.Frame < command.End)
        {
            battle.Tick();
        }
        Assert.Contains(battle.Actions, action => action.Frame == command.Impact && action.Ability == ability);

        Ff9BattleEffectPose Present(int local)
        {
            while (battle.Frame <= command.Start + local)
            {
                battle.Tick();
            }
            effects.Prepare(battle);
            scene.Draw(gpu, battle, 640, 440);
            var pixels = GpuTestDevice.Read(gpu.Target);
            scene.Draw(gpu, battle, 640, 440);
            Assert.True(pixels.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
            return Assert.IsType<Ff9BattleEffectPose>(effects.ActorPose(0));
        }
    }

    [Theory]
    [InlineData(11, 6, 10, 60)]
    [InlineData(98, 1, 41, 69)]
    public void InstalledSpellRendersOffscreenPages(int id, int caster, int ability, int first)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{id}") == "1", "Select the corresponding installed FFIX spell.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Battle battle = Cast(resources, caster, ability, out GameProgress progress);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(ability, command.Ability);

        Pass capture = new();
        Pass display = new();
        using (Ff9BattleRenderer scene = new(resources, () => capture))
        {
            Present(first);
            Assert.True(capture.Textured > 0);
            Assert.True(display.Generated > 0);
            Assert.Equal(id == 98 ? 1 : 0, capture.GroundCaptures);
            Assert.Equal(id == 98 ? 1 : 2, capture.Writes);
            Assert.Equal(id == 98 ? new Vector2(64, 128) : new Vector2(64, 96), capture.FirstTile);
            int revision = capture.Writes;
            int samples = display.Generated;
            Present(first);
            Assert.Equal(revision, capture.Writes);
            Assert.Equal(samples * 2, display.Generated);

            if (id == 98)
            {
                Assert.True(capture.GroundTriangles > 0);
                Assert.Equal(0, display.GroundSamples);
                Present(77);
                Assert.Equal(10, capture.Writes);
                Assert.True(capture.GroundSamples > 0);
                Assert.True(display.GroundSamples > 0);
                Assert.Equal(1, capture.GroundCaptures);
            }
            else
            {
                Present(62);
                Assert.Equal(4, capture.Writes);
            }
            Assert.True(capture.Restored > 0);
            Present(command.End - command.Start - 1);
            BattleAction cast = Assert.Single(battle.Actions, action => action.Kind == BattleActionKind.Spell);
            Assert.Equal(ability, cast.Ability);
            Assert.Equal(command.Impact, cast.Frame);
            Assert.Same(command, battle.CurrentTiming);

            void Present(int elapsed)
            {
                while (battle.Frame <= command.Start + elapsed)
                {
                    battle.Tick();
                }
                ulong random = progress.Random.State;
                scene.Draw(display, battle, 320, 220);
                Assert.False(capture.Active);
                Assert.Equal(random, progress.Random.State);
            }
        }
        Assert.True(capture.Disposed);
    }

    [Fact]
    public void InstalledFinalArenaBindsMaterialsAndModelBandsToTheSameEffect()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_435") == "1", "Select the installed FFIX final arena effect.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, 3];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Level = 70;
            member.MaxHp = member.Hp = 9000;
        }
        Ff9Battle battle = new(resources.LoadBattle(938), progress, resources.Party, new byte[2048], seed: 26);
        while (battle.Frame < 370)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        ((IBattleEventHost)battle).WriteMember(4, 36, 1);
        while (battle.Frame < 1500 && battle.CurrentTiming is not { Kind: BattleActionKind.ScriptSequence, Ability: 4 })
        {
            battle.Tick(battle.AutoPlayInput());
        }
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(435, resources.ReadBattleEffectCue(938, command.Ability)?.Id);
        var pages = resources.ReadEffectTextures(938, 435);
        Assert.NotNull(pages);
        Assert.Equal(9, pages.Count);
        Assert.Same(pages[new EffectPageKey(0x82, 0)].Image, pages[new EffectPageKey(0x83, 0)].Image);
        Assert.Equal(-128, pages[new EffectPageKey(0x82, 0)].OriginY);
        Assert.Equal(-256, pages[new EffectPageKey(0x83, 0)].OriginY);

        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer scene = new(resources, () => new GpuTriangleRenderer(device.Device));
        Display display = new(gpu) { PageYs = new(ReferenceEqualityComparer.Instance) };
        bool changed = false;
        foreach (int elapsed in new[] { 232, 320, 420, 510, 590, 625, 740 })
        {
            while (battle.Frame <= command.Start + elapsed)
            {
                battle.Tick(battle.AutoPlayInput());
            }
            scene.Draw(display, battle, 320, 220);
            if (!changed && elapsed >= 510)
            {
                var frame = GpuTestDevice.Read(gpu.Target);
                display.SuppressFloor = true;
                scene.Draw(display, battle, 320, 220);
                changed = !frame.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target));
                display.SuppressFloor = false;
            }
        }
        Assert.True(changed);
        foreach (EffectTexture page in pages.Values)
        {
            byte[] expected = page.Image.DecodeRgba32();
            PixelImage image = Assert.Single(display.PageYs.Keys, source => MemoryMarshal.AsBytes(source.Pixels.AsSpan()).SequenceEqual(expected));
            if (page == pages[new EffectPageKey(0x80, 0)])
            {
                Assert.InRange(display.PageYs[image], 0.5f, 1);
            }
        }
    }

    [Theory]
    [InlineData(23)]
    [InlineData(445)]
    [InlineData(1167)]
    public void InstalledSummonGroupsPalettesAndUsesTheFirstBlendWeight(int frame)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_381") == "1", "Select the installed FFIX summon.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Battle battle = Cast(resources, 2, 64, out _, mp: 240);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer scene = new(resources, () => new Pass());
        while (battle.Frame < command.Start + frame)
        {
            battle.Tick();
        }

        List<(TriangleVertex Vertex, PixelImage? Page)> triangles = [];
        Display display = new(gpu) { Additive = triangles };
        scene.Draw(display, battle, 320, 220);
        BattlePerformance.Playback summon = Assert.Single(battle.Performance!.Effects, effect => effect.EffectId == 381);
        Ff9BattleEffectFrame sample = summon.Frames[battle.Frame - 1 - summon.Start];
        Assert.Equal(frame, sample.NativeFrame);
        if (frame == 23)
        {
            Assert.Equal(123, sample.BackgroundIntensity);
            Assert.Equal(0, display.BlackSurfaces);
            PixelImage[] texture = triangles.Select(item => item.Page).OfType<PixelImage>().ToArray();
            Assert.Equal(10, texture.Length);
            Assert.NotSame(texture[0], texture[6]);
            Assert.All(texture[..6], item => Assert.Same(texture[0], item));
            Assert.All(texture[6..], item => Assert.Same(texture[6], item));
            int[] distances = [1856, 1856, 1840, 1840, 1696, 1696, 1856, 1856, 1696, 1696];
            float[] depths = triangles.Where(item => item.Page != null).Select(item => item.Vertex.Depth).ToArray();
            for (int i = 0; i < distances.Length; i++)
            {
                Assert.Equal(512f / (512 + 20 + distances[i]), depths[i], 6);
            }
        }
        else if (frame == 445)
        {
            // A zero-intensity arena is disabled. Even black surfaces would still occlude effects.
            Assert.Equal(0, sample.BackgroundIntensity);
            Assert.Equal(0, display.BlackSurfaces);
            // The previous frame's E1 remains active through two E7 moves.
            // The first additive quad is submitted before the next E1.
            Assert.Equal(0x220, sample.InitialPage);
            TriangleVertex edge = triangles.First(item => item.Page == null && item.Vertex.Position == new Vector2(143, 146)).Vertex;
            Assert.Equal(89 * 1.5f * 127 / (255 * 255), edge.Color.X, 5);
            Assert.Equal(256f / (256 + 20 + 528), edge.Depth, 6);
        }
        else
        {
            Assert.Equal(55, sample.BackgroundIntensity);
            // After the area closes, page 0x200 creates the additive mesh.
            // A later quad under 0x2B6 uses that same mesh's blend weight.
            TriangleVertex edge = triangles.First(item => item.Page == null && item.Vertex.Position == new Vector2(121, 93)).Vertex;
            Assert.Equal(1.5f * 63 / 255, edge.Color.X, 5);
            Assert.Equal(224f / (224 + 20 + 6096), edge.Depth, 6);
        }
    }

    [Fact]
    public void InstalledSummonMovesTheSubtractivePassAtTheNativeFrameBoundary()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_381") == "1", "Select the installed FFIX summon.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Battle battle = Cast(resources, 2, 64, out _, mp: 240);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(381, resources.Party.Abilities[command.Ability].VisualId);
        while (battle.Frame < command.Start + 51)
        {
            battle.Tick();
        }
        Assert.Equal(new ControllerVibration(0, 92), battle.Vibration);
        battle.Tick();
        Assert.Equal(new ControllerVibration(0, 90), battle.Vibration);
        Pass capture = new();
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer scene = new(resources, () => capture);
        while (battle.Frame < command.Start + 1192)
        {
            battle.Tick();
        }
        scene.Draw(gpu, battle, 320, 220);
        Assert.Equal([TriangleBlend.Replace, TriangleBlend.Alpha, TriangleBlend.AlphaAdd, TriangleBlend.Subtract], capture.Blends);
        battle.Tick();
        scene.Draw(gpu, battle, 320, 220);
        Assert.Equal([TriangleBlend.Replace, TriangleBlend.Subtract, TriangleBlend.Alpha, TriangleBlend.AlphaAdd], capture.Blends);
        while (battle.Frame <= command.Impact)
        {
            battle.Tick();
        }
        Assert.Equal(2, battle.Figures.Count);
        Assert.All(battle.Figures, figure =>
        {
            Assert.Equal(command.Impact + 12, figure.Frame);
            Assert.Equal(BattleFigureKind.Hp, figure.Kind);
            Assert.True(figure.Amount > 0);
        });
        while (battle.Frame <= command.Impact + 12)
        {
            battle.Tick();
        }
        scene.Draw(gpu, battle, 320, 220);
        Assert.All(battle.Figures, figure =>
        {
            Assert.NotNull(scene.FigureAnchor(figure.Slot));
            Assert.NotEqual(scene.FigureAnchor(figure.Slot), scene.FigureAnchor(figure.Slot, periodic: true));
            Assert.NotEqual(scene.ActorCenter(figure.Slot), scene.FigureAnchor(figure.Slot));
        });
        while (battle.Frame < command.End)
        {
            battle.Tick();
        }
        Assert.Equal(command.Impact, Assert.Single(battle.Actions, action => action.Kind == BattleActionKind.Spell).Frame);
    }

    [Fact]
    public void InstalledGeneratedPagesMatchTheirQuantizedReadbackAfterSkippedFrames()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_11_GPU") == "1", "Select the installed FFIX generated spell texture.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Battle battle = Cast(resources, 6, 10, out _);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer reference = new(resources, () => new GpuTriangleRenderer(device.Device));
        Display display = new(gpu);
        GpuTriangleRenderer? offscreen = null;
        using Ff9BattleRenderer direct = new(resources, () => offscreen = new GpuTriangleRenderer(device.Device));
        foreach (int frame in new[] { 60, 62, 62, 65 })
        {
            while (battle.Frame <= command.Start + frame)
            {
                battle.Tick();
            }
            reference.Draw(display, battle, 640, 440);
            Assert.True(display.Generated);
            var expected = GpuTestDevice.Read(gpu.Target);
            direct.Draw(gpu, battle, 640, 440);
            Assert.Equal(0, gpu.FrameReadbacks);
            Assert.Equal(0, offscreen?.FrameReadbacks);
            Assert.True(expected.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        }
    }

    [Fact]
    public void InstalledSleepGlyphUsesTheJointDepthAndSurvivesMagnification()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_STATUS_MARKS") == "1", "Select the installed FFIX status markers.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        progress.Party.Members[0].Status = (int)resources.StatusCatalog.Marks.Single(mark => mark.Name == "sleep").Mask;
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], 1);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleEffectRenderer effects = new(resources);
        battle.Tick();
        effects.Prepare(battle);
        Ff9BattleRenderer.View view = Ff9BattleRenderer.View.Create(640, 440, [4096, 0, 0, 0, 4096, 0, 0, 0, 4096, 0, 0, 2800, 280]);
        Assert.True(Draw(0.05f));
        Assert.False(Draw(0.2f));

        bool Draw(float depth)
        {
            gpu.Begin(view.Width, view.Height, new Vector4(0, 0, 0, 1), depth);
            effects.DrawStatuses(gpu, battle, view, (_, _) => Vector3.Zero);
            gpu.End();
            return GpuTestDevice.Read(gpu.Target).Any(pixel => pixel.R > 0 || pixel.G > 0 || pixel.B > 0);
        }
    }

    [Fact]
    public void InstalledDemiUsesRenderedFloor()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_98_GPU") == "1", "Select the installed FFIX Demi GPU check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        Ff9Battle battle = Cast(resources, 1, 41, out _);
        BattleCommandTiming command = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        while (battle.Frame <= command.Start + 88)
        {
            battle.Tick();
        }

        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer scene = new(resources, () => new GpuTriangleRenderer(device.Device));
        Display display = new(gpu);
        scene.Draw(display, battle, 640, 440);
        var original = GpuTestDevice.Read(gpu.Target);
        Assert.True(display.Generated);
        Assert.True(display.Floor);
        display.SuppressFloor = true;
        scene.Draw(display, battle, 640, 440);
        Assert.False(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        display.SuppressFloor = false;
        display.SuppressGenerated = true;
        scene.Draw(display, battle, 640, 440);
        Assert.False(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        display.SuppressGenerated = false;
        scene.Draw(display, battle, 640, 440);
        Assert.True(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        GpuTriangleRenderer? offscreen = null;
        using Ff9BattleRenderer direct = new(resources, () => offscreen = new GpuTriangleRenderer(device.Device));
        direct.Draw(gpu, battle, 640, 440);
        Assert.Equal(0, gpu.FrameReadbacks);
        Assert.Equal(0, offscreen?.FrameReadbacks);
        Assert.True(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
    }

    [Theory]
    [InlineData(45, 274)]
    [InlineData(338, 293)]
    public void InstalledFeedbackKeepsTheSelectedSceneAcrossRepeatedPresentations(int id, int effect)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1", "Select the installed FFIX feedback effect.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = id == 45 ? [3, 0, 1, 2] : [0, 5, 6, 7];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 3000;
        }

        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], seed: 1);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer reference = new(resources);
        using Ff9BattleRenderer direct = new(resources);
        Display display = new(gpu);
        int samples = 0;
        while (battle.Frame < 2400 && !battle.Finished && samples < 5)
        {
            battle.Tick(id == 45 || battle.Frame < 225 ? default : battle.AutoPlayInput());
            if (battle.CurrentTiming is not { Kind: BattleActionKind.EnemyCommand } active || resources.ReadBattleEffectCue(id, active.Ability)?.Id != effect)
            {
                continue;
            }
            int before = display.Copies;
            reference.Draw(display, battle, 640, 440);
            if (display.Copies == before && samples == 0)
            {
                continue;
            }
            var expected = GpuTestDevice.Read(gpu.Target);
            if (effect == 274 && samples == 4)
            {
                // Start presentation after the one-time capture, when the camera has already moved.
                for (int skipped = 0; skipped < 23; skipped++)
                {
                    battle.Tick();
                }
                reference.Draw(display, battle, 640, 440);
                expected = GpuTestDevice.Read(gpu.Target);
                direct.Unload();
                using Ff9BattleRenderer late = new(resources);
                late.Draw(gpu, battle, 640, 440);
                Assert.True(expected.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
                Assert.Equal(0, gpu.FrameReadbacks);
            }
            for (int repeat = 0; repeat < 2; repeat++)
            {
                direct.Draw(gpu, battle, 640, 440);
                Assert.Equal(0, gpu.FrameReadbacks);
                Assert.True(expected.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
            }
            samples++;
        }
        Assert.Equal(5, samples);
        Assert.Equal(effect == 274 ? 1 : samples, display.Copies);
    }

    [Fact]
    public void InstalledCounterSkipsFilteredScreenCopyAndWarp()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_395") == "1", "Select the installed FFIX counter effect.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [1, -1, -1, -1];
        progress.Party.Members[1].MaxHp = progress.Party.Members[1].Hp = 2400;
        Ff9Battle battle = new(resources.LoadBattle(326), progress, resources.Party, new byte[2048], seed: 1);
        while (battle.Frame < 1000 && battle.CurrentTiming is not { Kind: BattleActionKind.Counter, Ability: 4 })
        {
            int confirm = battle.SelectedAction == BattleActionKind.Spell ? Ff9Session.ConfirmButton : 0;
            battle.Tick(battle.ReadySlot == 0 ? new FieldInput(confirm, 0, 1) : default);
        }
        BattleCommandTiming counter = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(395, resources.ReadBattleEffectCue(326, counter.Ability)?.Id);
        using GpuTestDevice device = new();
        using GpuTriangleRenderer gpu = new(device.Device);
        using Ff9BattleRenderer scene = new(resources, () => new GpuTriangleRenderer(device.Device));
        using Ff9BattleRenderer direct = new(resources, () => new GpuTriangleRenderer(device.Device));
        Display display = new(gpu);
        Present(57);
        // The installed dispatch skips both the image transfer and the shaded texture quads.
        Assert.Equal(0, display.Copies);
        Assert.Equal(0, display.Aligned);
        Present(74);
        Assert.Equal(0, display.Warped);
        var original = GpuTestDevice.Read(gpu.Target);
        display.SuppressScreen = true;
        Present(74);
        Assert.True(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        display.SuppressScreen = false;
        Present(74);
        Assert.True(original.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
        Assert.Equal(0, display.Copies);
        Present(counter.End - counter.Start - 1);
        Assert.Contains(battle.Actions, action => action.Kind == BattleActionKind.Counter && action.Frame == counter.Impact);

        void Present(int elapsed)
        {
            while (battle.Frame <= counter.Start + elapsed)
            {
                battle.Tick();
            }
            scene.Draw(display, battle, 320, 220);
            if (!display.SuppressScreen)
            {
                var reference = GpuTestDevice.Read(gpu.Target);
                direct.Draw(gpu, battle, 320, 220);
                Assert.Equal(0, gpu.FrameReadbacks);
                Assert.True(reference.AsSpan().SequenceEqual(GpuTestDevice.Read(gpu.Target)));
            }
        }
    }

    private sealed class Display(GpuTriangleRenderer gpu) : ITriangleRenderer, IFramebufferCaptureRenderer
    {
        public bool Generated { get; private set; }
        public bool Floor { get; private set; }
        public bool SuppressGenerated { get; set; }
        public bool SuppressFloor { get; set; }
        public Dictionary<PixelImage, float>? PageYs { get; init; }
        public List<(TriangleVertex Vertex, PixelImage? Page)>? Additive { get; init; }
        public bool SuppressScreen { get; set; }
        public int Aligned { get; private set; }
        public int Warped { get; private set; }
        public int BlackSurfaces { get; private set; }
        public int Copies { get; private set; }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            Copies++;
            return gpu.TryCaptureArgb(out pixels);
        }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1) => gpu.Begin(width, height, clearColor, clearDepth);

        public void End() => gpu.End();

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            bool packet = material.Sampler is TriangleSampler.PointClamp or TriangleSampler.LinearClamp && a.ReciprocalW == 1 && a.Depth == b.Depth && b.Depth == c.Depth;
            if (material.Sampler == TriangleSampler.LinearWrap && material.Texture != null && a.Color.X == 0 && a.Color.Y == 0 && a.Color.Z == 0)
            {
                BlackSurfaces++;
            }
            if (packet && Additive != null && material.Blend is TriangleBlend.Add or TriangleBlend.AlphaAdd)
            {
                Assert.Equal(TriangleDepthComparison.GreaterEqual, material.DepthComparison);
                Assert.False(material.DepthWrite);
                Additive.Add((c, material.Texture));
            }
            if (packet && material.Texture is { Width: 320, Height: 220 })
            {
                Vector2 pixel = a.Uv * new Vector2(320, 220) - new Vector2(0.5f);
                if (Vector2.DistanceSquared(pixel, a.Position) < 0.01f)
                {
                    Aligned++;
                }
                else
                {
                    Warped++;
                }
                if (SuppressScreen)
                {
                    return;
                }
            }
            if (packet && material.Texture is { Height: 256 } texture)
            {
                if (texture.Width == 512)
                {
                    Generated = true;
                    if (SuppressGenerated)
                    {
                        return;
                    }
                }
                if (texture.Width == 256)
                {
                    if (PageYs != null)
                    {
                        PageYs[texture] = Math.Min(PageYs.GetValueOrDefault(texture, float.MaxValue), a.Uv.Y);
                    }
                    Floor = true;
                    if (SuppressFloor)
                    {
                        return;
                    }
                }
            }
            gpu.Draw(a, b, c, material);
        }
    }

    private static Ff9Battle Cast(Ff9Resources resources, int caster, int ability, out GameProgress progress, int? mp = null)
    {
        progress = new GameProgress();
        PartyState.Initialize(resources.Party, progress);
        if (caster == 6)
        {
            progress.Party.Join(resources.Party, 10, true, 6, resources.Party.Categories[6], 6);
        }
        progress.Party.Slots = [caster, -1, -1, -1];
        if (mp is int value)
        {
            progress.Party.Members[caster].Mp = progress.Party.Members[caster].MaxMp = value;
        }
        progress.Party.Members[caster].Abilities = [ability];
        Ff9Battle battle = new(resources.LoadBattle(226), progress, resources.Party, new byte[2048], seed: 1);
        ((IBattleEventHost)battle).WriteMember(0, 40, ushort.MaxValue);
        while (battle.ReadySlot == null && battle.Frame < 32)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        int index = battle.Choices.ToList().FindIndex(choice => choice.Kind == BattleActionKind.Spell && choice.Ability == ability);
        Assert.True(index >= 0);
        for (int i = 0; i < index; i++)
        {
            Press(0x40);
        }
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);
        BattleCommandTiming command = BattleTestInput.WaitForCommand(battle, "The selected spell did not begin after the ready pose.");
        Assert.Equal(ability, command.Ability);
        return battle;

        void Press(int button)
        {
            battle.Tick(new FieldInput(button));
            battle.Tick();
        }
    }

    private sealed class Pass : ITriangleRenderer, IFramebufferCaptureRenderer, IDisposable
    {
        private int width;
        public bool Active { get; private set; }
        public bool Disposed { get; private set; }
        public int GroundCaptures { get; private set; }
        public int GroundTriangles { get; private set; }
        public int GroundSamples { get; private set; }
        public int Generated { get; private set; }
        public int Restored { get; private set; }
        public int Textured { get; private set; }
        public int Writes { get; private set; }
        public List<TriangleBlend> Blends { get; } = [];
        public Vector2? FirstTile { get; private set; }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            Assert.False(Active);
            Active = true;
            Blends.Clear();
            this.width = width;
        }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            Assert.True(Active);
            pixels = new uint[width * 256];
            if (width == 256)
            {
                GroundCaptures++;
                Array.Fill(pixels, 0xFF152637u, 0, width * 128);
                Array.Fill(pixels, 0xFF70A98Cu, width * 128, width * 128);
            }
            else
            {
                Assert.Equal(512, width);
                Writes++;
                Array.Fill(pixels, 0xFFA46F2Au);
            }
            return true;
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            if (width == 256)
            {
                GroundTriangles++;
                return;
            }
            if (Blends.Count == 0 || Blends[^1] != material.Blend)
            {
                Blends.Add(material.Blend);
            }
            if (width == 512)
            {
                Assert.Equal(TriangleDepthComparison.Always, material.DepthComparison);
                Assert.False(material.DepthWrite);
            }
            if (material.Texture is not PixelImage texture)
            {
                if (width == 512)
                {
                    FirstTile ??= a.Position;
                }
                return;
            }
            Rgba32 first = texture.Pixels[0];
            if (texture.Width == 512 && texture.Height == 256 && first == new Rgba32(165, 109, 41, 255))
            {
                if (width == 512)
                {
                    Restored++;
                }
                else
                {
                    Assert.Equal(TriangleDepthComparison.GreaterEqual, material.DepthComparison);
                    Assert.InRange(a.Depth, float.Epsilon, 1);
                    Assert.InRange(a.Uv.X, 0.125f, 0.25f);
                    Generated++;
                }
            }
            else if (texture.Width == 256 && texture.Height == 256 && first == new Rgba32(112, 169, 140, 255))
            {
                Assert.Equal(new Rgba32(21, 38, 55, 255), texture.Pixels[^1]);
                GroundSamples++;
            }
            else if (width == 512)
            {
                Textured++;
            }
        }

        public void End()
        {
            Assert.True(Active);
            Active = false;
        }

        public void Dispose()
        {
            Assert.False(Active);
            Disposed = true;
        }
    }
}
