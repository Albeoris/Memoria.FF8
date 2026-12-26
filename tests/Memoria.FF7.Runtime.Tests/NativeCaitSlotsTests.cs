using System.Buffers.Binary;
using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class NativeCaitSlotsTests
{
    public static void Run() => Run(null, null);

    internal static void CheckPresentations(byte result, Action<Ff7BattleSession> observe) => Run(result, observe);

    private static void Run(byte? selection, Action<Ff7BattleSession>? observe)
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP original Slots resources: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        if (!selection.HasValue)
        {
            CheckReels(Ff7PcExecutableData.LoadCaitSlots(installation));
            CheckSummons(kernel[2].Data.Span);
            CheckBattleExit(installation, original);
        }
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        SceneFormation formation = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(item => item.FormationId == 300);
        using LgpArchive archive = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        using LgpArchive magic = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.MagicArchive).Path);
        Ff7BattleAnimationResources animations = new(archive, Ff7PcExecutableData.LoadBattlePlacement(installation), magic, Ff7PcExecutableData.LoadBattleJumpDeltas(installation), Ff7PcExecutableData.LoadBattleHitmarks(installation), Ff7PcExecutableData.LoadBattleActorModelResources(installation));
        IReadOnlyList<Ff7BattleAttack> limits = Ff7PcExecutableData.LoadBattleLimits(installation);
        Ff7CharacterState[] members = original.Progress.Characters.ToArray();
        byte[] record = Ff7CharacterNamingResources.Load(installation).CreateTemplate(6);
        record[14] = 2;
        record[15] = byte.MaxValue;
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(34), 9);
        record.AsSpan(64, 64).Fill(byte.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(64), 0x34);
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(68), 48);
        members[6] = members[6] with
        {
            Name = Ff7NativeSaveSlot.ReadText(record.AsSpan(16, 12)),
            Level = record[1],
            Experience = BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(60)),
            HitPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(44)),
            MagicPoints = BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(48)),
            NativeRecord = record
        };
        Ff7Progress progress = original.Progress with { Party = [6, 1, 0], Characters = members, FullCombatEnabled = true };
        progress = Ff7NativePartyRecovery.Publish(progress, Ff7MateriaResources.LoadRecords(installation), executable.NativeMateriaStatModifiers).Progress;
        Ff7BattleSession Open(Ff7BattleSnapshot? snapshot = null) => new(formation, progress, kernel, executable.NativeMateriaStatModifiers, 1, snapshot: snapshot, animations: animations, limits: limits, installation: installation);
        Ff7BattleSnapshot entry = Open().Capture();
        Ff7BattleSnapshot ready = entry with
        {
            Intro = null,
            Actors = entry.Actors.Select(actor => actor with
            {
                Actor = actor.Actor with { HitPoints = 500, MaxHitPoints = 1000, MagicPoints = 0, MaxMagicPoints = 170 },
                AwaitingTurn = actor.Actor.Slot == 0,
                Gauge = actor.Actor.Slot == 0 ? ushort.MaxValue : (ushort)0
            }).ToArray()
        };
        if (selection.HasValue)
        {
            if (selection == 0x6F)
            {
                for (int toy = 0; toy < 7; toy++)
                {
                    CheckResult(0x6F, toy: toy);
                }
            }
            else
            {
                CheckResult(selection.Value);
            }
            return;
        }
        Ff7BattleSession cancelled = Open(ready);
        CompareBattleUpdates(Open(ready), Open(ready));
        Begin(cancelled);
        for (int tick = 0; tick < 9; tick++)
        {
            cancelled.Advance(waitForCommand: true, confirmLimit: true);
        }
        cancelled.CancelCaitSlots();
        Check(cancelled.ReadyPlayer == 0 && !cancelled.CaitSlotsSelecting && cancelled.Actors[0].LimitGauge == byte.MaxValue, "Cancelling before the first stop must restore the ready owner and the full gauge.");
        Begin(cancelled);
        Check(cancelled.CaitSlots.First == 9 && cancelled.CaitSlots.Delay == 10, "Reopening Slots must retain the counters and reset the delay.");

        CheckResult(0x69);
        CheckResult(0x6A);
        CheckResult(0x6B);
        CheckResult(0x6C);
        CheckResult(0x6D);
        CheckResult(0x6E);
        CheckResult(0x6F);
        CheckResult(0);
        CheckResult(0x6A, mixed: true);
        CheckResult(0x6C, mixed: true);
        CheckResult(0x6D, mixed: true);
        CheckResult(0x6E, mixed: true);
        CheckResult(0x6E, mixed: true, guestKo: true);

        void CheckResult(byte result, bool mixed = false, bool guestKo = false, int? toy = null)
        {
            (int left, int middle, int right) = result switch
            {
                0x69 => (32, 64, 88),
                0x6A => (32, 64, 104),
                0x6B => (48, 56, 72),
                0x6C => (64, 88, 120),
                0x6D => (40, 72, 96),
                0x6E => (24, 40, 80),
                0x6F => (24, 48, 88),
                0 => (16, 48, 64),
                _ => throw new ArgumentOutOfRangeException(nameof(result))
            };
            Ff7BattleSession battle = Open(ready);
            battle.ElapsedSeconds = result == 0x6A ? 1u : 0u;
            if (mixed)
            {
                battle.BindGuestVitals(new(Guid.NewGuid(), new('A', 64), 1, 1, 0, 0, guestKo ? (ushort)0 : (ushort)500, 1000, 6, 14, 24, 17));
            }
            Begin(battle);
            for (int frame = 1; frame <= right + 50 && battle.CaitSlotsSelecting; frame++)
            {
                battle.Advance(waitForCommand: true, confirmLimit: frame == left || frame == middle || frame == right);
                if (frame == middle)
                {
                    battle.CancelCaitSlots();
                    Check(battle.CaitSlotsSelecting && battle.CaitSlots.Stops == 2, "After stopping a reel, Cancel must not reopen the turn.");
                    battle = Open(Cold(battle));
                }
            }
            Check(!battle.CaitSlotsSelecting && battle.CaitSlots.Result == result, $"Unexpected completed Slots result {battle.CaitSlots.Result:X2}, expected {result:X2}.");
            Ff7BattleSnapshot queued = Cold(battle);
            if (toy.HasValue)
            {
                int index = Enumerable.Range(0, 256).First(i => kernel[2].Data.Span[0xE1C + i] * 7 >> 8 == toy.Value);
                // The two guards consume one word each between the selected reels and the queued action.
                Ff7BattleRng preview = new(kernel[2].Data.Span, queued.Random);
                preview.NextWord();
                preview.NextWord();
                Ff7BattleRngState next = preview.Capture();
                int slot = next.Stream;
                queued.Random.Indices[slot] = unchecked((byte)(index + queued.Random.Indices[slot] - next.Indices[slot]));
            }
            battle = Open(queued);
            for (int frame = 0; frame < 300 && battle.Action is not { Applied: true }; frame++)
            {
                battle.Advance(waitForCommand: true);
            }
            Check(battle.Action is { Applied: true } && battle.Actors[0].LimitGauge == 0, $"Slots {result:X2} must consume the gauge when its action starts.");
            Ff7BattleQueuedCommand command = battle.Action!.Command;
            Ff7BattleActorState caster = battle.Actors[0];
            Check(result == 0 || command.AttackId == result, "The Limit must publish the selected kernel attack.");
            switch (result)
            {
                case 0:
                    Check(command is { CommandId: 3, Argument: >= 0x38 and < 0x48, AttackId: not null } && caster.Actor.MagicPoints == 0 && caster.SummonUses is null, "Slots must summon without materia, MP or stock.");
                    break;
                case 0x69:
                case 0x6A:
                    Check(battle.Actors.All(actor => (actor.Actor.HitPoints == 0) == ((actor.Actor.Slot < 3) == (result == 0x6A))), "The two Death outcomes must select opposite sides.");
                    break;
                case 0x6B:
                    Check(battle.Actors.Where(actor => actor.Actor.Slot >= 4).All(actor => actor.Actor.HitPoints < 500), "The physical Slots outcome must hit both guards.");
                    break;
                case 0x6C:
                    Check(battle.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => (actor.Actor.Statuses & Ff7NativeBattleStatuses.LuckyGirl) != 0), "Lucky Girl must cover the entire party.");
                    CheckCriticalRoll(kernel[2].Data.Span, caster.Actor.Statuses);
                    break;
                case 0x6D:
                    Check(battle.Actors.Where(actor => actor.Actor.Slot < 3).All(actor => actor.Actor.HitPoints == 1000 && actor.Actor.MagicPoints == actor.Actor.MaxMagicPoints), "Full recovery must include HP and MP.");
                    break;
                case 0x6E:
                    Check(caster.CaitTransform is not null && caster.Actor.HitPoints == (guestKo ? 1000 : 1500) && caster.Actor.MaxHitPoints == 3000 && battle.Actors.Where(actor => actor.Actor.Slot is 1 or 2).All(actor => actor.RemovedFromParty), "Transform must aggregate the party and retire the other members.");
                    Check(!battle.IsActorPresentationReady(1) && !battle.IsActorPresentationReady(2), "The guest and resident renderers still see the actors consumed by Transform.");
                    break;
                case 0x6F:
                    Check(!toy.HasValue || command.ToyEffect == 0x46 + toy.Value, $"Expected Toy Box {toy}, got selector {command.ToyEffect:X2}.");
                    Check(battle.Actors.Count(actor => actor.Actor.Slot >= 4 && actor.Actor.HitPoints < 500) == 1, "Toy Box must strike one random enemy.");
                    break;
            }
            Ff7BattleSession restored = Open(Cold(battle));
            observe?.Invoke(battle);
            for (int frame = 0; frame < 3600 && battle.Action is not null; frame++)
            {
                battle.Advance(waitForCommand: true);
                restored.Advance(waitForCommand: true);
                if (selection == 0x6E && restored.PrimaryEffects?.Slots.OfType<Ff7BattlePrimaryCountdown>().FirstOrDefault() is { Age: 8 or 30 })
                {
                    restored = Open(Cold(restored));
                }
                observe?.Invoke(battle);
            }
            Check(battle.Action is null && JsonSerializer.Serialize(battle.Capture()) == JsonSerializer.Serialize(restored.Capture()), $"Slots {result:X2} must finish identically after cold restoration.");
            if (result == 0x6E)
            {
                CheckTransformExit(battle, mixed);
                if (!mixed)
                {
                    Ff7BattleSnapshot history = Cold(battle);
                    Check(history.MimeHistory is [{ Argument: 0xAC }], "Mime must retain Slots as the original command.");
                    history.Actors[0] = history.Actors[0] with { AwaitingTurn = true, Gauge = ushort.MaxValue, LimitGauge = 42 };
                    Ff7BattleSession mime = Open(history);
                    Check(mime.Submit(0, Ff7BattleCommand.Mime, 0, 1), "Cait Sith must be able to repeat the selected action.");
                    for (int tick = 0; tick < 720 && mime.Action is not { Applied: true, Command.AttackId: 0x6E }; tick++)
                    {
                        mime.Advance(waitForCommand: true);
                    }
                    Check(mime.Action?.Command.AttackId == 0x6E && mime.Actors[0] is { LimitGauge: 42, CaitTransform.Participants: 7, Actor.HitPoints: 1500 }, "Mime must restore the previous result without spending the gauge or losing the original Transform participants.");
                }
            }
        }

        void CheckTransformExit(Ff7BattleSession battle, bool mixed)
        {
            Ff7BattleSnapshot victory = Cold(battle) with { Outcome = Ff7BattleOutcome.Victory, TerminalFrames = 49 };
            for (int index = 0; index < victory.Actors.Length; index++)
            {
                Ff7BattleActorState actor = victory.Actors[index];
                if (actor.Actor.Slot >= 4)
                {
                    victory.Actors[index] = actor with { Actor = actor.Actor with { HitPoints = 0, Statuses = 1 } };
                }
            }
            Ff7BattleActorState caster = victory.Actors[0];
            Check(caster.CaitTransform is { Participants: 7 }, "Transform must retain the exact original members.");
            victory.Actors[0] = caster with { Actor = caster.Actor with { HitPoints = 305, MagicPoints = 59 } };
            Ff7BattleSession completed = Open(victory);
            Ff7Progress source = progress with { AvailableCharacters = 0x43 };
            Ff7Progress split = completed.PublishVitals(source);
            Check(split.Party.SequenceEqual(source.Party), "Returning from Transform must retain the field party.");
            foreach (int id in new[] { 0, 1, 6 })
            {
                Ff7CharacterState character = split.Characters[id];
                if (mixed && id == 1)
                {
                    Check(ReferenceEquals(character, source.Characters[id]), "Transform must not write through a guest into the dormant story character.");
                    continue;
                }
                int maxHp = BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(56));
                int maxMp = BinaryPrimitives.ReadUInt16LittleEndian(character.NativeRecord.AsSpan(58));
                Check(character.HitPoints == Math.Min(101, maxHp) && character.MagicPoints == Math.Min(19, maxMp), "Transform must divide HP and MP before clipping each member to its original maxima.");
            }
            Ff7VictoryProjection result = completed.ProjectVictory(source, 1);
            Check(result.Reward.Experience > 1 && result.Reward.AbilityPoints > 0, "The formation must exercise both EXP and AP.");
            Check(result.Progress.Characters[6].Experience - source.Characters[6].Experience == result.Reward.Experience, "Cait Sith must earn full EXP.");
            Check(result.Progress.Characters[0].Experience - source.Characters[0].Experience == result.Reward.Experience / 2, "A removed member must receive only reserve EXP.");
            Check(result.Progress.Characters[1].Experience - source.Characters[1].Experience == (mixed ? 0 : result.Reward.Experience / 2), "The dormant guest record cannot earn EXP.");
            Check(BinaryPrimitives.ReadUInt32LittleEndian(result.Progress.Characters[6].NativeRecord.AsSpan(64)) > 0x34 && result.Progress.Characters[0].NativeRecord.AsSpan(64, 64).SequenceEqual(source.Characters[0].NativeRecord.AsSpan(64, 64)), "Only the participating character earns AP.");
        }
    }

    private static void CheckCriticalRoll(ReadOnlySpan<byte> kernel, uint statuses)
    {
        Ff7BattleDamageActor attacker = new(1, 100, 0, 100, 0, 0, 0, 0, 0);
        Ff7BattleDamageActor target = attacker with { Level = 99, IsEnemy = true };
        Ff7BattleDamageAction action = new(0x11, 16, 255);
        Ff7BattleRng normal = new(kernel, Ff7BattleRng.BeginBattle());
        Ff7BattleRng lucky = new(kernel, normal.Capture());
        Ff7BattleDamageResult baseline = Ff7NativeBattleDamage.Resolve(attacker, target, action, normal);
        Ff7BattleDamageResult boosted = Ff7NativeBattleDamage.Resolve(attacker with { Statuses = statuses }, target, action, lucky);
        Check(!baseline.Critical && boosted.Critical && boosted.Damage > baseline.Damage && normal.Capture().Indices.SequenceEqual(lucky.Capture().Indices), "Lucky Girl must guarantee the next eligible critical hit without skipping the native critical roll.");
    }

    private static void CompareBattleUpdates(Ff7BattleSession waiting, Ff7BattleSession selecting)
    {
        Begin(selecting);
        Measure(waiting, 16);
        Measure(selecting, 16);
        const int ticks = 128;
        long baseline = Measure(waiting, ticks);
        long withReels = Measure(selecting, ticks);
        Console.WriteLine($"Slots battle ticks = {ticks}, waiting bytes = {baseline}, selecting bytes = {withReels}.");

        static long Measure(Ff7BattleSession battle, int frames)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int tick = 0; tick < frames; tick++)
            {
                battle.Advance(waitForCommand: true);
            }
            return GC.GetAllocatedBytesForCurrentThread() - start;
        }
    }

    private static void CheckBattleExit(Ff7Installation installation, Ff7Session original)
    {
        Ff7Progress progress = original.Progress with { Party = [0, 1, 2], FullCombatEnabled = true };
        using Ff7Session host = Ff7Session.Restore(installation, original.Capture() with { Progress = progress });
        host.Host.StartEncounter(new(host.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7SessionSave entry = host.Capture();
        foreach (Ff7BattleOutcome outcome in new[] { Ff7BattleOutcome.Victory, Ff7BattleOutcome.Escaped })
        {
            Ff7BattleSnapshot terminal = entry.Battle! with { Intro = null, Outcome = outcome };
            for (int slot = 0; slot < 3; slot++)
            {
                Ff7BattleActorState actor = terminal.Actors[slot];
                terminal.Actors[slot] = actor with { Actor = actor.Actor with { HitPoints = (uint)(7776 + slot), MaxHitPoints = 9999 } };
            }
            using Ff7Session resumed = Ff7Session.Restore(installation, entry with { Battle = terminal });
            for (int tick = 0; tick < 360 && !resumed.Battle!.ResultReady; tick++)
            {
                resumed.Battle!.Advance();
            }
            Check(outcome == Ff7BattleOutcome.Victory ? resumed.ConfirmBattleVictory() : resumed.ConfirmBattleEscape(), "The terminal battle must return to the field.");
            Check(resumed.Progress.Characters[0].HitPoints == 7776 && resumed.Progress.Characters[1].HitPoints == 1 && resumed.Progress.Characters[2].HitPoints == 7778, $"Only 7777 HP must reset to one on {outcome}.");
        }
    }

    private static void CheckSummons(ReadOnlySpan<byte> kernel)
    {
        foreach (int roll in new[] { 0, 255 })
        {
            byte start = checked((byte)kernel.Slice(0xE1C, 256).IndexOf((byte)roll));
            Ff7BattleRng random = new(kernel, new([start, start, start, start, 0, 0, 0, 0]));
            byte selected = Ff7BattleSession.RollCaitSummon(99, random);
            Ff7BattleRngState state = random.Capture();
            Check(selected == (roll == 0 ? 0x38 : 0x47) && state.Stream == 4 && state.Indices.Take(4).All(index => index == unchecked((byte)(start + 1))), "Slots must draw from four successive RNG streams and clamp the summon range.");
        }
    }

    private static void Begin(Ff7BattleSession battle)
    {
        Ff7BattleCommandOption option = battle.PlayerMenuCommands(0).Single(action => action.Command == Ff7BattleCommand.Limit);
        Check(option.Argument == 0xAC && battle.Submit(0, option.Command, option.Argument, option.ValidTargets) && battle.CaitSlotsSelecting && battle.ReadyPlayer is null, "The second Limit must open the Slots controls.");
    }

    private static void CheckReels(Ff7CaitSlotResources resources)
    {
        Check(Enumerable.Range(0, 8).Select(index => resources.TransformStat(index, 300, 3)).SequenceEqual(new byte[] { 200, 120, 120, 120, 80, 50, 50, 100 }) && resources.TransformStat(0, 450, 3) == 255, "Transform must apply the signed modifiers after averaging and saturate each stat.");
        Ff7CaitSlotsState reels = default(Ff7CaitSlotsState).Open(0, 0x30);
        for (int index = 0; index < 31; index++)
        {
            reels = reels.Advance(resources, false, 1);
        }
        Check(!reels.Advance(resources, true, 1).Match && reels.Advance(resources, true, 64).Match, "The first face must test the low six bits of the game clock.");
        Measure(reels);
        long allocated = Measure(reels);
        Check(allocated == 0, $"Hot Slots updates allocated {allocated} bytes.");
        Console.WriteLine($"Slots reel updates = 16384, allocated bytes = {allocated}.");

        long Measure(Ff7CaitSlotsState current)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int index = 0; index < 16384; index++)
            {
                current = current.Advance(resources, false, 0);
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Check(current.First == 16415, "Spinning counters must advance on each tick.");
            return bytes;
        }
    }

    private static Ff7BattleSnapshot Cold(Ff7BattleSession battle) => JsonSerializer.Deserialize<Ff7BattleSnapshot>(JsonSerializer.Serialize(battle.Capture()))!;

    private static void Check(bool success, string message)
    {
        if (!success)
        {
            throw new InvalidOperationException(message);
        }
    }
}
