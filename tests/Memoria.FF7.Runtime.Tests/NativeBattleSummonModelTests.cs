using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static partial class NativeBattleSummonModelTests
{
    public static void Run()
    {
        string? directory = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(directory))
        {
            Console.WriteLine("SKIP installed FFVII summon models: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(directory);
        Ff7BattleSummonCameraResources cameras = Ff7PcExecutableData.LoadBattleActorModelResources(installation).SummonCameras!;
        VerifyCameras(cameras, Ff7PcExecutableData.LoadBattleCameraMath(installation));
        Ff7BattleSummonModelResources models = Ff7PcExecutableData.LoadSummonModels(installation);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        IReadOnlyList<byte> identities = [.. Enumerable.Range(0x38, 16).Select(id => (byte)id), 0x60, 0x61];
        string[] installedBanks = identities.SelectMany(models.Banks).ToArray();
        Check(installedBanks.Length == 30 && installedBanks.Distinct(StringComparer.Ordinal).Count() == 30, "The model catalog must preserve the native selectors, both alternates, and all thirteen Knights.");
        foreach (string bank in installedBanks)
        {
            Ff7BattleSummonAnimation animation = Ff7BattleSummonAnimation.Load(archive, bank);
            Ff7BattleSummonModel model = animation.LoadModel(archive);
            Check(ReferenceEquals(animation.Model, model.Model) && ReferenceEquals(animation.Frame(0, 0).Rotations, model.Frame(0, 0).Rotations), $"The camera and renderer must share the same clip buffer for {bank}.");
            Check(model.Model.Bones.Count != 0 && model.Parts.Any(part => part is not null) && model.Sequence is { Clips.Count: > 0 }, $"The native summon bank {bank} must bind its authored actor and clip order.");
            for (int clip = 0; clip < model.Model.BodyClips.Count; clip++)
            {
                Check(model.Frame(clip, 0).Rotations.Count > 0, $"The native summon bank {bank} has an empty body clip.");
            }
        }
        Ff7BattleSummonModel phoenix = Ff7BattleSummonModel.Load(archive, models.Banks(0x42).Single());
        Check(phoenix.Sequence is { LoopFrom: 2 } && phoenix.Sequence.Clips.SequenceEqual(new[] { 0, 1, 2 }), "Phoenix must loop only its native final body clip.");
        Check(Ff7BattleSummonModel.Load(archive, models.Banks(0x3E).Single()).Textures.Count == 12, "Leviathan must load every authored texture from the model header.");
        using Ff7Session original = Ff7Session.NewGame(installation);
        List<(byte Attack, WeakReference Battle, WeakReference Packet)> retired = [];
        foreach (byte selected in identities)
        {
            if (selected is not (0x38 or 0x60))
            {
                RunCast(installation, original, models, cameras, selected, retired: retired);
            }
        }
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        foreach (var sample in retired)
        {
            Check(!sample.Battle.IsAlive && !sample.Packet.IsAlive, $"Summon {sample.Attack:X2} retained a finished battle or particle packet.");
        }
        GC.KeepAlive(original);
        GC.KeepAlive(models);
        GC.KeepAlive(cameras);
        Console.WriteLine("PASS installed FFVII summon actors, clip sequences, and shared presentation");
    }

    private static void VerifyCameras(Ff7BattleSummonCameraResources cameras, Ff7BattleCameraMath angles)
    {
        Ff7BattleSummonCameraState next = Ff7BattleSummonCamera.Advance(new(), cameras.Script(0x39, true));
        Check(next.ProgramCounter == 4 && next.Position.Remaining == 3, "Shiva must reserve four callbacks before replacing the battle camera.");
        List<string> failures = [];
        Verify(0x39, 254, 0xA25C610E68DE6E8F, 0x002148383C74BDE0);
        Verify(0x3A, 211, 0x5ABF6D60574EA1A7, 0xE22B9E283B227BF1);
        Verify(0x3B, 258, 0x620BF0E9633D8C84, 0x82A2F174A89329B6);
        Verify(0x3C, 198, 0x6599B48D3C368528, 0x5D341A7A9E9B15A2);
        Verify(0x3D, 304, 0x030C22EB08535F4A, 0x030C22EB08535F4A);
        Verify(0x3E, 242, 0x3DD79B5843403EA9, 0x2B4D73352AAE972F);
        Verify(0x3F, 359, 0x9F28AEC005740975, 0x9812AFE466E8312F);
        Verify(0x40, 334, 0x343B4C6D294FB92A, 0xF418D8190B2C4F98);
        Verify(0x41, 315, 0xA85845622C71FAF4, 0xABB28878985138C3);
        Verify(0x42, 229, 0xAF97C775334CC64D, 0x0AB123F84F369875);
        Verify(0x43, 579, 0xB56D04A35043FE3A, 0xB56D04A35043FE3A);
        Verify(0x44, 453, 0x36B0F0F59F22F761);
        Verify(0x45, 419, 0x62516E48E26AF2E0);
        Verify(0x46, 774, 0x012BFAB3D6A3B032);
        Verify(0x47, 1114, 0xC455BA7612AA91E4);
        Verify(0x61, 394, 0x8F27F8E5A6483764, 0x8F27F8E5A6483764);
        Check(failures.Count == 0, "Original summon camera differences: " + string.Join(", ", failures));
        MeasureCameraCallbacks(cameras.Script(0x47, true), angles);

        void Verify(byte attack, int frames, ulong first, ulong? second = null)
        {
            Ff7BattleSummonCameraContext context = new(attack, angles, attack == 0x3D ? 30 : 15);
            CheckVariant(true, first);
            if (second is ulong other)
            {
                CheckVariant(false, other);
            }

            void CheckVariant(bool variant, ulong expected)
            {
                IReadOnlyList<short> script = cameras.Script(attack, variant);
                Ff7BattleSummonCameraState camera = new();
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                Span<byte> packet = stackalloc byte[14];
                for (int frame = 0; frame < frames; frame++)
                {
                    if (frame == frames / 2)
                    {
                        camera = JsonSerializer.Deserialize<Ff7BattleSummonCameraState>(JsonSerializer.Serialize(camera))!;
                    }
                    camera = Ff7BattleSummonCamera.Advance(camera, script, context);
                    Check(!camera.Retired, $"Summon {attack:X2} camera retired on callback {frame}.");
                    Ff7BattleCameraPoint eye = camera.Position.Point;
                    Ff7BattleCameraPoint focus = camera.Focus.Point;
                    BinaryPrimitives.WriteInt16LittleEndian(packet, eye.X);
                    BinaryPrimitives.WriteInt16LittleEndian(packet[2..], eye.Y);
                    BinaryPrimitives.WriteInt16LittleEndian(packet[4..], eye.Z);
                    BinaryPrimitives.WriteInt16LittleEndian(packet[6..], focus.X);
                    BinaryPrimitives.WriteInt16LittleEndian(packet[8..], focus.Y);
                    BinaryPrimitives.WriteInt16LittleEndian(packet[10..], focus.Z);
                    BinaryPrimitives.WriteUInt16LittleEndian(packet[12..], checked((ushort)camera.ProgramCounter));
                    hash.AppendData(packet);
                }
                camera = Ff7BattleSummonCamera.Advance(camera, script, context);
                ulong actual = BinaryPrimitives.ReadUInt64BigEndian(hash.GetHashAndReset());
                if (!camera.Retired || camera.ProgramCounter != script.Count || actual != expected)
                {
                    failures.Add($"{attack:X2}/{variant}: {actual:X16} at {camera.ProgramCounter}/{script.Count}");
                }
            }
        }
    }

    private static void MeasureCameraCallbacks(IReadOnlyList<short> script, Ff7BattleCameraMath angles)
    {
        Ff7BattleSummonCameraContext context = new(0x47, angles);
        Ff7BattleSummonCameraState camera = new();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1115; i++)
        {
            camera = Ff7BattleSummonCamera.Advance(camera, script, context);
        }
        long active = GC.GetAllocatedBytesForCurrentThread() - start;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1115; i++)
        {
            camera = Ff7BattleSummonCamera.Advance(camera, script, context);
        }
        long retired = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(camera.Retired && retired == 0 && active <= 1115 * 192, "A summon camera must allocate only its new immutable cursor until retirement.");
        Console.WriteLine($"FFVII summon camera allocations for 1115 callbacks: active {active} bytes, retired {retired} bytes.");
    }

    private static void RunCast(Ff7Installation installation, Ff7Session original, Ff7BattleSummonModelResources models, Ff7BattleSummonCameraResources cameras, byte selected, Action<Ff7BattleSession>? observe = null, int protectedTarget = -1, List<(byte Attack, WeakReference Battle, WeakReference Packet)>? retired = null)
    {
        byte attack = selected == 0x61 ? (byte)0x3D : selected;
        bool coldRestore = true;
        Ff7SessionSave source = original.Capture();
        Ff7CharacterState cloud = source.Progress.Characters.Single(character => character.Id == 0);
        byte[] record = cloud.NativeRecord.ToArray();
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), (uint)(0x4A + attack - 0x38));
        Ff7Progress progress = source.Progress with
        {
            Party = attack == 0x42 ? [0, 1, 255] : [0, 255, 255],
            FullCombatEnabled = true,
            Characters = source.Progress.Characters.Select(character => character.Id == 0 ? cloud with { NativeRecord = record } : character).ToArray()
        };
        using Ff7Session entry = Ff7Session.Restore(installation, source with { Progress = progress });
        ushort formation = attack == 0x42 ? (ushort)324 : (ushort)300;
        entry.Host.StartEncounter(new FieldHostRequest(1L << 40, entry.Host.Process.Actors[0].Entity, 7, 0, new FieldBattleCommand(formation)), 0);
        Ff7SessionSave captured = entry.Capture();
        Ff7BattleSnapshot snapshot = captured.Battle! with { Intro = null };
        Ff7BattleActorState caster = snapshot.Actors[0];
        snapshot.Actors[0] = caster with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = caster.Actor with { MagicPoints = 999, MaxMagicPoints = 999 } };
        if (protectedTarget >= 0)
        {
            snapshot = snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot == protectedTarget ? actor with { StatusProtection = Ff7NativeBattleActionResolver.Death } : actor).ToArray() };
        }
        if (selected == 0x61)
        {
            snapshot = snapshot with { Actors = snapshot.Actors.Select(actor => actor.Actor.Slot >= 4 ? actor with { StatusProtection = Ff7NativeBattleActionResolver.Death } : actor).ToArray() };
        }
        if (attack == 0x42)
        {
            Ff7BattleActorState ally = snapshot.Actors[1];
            snapshot.Actors[1] = ally with { Actor = ally.Actor with { HitPoints = 0, Statuses = Ff7NativeBattleActionResolver.Death } };
        }
        if (attack == 0x47)
        {
            for (int index = 1; index < snapshot.Actors.Length; index++)
            {
                Ff7BattleActorState enemy = snapshot.Actors[index];
                snapshot.Actors[index] = enemy with { Actor = enemy.Actor with { HitPoints = 150_000, MaxHitPoints = 150_000 } };
            }
        }
        using Ff7Session host = Ff7Session.Restore(installation, captured with { Battle = snapshot });
        Ff7BattleSession battle = host.Battle!;
        Ff7BattleCommandOption option = battle.Commands(0).Single(command => command.Command == Ff7BattleCommand.Summon && command.Argument == attack);
        ushort singleTarget = (ushort)(option.ValidTargets & -option.ValidTargets);
        Check(battle.Submit(0, Ff7BattleCommand.Summon, attack, singleTarget), $"Summon 0x{attack:X2} must enter the normal native queue.");
        List<string> shown = [];
        bool sawCamera = false;
        bool sawFocalChange = false;
        bool cameraFinished = false;
        List<ushort> cached = [];
        List<ushort> soundReleases = [];
        List<(ushort Sound, int Channel)> channels = [];
        int restoredCues = 0;
        int? firstDraw = null;
        int? releasedAt = null;
        int knightStrikes = 0;
        int knightAge = -1;
        bool restoredPair = false;
        bool released = false;
        bool complete = false;
        Ff7Session? restored = null;
        WeakReference? packet = null;
        long totalBytes = 0;
        long peakBytes = 0;
        long elapsed = 0;
        int samples = 0;
        try
        {
            for (int update = 0; update < 6400; update++)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                long tickStart = System.Diagnostics.Stopwatch.GetTimestamp();
                battle.Advance(waitForCommand: true);
                if (retired != null && battle.Action?.Summon is { Age: > 15 })
                {
                    elapsed += System.Diagnostics.Stopwatch.GetTimestamp() - tickStart;
                    long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                    totalBytes += bytes;
                    peakBytes = Math.Max(peakBytes, bytes);
                    samples++;
                    if (packet == null && battle.PrimaryEffects?.Draws is [var first, ..])
                    {
                        packet = new WeakReference(first);
                    }
                }
                observe?.Invoke(battle);
                Ff7BattleSoundReceipt[] requests = battle.DrainSoundRequests();
                foreach (Ff7BattleSoundReceipt request in requests)
                {
                    if (request.PlayCached)
                    {
                        cached.Add(request.Sound);
                    }
                    else if (request.ReleaseQueueBank is not null)
                    {
                        soundReleases.Add(request.Sound);
                    }
                    else if (selected == 0x3E && request.Sound is 14 or 17 or 19)
                    {
                        Check(request.Routing == Ff7BattleSoundRouting.PreloadedChannel, "Leviathan lost its preloaded physical channel.");
                        channels.Add((request.Sound, request.Channel));
                    }
                }
                if (restored is not null)
                {
                    restored.Battle!.Advance(waitForCommand: true);
                    Check(requests.SequenceEqual(restored.Battle.DrainSoundRequests()), $"Summon 0x{selected:X2} replayed or lost sound after restoration.");
                    string actual = JsonSerializer.Serialize(restored.Battle.Capture());
                    string expected = JsonSerializer.Serialize(battle.Capture());
                    if (actual != expected)
                    {
                        int start = Math.Max(0, actual.AsSpan().CommonPrefixLength(expected) - 48);
                        throw new InvalidOperationException($"Summon 0x{selected:X2} diverged after restoring its live cursor. Expected {expected.Substring(start, Math.Min(120, expected.Length - start))} but got {actual.Substring(start, Math.Min(120, actual.Length - start))}.");
                    }
                    if (attack != 0x39 || restoredCues == 0 || battle.Action?.Summon?.Age >= 100 + restoredCues)
                    {
                        restored.Dispose();
                        restored = null;
                    }
                }
                if (battle.Action is { Summon.NativeModel: { } state } action)
                {
                    if (attack == 0x39 && restoredCues < 2 && action.Summon.Age == 100 + restoredCues)
                    {
                        restored = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                        restoredCues++;
                    }
                    if (action.Summon.CameraView is { } view)
                    {
                        Check(battle.RenderCameraOutput == view.ToPlacement() && view.Position != view.Focus, $"Summon 0x{selected:X2} must own a nondegenerate render camera.");
                        sawCamera = true;
                        sawFocalChange |= battle.RenderCameraOutput.FocalLength == 256;
                    }
                    if (action.Summon.Camera is { } camera)
                    {
                        int terminal = cameras.Script(selected, action.Summon.FirstCameraVariant).Count - 1;
                        cameraFinished |= camera.Retired || camera.ProgramCounter == terminal && Math.Min(camera.Position.Remaining, camera.Focus.Remaining) == 0;
                    }
                    if (action.Summon?.Model is { ModelBank: string bank } && (shown.Count == 0 || shown[^1] != bank))
                    {
                        firstDraw ??= action.Summon.Age;
                        shown.Add(bank);
                        if (selected == 0x61)
                        {
                            Ff7BattleSnapshot live = battle.Capture();
                            Check(action.ResolvedSummonAttack == 0x61 && live.LastHit is { AttackId: 0x61 } lance && action.Command.TargetMask == 1 << lance.Target && live.ModelPrimaryTarget == lance.Target && live.Sounds?.PreparedImpacts is [var impact] && impact.Target == lance.Target, $"Odin's lance must replace the failed group attack with one target for the camera and reaction. Mask={action.Command.TargetMask:X}, impacts={live.Sounds?.PreparedImpacts.Length}.");
                        }
                        if (coldRestore)
                        {
                            restored = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                            if (attack == 0x44)
                            {
                                Check(battle.Actors.Any(actor => (actor.Actor.Statuses & Ff7NativeBattleStatuses.Small) != 0) && battle.GetActorScale(4) == 4096 && restored.Battle!.GetActorScale(4) == 4096, "Hades must leave the pending Small presentation at its original scale across a cold restore.");
                            }
                            coldRestore = false;
                        }
                    }
                    released |= state.Returning;
                    if (attack == 0x47 && knightAge != action.Summon!.Age)
                    {
                        knightAge = action.Summon.Age;
                        if (!restoredPair && action.Summon.Model?.Companion is not null)
                        {
                            restored = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(host.Capture()))!);
                            restoredPair = true;
                        }
                        knightStrikes += CheckKnightStrike(battle, action, knightAge - 16, knightStrikes);
                    }
                    if (state.Returning)
                    {
                        if (attack == 0x42 && releasedAt is null)
                        {
                            Ff7BattleAiActor ally = battle.Actors[1].Actor;
                            Check(ally.HitPoints == ally.MaxHitPoints && (ally.Statuses & Ff7NativeBattleActionResolver.Death) == 0, "Phoenix must revive the fallen ally.");
                            Check(battle.DisplayedHit is { AttackId: 0x42, Target: 4 } && battle.DamagePopups().Single().Hit.Target == 4, "Phoenix revival must preserve the single enemy's damage at the summon release.");
                        }
                        if (selected == 0x61 && releasedAt is null)
                        {
                            Check(battle.DisplayedHit is { AttackId: 0x61 } lance && battle.DamagePopups().Single().Hit.Target == lance.Target, "Odin's lance must release only the selected target's damage.");
                        }
                        releasedAt ??= action.Summon!.Age;
                    }
                }
                if (released && battle.Action is null)
                {
                    complete = true;
                    break;
                }
            }
        }
        finally
        {
            restored?.Dispose();
        }
        if (retired != null)
        {
            Check(packet != null && samples > 0, $"Summon {selected:X2} published no effect packet.");
            retired.Add((selected, new WeakReference(battle), packet!));
            double micros = elapsed * 1_000_000.0 / System.Diagnostics.Stopwatch.Frequency / samples;
            Console.WriteLine($"Summon {selected:X2}, {samples} updates, {totalBytes / samples} B/update, peak {peakBytes} B, mean {micros:F2} us.");
        }
        Check(sawCamera && cameraFinished, $"Summon 0x{selected:X2} must reach the camera's terminal instruction. Camera={sawCamera}, finished={cameraFinished}, first draw={firstDraw}, release={releasedAt}.");
        if (selected == 0x3E)
        {
            Check(channels.SequenceEqual(new (ushort, int)[] { (19, 3), (14, 1), (17, 2) }) && cached.Count == 0 && soundReleases.SequenceEqual(new ushort[] { 14, 17, 19 }), "Leviathan must use the three physical channels in order.");
        }
        else
        {
            Check(cached.Count > 0 && cached.Distinct().Order().SequenceEqual(soundReleases.Where(id => id != 419).Order()), $"Summon 0x{selected:X2} must release every played voice. Played={string.Join(",", cached)}, released={string.Join(",", soundReleases)}.");
        }
        Check(selected != 0x39 || restoredCues == 2 && cached.SequenceEqual(Enumerable.Range(612, 11).Select(id => (ushort)id)), $"Shiva must preserve the two-voice cached row across restores on both sides of its dispatch. Restores={restoredCues}, played={string.Join(",", cached)}.");
        Check(selected != 0x3D || cached.Count(id => id == 583) == 3, "Odin's repeated charge must restart its cached sound three times.");
        Check(sawFocalChange == (selected is 0x3F or 0x43 or 0x46 or 0x47 or 0x61), $"Summon 0x{selected:X2} must apply the original lens changes.");
        Check(attack != 0x39 || firstDraw == 50 && releasedAt == 251, "Shiva must enter on her actor callback and strike after the actor has left.");
        Check(attack != 0x42 || firstDraw == 90, "Phoenix body playback must wait for the original entrance.");
        Check(shown.SequenceEqual(models.Banks(selected)) && complete && !coldRestore, $"Summon 0x{selected:X2} must show each original bank, release the party, and complete its action. Banks={string.Join(", ", shown)}; released={releasedAt}; complete={complete}.");
        Check(attack != 0x42 || releasedAt == 231, "Phoenix must release at its original controller boundary after the common fade.");
        Check(attack != 0x47 || releasedAt == 1146, "Knights must release at the original final controller boundary after the common fade.");
        if (attack == 0x47)
        {
            Check(firstDraw == 132 && knightStrikes == 13 && restoredPair && !battle.DamagePopups().Any(), $"Knights must show all thirteen attacks, restore an overlapping pair, and finish without replaying damage. First model {firstDraw}, strikes {knightStrikes}, pair {restoredPair}.");
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
