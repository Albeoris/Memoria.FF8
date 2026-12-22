using System.Buffers.Binary;
using System.Text.Json;
using System.Security.Cryptography;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleCameraTests
{
    public static void Run()
    {
        MotionCallbacks();
        IndexedTargetMotion();
        OutputSelection();
        Check(Ff7NativeBattleCamera.SelectTrack(1, 3) == 1 && Ff7NativeBattleCamera.SelectTrack(3, 2) == 3 && Ff7NativeBattleCamera.SelectTrack(0, 1) == 1 && Ff7NativeBattleCamera.SelectTrack(2, 255) == 2, "Native camera track selection must use counter low bits and preserve either special value three.");
        Ff7BattleAttack attack = Ff7BattleAttack.Read(new byte[Ff7BattleAttack.RecordSize]) with { SingleTargetCamera = 12, MultipleTargetCamera = 36 };
        Check(Ff7NativeBattleCamera.SelectAction(attack, ushort.MaxValue, false, false) == new Ff7BattleActionCameras(12, 36), "Ordinary camera selection lost independent attack cameras.");
        Check(Ff7NativeBattleCamera.SelectAction(attack, 210, false, false) == new Ff7BattleActionCameras(210, 210), "Enemy camera override must replace both cameras.");
        Check(Ff7NativeBattleCamera.SelectAction(attack, 210, true, false) == new Ff7BattleActionCameras(12, 12), "Limit single camera must take precedence over the enemy override.");
        Check(Ff7NativeBattleCamera.SelectAction(attack, 210, true, true) == new Ff7BattleActionCameras(36, 36), "Limit multiple-target camera must replace both cameras.");
        Check(Ff7NativeBattleCamera.SelectAction(attack with { SingleTargetCamera = ushort.MaxValue }, 210, true, false) == new Ff7BattleActionCameras(ushort.MaxValue, 36), "The native camera sentinel must retain the original pair after Limit selection.");

        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed battle camera resources: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        Ff7BattleCameraMath math = Ff7PcExecutableData.LoadBattleCameraMath(installation);
        Check(math.DegreesPerAngleUnit == 0.087890625f && BitConverter.DoubleToInt64Bits(math.RadiansPerDegree) == 0x3F91DF46A2529E84 && math.Sine(1024) == 4096 && math.Cosine(2048) == -4096 && math.Angle(0, 100) == 0 && math.Angle(100, 0) == 1024, "Original camera angle conversion constants changed their native consumers.");
        Ff7BattleCameraPoint joint = new(100, 200, 300);
        Ff7BattleCameraPoint modelOffset = new(300, -829, -1234);
        Ff7BattleCameraModelParameters cloud = new(384, 306, 384, 300);
        Check(Ff7NativeBattleCameraGeometry.Position(joint, modelOffset, cloud, 0x1000, false, 0, math) == new Ff7BattleCameraPoint(550, -791, -1551), "Native camera offsets lost their unsigned per-axis scale or arithmetic shift.");
        Check(Ff7NativeBattleCameraGeometry.Position(joint, modelOffset, cloud, 0xFFF, false, 0, math) == new Ff7BattleCameraPoint(400, -629, -934), "The native scale-control threshold must halve each axis with a minimum of 100 hex.");
        Check(Ff7NativeBattleCameraGeometry.Position(joint, new(0, 0, 1024), new(256, 256, 256, 0), 0x1000, true, 1024, math) == new Ff7BattleCameraPoint(1124, 200, 300), "Native inverted camera offsets must rotate around the selected native actor facing.");
        Check(Ff7NativeBattleCameraGeometry.Focus(joint, new(10, 20, 30), 500, 0, true) == new Ff7BattleCameraPoint(110, 720, 330), "Immediate focus must retain its signed model height adjustment.");
        Check(Ff7NativeBattleCameraGeometry.Focus(joint, new(10, 20, 30), 500, 1, true) == new Ff7BattleCameraPoint(110, 220, 330), "Focus motion mode one with positive model height must skip the extra height.");
        Check(Ff7NativeBattleCameraGeometry.Focus(joint, new(10, 20, 30), 500, 0, false) == new Ff7BattleCameraPoint(110, 220, 330), "A focus follow callback must retain its saved Y after the overwritten height computation.");
        IReadOnlyList<Ff7BattleCameraEntryScript> entryScripts = Ff7PcExecutableData.LoadBattleCameraEntryScripts(installation);
        Check(entryScripts.Count == 103 && entryScripts.All(script => !script.Position.IsEmpty && !script.Focus.IsEmpty), "Original battle entry camera pointer tables must retain all 103 pairs.");
        Check(entryScripts[0].Position.Span.SequenceEqual(new byte[] { 0xF9, 0xE8, 3, 0, 0x83, 0xE8, 3, 0xE2, 60, 0xF5, 60, 0xF4, 0xFF, 0, 0, 0 }), "Original entry camera zero must retain its signed Y point, 60-callback motion and wait.");
        Check(entryScripts[88].Position.Length == 224 && entryScripts[88].Focus.Length == 208, "Long original entry scripts must not be truncated to ordinary 16-byte rows.");
        EntryCallbacks(entryScripts, math);
        FinalDuelEntry(installation);
        using LgpArchive actors = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        foreach ((string name, Ff7BattleCameraModelParameters parameters) in new[]
        {
            ("rtab", new Ff7BattleCameraModelParameters(384, 306, 384, 300)),
            ("sbab", new Ff7BattleCameraModelParameters(384, 306, 384, 300)),
            ("ruab", new Ff7BattleCameraModelParameters(384, 306, 384, 300)),
            ("aeab", new Ff7BattleCameraModelParameters(512, 370, 512, 500)),
            ("arab", new Ff7BattleCameraModelParameters(370, 306, 370, 300)),
            ("atab", new Ff7BattleCameraModelParameters(370, 306, 370, 200)),
            ("beab", new Ff7BattleCameraModelParameters(370, 306, 370, 200))
        })
        {
            Check(Ff7BattleCameraModelParameters.Read(actors.ReadEntry(actors.Find(name).Single())) == parameters, "Native camera offsets must retain distinct original actor axis scales and focus heights.");
        }
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        foreach ((int item, ushort camera) in new (int, ushort)[] { (0, 42), (3, 44), (7, 45), (8, 42), (20, ushort.MaxValue) })
        {
            Check(Ff7NativeBattleCamera.SelectItem(kernel[4].Data.Span.Slice(item * 28, 28)) == new Ff7BattleActionCameras(camera, camera), "Original item camera must use only its one WORD at +8, including FFFF.");
        }
        Ff7ResourceRole[] roles = [Ff7ResourceRole.BattleCamera0, Ff7ResourceRole.BattleCamera1, Ff7ResourceRole.BattleCamera2];
        int[] counts = [394, 375, 374];
        for (int bank = 0; bank < roles.Length; bank++)
        {
            byte[] bytes = File.ReadAllBytes(installation.GetRequired(roles[bank]).Path);
            Ff7BattleCameraArchive archive = Ff7BattleCameraArchive.Read(bytes);
            Check(archive.CameraCount == counts[bank], "Original camera count must use DWORD entries and three variants.");
            for (int camera = 0; camera < archive.CameraCount; camera++)
            {
                foreach (Ff7BattleCameraComponent component in Enum.GetValues<Ff7BattleCameraComponent>())
                {
                    for (int track = 0; track < 3; track++)
                    {
                        ReadOnlyMemory<byte> script = archive.Script(camera, track, component);
                        int table = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)component * 4)) - 0x801A0000));
                        int offset = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(table + (camera * 3 + track) * 4)) - 0x801A0000));
                        Check(!script.IsEmpty && script.Span.SequenceEqual(bytes.AsSpan(offset, script.Length)), "A camera track changed its relocated pointer or script bytes.");
                    }
                }
            }

            for (int track = 0; track < 3; track++)
            {
                foreach (Ff7BattleCameraComponent component in Enum.GetValues<Ff7BattleCameraComponent>())
                {
                    Check(!archive.SpecialScript(track, component).IsEmpty, "The special tracks after the main tables must remain readable.");
                }
            }

            byte[] corrupt = (byte[])bytes.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(corrupt, 0x801A0000);
            Throws<InvalidDataException>(() => Ff7BattleCameraArchive.Read(corrupt));
            int focus = checked((int)(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) - 0x801A0000));
            BinaryPrimitives.WriteUInt32LittleEndian(corrupt.AsSpan(0), BinaryPrimitives.ReadUInt32LittleEndian(bytes));
            BinaryPrimitives.WriteUInt32LittleEndian(corrupt.AsSpan(focus), 0x801A0000 + (uint)focus);
            Throws<InvalidDataException>(() => Ff7BattleCameraArchive.Read(corrupt));
            Throws<ArgumentOutOfRangeException>(() => archive.Script(archive.CameraCount, 0, Ff7BattleCameraComponent.Position));
            Throws<ArgumentOutOfRangeException>(() => archive.Script(0, 3, Ff7BattleCameraComponent.Position));
        }

        Ff7BattleCameraArchive normal = Ff7BattleCameraResources.Load(installation, 0);
        Ff7BattleCameraScriptResources resources = Ff7BattleCameraResources.LoadScripts(installation, 0);
        Check(resources.Script(-1, 0, 0, Ff7BattleCameraComponent.Position).Span.SequenceEqual(new byte[] { 0xFF }) && resources.Script(-2, 0, 1, Ff7BattleCameraComponent.Focus).Span.SequenceEqual(entryScripts[0].Focus.Span) && resources.Script(-3, 0, 2, Ff7BattleCameraComponent.Position).Span.SequenceEqual(normal.SpecialScript(2, Ff7BattleCameraComponent.Position).Span), "Native negative camera IDs must resolve idle, executable entry and archive special owners independently.");
        Throws<InvalidDataException>(() => resources.Script(-2, 103, 0, Ff7BattleCameraComponent.Position));
        OpeningCameraCallbacks(installation, actors, math);
        OpeningEntryCallbacks(installation, math);
        SessionCallbacks(installation, kernel, actors);
        Check(normal.Script(6, 0, Ff7BattleCameraComponent.Position).Span[..8].SequenceEqual(new byte[] { 0xDC, 0xF0, 0, 0x2C, 1, 0xC3, 0xFC, 0x2E }), "Original camera 6 position operands changed.");
        Check(normal.Script(50, 1, Ff7BattleCameraComponent.Position).Span.SequenceEqual(normal.Script(50, 2, Ff7BattleCameraComponent.Position).Span), "Aliased camera track pointers changed their shared bytes.");
        Check(Ff7BattleCameraResources.Load(installation, 1).CameraCount == 394 && Ff7BattleCameraResources.Load(installation, 2).CameraCount == 375 && Enumerable.Range(3, 5).All(layout => Ff7BattleCameraResources.Load(installation, (byte)layout).CameraCount == 374) && Ff7BattleCameraResources.Load(installation, 8).CameraCount == 394, "Native formation layout must select its original camera bank.");
        Throws<NotSupportedException>(() => Ff7BattleCameraResources.Load(installation, 9));
    }

    private static void SessionCallbacks(Ff7Installation installation, IReadOnlyList<KernelSection> kernel, LgpArchive archive)
    {
        using Ff7Session original = Ff7Session.NewGame(installation);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        ModelEndCallbacks(animations);
        ModelReactionSelection(animations.ActorResources!.PlayerHurtActions);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(formation => formation.FormationId == 300);
        Ff7BattleCameraScriptResources scripts = Ff7BattleCameraResources.LoadScripts(installation, formation.Layout);
        Ff7BattleSession Restore(Ff7BattleSnapshot snapshot) => new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, cameraScripts: scripts);
        Ff7BattleSession battle = new(formation, original.Progress, kernel, executable.NativeMateriaStatModifiers, 1, animations: animations, cameraScripts: scripts, cameraPresentationCounter: 250);
        Ff7BattleSnapshot initial = battle.Capture();
        string random = JsonSerializer.Serialize(initial.Random);
        ushort[] gauges = initial.Actors.Select(actor => actor.Gauge).ToArray();
        Check(battle.IntroActive && battle.ReadyPlayer is null && initial.Camera!.Scripts.CameraId == -2 && !battle.IsActorPresentationReady(0), "Fresh native startup must issue its explicit entry-camera receipt before player admission.");
        for (int callback = 0; callback < 63; callback++)
        {
            SceneCameraPlacement previous = battle.CameraOutput;
            Ff7BattleSnapshot saved = JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;
            Ff7BattleSession cold = Restore(saved);
            int updates = callback == 0 ? 1 : 4;
            for (int logic = 0; logic < updates; logic++)
            {
                battle.Advance(waitForCommand: true);
                cold.Advance(waitForCommand: true);
            }
            string liveJson = JsonSerializer.Serialize(battle.Capture());
            string coldJson = JsonSerializer.Serialize(cold.Capture());
            using JsonDocument liveDocument = JsonDocument.Parse(liveJson);
            using JsonDocument coldDocument = JsonDocument.Parse(coldJson);
            string changed = string.Join(",", liveDocument.RootElement.EnumerateObject().Where(property => property.Value.GetRawText() != coldDocument.RootElement.GetProperty(property.Name).GetRawText()).Select(property => property.Name));
            Check(liveJson == coldJson, $"Startup callback {callback} changed after a cold restore: {changed}.");
            Check(battle.RenderCameraOutput == previous, "Camera matrices must retain the previously published raw output for the current rendered callback.");
            Check(battle.CameraPresentationCounter == unchecked((byte)(251 + callback)), "Camera variants must use the unsigned outer presentation counter across wrap.");
            Check(battle.IsActorPresentationReady(4) == (callback >= 5) && battle.IsActorPresentationReady(0) == (callback >= 6), "Resident startup model readiness lost its post-render enemy/party creation order.");
            Check(JsonSerializer.Serialize(battle.Capture().Random) == random && battle.Actors.Select(actor => actor.Gauge).SequenceEqual(gauges) && battle.Action is null, "Startup must not run a gauge, AI main, action, escape RNG or effect callback.");
        }
        Check(!battle.IntroActive && battle.Capture().Intro!.Callbacks == 63, "Resident startup must release after exactly 63 presentation callbacks.");
        Ff7BattleSnapshot complete = battle.Capture();
        Ff7BattleSession legacy = Restore(complete with { Camera = null, Intro = null });
        Check(!legacy.IntroActive && legacy.Tick == complete.Tick && legacy.Capture().Camera!.Scripts.CameraId == -1 && JsonSerializer.Serialize(legacy.Capture().Random) == random, "An older in-progress snapshot must initialize presentation from saved facts without replaying startup or numeric progress.");
        complete.ActorModels[0].Joints![0] = new(123, 456, 789);
        Check(battle.Capture().ActorModels[0].Joints![0] != new Ff7BattleWorldJoint(123, 456, 789), "Captured joint arrays must not alias the live camera cache.");
        Ff7BattleSnapshot invalid = battle.Capture();
        invalid.ActorModels[0] = invalid.ActorModels[0] with { Joints = [] };
        Throws<InvalidDataException>(() => Restore(invalid));
        Throws<InvalidDataException>(() => Restore(battle.Capture() with { Intro = new(64) }));
        foreach (int weapon in new[] { 0, 32, 64 })
        {
            Check(Ff7NativeBattleCamera.SelectWeapon(kernel[5].Data.Span.Slice(weapon * 44, 44)) == new Ff7BattleActionCameras(ushort.MaxValue, ushort.MaxValue), "Starting ordinary attacks must select the original weapon's FFFF camera sentinel.");
        }
        foreach (Ff7BattleOutcome outcome in new[] { Ff7BattleOutcome.Victory, Ff7BattleOutcome.Defeat, Ff7BattleOutcome.Escaped })
        {
            Ff7BattleSession terminal = Restore(battle.Capture() with { Outcome = outcome });
            for (int logic = 0; logic < 4; logic++)
            {
                terminal.Advance();
            }
            Ff7BattleCameraPresentation camera = terminal.Capture().Camera!;
            Check(camera.TerminalOutcome == outcome && camera.Scripts.CameraId == (outcome == Ff7BattleOutcome.Victory ? -3 : -1), "Terminal camera receipts must distinguish victory special scripts from defeat/escape idle return.");
            Ff7BattleSession cold = Restore(JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(terminal.Capture()))!);
            for (int logic = 0; logic < 4; logic++)
            {
                terminal.Advance();
                cold.Advance();
            }
            Check(JsonSerializer.Serialize(terminal.Capture()) == JsonSerializer.Serialize(cold.Capture()), "A terminal camera must continue its retained script cursor without replaying the receipt after restore.");
        }
        Ff7BattleQueuedCommand attack = new(6, 0, (byte)Ff7BattleCommand.Attack, 0, 16);
        Ff7BattleSnapshot queued = battle.Capture() with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), attack) };
        battle = Restore(queued);
        for (int logic = 0; logic < 8; logic++)
        {
            battle.Advance(waitForCommand: true);
        }
        Check(battle.Action is { Applied: true } && battle.Capture().Camera is { Attacker: 0, Target: 4, TargetMask: 16, Scripts.CameraId: -1 }, "A numeric attack receipt must publish its actual target row before the camera model phase.");
    }

    private static void ModelEndCallbacks(Ff7BattleAnimationResources animations)
    {
        BattleActionSequence beatRush = animations.Get("ru", 0x3C, 0x95);
        BattleActionPoseState pose = new();
        for (int callback = 0; callback < 1000 && pose.TerminalOpcode != 0x9E; callback++)
        {
            pose = beatRush.Advance(pose, effectReady: true, primaryCallbacksReady: false, linkedActorReady: true).State;
            pose = JsonSerializer.Deserialize<BattleActionPoseState>(JsonSerializer.Serialize(pose))!;
        }
        Check(pose is { TerminalOpcode: 0x9E, Completed: false, ClipIndex: >= 0 }, "Original Beat Rush must reach a blocked 9E without transferring to idle.");
        BattleActionPoseState linked = beatRush.Advance(pose, effectReady: true, primaryCallbacksReady: true, linkedActorReady: false).State;
        Check(!linked.Completed && linked.NextInstruction == pose.NextInstruction && linked.ClipIndex == pose.ClipIndex && linked.ClipFrame == pose.ClipFrame, "A non-owner 9E must retain its PC and final pose until the linked actor is ready.");
        BattleActionPoseState finished = beatRush.Advance(linked, effectReady: false, primaryCallbacksReady: true, linkedActorReady: true).State;
        Check(finished is { Completed: true, TerminalOpcode: 0x9E } && finished.ClipIndex == pose.ClipIndex && finished.ClipFrame == pose.ClipFrame, "Ready 9E must hold its final body pose and must not depend on the effect-resource admission flag.");
        Check(beatRush.Advance(finished).State == finished, "A retained ready model must not replay a completed 9E script.");
    }

    private static void ModelReactionSelection(IReadOnlyList<byte> table)
    {
        Check(table.SequenceEqual(new byte[] { 5, 6, 7, 18, 15 }), "Player hurt indices must come from the original model-action table.");
        foreach ((int target, byte index, uint status, bool missed, int damage, bool mp, short expected) in new (int, byte, uint, bool, int, bool, short)[]
        {
            (0, 0, 0, false, 17, false, 5),
            (0, 1, 0, false, 17, false, 6),
            (0, 2, 0, false, 17, false, 7),
            (0, 0, 0, false, -17, false, 8),
            (0, 0, 0, true, 17, false, 10),
            (0, 0, 0, false, 0, false, 0x33),
            (0, 0, 0, false, 17, true, 0x33),
            (4, 0, 0, false, 17, false, 1),
            (4, 0, 0, false, -17, false, 2),
            (4, 0, 0, true, 17, false, 2),
            (0, 0, 0x400, false, 17, false, 0x30),
            (4, 0, 0x800, false, 17, false, 5)
        })
        {
            short actual = Ff7NativeBattleModelReaction.Select(target < 3, target < 3 ? (byte)5 : (byte)1, index, table, 16, status, missed, damage, mp, false, false);
            Check(actual == expected, "A model reaction differs from the executed original numerical queue selector.");
        }
        Check(Ff7NativeBattleModelReaction.Select(true, 5, 0, table, 0, 0, false, 0, false, false, false) == 0x33, "Zero-power status actions must retain the no-model reaction sentinel.");
    }

    private static void IndexedTargetMotion()
    {
        SceneCameraPlacement idle = new(default, default);
        SceneCameraPlacement[] placements = [idle, idle, idle];
        Ff7BattleCameraMath math = new(360f / 4096, Math.PI / 180, 180 / Math.PI, 4096f / 360);
        Ff7BattleCameraActors actors = new(0, 15, (_, selector) => selector, (actor, bone) => new((short)(actor * 100 + bone), 300, 400), _ => new(new(256, 256, 256, 500), 0x1000, 0, 1024, 0), () => throw new InvalidOperationException("Indexed camera motion used the group center."), math);
        byte[] source = [0xD8, 2, 3, 0xEC, 0xFF, 11, 0, 30, 0, 1, 0xFF];
        ReadOnlyMemory<byte> Script(short camera, byte entry, int track, Ff7BattleCameraComponent component) => source;
        Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create(88, 0, idle) with { TargetRows = [5, 5, 4] };
        Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
        Ff7NativeBattleCameraScripts.Validate(cold, Script);
        Ff7BattleCameraScriptUpdate update = Ff7NativeBattleCameraScripts.Advance(cold, true, false, Script, placements, idle, math.Cosine, actors);
        Check(update.TargetWrite is null && update.State.Tracks[0].Point == new Ff7BattleCameraPoint(383, 311, 430) && update.State.Tracks[4].Point == new Ff7BattleCameraPoint(383, 0, 430), "Indexed camera motion must preserve repeated hit order, signed offsets and ground-level focus without changing the shared group selector.");
        Check(update.State.Tracks[4].Pc == 10 && update.State.Callbacks.All(callback => callback is null), "Indexed camera motion lost its one-byte duration or retained completed callbacks.");
        Check(!ReferenceEquals(Ff7NativeBattleCameraScripts.Copy(state).TargetRows, state.TargetRows) && Ff7NativeBattleCameraScripts.Start(state, 1).TargetRows is null, "Indexed camera target rows were shared or carried into a new camera.");
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Advance(state with { TargetRows = [5, 4] }, true, false, Script, placements, idle, math.Cosine, actors));
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Validate(state with { TargetRows = [15] }, Script));
    }

    private static void MotionCallbacks()
    {
        Ff7BattleCameraPoint point = new(5, 100, -100);
        Ff7BattleCameraMotion? motion = new(point, new(-8, -27, 101), 5);
        Ff7BattleCameraPoint[] expected = [new(2, 74, -60), new(-1, 48, -20), new(-4, 22, 20), new(-7, -4, 60), new(-8, -27, 101)];
        for (int callback = 0; callback < expected.Length; callback++)
        {
            Ff7BattleCameraMotion cold = JsonSerializer.Deserialize<Ff7BattleCameraMotion>(JsonSerializer.Serialize(motion))!;
            Ff7BattleCameraMotionUpdate update = Ff7NativeBattleCameraMotion.Advance(motion!, point, true, _ => throw new InvalidOperationException("Linear camera motion consumed cosine."));
            Check(update == Ff7NativeBattleCameraMotion.Advance(cold, point, true, _ => throw new InvalidOperationException("Restored linear camera consumed cosine.")), "Cold camera motion changed the next callback.");
            Check(update.Point == expected[callback], "Native linear camera motion changed signed speed, per-step rounding or final snap.");
            motion = update.Motion;
            point = update.Point;
        }
        Check(motion is null, "Native camera motion must retire on its final callback.");

        point = new(1000, 2000, -3000);
        motion = new(point, new(-1000, -2000, 3000), 4);
        expected = [new(1000, 2000, -3000), new(708, 1415, -2122), new(0, 0, 0), new(-1000, -2000, 3000)];
        int Cosine(int angle) => angle switch
        {
            0x800 => -4096,
            0xA00 => -2896,
            0xC00 => 0,
            _ => throw new InvalidOperationException("Camera easing sampled an unexpected native angle.")
        };
        for (int callback = 0; callback < expected.Length; callback++)
        {
            Ff7BattleCameraMotion cold = JsonSerializer.Deserialize<Ff7BattleCameraMotion>(JsonSerializer.Serialize(motion))!;
            Ff7BattleCameraMotionUpdate update = Ff7NativeBattleCameraMotion.Advance(motion!, point, false, Cosine);
            Check(update == Ff7NativeBattleCameraMotion.Advance(cold, point, false, Cosine), "Cold easing changed the next native point or retained duration.");
            Check(update.Point == expected[callback], "Native camera easing changed its initial hold, signed truncation or final snap.");
            motion = update.Motion;
            point = update.Point;
        }
        Check(motion is null, "Native easing must retire on its final callback.");
        Ff7BattleCameraMotion one = new(new(1, 2, 3), new(4, 5, 6), 1);
        Check(Ff7NativeBattleCameraMotion.Advance(one, one.Start, false, _ => throw new InvalidOperationException("A one-callback camera sampled cosine.")).Point == one.Destination, "A one-callback motion must immediately snap to its destination.");
    }

    private static void OutputSelection()
    {
        SceneCameraPlacement idle = new(new(1000, 1001, 1002), new(1003, 1004, 1005));
        SceneCameraPlacement displayed = new(new(101, -101, 202), new(-202, 303, -303));
        SceneCameraPlacement selected = new(new(20, 21, 22), new(24, 25, 26));
        SceneCameraPlacement smooth = new(new(550, 450, 602), new(400, 653, 351));
        Ff7BattleCameraOutputInputs input = new(1, 0, 0, 1, 0);
        (short Camera, Ff7BattleCameraOutputInputs Input, bool Returning, SceneCameraPlacement Expected, bool ExpectedReturning, ushort Options, sbyte Active)[] cases =
        [
            (6, input, false, selected, true, 0, 0),
            (6, input with { MenuPhase = 0 }, true, smooth, true, 0, 0),
            (6, input with { MenuPhase = 0 }, false, displayed, false, 0, 0),
            (6, input with { Options = 256 }, false, idle, false, 256, 0),
            (59, input with { Options = 256, PrimaryQueueState = 1 }, true, smooth, true, 256, 0),
            (-1, input with { Options = 256 }, false, idle, false, 256, 0),
            (-2, input with { Options = 256 }, false, selected, true, 256, 0),
            (6, input with { BattlePhase = 100 }, false, selected, true, 0, 0),
            (6, input with { BattlePhase = 100, Options = 256 }, false, idle, false, 256, 0),
            (6, input with { MenuPhase = 0 }, false, selected, true, 0, 1),
            (6, input with { PrimaryQueueState = 1 }, true, smooth, true, 0, 0),
            (6, input with { Location = 78, Options = 768, PrimaryQueueState = 1 }, false, selected, true, 0, 0)
        ];
        foreach (var test in cases)
        {
            Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create(test.Camera, 0, idle) with { ReturningToIdle = test.Returning, SelectedTrack = 2, ActiveAction = test.Active };
            for (int track = 0; track < 4; track++)
            {
                state.Tracks[track] = state.Tracks[track] with { Point = new((short)(track * 10), (short)(track * 10 + 1), (short)(track * 10 + 2)) };
                state.Tracks[track + 4] = state.Tracks[track + 4] with { Point = new((short)(track * 10 + 4), (short)(track * 10 + 5), (short)(track * 10 + 6)) };
            }
            Ff7BattleCameraOutput output = Ff7NativeBattleCameraOutput.Select(state, test.Input, [idle, idle, idle], displayed);
            Check(output.Camera == test.Expected && output.State.ReturningToIdle == test.ExpectedReturning && output.Options == test.Options, "Native camera output selection changed its idle blend, active track, fixed option or special arena branch.");
            Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
            Check(JsonSerializer.Serialize(output) == JsonSerializer.Serialize(Ff7NativeBattleCameraOutput.Select(cold, test.Input, [idle, idle, idle], displayed)), "Cold camera output changed its native return-to-idle owner.");
        }
    }

    internal static void RunFinalDuelEntry()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed final duel camera: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        FinalDuelEntry(Ff7Installation.Discover(root));
    }

    private static void FinalDuelEntry(Ff7Installation installation)
    {
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(entry => entry.FormationId == 925);
        Ff7BattleCameraScriptResources resources = Ff7BattleCameraResources.LoadScripts(installation, formation.Layout);
        Check(formation.InitialCamera == 0x58, "The installed final duel must select its authored entry camera.");
        IReadOnlyList<SceneCameraPlacement> placements = SceneBattleData.Read(formation).Cameras;
        SceneCameraPlacement idle = placements[0];
        Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create(-2, formation.InitialCamera, idle);
        int[] flashCallbacks = [60, 108, 145, 150, 155, 181, 185, 189];
        for (int callback = 0; callback <= 223; callback++)
        {
            Ff7NativeBattleCameraScripts.Validate(state, resources.Script);
            Ff7BattleCameraScriptUpdate update = Ff7NativeBattleCameraScripts.Advance(state, true, false, resources.Script, placements, idle, resources.Math.Cosine);
            Check(update.ScreenFlashes == (flashCallbacks.Contains(callback) ? 3 : 0), $"The installed camera flash occurred on the wrong native tracks or callback {callback}.");
            byte? expectedClock = callback == 0 ? (byte)0x58 : callback == 222 ? (byte)0 : null;
            Check(update.ActionClockWrite == expectedClock, "The original final duel camera must resume the action clock only when its intro finishes.");
            if (callback == 60)
            {
                Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
                Ff7BattleCameraScriptUpdate restored = Ff7NativeBattleCameraScripts.Advance(cold, true, false, resources.Script, placements, idle, resources.Math.Cosine);
                Check(JsonSerializer.Serialize(update) == JsonSerializer.Serialize(restored), "Cold continuation changed the first camera flash or consumed it twice.");
                Check(update.State.Tracks.Take(3).All(track => track.Pc == 36 && track.Wait == 5), "The camera flash must consume no operands and continue into the same callback's wait.");
            }
            state = update.State;
        }
        Check(state.Callbacks.All(callback => callback is null) && state.Tracks[0].Pc == 217 && state.Tracks[4].Pc == 203, "The installed final duel must retire both camera scripts at their own stop instructions.");
    }

    private static void EntryCallbacks(IReadOnlyList<Ff7BattleCameraEntryScript> entryScripts, Ff7BattleCameraMath math)
    {
        SceneCameraPlacement idle = new(new(1000, 2000, 3000), new(-1000, -2000, -3000));
        SceneCameraPlacement[] placements = [idle, idle, idle];
        Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create(-2, 0, idle);
        ReadOnlyMemory<byte> Script(short camera, byte entry, int track, Ff7BattleCameraComponent component)
        {
            Check(camera == -2 && entry == 0 && (uint)track < 3, "Entry camera script owner changed its resource identity.");
            return component == Ff7BattleCameraComponent.Position ? entryScripts[entry].Position : entryScripts[entry].Focus;
        }
        int Cosine(int angle) => math.Cosine(angle);
        Dictionary<int, (Ff7BattleCameraPoint Position, Ff7BattleCameraPoint Focus, ushort Pc, ushort Wait)> expected = new()
        {
            [0] = (new(1000, -32000, 1000), new(-1000, -1000, -1000), 11, 59),
            [1] = (new(1000, -31976, 1001), new(-1000, -1000, -1001), 11, 58),
            [2] = (new(1000, -31905, 1005), new(-1000, -1002, -1005), 11, 57),
            [3] = (new(1000, -31789, 1012), new(-1000, -1006, -1012), 11, 56),
            [4] = (new(1000, -31631, 1021), new(-1000, -1010, -1021), 11, 55),
            [58] = (new(1000, 1904, 2994), new(-1000, -1997, -2994), 11, 1),
            [59] = (new(1000, 2000, 3000), new(-1000, -2000, -3000), 11, 0),
            [60] = (new(1000, 2000, 3000), new(-1000, -2000, -3000), 12, 0)
        };
        for (int callback = 0; callback < 62; callback++)
        {
            Ff7NativeBattleCameraScripts.Validate(state, Script);
            Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
            Check(ReferenceEquals(state, Ff7NativeBattleCameraScripts.Advance(state, false, false, Script, placements, idle, Cosine).State), "A non-live camera callback advanced scripts or motion.");
            Check(ReferenceEquals(state, Ff7NativeBattleCameraScripts.Advance(state, true, true, Script, placements, idle, Cosine).State), "The native camera suspension owner failed to freeze scripts and motion.");
            Ff7BattleCameraScriptState update = Ff7NativeBattleCameraScripts.Advance(state, true, false, Script, placements, idle, Cosine).State;
            Check(JsonSerializer.Serialize(update) == JsonSerializer.Serialize(Ff7NativeBattleCameraScripts.Advance(cold, true, false, Script, placements, idle, Cosine).State), "Cold entry camera changed its next original callback.");
            if (expected.TryGetValue(callback, out var sample))
            {
                for (int track = 0; track < 3; track++)
                {
                    Check(update.Tracks[track].Point == sample.Position && update.Tracks[track + 4].Point == sample.Focus && update.Tracks[track].Pc == sample.Pc && update.Tracks[track].Wait == sample.Wait && update.Tracks[track + 4].Pc == sample.Pc && update.Tracks[track + 4].Wait == sample.Wait, "Original entry camera changed position, focus, per-track WORD PC or wait timing.");
                }
            }
            state = update;
        }
        Check(state.Callbacks.All(callback => callback is null), "Entry camera retained a completed motion callback.");
        Check(ReferenceEquals(state, Ff7NativeBattleCameraScripts.Start(state, -4)), "Native camera sentinel -4 must preserve all existing owners.");
        Ff7BattleCameraScriptState restarted = Ff7NativeBattleCameraScripts.Start(state, 6);
        Check(restarted.Tracks.All(track => track.Pc == 255) && restarted.Callbacks.All(callback => callback is null) && restarted.Tracks[0].Point == state.Tracks[0].Point, "A new camera must invalidate eight PCs and clear the callback pool while retaining coordinates.");
        Ff7BattleCameraScriptState counter = Ff7NativeBattleCameraScripts.Create(-2, 0, idle, 255);
        Check(Ff7NativeBattleCameraScripts.AdvanceOuterCallback(counter).PresentationCounter == 0, "The native outer presentation counter must wrap independently of the camera live gate.");
        Ff7BattleCameraScriptState copy = Ff7NativeBattleCameraScripts.Copy(state);
        Check(!ReferenceEquals(copy.Tracks, state.Tracks) && !ReferenceEquals(copy.Callbacks, state.Callbacks), "Camera snapshots must not alias their mutable owner arrays.");
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Validate(state with { Tracks = [] }, Script));
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Validate(state with { SelectedTrack = -1 }, Script));
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Validate(state with { ActiveAction = 2 }, Script));
        copy.Tracks[0] = copy.Tracks[0] with { Pc = 254 };
        Throws<InvalidDataException>(() => Ff7NativeBattleCameraScripts.Validate(copy, Script));
    }

    private static void OpeningCameraCallbacks(Ff7Installation installation, LgpArchive models, Ff7BattleCameraMath math)
    {
        Dictionary<int, (int Frames, string Hash)> original = new()
        {
            [0] = (79, "A7E254AE6EB486DA00EBF3094389B981B52A6EF5C2BF07A48B21BE24C82DEE5E"),
            [6] = (74, "7C442E6FB12E28579C55BB2F7C89BCFA4212946CEF2987D5855F9DE53D470FF4"),
            [8] = (59, "C3D7B1F506DF46373CBD19E4D61907A36D5E7FEB916718427F7B1B68AF454EBB"),
            [42] = (63, "D954AFDF8433243546707D00D5D3559F8483F62D802E280A0E02EA5B40903EA1"),
            [50] = (75, "C3834FFCEDD263079A8EE1A40E5E2BA978C137216303476681FA16C0FE853EEF"),
            [52] = (83, "F91D4BFB8757048517E920B0436D08203B0E0F36BAA936C6B51A8436CFF70ACB"),
            [62] = (85, "CB0A89004D9D50F403A97225468E002DE2969000BC625F6F805396F9C0C86AC4"),
            [70] = (74, "CF7F6CD2AB1AA96149692008CBDB4D3CDB8BB441D03DF0B1892CCD8C63D1FE57"),
            [73] = (70, "33154C50EAA030E10CE17B28E158548DEE7253B5A77D5345556783F3F73AA887"),
            [210] = (51, "7848D22536E172D1AE0F1062E67779C11BFE0D705BCE6CF7E2757B5C5084DE37"),
            [272] = (51, "FBB8FF023B959C8D6441F1B5761911DF755919F9A9E7560C655302E0FE7AABC8"),
            [350] = (54, "768A19F467BC5E132A7AE8F51A306D5329ED7BB049FF5FA18E292CDB9AD77F87")
        };
        int[] cameras = [0, 6, 7, 8, 36, 40, 42, 44, 45, 50, 52, 62, 70, 73, 210, 211, 212, 213, 214, 215, 216, 217, 218, 219, 240, 250, 261, 267, 268, 272, 275, 350];
        SceneCameraPlacement idle = new(new(2500, -1500, 4000), new(0, -300, 0));
        SceneCameraPlacement[] placements = [idle, idle, idle];
        BattleActionBank bank = BattleActionBank.Read(models.ReadEntry(models.Find("rtab").Single()));
        Ff7BattleCameraModelParameters parameters = Ff7BattleCameraModelParameters.Read(models.ReadEntry(models.Find("rtab").Single()));
        Ff7BattleCameraActors input = new(0, 4, (_, selector) => bank.JointSelectors.Span[selector], (actor, bone) => new((short)(actor * 100 + bone), (short)(-bone * 10), (short)(actor * -200)), _ => new(parameters, 0x1000, 0, 2048, 0), () => new(0, 0, 0), math, (_, _, _) => default);
        foreach (byte layout in new byte[] { 0, 2, 3 })
        {
            Ff7BattleCameraArchive archive = Ff7BattleCameraResources.Load(installation, layout);
            foreach (int camera in cameras)
            {
                Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create((short)camera, 0, idle);
                int target = 4;
                ReadOnlyMemory<byte> Script(short id, byte entry, int track, Ff7BattleCameraComponent component) => archive.Script(id, track, component);
                bool complete = false;
                int callbacks = 0;
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                byte[] packet = new byte[63];
                for (int callback = 0; callback < 3000; callback++)
                {
                    Ff7BattleCameraActors actors = input with { Target = target };
                    Ff7BattleCameraScriptUpdate update = Ff7NativeBattleCameraScripts.Advance(state, true, false, Script, placements, idle, math.Cosine, actors);
                    if (callback is 0 or 1 or 12)
                    {
                        Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
                        Check(JsonSerializer.Serialize(update) == JsonSerializer.Serialize(Ff7NativeBattleCameraScripts.Advance(cold, true, false, Script, placements, idle, math.Cosine, actors)), "Cold opening camera changed a relative/follow/spiral callback or shared target write.");
                    }
                    state = update.State;
                    target = update.TargetWrite ?? target;
                    int cursor = 0;
                    foreach (int track in new[] { 0, 1, 2, 4, 5, 6 })
                    {
                        Ff7BattleCameraTrack row = state.Tracks[track];
                        BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(cursor), row.Point.X);
                        BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(cursor + 2), row.Point.Y);
                        BinaryPrimitives.WriteInt16LittleEndian(packet.AsSpan(cursor + 4), row.Point.Z);
                        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(cursor + 6), row.Pc);
                        BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(cursor + 8), row.Wait);
                        cursor += 10;
                    }
                    int activeMask = 0;
                    for (int slot = 0; slot < state.Callbacks.Length; slot++)
                    {
                        if (state.Callbacks[slot] is not null)
                        {
                            activeMask |= 1 << slot;
                        }
                    }
                    BinaryPrimitives.WriteUInt16LittleEndian(packet.AsSpan(60), (ushort)activeMask);
                    packet[62] = (byte)target;
                    hash.AppendData(packet);
                    callbacks++;
                    complete = state.Callbacks.All(entry => entry is null) && Enumerable.Range(0, 3).All(track => archive.Script(camera, track, Ff7BattleCameraComponent.Position).Span[state.Tracks[track].Pc] == 0xFF && archive.Script(camera, track, Ff7BattleCameraComponent.Focus).Span[state.Tracks[track + 4].Pc] == 0xFF);
                    if (complete)
                    {
                        break;
                    }
                }
                Check(complete, $"Original camera {camera} in layout {layout} did not retire its supported script callbacks.");
                if (layout == 0 && original.TryGetValue(camera, out var expected))
                {
                    Check(callbacks == expected.Frames && Convert.ToHexString(hash.GetHashAndReset()) == expected.Hash, $"Camera {camera} changed its original per-callback point, PC, wait, physical callback-slot occupancy or target trajectory.");
                }
            }
        }
        Check(Ff7NativeBattleCamera.InitialTarget([]) is null && Ff7NativeBattleCamera.InitialTarget([6]) == 6 && Ff7NativeBattleCamera.InitialTarget([4, 6]) == 15 && Ff7NativeBattleCamera.InitialTarget([4, 4]) == 15, "Native initial presentation target must follow actual target-row count, preserving an empty owner.");
    }

    private static void OpeningEntryCallbacks(Ff7Installation installation, Ff7BattleCameraMath math)
    {
        IReadOnlyList<SceneFormation> formations = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path));
        int[] opening = [.. Enumerable.Range(300, 25), 328, 329, 330, .. Enumerable.Range(332, 28), 364, 367, 392, 393, 394, 395];
        Dictionary<byte, Ff7BattleCameraScriptResources> resources = [];
        Ff7BattleCameraActors actors = new(0, 4, (_, selector) => selector, (actor, bone) => new((short)(actor * 100 + bone), (short)(-bone * 10), (short)(actor * -200)), _ => new(new(256, 256, 256, 0), 0x1000, 0, 2048, 0), () => new(0, 0, 0), math);
        foreach (int id in opening)
        {
            SceneFormation formation = formations[id];
            SceneBattleData battle = SceneBattleData.Read(formation);
            if (!resources.TryGetValue(formation.Layout, out Ff7BattleCameraScriptResources? source))
            {
                source = Ff7BattleCameraResources.LoadScripts(installation, formation.Layout);
                resources.Add(formation.Layout, source);
            }
            foreach (short camera in new short[] { -2, -3 })
            {
                Ff7BattleCameraScriptState state = Ff7NativeBattleCameraScripts.Create(camera, formation.InitialCamera, battle.Cameras[0]);
                bool complete = false;
                for (int callback = 0; callback < 3000; callback++)
                {
                    Ff7NativeBattleCameraScripts.Validate(state, source.Script);
                    Ff7BattleCameraScriptUpdate update = Ff7NativeBattleCameraScripts.Advance(state, true, false, source.Script, battle.Cameras, battle.Cameras[0], source.Math.Cosine, actors);
                    if (callback == 1)
                    {
                        Ff7BattleCameraScriptState cold = JsonSerializer.Deserialize<Ff7BattleCameraScriptState>(JsonSerializer.Serialize(state))!;
                        Check(JsonSerializer.Serialize(update) == JsonSerializer.Serialize(Ff7NativeBattleCameraScripts.Advance(cold, true, false, source.Script, battle.Cameras, battle.Cameras[0], source.Math.Cosine, actors)), "Original formation entry or terminal camera changed after JSON restoration.");
                    }
                    state = update.State;
                    complete = state.Callbacks.All(entry => entry is null) && Enumerable.Range(0, 3).All(track => source.Script(camera, formation.InitialCamera, track, Ff7BattleCameraComponent.Position).Span[state.Tracks[track].Pc] == 0xFF && source.Script(camera, formation.InitialCamera, track, Ff7BattleCameraComponent.Focus).Span[state.Tracks[track + 4].Pc] == 0xFF);
                    if (complete)
                    {
                        break;
                    }
                }
                Check(complete, $"Original formation {id} camera {camera}/{formation.InitialCamera} did not retire its supported callbacks.");
            }
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void Throws<T>(Action action) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}.");
    }
}
