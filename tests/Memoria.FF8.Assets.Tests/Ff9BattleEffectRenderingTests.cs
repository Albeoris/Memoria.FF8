using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Rendering;
using Memoria.FF9.Formats;
using Memoria.FF9.Resources;
using Memoria.FF9.Runtime;
using Memoria.FF9.Runtime.Tests;

namespace Memoria.FF8.Assets.Tests;

public sealed class Ff9BattleEffectRenderingTests
{
    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    public void AttachedTargetFollowsItsHostBeforeTheScriptAndAcrossResume(int id)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_RESCUE_{id}") == "1", "Select the installed FFIX rescue formation.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new() { LastBattle = id };
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 3, -1, -1];
        progress.AddItem(236, 15);
        BattleResources data = resources.LoadBattle(id);
        BattleAttachment mount = Assert.IsType<BattleAttachment>(data.Attachment);
        Assert.Equal(new BattleAttachment(4, 5, 55, 100), mount);
        byte[] globals = new byte[2048];
        Ff9Battle battle = new(data, progress, resources.Party, globals, 1);
        BattleUnit child = battle.Units.Single(unit => unit.Slot == mount.Child);
        Assert.Null(child.AttachedTo);
        Assert.Equal(mount, battle.VisualAttachment(child));
        BattleUnit parent = battle.Units.Single(unit => unit.Slot == mount.Parent);
        Ff9BattleEffectNative.Actor origin = new(battle.Rig, parent, 2, data.Scene.Patterns[battle.PatternIndex], 0);
        Vector3 expected = origin.Joint(mount.Bone) - Vector3.UnitY * mount.Offset;
        BattleAction action = new(0, BattleActionKind.EnemyCommand, parent.Slot, child.Mask, 0, 0, 0, false, false);
        Ff9BattleEffectNative native = new(resources, battle.Rig, battle, action, default);
        Assert.Equal(expected, native.Target);
        for (int i = 0; i < 900 && battle.CurrentTiming?.TargetMask != child.Mask; i++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        Assert.Equal(mount.Parent, child.AttachedTo);
        Assert.Equal(mount.Bone, child.AttachmentBone);
        BattleCommandTiming timing = Assert.IsType<BattleCommandTiming>(battle.CurrentTiming);
        Assert.Equal(child.Mask, timing.TargetMask);
        progress.Ticks = battle.Frame;
        Ff9Battle.Snapshot snapshot = battle.Capture(false);
        BattlePerformance.Snapshot performance = Assert.IsType<BattlePerformance.Snapshot>(snapshot.Performance);
        Assert.Equal(mount.Bone, performance.Opening.Actors.Single(actor => actor.Slot == mount.Child).AttachmentBone);
        Assert.NotEmpty(battle.Performance!.Effects);
        Vector3[] targets = battle.Performance.Effects.Select(effect => effect.Target).ToArray();
        foreach (bool legacy in new[] { false, true })
        {
            if (legacy)
            {
                var previous = performance.Opening with { Actors = performance.Opening.Actors.Select(actor => actor with { AttachmentBone = null }).ToArray() };
                snapshot = snapshot with { Performance = performance with { Opening = previous } };
            }
            Ff9Battle restored = Ff9Battle.Restore(resources, progress, (byte[])globals.Clone(), snapshot, true);
            Assert.Equal(targets, restored.Performance!.Effects.Select(effect => effect.Target));
            restored.Tick();
            Assert.Equal(battle.Frame + 1, restored.Frame);
            Assert.Equal(timing, restored.CurrentTiming);
        }
    }

    [Fact]
    public void EffectActorAndArenaShareTheAnimatedJointTransform()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, -1, -1, -1];
        Ff9Battle battle = new(resources.LoadBattle(226), progress, resources.Party, new byte[2048], 1);
        BattleUnit unit = battle.Units.Single(actor => actor.IsPlayer);
        Ff9BattleEffectRig rig = new(resources);
        Ff9BattleEffectNative.Actor actor = new(rig, unit, 1, battle.Resources.Scene.Patterns[battle.PatternIndex], 0);
        nint buffer = Marshal.AllocHGlobal(32);
        try
        {
            Marshal.WriteInt16(buffer, 512);
            Marshal.WriteInt16(buffer, 2, 2048);
            Marshal.WriteInt16(buffer, 4, -1024);
            actor.Handle(4, 2, 0, 0, 0, buffer);
            actor.Handle(6, 129, 4096, 2048, 8192, buffer);
            Assert.Equal(34, actor.Handle(7, 0, 0, 0, 0, buffer));
            actor.Handle(19, 0, 0, 0, 0, buffer);
            Ff9BattleEffectPose pose = actor.Pose();
            Assert.True(pose.WeaponHidden);
            Assert.Equal(45, pose.Pitch);
            Assert.Equal(0, pose.Heading);
            Assert.Equal(-90, pose.Roll);
            Matrix4x4 world = Ff9BattleEffectRig.World(unit, pose.Position, pose);
            Vector3 axis = Vector3.TransformNormal(Vector3.UnitX, world);
            Assert.True(Vector3.Distance(axis, Vector3.Normalize(new Vector3(0, 1, 1))) < 0.0001f);
            Assert.Equal(0.5f, Vector3.TransformNormal(Vector3.UnitY, world).Length(), 5);
            Assert.Equal(2, Vector3.TransformNormal(Vector3.UnitZ, world).Length(), 5);
            actor.Handle(5, 0, 0, 0, 0, buffer);
            Assert.Equal(2048, Marshal.ReadInt32(buffer, 4));
            Assert.Equal(8192, Marshal.ReadInt32(buffer, 8));
            int bone = resources.Catalog.BattleModels.WeaponBone(unit.Member!.SerialId);
            actor.Handle(14, 2, bone, 0, 0, buffer);
            Vector3 joint = actor.Joint(bone);
            Assert.NotEqual(Vector3.Zero, joint);
            Assert.Equal((int)joint.X, Marshal.ReadInt32(buffer, 20));
            Assert.Equal((int)joint.Y, Marshal.ReadInt32(buffer, 24));
            Assert.Equal((int)joint.Z, Marshal.ReadInt32(buffer, 28));
            Assert.Equal(0, Marshal.ReadInt16(buffer, 18));
            Assert.Equal(0, actor.Handle(13, 1, 0, 0, 0, buffer));
            actor.Advance();
            Assert.Equal(0, actor.Pose().MotionFrame);
            Assert.Equal(1, actor.Handle(13, 0, 0, 0, 0, buffer));
            actor.Advance();
            Assert.Equal(1, actor.Pose().MotionFrame);
            actor.Handle(6, 0, 0, 0, 0, buffer);
            Assert.Equal(32, actor.Handle(7, 0, 0, 0, 0, buffer));
            actor.SetMeshes(ushort.MaxValue);
            Assert.Equal(0, actor.Handle(7, 0, 0, 0, 0, buffer));
            actor.SetMeshes(0);
            actor.Handle(4, 0, 0, 0, 0, buffer);
            actor.Handle(19, 1, 0, 0, 0, buffer);
            Assert.False(actor.Pose().WeaponHidden);
            Assert.Null(actor.Pose().AxisScale);
            Assert.Equal(unit.Heading, actor.Pose().Heading);
            Assert.Equal(4096, unit.Scale);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [Fact]
    public void InstalledPrimitiveFiltersMatchThePlayerDispatch()
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path!);
        ReadOnlySpan<BattleEffectStyle> styles = resources.BattleEffectStyles;
        Assert.False(styles[149].AcceptsPacket(0x24));
        Assert.False(styles[149].AcceptsPacket(0x27));
        Assert.True(styles[149].AcceptsPacket(0xE7));
        foreach (int id in new[] { 126, 395 })
        {
            Assert.False(styles[id].AcceptsPacket(0xE7));
            Assert.False(styles[id].AcceptsPacket(0x3F));
            Assert.True(styles[id].AcceptsPacket(0x24));
        }
        Assert.True(styles[251].AcceptsPacket(0x3C));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InstalledEffectMeshesPreserveTransferOrderAndPerVertexModulation(bool feedback)
    {
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(OperatingSystem.IsWindows() && Directory.Exists(path) && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_THEATRE_EFFECTS") == "1", "Select the installed FFIX theatre effect checks.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], 1);
        for (int tick = 0; tick < 600 && battle.Performance == null; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
        }
        BattlePerformance performance = Assert.IsType<BattlePerformance>(battle.Performance);
        performance.Effects.Clear();
        Ff9BattleEffectMemory before = new();
        nint buffer = Marshal.AllocHGlobal(sizeof(short));
        try
        {
            Marshal.WriteInt16(buffer, 31);
            before.Transfer(384, 0, 1, 1, buffer, store: false);
            Marshal.WriteInt16(buffer, 31 << 5);
            before.Transfer(448, 0, 1, 1, buffer, store: false);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        Ff9BattleEffectMemory after = before.Copy();
        after.Move(448, 0, 1, 1, 384, 0);

        // A sprite inherits page 0x106. The display move prevents a later
        // opaque tile from jumping in front of it. Only the second move
        // replaces the first texel, from red to green.
        byte[] first =
        [
            0, 0, 0, 4, 64, 128, 160, 0x64, 3, 0, 4, 0, 0, 0, 0, 0, 4, 0, 2, 0,
            0, 0, 0, 4, 0, 0, 0, 0xE7, 232, 255, 32, 0, 0, 1, 0, 1, 0, 0, 128, 1,
            0, 0, 0, 2, 128, 128, 128, 0x68, 3, 0, 4, 0
        ];
        byte[] packets =
        [
            .. first,
            0, 0, 0, 4, 0, 0, 0, 0xE7, 0, 0, 192, 1, 1, 0, 1, 0, 0, 0, 128, 1,
            0, 0, 0, 2, 0, 0, 0, 0xE5, 4, 0, 7, 0,
            0, 0, 0, 12, 16, 32, 48, 0x48, 255, 255, 4, 0, 1, 2, 0, 0,
            32, 64, 96, 0, 3, 0, 4, 0, 4, 2, (byte)(feedback ? 2 : 6), 1,
            48, 96, 144, 0, 255, 255, 6, 0, 1, 4, 0, 0,
            64, 128, 192, 0, 3, 0, 6, 0, 4, 4, 0, 0
        ];
        float[] camera = [4096, 0, 0, 0, 4096, 0, 0, 0, 4096, 0, 0, 2800, 280];
        Ff9BattleEffectFrame frame = new(packets, [8, 12, 16], after, camera, [], false, 128, [], default, null, false, feedback, 0x106, 1, null, [new Ff9BattleImageSource(first.Length, before)]);
        performance.Effects.Add(new BattlePerformance.Playback(362, battle.Frame - 1, true, 0, default, [frame]));
        List<(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Pass)> draws = [];
        Sink sink = new() { Draws = draws };
        effects.Draw(sink, battle, 320, 220, Center);
        Assert.Equal(feedback ? 1 : 0, sink.Captures);
        Assert.Equal(6, draws.Count);
        Assert.Equal(248, draws[0].Pass.Texture!.Pixels[0].R);
        Assert.Equal(new Vector2(0.5f, 0.5f) / 256, draws[0].A.Uv);
        Assert.Equal(new Vector2(3.5f, 1.5f) / 256, draws[1].C.Uv);
        Assert.Null(draws[2].Pass.Texture);
        Assert.Equal(new Vector2(3, 11), draws[4].A.Position);
        Assert.Equal(new Vector2(7, 13), draws[5].C.Position);
        if (feedback)
        {
            Assert.Equal(new Vector2(129.5f / 320, 1.5f / 240), draws[4].A.Uv);
            Assert.Equal(new Vector2(132.5f / 320, 3.5f / 240), draws[5].C.Uv);
        }
        else
        {
            Assert.Equal(248, draws[4].Pass.Texture!.Pixels[0].G);
            Assert.Equal(new Vector2(129.5f, 238.5f) / 256, draws[4].A.Uv);
            Assert.Equal(new Vector2(132.5f, 236.5f) / 256, draws[5].C.Uv);
        }
        float intensity = resources.BattleEffectStyles[362].Intensity;
        Assert.Equal(64 * intensity / 255, draws[0].A.Color.X, 6);
        Assert.Equal(16 * intensity * 128 / (255 * 255), draws[4].A.Color.X, 6);
        Assert.Equal(192 * intensity * 128 / (255 * 255), draws[5].C.Color.Z, 6);
        Assert.Equal(280f / (280 + 20 + 16), draws[4].A.Depth, 6);
    }

    [Fact]
    public void EffectDrawingOffsetUsesUnsignedWordsButGeometryUsesSignedWords()
    {
        byte[] source = [0, 0, 0, 2, 0, 0, 0, 0xE5, 0xF0, 0xFF, 0x00, 0x80];
        BattleDrawPacket offset = new(source);
        Assert.Equal(new Vector2(65520, 32768), offset.Position);
        source[7] = 0x68;
        BattleDrawPacket pixel = new(source);
        Assert.Equal(new Vector2(-16, -32768), pixel.Position);
    }

    [Fact]
    public void DirectBytePairsPreserveBothChannelsAcrossPageAndTileBoundaries()
    {
        Ff9BattleEffectMemory original = new();
        Ff9BattleEffectMemory changed = original.Copy();
        PsxTextureLayout page = new(0x18F, 0x7FFF);
        Assert.Equal(256, page.RowWords);
        Assert.Equal(0, page.PaletteWords);
        nint buffer = Marshal.AllocHGlobal(sizeof(short));
        try
        {
            Marshal.WriteInt16(buffer, unchecked((short)0x89AB));
            changed.Transfer(0, 1, 1, 1, buffer, store: false);
            Assert.False(changed.SharesTexture(original, page));
            byte[] pixels = new byte[256 * 256 * 4];
            PsxTexturePage.DecodeRgba32(changed, page.Page, page.Palette, pixels);
            Assert.Equal(new byte[] { 255, 0, 0, 255, 0xAB, 0x89, 0, 255 }, pixels[(63 * 4)..(65 * 4)]);
            PsxTexturePage.DecodeRgba32(original, page.Page, 0, pixels);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels[(64 * 4)..(65 * 4)]);

            Ff9BattleEffectMemory next = changed.Copy();
            next.Transfer(0, 0, 1, 1, buffer, store: false);
            Assert.True(changed.SharesTexture(next, page));
            next.Transfer(0, 256, 1, 1, buffer, store: false);
            Assert.False(changed.SharesTexture(next, page));
            PsxTexturePage.DecodeRgba32(next, page.Page, page.Palette, pixels);
            int last = (255 * 256 + 64) * 4;
            Assert.Equal(new byte[] { 0xAB, 0x89, 0, 255 }, pixels[last..(last + 4)]);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [Fact]
    public void TransferAndPrimitiveChecksRejectUnmappedRangesBeforeCopying()
    {
        Ff9BattleEffectMemory memory = new();
        Assert.Throws<InvalidDataException>(() => memory.Transfer(0, 0, 1, 1, 0, store: false));
        Assert.Throws<InvalidDataException>(() => memory.Move(0, 0, 0));
        Assert.Throws<InvalidDataException>(() => Ff9BattleEffectBuffer.Require(-1, 4));
        Assert.Throws<InvalidDataException>(() => memory.CopyRow(1023, 0, new ushort[2]));
        if (OperatingSystem.IsWindows())
        {
            Assert.Throws<InvalidDataException>(() => memory.Transfer(0, 0, 4, 1, 1, store: true));
            Ff9BattleEffectBuffer cache = default;
            Assert.Throws<InvalidDataException>(() => cache.Read(1, 4));
        }
    }

    [Fact]
    public void TextureSharingTracksTheActualPaletteAndWrappingPage()
    {
        Ff9BattleEffectMemory original = new();
        PsxTextureLayout indexed = new(0x84, 0x7FFF);
        PsxTextureLayout direct = new(0x10F, 0);
        nint buffer = Marshal.AllocHGlobal(2);
        try
        {
            Marshal.WriteInt16(buffer, 31);
            Ff9BattleEffectMemory next = original.Copy();
            next.Transfer(260, 511, 1, 1, buffer, store: false);
            Assert.True(original.SharesTexture(next, indexed));
            Assert.True(original.SharesTexture(next, direct));
            next.Transfer(10, 0, 1, 1, buffer, store: false);
            Assert.False(original.SharesTexture(next, indexed));
            Assert.True(original.SharesTexture(next, direct));
            next.Transfer(10, 200, 1, 1, buffer, store: false);
            Assert.False(original.SharesTexture(next, direct));
            Ff9BattleEffectMemory changed = next.Copy();
            changed.Transfer(256, 200, 1, 1, buffer, store: false);
            Assert.False(next.SharesTexture(changed, indexed));
            Assert.True(next.SharesTexture(changed, direct));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [Fact]
    public void PageMovesReadEarlierWritesInRowOrderAndKeepSnapshotsIndependent()
    {
        Ff9BattleEffectMemory before = new();
        short[] original = Enumerable.Range(1, 200).Select(i => (short)i).ToArray();
        nint buffer = Marshal.AllocHGlobal(original.Length * sizeof(short));
        try
        {
            Marshal.Copy(original, 0, buffer, original.Length);
            before.Transfer(58, 15, 100, 2, buffer, store: false);
            Ff9BattleEffectMemory after = before.Copy();
            after.Move(58, 15, 100, 2, 60, 16);
            short[] moved = [.. original[..100], 101, 102, .. original[..98]];
            Assert.Equal(moved, Read(after, 60, 16));
            Assert.Equal(original, Read(before, 58, 15));
            before.Move(58, 15, 99, 2, 59, 15);
            short[] shifted = Read(before, 58, 15);
            Assert.All(shifted[..100], word => Assert.Equal(1, word));
            Assert.All(shifted[100..], word => Assert.Equal(101, word));
            Assert.Equal(moved, Read(after, 60, 16));
            Assert.Throws<InvalidDataException>(() => after.Move(0, 0, 64, 16, 961, 0));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        short[] Read(Ff9BattleEffectMemory memory, int x, int y)
        {
            short[] words = new short[original.Length];
            memory.Transfer(x, y, 100, 2, buffer, store: true);
            Marshal.Copy(buffer, words, 0, words.Length);
            return words;
        }
    }

    [Theory]
    [InlineData(336, 1, 362)]
    [InlineData(338, 1, 293)]
    [InlineData(338, 2, 159)]
    [InlineData(337, 1, 418)]
    public void InstalledTheatreEffectsAdvanceWithBattleAndReachScene(int id, int seed, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_THEATRE_EFFECTS") == "1", "Select the installed FFIX theatre effect checks.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = id == 337 ? [0, 2, 7, -1] : [0, 5, 6, 7];
        byte[] globals = new byte[2048];
        BattleResources encounter = resources.LoadBattle(id);
        Ff9Battle battle = new(encounter, progress, resources.Party, globals, seed);
        GameProgress headlessProgress = new();
        PartyState.Initialize(resources.Party, headlessProgress);
        headlessProgress.Party.Slots = [.. progress.Party.Slots];
        byte[] headlessGlobals = new byte[2048];
        Ff9Battle headless = new(encounter, headlessProgress, resources.Party, headlessGlobals, seed, retainEffectGraphics: false);
        BattleCommandTiming? previous = null;
        bool delayed = false;
        Sink sink = new();
        bool camera = false;
        bool motion = false;
        bool integrated = false;
        int seen = 0;
        int visibleFrames = 0;
        int start = -1;
        bool sequence = false;
        HashSet<int> issued = [];
        for (int tick = 0; tick < 1200 && !battle.Finished; tick++)
        {
            // Let both guards take their first turn before selecting party attacks.
            FieldInput input = id == 338 && tick < 225 ? default : battle.AutoPlayInput();
            headless.Tick(input);
            battle.Tick(input);
            if (previous != null && tick < previous.End)
            {
                Assert.Same(previous, battle.CurrentTiming);
            }
            previous = battle.CurrentTiming;
            if (previous != null && tick < previous.Impact)
            {
                Assert.Equal(seen, battle.Actions.Count);
                delayed = true;
            }
            while (seen < battle.Actions.Count)
            {
                BattleAction action = battle.Actions[seen++];
                Assert.Equal(tick, action.Frame);
                Assert.NotNull(previous);
                Assert.InRange(tick, previous.Impact, previous.End - 1);
                if (action.Kind is BattleActionKind.EnemyCommand or BattleActionKind.ScriptSequence &&
                    resources.ReadBattleEffectCue(id, action.Ability) is { } cue)
                {
                    issued.Add(cue.Id);
                    if (cue.Id == expected)
                    {
                        start = action.Frame;
                    }
                }
            }

            ulong random = progress.Random.State;
            int frame = battle.Frame;
            byte script = globals[199];
            ReadOnlyMemory<float> view = effects.Prepare(battle);
            if (!view.IsEmpty)
            {
                Assert.Equal(13, view.Length);
                Assert.True(view.Span[12] > 0);
                camera = true;
            }
            motion |= battle.Units.Any(unit => effects.ActorPose(unit.Slot) is { Motion: > 0 });
            sequence |= battle.Units.Any(unit => effects.ActorPose(unit.Slot) is { AnimationId: not null, MotionFrame: > 0 });
            sink.Clear();
            effects.Draw(sink, battle, 320, 220, Center);
            if (sink.Colored > 0)
            {
                visibleFrames++;
                if (!integrated && start >= 0 && (expected == 362 || !view.IsEmpty))
                {
                    int triangles = sink.Effects;
                    sink.Clear();
                    effects.Draw(sink, battle, 320, 220, Center);
                    Assert.Equal(triangles, sink.Effects);
                    sink.Clear();
                    scene.Draw(sink, battle, 320, 220);
                    Assert.True(sink.Scene > 0 && sink.Effects > 0 && sink.Colored > 0);
                    integrated = true;
                }
            }

            Assert.Equal(random, progress.Random.State);
            Assert.Equal(frame, battle.Frame);
            Assert.Equal(script, globals[199]);
            Assert.Equal(headless.CurrentTiming, battle.CurrentTiming);
            Assert.Equal(headless.Frame, battle.Frame);
            Assert.Equal(headless.Actions.Count, battle.Actions.Count);
            Assert.Equal(headlessProgress.Random.State, progress.Random.State);
            Assert.Equal(headlessGlobals[199], script);
            Assert.Equal(headless.Units.Select(unit => (unit.Hp, unit.Mp, unit.Status, unit.Atb)), battle.Units.Select(unit => (unit.Hp, unit.Mp, unit.Status, unit.Atb)));
            if (id == 337 && start >= 0)
            {
                if (tick - start == 20)
                {
                    Assert.True(effects.ActorPose(4) is { AnimationId: not null, MotionFrame: 20 });
                }
                if (tick - start == 129)
                {
                    Assert.True(effects.ActorPose(0)?.Hidden);
                    Assert.Equal(0, effects.ActorPose(5)?.HiddenMeshes);
                    Assert.Equal(0, battle.Units.Single(unit => unit.Slot == 5).HiddenMeshes);
                    Assert.Equal(0, headless.Units.Single(unit => unit.Slot == 5).HiddenMeshes);
                }
                Assert.Equal(tick >= start + 224, (script & 16) != 0);
            }
        }

        Assert.True(battle.Finished && headless.Finished);
        Assert.True(delayed);
        Assert.Equal(headless.Result, battle.Result);
        Assert.Equal(headless.Actions, battle.Actions);
        Assert.Equal(id == 337 ? 5 : 1, battle.Result);
        Assert.Contains(expected, issued);
        Assert.True(visibleFrames > 4);
        Assert.True(integrated);
        Assert.True(motion);
        Assert.True(sequence);
        Assert.True(camera);
        if (id == 338 && seed == 1)
        {
            Assert.Contains(469, issued);
            Assert.Contains(347, issued);
        }
    }

    [Fact]
    public void InstalledResidentEffectsOverlapBeforeOneImpact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_EFFECT_484") == "1", "Select the installed FFIX overlapping effect check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        Ff9Battle battle = new(resources.LoadBattle(104), progress, resources.Party, new byte[2048], 1);
        Sink sink = new();
        int overlap = 0;
        int visibleBefore = 0;
        int visibleAfter = 0;
        bool approached = false;
        Vector3? origin = null;
        for (int tick = 0; tick < 100; tick++)
        {
            battle.Tick();
            if (battle.CurrentTiming is not { Slot: 4 } timing)
            {
                continue;
            }

            sink.Clear();
            int projections = 0;
            effects.Draw(sink, battle, 320, 220, slot =>
            {
                Assert.Equal(1, slot);
                projections++;
                return Center(slot);
            });
            overlap = Math.Max(overlap, projections);
            if (effects.ActorPose(4) is { } actor)
            {
                origin ??= actor.Position;
                approached |= Vector3.DistanceSquared(origin.Value, actor.Position) > 1;
            }
            if (sink.Colored == 0)
            {
                continue;
            }
            if (tick < timing.Impact)
            {
                visibleBefore++;
            }
            else
            {
                visibleAfter++;
            }
        }
        Assert.Equal(3, overlap);
        Assert.True(approached);
        Assert.True(visibleBefore > 0 && visibleAfter > 0);
        Assert.Single(battle.Actions);
    }

    [Fact]
    public void InstalledScriptCameraAndGuardFadesAdvanceTogether()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_BATTLE_335") == "1", "Select the installed FFIX guard retreat check.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer renderer = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 1, 2, -1];
        Ff9Battle battle = new(resources.LoadBattle(335), progress, resources.Party, new byte[2048], 1);
        Sink sink = new();
        int projections = 0;
        Dictionary<int, List<int>> fades = [];
        for (int tick = 0; tick < 1600 && !battle.Finished; tick++)
        {
            // Strike the officer directly so both guards use their scripted retreat.
            FieldInput input = battle.ReadySlot == null ? battle.AutoPlayInput()
                : battle.SelectedTarget == 5 ? new FieldInput(Ff9Session.ConfirmButton) : new FieldInput(0, tick % 2, 0);
            battle.Tick(input);
            ReadOnlyMemory<float> view = effects.Prepare(battle);
            if (!view.IsEmpty && battle.CurrentTiming?.Kind == BattleActionKind.ScriptSequence)
            {
                projections++;
                Assert.True(view.Span[12] > 0);
            }

            foreach (BattleUnit guard in battle.Units.Where(unit => unit.SequenceFade != null))
            {
                if (!fades.TryGetValue(guard.Slot, out List<int>? values))
                {
                    fades.Add(guard.Slot, values = []);
                }
                if (values.LastOrDefault(-1) == 0)
                {
                    continue;
                }

                int level = guard.SequenceFade!.Value;
                values.Add(level);
                Assert.Equal(level == 0, guard.Hidden);
                if (level == 16)
                {
                    sink.Clear();
                    renderer.Draw(sink, battle, 320, 220);
                    Assert.True(sink.Scene > 0);
                }
            }
        }
        Assert.Equal(1, battle.Result);
        Assert.True(projections > 0);
        Assert.Equal([4, 6], fades.Keys.OrderBy(slot => slot));
        foreach (List<int> values in fades.Values)
        {
            Assert.Equal(Enumerable.Range(1, 12).Select(tick => (12 - tick) * 32 / 12), values);
        }
    }

    [Theory]
    [InlineData(338, 293)]
    [InlineData(45, 274)]
    [InlineData(294, 3)]
    [InlineData(296, 73)]
    public void InstalledScreenAndLineEffectsReadTheBattleScene(int id, int effect)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1", "Select the corresponding installed FFIX screen effect.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = id switch
        {
            45 or 294 => [3, 0, 1, 2],
            296 => [1, 0, 3, -1],
            _ => [0, 5, 6, 7]
        };
        if (id != 338)
        {
            foreach (PartyMember member in progress.Party.Members)
            {
                member.Hp = member.MaxHp = id == 45 ? 3000 : 300;
            }
        }

        byte[] globals = new byte[2048];
        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, globals, 1);
        Sink sink = new();
        HashSet<float> lighting = [];
        bool integrated = false;
        int feedback = 0;
        int lines = 0;
        BattleCommandTiming? command = null;
        for (int tick = 0; tick < 2400 && !battle.Finished; tick++)
        {
            // Let the enemy finish its rotation before the party can defeat it.
            battle.Tick(id is 45 or 294 || id == 338 && tick < 225 ? default : battle.AutoPlayInput());
            if (command != null && tick >= command.End)
            {
                break;
            }
            if (battle.CurrentTiming is not { Kind: BattleActionKind.EnemyCommand } active || resources.ReadBattleEffectCue(id, active.Ability)?.Id != effect)
            {
                continue;
            }

            command ??= active;
            sink.Clear();
            int previous = sink.Captures;
            effects.Draw(sink, battle, 320, 220, Center);
            lighting.Add(effects.BackgroundIntensity);
            feedback += sink.Feedback;
            lines += sink.Lines;
            if (sink.Feedback != 0)
            {
                if (effect == 274 && feedback == sink.Feedback)
                {
                    Assert.Equal(185f / 360, sink.Top, 5);
                    Assert.Equal(359f / 360, sink.Bottom, 5);
                    CheckFrozenScene(resources, battle, progress, globals);
                }
                Assert.Equal(previous, sink.FeedbackNumber);
                int after = sink.Captures;
                effects.Draw(sink, battle, 320, 220, Center);
                Assert.Equal(after, sink.Captures);
                Assert.Equal(previous, sink.FeedbackNumber);
            }
            if (!integrated && (sink.Feedback != 0 || sink.Lines != 0))
            {
                Sink world = new();
                scene.Draw(world, battle, 320, 220);
                integrated = world.Scene > 0 && (world.Feedback != 0 || world.Lines != 0);
            }
        }

        Assert.True(integrated);
        if (effect == 274)
        {
            Assert.Equal(1, Assert.Single(lighting));
        }
        else
        {
            Assert.True(lighting.Count > 1);
        }
        if (effect == 274)
        {
            Assert.True(feedback > 0);
            Assert.Equal(1, sink.Captures);
        }
        else if (effect == 293)
        {
            Assert.True(feedback > 0 && sink.Captures > 1);
        }
        else
        {
            Assert.True(lines > 0);
            Assert.Equal(0, sink.Captures);
        }
    }

    [Theory]
    [InlineData(294, 10)]
    [InlineData(296, 63)]
    [InlineData(296, 9)]
    public void InstalledPartyMagicFollowsTheCommandTimeline(int id, int program)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_BATTLE_{id}") == "1", "Select the corresponding installed FFIX encounter.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = id == 294 ? [3, 0, 1, 2] : [1, 0, 3, -1];
        foreach (PartyMember member in progress.Party.Members)
        {
            member.Hp = member.MaxHp = 300;
        }
        progress.AddItem(236, 14);

        Ff9Battle battle = new(resources.LoadBattle(id), progress, resources.Party, new byte[2048], 1);
        Sink sink = new();
        BattleCommandTiming? spell = null;
        bool visible = false;
        bool integrated = false;
        bool caster = false;
        bool partner = false;
        for (int tick = 0; tick < 1600 && !battle.Finished; tick++)
        {
            battle.Tick(battle.AutoPlayInput());
            if (spell != null && tick >= spell.End)
            {
                break;
            }
            if (battle.CurrentTiming is not { Kind: BattleActionKind.Spell } active || resources.Party.Abilities[active.Ability].Program != program)
            {
                continue;
            }

            spell ??= active;
            sink.Clear();
            effects.Draw(sink, battle, 320, 220, Center);
            caster |= effects.ActorPose(active.Slot) != null;
            partner |= effects.ActorPose(0) != null;
            if (sink.Colored > 0 && !integrated)
            {
                visible = true;
                sink.Clear();
                scene.Draw(sink, battle, 320, 220);
                integrated = sink.Colored > 0 && sink.Scene > 0;
            }
            Assert.Equal(tick + 1, battle.Frame);
        }

        Assert.NotNull(spell);
        Assert.True(caster);
        Assert.True(visible);
        Assert.True(integrated);
        if (program == 63)
        {
            Assert.True(partner);
        }
        Assert.Contains(battle.Actions, action => action.Frame == spell.Impact && action.Program == program && action.Damage != 0);
    }

    [Theory]
    [InlineData(16, TriangleBlend.Subtract)]
    [InlineData(1 << 17, TriangleBlend.PremultipliedAlpha)]
    [InlineData(1 << 19, TriangleBlend.Alpha)]
    [InlineData(1 << 29, TriangleBlend.Add)]
    public void InstalledStatusMarkersTrackCharacterJoints(int status, TriangleBlend blend)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("MEMORIA_FF9_TEST_STATUS_MARKS") == "1", "Select the installed FFIX status marker checks.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [0, 5, 6, 7];
        progress.Party.Members[0].Status = status;
        Ff9Battle battle = new(resources.LoadBattle(336), progress, resources.Party, new byte[2048], 1);
        BattleStatusMark marker = Assert.Single(resources.StatusCatalog.Marks, value => value.Mask == status);
        int joint = resources.StatusCatalog.Characters[progress.Party.Members[0].SerialId][marker.Anchor].Bone;
        Ff9BattleRenderer.View view = Ff9BattleRenderer.View.Create(320, 220, [4096, 0, 0, 0, 4096, 0, 0, 0, 4096, 0, 0, 2800, 280]);

        Sink sink = new();
        bool colored = false;
        bool integrated = false;
        for (int tick = 0; tick < 10; tick++)
        {
            battle.Tick();
            effects.Prepare(battle);
            sink.Clear();
            effects.DrawStatuses(sink, battle, view, Joint);
            if (sink.Effects != 0)
            {
                Assert.Equal(blend, sink.LastBlend);
                Assert.True(sink.LastPass.PremultiplyAlpha);
                Assert.Equal(TriangleDepthComparison.GreaterEqual, sink.LastPass.DepthComparison);
                Assert.Equal(blend is TriangleBlend.Alpha or TriangleBlend.PremultipliedAlpha, sink.LastPass.DepthWrite);
                Assert.Equal(blend == TriangleBlend.Add ? 0.035f : 0, sink.LastPass.MinimumCoveredColor);
                Assert.InRange(sink.LastDepth, 0.05f, 0.2f);
                Assert.Equal(0, sink.Effects % 2);
            }
            colored |= sink.Colored != 0;
            sink.Clear();
            scene.Draw(sink, battle, 320, 220);
            integrated |= sink.Scene != 0 && sink.Effects != 0;
            Assert.Equal(tick + 1, battle.Frame);
        }

        Assert.True(colored);
        Assert.True(integrated);

        Vector3 Joint(int slot, int bone)
        {
            Assert.Equal(0, slot);
            Assert.Equal(joint, bone);
            return Vector3.Zero;
        }
    }

    [Theory]
    [InlineData(200, 0)]
    [InlineData(273, 0)]
    [InlineData(19, 5)]
    [InlineData(119, 6)]
    [InlineData(20, 7)]
    [InlineData(231, 0)]
    public void InstalledTheftCommandsMoveTheSelectedModel(int effect, int member)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable($"MEMORIA_FF9_TEST_EFFECT_{effect}") == "1", "Select the installed FFIX thief effect.");
        string? path = Environment.GetEnvironmentVariable("MEMORIA_FF9_GAME_DIR");
        Assert.SkipUnless(Directory.Exists(path), "Select installed FFIX resources.");
        using Ff9Resources resources = new(path);
        using Ff9BattleEffectRenderer effects = new(resources);
        using Ff9BattleRenderer scene = new(resources);
        GameProgress progress = new();
        PartyState.Initialize(resources.Party, progress);
        progress.Party.Slots = [member, -1, -1, -1];
        PartyMember thief = progress.Party.Members[member];
        if (effect == 273)
        {
            thief.Equipment[0] = 10;
            thief.SerialId = 1;
        }
        int ability = effect == 231 ? 108 : 177;
        thief.Abilities = [108];
        thief.Mp = thief.MaxMp = 40;
        progress.StealCount = 5;
        Ff9Battle battle = new(resources.LoadBattle(305), progress, resources.Party, new byte[2048], 1, 1);
        foreach (BattleUnit unit in battle.Units)
        {
            ((Memoria.FF9.Events.IBattleEventHost)battle).WriteMember(unit.Slot, 40, unit.IsPlayer ? 65535 : 0);
        }
        for (int tick = 0; tick < 20 && battle.ReadySlot == null; tick++)
        {
            battle.Tick();
        }
        Press(Ff9Session.MenuButton);
        for (int i = 0; i < battle.Choices.Count && battle.SelectedAbility != ability; i++)
        {
            Press(0x40);
        }
        Assert.Equal(ability, battle.SelectedAbility);
        Press(Ff9Session.ConfirmButton);
        Press(Ff9Session.ConfirmButton);

        BattleCommandTiming timing = BattleTestInput.WaitForCommand(battle, "The selected thief command did not begin after the ready pose.");
        HashSet<(int Motion, int Frame)> poses = [];
        HashSet<Vector3> roots = [];
        Sink sink = new();
        int visible = 0;
        bool integrated = false;
        while (battle.Frame <= timing.End && !battle.Finished)
        {
            sink.Clear();
            effects.Draw(sink, battle, 320, 220, Center);
            if (effects.ActorPose(0) is { Hidden: false } pose)
            {
                poses.Add((pose.Motion, pose.MotionFrame));
                roots.Add(pose.Position);
            }
            visible += sink.Colored;
            if (battle.Frame == timing.Impact + 1 || !integrated && sink.Colored > 0)
            {
                sink.Clear();
                scene.Draw(sink, battle, 320, 220);
                Assert.True(sink.Scene > 0);
                Vector2 center = scene.ActorCenter(0);
                Assert.True(float.IsFinite(center.X) && float.IsFinite(center.Y));
                integrated |= sink.Colored > 0;
            }
            battle.Tick();
        }
        Assert.True(poses.Count > 1);
        Assert.True(roots.Count > 1);
        if (effect == 231)
        {
            Assert.True(visible > 0 && integrated);
        }
        else
        {
            // The five theft animations move the model without emitting primitives.
            Assert.Equal(0, visible);
        }
        Assert.Equal(timing.Impact, Assert.Single(battle.Actions).Frame);

        void Press(int buttons)
        {
            battle.Tick(new FieldInput(buttons));
            battle.Tick();
        }
    }

    private static void CheckFrozenScene(Ff9Resources resources, Ff9Battle battle, GameProgress progress, byte[] globals)
    {
        JsonSerializerOptions options = new() { IncludeFields = true, IgnoreReadOnlyProperties = true };
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(battle.Capture(false), options);
        Ff9Battle.Snapshot saved = JsonSerializer.Deserialize<Ff9Battle.Snapshot>(bytes, options)!;
        BattlePerformance.Snapshot performance = Assert.IsType<BattlePerformance.Snapshot>(saved.Performance);
        BattleStill still = Assert.IsType<BattleStill>(performance.Still);
        Assert.Equal(battle.Frame - 3, still.Tick);
        Assert.True(still.Actors[0].TextureFrame < battle.Units[0].TextureFrame);
        foreach (bool legacy in new[] { false, true })
        {
            Ff9Battle.Snapshot state = legacy ? saved with { Performance = performance with { Still = null } } : saved;
            GameProgress copy = JsonSerializer.Deserialize<GameProgress>(JsonSerializer.SerializeToUtf8Bytes(progress, options), options)!;
            copy.LastBattle = battle.Resources.Id;
            copy.Ticks = battle.Frame;
            Ff9Battle restored = Ff9Battle.Restore(resources, copy, [.. globals], state, retainEffectGraphics: true);
            byte[] before = JsonSerializer.SerializeToUtf8Bytes(restored.Capture(false), options);
            using Ff9BattleRenderer renderer = new(resources);
            Sink image = new();
            renderer.Draw(image, restored, 320, 220);
            Assert.True(image.Feedback > 0);
            Assert.Equal(1, image.Captures);
            renderer.Draw(image, restored, 320, 220);
            Assert.Equal(1, image.Captures);
            renderer.Draw(image, restored, 640, 440);
            Assert.Equal(2, image.Captures);
            Assert.Equal(before, JsonSerializer.SerializeToUtf8Bytes(restored.Capture(false), options));
            restored.Tick();
            Assert.Equal(battle.Frame + 1, restored.Frame);
        }
    }

    private static Vector2 Center(int slot)
    {
        return new Vector2(160, 110);
    }

    private sealed class Sink : ITriangleRenderer, IFramebufferCaptureRenderer
    {
        public List<(TriangleVertex A, TriangleVertex B, TriangleVertex C, TriangleMaterial Pass)>? Draws { get; init; }
        private int pixelCount = 320 * 220;
        public int Feedback { get; private set; }
        public int FeedbackNumber { get; private set; }
        public float Top { get; private set; }
        public float Bottom { get; private set; }
        public int Lines { get; private set; }
        public int Captures { get; private set; }

        public bool TryCaptureArgb(out uint[] pixels)
        {
            pixels = new uint[pixelCount];
            Array.Fill(pixels, 0xFF40AA00u | (uint)++Captures);
            return true;
        }

        public TriangleBlend LastBlend { get; private set; }
        public TriangleMaterial LastPass { get; private set; }
        public float LastDepth { get; private set; }
        public int Scene { get; private set; }
        public int Effects { get; private set; }
        public int Colored { get; private set; }

        public void Clear()
        {
            Scene = 0;
            Effects = 0;
            Colored = 0;
            Feedback = 0;
            Top = float.MaxValue;
            Bottom = float.MinValue;
            Lines = 0;
        }

        public void Begin(int width, int height, Vector4 clearColor, float clearDepth = 1)
        {
            pixelCount = checked(width * height);
        }

        public void Draw(in TriangleVertex a, in TriangleVertex b, in TriangleVertex c, in TriangleMaterial material)
        {
            Draws?.Add((a, b, c, material));
            if (material.DepthComparison != TriangleDepthComparison.Always && (a.ReciprocalW != 1 || a.Depth != b.Depth || b.Depth != c.Depth || material.Sampler is not (TriangleSampler.PointClamp or TriangleSampler.LinearClamp)))
            {
                Scene++;
                return;
            }

            if (material.Texture is { Width: 80, Height: 55 } sample)
            {
                Assert.Equal(TriangleSampler.LinearClamp, material.Sampler);
                Assert.Equal(0x40, sample.Pixels[0].R);
                Assert.Equal(0xAA, sample.Pixels[0].G);
                FeedbackNumber = sample.Pixels[0].B;
                Top = Math.Min(Top, Math.Min(a.Uv.Y, Math.Min(b.Uv.Y, c.Uv.Y)));
                Bottom = Math.Max(Bottom, Math.Max(a.Uv.Y, Math.Max(b.Uv.Y, c.Uv.Y)));
                Feedback++;
            }
            if (material.Texture == null && a.Color == b.Color && a.Color != c.Color && MathF.Abs(Vector2.Distance(a.Position, b.Position) - 1) < 0.0001f)
            {
                Lines++;
            }

            LastBlend = material.Blend;
            LastPass = material;
            LastDepth = a.Depth;
            Effects++;
            Vector2 point = (a.Position + b.Position + c.Position) / 3;
            Assert.True(float.IsFinite(point.X) && float.IsFinite(point.Y));
            if (point.X is < 0 or >= 320 || point.Y is < 0 or >= 220 || material.Texture is not PixelImage texture)
            {
                return;
            }

            // Thin particles can miss both triangle centroids. Some animated status
            // symbols occupy just a corner of their cell, away from the diagonal.
            Vector2 diagonal = (b.Uv + c.Uv) / 2;
            if (a.Color.X + a.Color.Y + a.Color.Z > 0 && (Visible((a.Uv + b.Uv + c.Uv) / 3) || Visible(diagonal) || Visible((a.Uv + diagonal) / 2)))
            {
                Colored++;
            }

            bool Visible(Vector2 uv)
            {
                int x = Math.Clamp((int)(uv.X * texture.Width), 0, texture.Width - 1);
                int y = Math.Clamp((int)(uv.Y * texture.Height), 0, texture.Height - 1);
                Rgba32 texel = texture.Pixels[y * texture.Width + x];
                return texel.A != 0 && (texel.R | texel.G | texel.B) != 0;
            }
        }

        public void End()
        {
        }
    }
}
