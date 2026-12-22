using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeBattleVincentTests
{
    public static void Run()
    {
        Ff7VincentBattleForm beast = new(0, 9000, 0, false);
        Ff7VincentBattleForm gigas = new(1, 5500, -70, false);
        Check(beast.MaxHitPoints == 9999 && beast.DexterityModifier == 50 && gigas.MaxHitPoints == 9999 && gigas.DexterityModifier == -20, "The form must cap maximum HP and apply its own speed change.");
        Check(gigas.WithDefenseChange(50).MagicDefenseModifier == -20 && gigas.WithDefenseChange(-50).MagicDefenseModifier == -100, "Subsequent defense adjustments must preserve the separate magical modifier.");
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed Vincent battle forms. MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        IReadOnlyList<Ff7BattleAttack> limits = Ff7PcExecutableData.LoadBattleLimits(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(scene => scene.FormationId == 300);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation, magic), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        Ff7BattleCameraScriptResources cameras = Ff7BattleCameraResources.LoadScripts(installation, Ff7NativeAtb.ResolveLayout(formation.Layout, formation.BattleFlags, false));
        Ff7BattleCommandResources commands = Ff7BattleCommandResources.Load(installation);
        Ff7CharacterState vincent = original.Progress.Characters.Single(character => character.Id == 7);
        (uint MaxHp, sbyte Defense, sbyte MagicDefense, sbyte Evasion, string Model)[] expected = [(3901, 0, 0, 20, "sj"), (6002, 50, -70, 0, "sk"), (3001, 50, 0, 50, "sl"), (3001, 100, 100, 0, "sm")];
        for (byte index = 0; index < 4; index++)
        {
            byte[] data = vincent.NativeRecord.ToArray();
            data[14] = (byte)(index + 1);
            data[15] = byte.MaxValue;
            data[28] = 96;
            data[30] = byte.MaxValue;
            data.AsSpan(64, 64).Fill(byte.MaxValue);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(64), 25_000u << 8 | 16);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(34), 0xFFF);
            Ff7Progress progress = original.Progress with
            {
                Party = [7, 0, 255],
                Characters = original.Progress.Characters.Select(member => member.Id == 7 ? vincent with { NativeRecord = data } : member).ToArray()
            };
            Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, limits: limits, cameraScripts: cameras, commandResources: commands, installation: installation);
            Ff7BattleSnapshot entry = Open().Capture() with { Intro = null };
            Ff7BattleActorState source = entry.Actors[0];
            entry.Actors[0] = source with { AwaitingTurn = true, Gauge = ushort.MaxValue, Actor = source.Actor with { HitPoints = 11, MaxHitPoints = 3001 } };
            for (int enemy = 2; enemy < entry.Actors.Length; enemy++)
            {
                Ff7BattleActorState target = entry.Actors[enemy];
                entry.Actors[enemy] = target with { Gauge = 0, Actor = target.Actor with { HitPoints = 200000, MaxHitPoints = 200000 }, StatusProtection = 1 };
            }
            Ff7BattleSession battle = Open(entry);
            ushort attack = (ushort)(0xAD + index);
            Ff7BattleCommandOption option = battle.Commands(0).Single(candidate => candidate.Command == Ff7BattleCommand.Limit && candidate.Argument == attack);
            Check(battle.Submit(0, Ff7BattleCommand.Limit, attack, option.ValidTargets), $"Cannot submit Vincent Limit {attack:X2}.");
            bool restored = false;
            for (int step = 0; step < 900; step++)
            {
                battle.Advance(waitForCommand: true);
                if (!restored && battle.Actors[0].VincentForm is { PendingModel: true })
                {
                    battle = Open(RoundTrip(battle));
                    restored = true;
                }
                if (restored && battle.Action is null)
                {
                    break;
                }
            }
            var result = expected[index];
            Ff7BattleActorState actor = battle.Actors[0];
            Check(restored && actor.VincentForm is { PendingModel: false } && battle.ActorModelPrefix(0) == result.Model, $"Vincent Limit {attack:X2} did not finish its model transfer.");
            Check(actor.Actor.HitPoints == result.MaxHp && actor.Actor.MaxHitPoints == result.MaxHp && actor.LimitGauge == 0 && (actor.Actor.Conditions & 0x10) != 0, $"Incorrect Vincent recovery for {attack:X2}.");
            Check(actor.DefensiveModifier == result.Defense && actor.EvasionModifier == result.Evasion && actor.VincentForm?.MagicDefenseModifier == result.MagicDefense, $"Incorrect Vincent defense for {attack:X2}.");
            Ff7BattleSnapshot active = RoundTrip(battle);
            Check(active.AiGlobalMemory![7] == index, $"Vincent AI did not receive form {index}.");
            Check(battle.PublishVitals(progress).Characters.Single(character => character.Id == 7).HitPoints == 3001, "The temporary HP maximum escaped the battle.");
            CheckIncomingDamage();
            Ff7BattleSession removed = Open(active with { PendingPartyRemoval = 1 });
            removed.Advance(waitForCommand: true);
            removed = Open(RoundTrip(removed));
            Check(removed.Actors[0] is { VincentForm: null, RemovedFromParty: true, Actor.MaxHitPoints: 3001 } && removed.ActorModelPrefix(0) == "sf" && !removed.ActorModelOutput(0).Visible, "A removed party member retained Vincent's transformed skeleton.");
            if (index == 0)
            {
                MeasureFormProjection(active, battle.Data, kernel);
                CheckStatusProtection();
            }
            for (int variant = 0; variant < 2; variant++)
            {
                byte technique = (byte)(0x70 + index * 2 + variant);
                Ff7BattleRngState seed = FindRoll(kernel[2].Data.Span, variant == 1);
                Ff7BattleSession turn = Open(active with { Random = seed });
                bool selected = false;
                List<long> impacts = [];
                for (int step = 0; step < 900; step++)
                {
                    turn.Advance(waitForCommand: true);
                    if (!selected && turn.Action is { Applied: true, Command: { ActorSlot: 0, CommandId: (byte)Ff7BattleCommand.Limit } command } action)
                    {
                        Check(command.Argument == technique && action.Animation == 0x40 + technique - 0x70 && (command.TargetMask & 0x3F0) != 0, $"Expected AI technique {technique:X2}, got {command.Argument:X2} with target {command.TargetMask:X}.");
                        selected = true;
                        turn = Open(RoundTrip(turn));
                    }
                    if (technique == 0x74 && turn.DisplayedHit is { AttackId: 0x74 } impact && (impacts.Count == 0 || impact.Tick != impacts[^1]))
                    {
                        impacts.Add(impact.Tick);
                        if (impacts.Count == 2)
                        {
                            turn = Open(RoundTrip(turn));
                        }
                    }
                    if (selected && turn.Action is null)
                    {
                        break;
                    }
                }
                Check(selected && turn.Action is null && turn.LastHit is { Source: 0 }, $"Vincent AI technique {technique:X2} did not finish.");
                if (technique == 0x74)
                {
                    Check(impacts.Count == 5 && impacts.Zip(impacts.Skip(1), (a, b) => b - a).All(spacing => spacing == 15 * Ff7BattleSession.LogicUpdatesPerPresentation), $"Hellmasker's five impacts did not follow its action script. Updates {string.Join(", ", impacts)}.");
                }
                if (technique == 0x77)
                {
                    Check(turn.LastHit is { AttackId: 0x79, Damage.Damage: > 0 }, "Chaos failed to attack survivors of its instant death roll.");
                }
                if (variant == 0)
                {
                    Ff7BattleSnapshot next = RoundTrip(turn);
                    next.Actors[0] = next.Actors[0] with { Gauge = ushort.MaxValue - 1, AwaitingTurn = false };
                    Ff7BattleSession automatic = Open(next);
                    automatic.Advance(waitForCommand: false);
                    for (int tick = 0; tick < 240 && automatic.Action is null; tick++)
                    {
                        automatic.Advance(waitForCommand: true);
                    }
                    Check(automatic.ReadyPlayer != 0 && automatic.Action?.Command is { ActorSlot: 0, Callback: 1 } ai && (ai.Argument - 0x70) / 2 == index, "A subsequent full ATB must retain Vincent's automatic command.");
                }
            }

            void CheckStatusProtection()
            {
                foreach (ushort spell in new ushort[] { 0x0A, 0x0C, 0x0E })
                {
                    Ff7BattleQueuedCommand cast = new(2, 1, (byte)Ff7BattleCommand.Magic, spell, 1);
                    Ff7BattleCommandQueueState queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), cast);
                    Ff7BattleSession protectedTarget = Open(active with { Queue = queue });
                    for (int tick = 0; tick < 240 && protectedTarget.LastHit is null; tick++)
                    {
                        protectedTarget.Advance(waitForCommand: true);
                    }
                    Check(protectedTarget.LastHit is { Source: 1, Target: 0 } && (protectedTarget.Actors[0].Actor.Statuses & 0x00800840) == 0, $"Transformation failed to protect against spell {spell:X2}.");
                }
            }

            void CheckIncomingDamage()
            {
                SceneBattleAttack enemyAttack = battle.Data.Attacks.Single(record => record.Id == 272);
                Ff7BattleQueuedCommand hit = new(2, 4, 0x20, checked((ushort)enemyAttack.Slot), 1, enemyAttack.Id);
                Ff7BattleActorState[] actors = active.Actors.ToArray();
                actors[2] = actors[2] with { Actor = actors[2].Actor with { Strength = 200, Level = 60 } };
                Ff7BattleSnapshot incoming = active with { Actors = actors, Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), hit) };
                Ff7BattleSession ally = Open(incoming with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), hit with { TargetMask = 2 }) });
                AdvanceToHit(ally);
                Check(ally.LastHit?.Target == 1, "The transformed actor must be excluded from Cover.");
                Ff7BattleSession damaged = Open(incoming);
                AdvanceToHit(damaged);
                Check(damaged.Actors[0].Actor.HitPoints < result.MaxHp && damaged.Actors[0].Actor.HitPoints > 0, $"Expected a surviving hit in form {index}.");
                Check(damaged.Actors[0].LimitGauge == 0, $"Transformed Vincent gained Limit from enemy damage in form {index}.");
                actors[0] = actor with { Actor = actor.Actor with { HitPoints = 1 } };
                Ff7BattleSession knockedOut = Open(incoming);
                AdvanceToHit(knockedOut);
                Ff7BattleActorState dead = knockedOut.Actors[0];
                Check(dead is { VincentForm: null, Actor: { HitPoints: 0, MaxHitPoints: 3001 }, DefensiveModifier: 0, EvasionModifier: 0 } && (dead.Actor.Conditions & 0x10) == 0 && knockedOut.ActorModelPrefix(0) == "sf", $"Knockout did not restore Vincent from form {index}. HP {dead.Actor.HitPoints}/{dead.Actor.MaxHitPoints}, status {dead.Actor.Statuses:X}, conditions {dead.Actor.Conditions:X}, model {knockedOut.ActorModelPrefix(0)}, hit {knockedOut.LastHit}");
                knockedOut = Open(RoundTrip(knockedOut));
                Ff7BattleQueuedCommand life = new(2, 1, (byte)Ff7BattleCommand.Magic, 7, 1);
                Ff7BattleSnapshot revive = knockedOut.Capture() with { Queue = Ff7BattleCommandQueue.Enqueue(Ff7BattleCommandQueueState.Create(), life) };
                Ff7BattleSession healed = Open(revive);
                for (int tick = 0; tick < 900 && healed.Actors[0].Actor.HitPoints == 0; tick++)
                {
                    healed.Advance(waitForCommand: true);
                }
                Check(healed.Actors[0].Actor.HitPoints == 750 && healed.Actors[0].VincentForm is null, $"Life must use Vincent's normal maximum after KO in form {index}.");
            }
        }
    }

    private static void MeasureFormProjection(Ff7BattleSnapshot active, SceneBattleData data, IReadOnlyList<KernelSection> kernel)
    {
        Ff7VincentBattleForm form = active.Actors[0].VincentForm!.Value;
        long start = GC.GetAllocatedBytesForCurrentThread();
        int samples = 0;
        for (int index = 0; index < 4096; index++)
        {
            form = form.WithDefenseChange(index % 2 == 0 ? 1 : -1);
            samples += form.ModelPrefix.Length + form.DexterityModifier + form.MagicDefenseModifier;
        }
        long projection = GC.GetAllocatedBytesForCurrentThread() - start;
        Check(samples > 0 && projection == 0, "Vincent's form projection allocated memory.");
        Ff7BattleAiContext context = new(0, active.Actors.Select(actor => actor.Actor).ToArray(), 0x33, 0, GlobalMemory: active.AiGlobalMemory) { ScriptIdentity = 7 };
        Ff7BattleRng random = new(kernel[2].Data.Span, active.Random);
        ReadOnlySpan<byte> script = Ff7KernelBattleAi.ReadScript(kernel[2].Data, 7, 1).Span;
        Ff7BattleAiResult result = Ff7BattleAi.Run(script, context, active.Actors[0].AiMemory, data, random, kernel[1].Data);
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < 128; index++)
        {
            result = Ff7BattleAi.Run(script, context, result.LocalMemory, data, random, kernel[1].Data);
        }
        long callback = (GC.GetAllocatedBytesForCurrentThread() - start) / 128;
        Console.WriteLine($"Vincent form projection allocated {projection} bytes for 4096 reads. The shared AI allocated {callback} bytes per turn callback.");
    }

    private static void AdvanceToHit(Ff7BattleSession battle)
    {
        for (int tick = 0; tick < 900 && battle.LastHit is not { Source: 4 }; tick++)
        {
            battle.Advance(waitForCommand: true);
        }
    }

    private static Ff7BattleRngState FindRoll(ReadOnlySpan<byte> kernel, bool alternate)
    {
        for (int i = 0; i < 256; i++)
        {
            Ff7BattleRngState state = new([(byte)i, 0, 0, 0, 0, 0, 0, 0]);
            if ((new Ff7BattleRng(kernel, state).NextWord() % 10 < 3) == alternate)
            {
                return state;
            }
        }
        throw new InvalidDataException("No matching Vincent AI roll in the installed kernel.");
    }

    private static Ff7BattleSnapshot RoundTrip(Ff7BattleSession battle)
    {
        return JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.SerializeToUtf8Bytes(battle.Capture()))!;
    }

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
