using System.Text.Json;
using System.Text.Json.Nodes;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class InstalledOpeningTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed opening: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        var entry = Ff7FieldResources.Load(installation, "md1stin").Triggers.Gateways.Single(gateway => gateway.DestinationField == 117);
        Equal(58, entry.Direction);
        using Ff7Session original = Ff7Session.NewGame(installation);
        Ff7Session? cold = null;
        try
        {
            for (int tick = 0; tick < 4500; tick++)
            {
                Step(original, tick);
                if (cold is not null)
                {
                    Step(cold, tick);
                    string expected = JsonSerializer.Serialize(original.Capture());
                    string actual = JsonSerializer.Serialize(cold.Capture());
                    if (expected != actual)
                    {
                        int difference = Enumerable.Range(0, Math.Min(expected.Length, actual.Length)).First(index => expected[index] != actual[index]);
                        throw new Exception($"Cold opening mismatch tick {tick}, JSON offset {difference}: {expected.Substring(Math.Max(0, difference - 40), Math.Min(120, expected.Length - Math.Max(0, difference - 40)))} versus {actual.Substring(Math.Max(0, difference - 40), Math.Min(120, actual.Length - Math.Max(0, difference - 40)))}");
                    }
                }
                if (tick is 3740 or 4000 or 4262 or 4264)
                {
                    cold?.Dispose();
                    Ff7SessionSave save = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(original.Capture()))!;
                    cold = Ff7Session.Restore(installation, save);
                }
            }
            Equal("md1stin", original.Field.Name);
            Equal(false, original.Host.Process.PlayerLocked);
            Equal(false, original.CanSave);
            Equal((byte)2, (byte)(original.Machine.Variables.ReadByte(FieldBank.Persistent0Byte, 31) & 2));
            Equal(1, original.Progress.CompletedBattles.Length);
            Equal((ushort)300, original.Progress.CompletedBattles[0].Formation);
            Equal(7, original.Progress.Characters[0].Level);
            Equal(0, original.Host.Process.BattleResult);
            Equal(0, original.Host.Process.Actors.Single(actor => actor.PlayerControlled).PartyCharacter);
            Equal(true, original.Host.Process.Movie is { Completed: true });
            Equal(2, original.Host.Process.Actors.Count(actor => actor.Entity == 5));
            Equal(1, original.Host.Process.Actors.Count(actor => actor.Entity == 5 && actor.EntityBound));
            original.Capture().Validate();
        }
        finally
        {
            cold?.Dispose();
        }
    }

    public static void RunGuestInstantVictory()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed guest instant victory: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.GuestFieldVitals = new GuestFieldVitalsFixture();
        string dormant = JsonSerializer.Serialize(original.Progress.Characters.Single(character => character.Id == 0));
        uint gil = original.Progress.Gil;
        int tick = 0;
        while (tick < 4500 && original.Progress.CompletedBattles.Length == 0)
        {
            Step(original, tick++);
        }
        Equal(1, original.Progress.CompletedBattles.Length);
        Equal(true, original.Progress.Gil > gil);
        Equal(dormant, JsonSerializer.Serialize(original.Progress.Characters.Single(character => character.Id == 0)));
        Equal<Ff7BattleSession?>(null, original.Battle);
        Ff7SessionSave checkpoint = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(original.Capture()))!;
        using Ff7Session cold = Ff7Session.Restore(installation, checkpoint);
        cold.GuestFieldVitals = new GuestFieldVitalsFixture();
        for (int continuation = 0; continuation < 60; continuation++)
        {
            Step(original, tick + continuation);
            Step(cold, tick + continuation);
        }
        Equal(JsonSerializer.Serialize(original.Capture()), JsonSerializer.Serialize(cold.Capture()));
        Equal(1, cold.Progress.CompletedBattles.Length);
        Equal(dormant, JsonSerializer.Serialize(cold.Progress.Characters.Single(character => character.Id == 0)));
    }

    private sealed class GuestFieldVitalsFixture : IFf7GuestFieldVitals
    {
        public Ff7GuestFieldVitalsView Read() => new(0, "Squall", 7, 486, 486);

        public void Recover(bool clearStatuses)
        {
            throw new InvalidOperationException("The instant victory fixture expects no guest recovery.");
        }

        public void AddHitPoints(short amount)
        {
            throw new InvalidOperationException("The instant victory fixture expects no guest HP mutation.");
        }
    }

    public static void RunDeferredBattle()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed deferred opening battle: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.SetRandomEncountersEnabled(false);
        FieldHostRequest? started = null;
        original.Host.BeginBattleRequest = request =>
        {
            Equal<FieldHostRequest?>(null, started);
            started = request;
            return new(false);
        };
        for (int tick = 0; tick < 4500 && started is null; tick++)
        {
            Step(original, tick);
        }
        Equal((ushort)300, (started?.Command as FieldBattleCommand)?.Formation ?? ushort.MaxValue);
        long requestId = started!.Id;
        Ff7SessionSave checkpoint = original.Capture();
        Equal(true, original.Host.HasUnfinishedBattle);
        Equal(false, original.CanSave);
        Equal(0, original.Progress.CompletedBattles.Length);
        Equal(true, checkpoint.Vm.PendingRequests!.Any(request => request.Id == requestId));
        string saved = JsonSerializer.Serialize(checkpoint);
        using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(saved)!);
        Equal(false, cold.Progress.RandomEncountersEnabled);

        JsonObject legacy = JsonNode.Parse(saved)!.AsObject();
        legacy[nameof(Ff7SessionSave.Progress)]!.AsObject().Remove(nameof(Ff7Progress.RandomEncountersEnabled));
        legacy[nameof(Ff7SessionSave.Progress)]!.AsObject().Remove(nameof(Ff7Progress.FullCombatEnabled));
        using Ff7Session legacyCold = Ff7Session.Restore(installation, legacy.Deserialize<Ff7SessionSave>()!);
        Equal(true, legacyCold.Progress.RandomEncountersEnabled);
        Equal(false, legacyCold.Progress.FullCombatEnabled);

        original.AdvanceTick();
        cold.AdvanceTick();
        Equal(saved, JsonSerializer.Serialize(original.Capture()));
        Equal(saved, JsonSerializer.Serialize(cold.Capture()));
        RunFirstEnemyAction(installation, cold.Progress, (FieldBattleCommand)started.Command);
        Equal(saved, JsonSerializer.Serialize(cold.Capture()));
        original.Host.PublishBattleResult(requestId, 0);
        cold.Host.PublishBattleResult(requestId, 0);
        original.AdvanceTick();
        cold.AdvanceTick();
        Equal(JsonSerializer.Serialize(original.Capture()), JsonSerializer.Serialize(cold.Capture()));
        Equal(false, cold.Host.HasUnfinishedBattle);
        Equal(false, (cold.Machine.Capture().PendingRequests ?? []).Any(request => request.Id == requestId));
        Equal(0, cold.Progress.CompletedBattles.Length);
        Console.WriteLine("Original formation 300 held its field request over a cold restore and consumed the test completion once.");
    }

    public static void RunPlayableBattle()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed playable opening battle: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session original = Ff7Session.NewGame(installation);
        original.SetRandomEncountersEnabled(false);
        original.SetFullCombatEnabled(true);
        for (int tick = 0; tick < 4500 && original.Battle is null; tick++)
        {
            Step(original, tick);
        }
        Ff7BattleSession battle = original.Battle ?? throw new Exception("Original opening script failed to start combat.");
        Equal(300, battle.Formation.FormationId);
        Equal(true, original.Host.HasUnfinishedBattle);
        Equal(false, original.CanSave);
        long fieldTick = original.Machine.Capture().Tick;
        uint startHp = battle.Actors.Single(actor => actor.Actor.Slot == 0).Actor.HitPoints;
        for (int tick = 0; tick < 1000 && battle.LastHit is null; tick++)
        {
            original.AdvanceTick();
        }
        Ff7BattleHit firstHit = battle.LastHit ?? throw new Exception("Opening enemy did not land its first action.");
        Equal(4, firstHit.Source);
        Equal(0, firstHit.Target);
        Equal((ushort)273, firstHit.AttackId);
        Equal(false, firstHit.Damage.Missed);
        Equal(7, firstHit.Damage.Damage);
        Equal(startHp - (uint)firstHit.Damage.Damage, battle.Actors[0].Actor.HitPoints);
        Equal(fieldTick, original.Machine.Capture().Tick);
        string saved = JsonSerializer.Serialize(original.Capture());
        using Ff7Session cold = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(saved)!);
        bool approached = false;
        for (int tick = 0; tick < 6000 && battle.Outcome == Ff7BattleOutcome.Fighting; tick++)
        {
            SubmitAttack(battle);
            SubmitAttack(cold.Battle!);
            original.AdvanceTick();
            cold.AdvanceTick();
            approached |= battle.Action is { Command.ActorSlot: 0, Motion: { Remaining: > 0 } };
            if (battle.LastHit?.Tick == battle.Tick || tick % 100 == 0)
            {
                Equal(JsonSerializer.Serialize(original.Capture()), JsonSerializer.Serialize(cold.Capture()));
            }
        }
        Equal(Ff7BattleOutcome.Victory, battle.Outcome);
        Equal(true, approached);
        Equal(false, original.ConfirmBattleVictory());
        while (!battle.ResultReady)
        {
            original.AdvanceTick();
            cold.AdvanceTick();
        }
        Equal(0, original.Progress.CompletedBattles.Length);
        Equal(true, original.ConfirmBattleVictory());
        Equal(true, cold.ConfirmBattleVictory());
        Equal(false, original.ConfirmBattleVictory());
        original.AdvanceTick();
        cold.AdvanceTick();
        Equal(JsonSerializer.Serialize(original.Capture()), JsonSerializer.Serialize(cold.Capture()));
        Equal(false, original.Host.HasUnfinishedBattle);
        Equal(1, original.Progress.CompletedBattles.Length);
        Equal((ushort)300, original.Progress.CompletedBattles[0].Formation);
        Console.WriteLine($"Original BATTLE 300 took native attack {firstHit.AttackId} for {firstHit.Damage.Damage} HP, restored cold and published one victory.");
        CheckEncounterEscape(original);
        CheckMateriaEquipment(installation, original);
        CheckBattlePresentationGlobals(installation, original);
        CheckBattleArchiveReaders(original, cold);

        static void SubmitAttack(Ff7BattleSession battle)
        {
            if (battle.ReadyPlayer is int slot)
            {
                Ff7BattleCommandOption attack = battle.Commands(slot).Single(command => command.Command == Ff7BattleCommand.Attack);
                int target = battle.Actors.First(actor => actor.Actor.Slot >= 4 && (attack.ValidTargets & 1 << actor.Actor.Slot) != 0).Actor.Slot;
                Equal(true, battle.Submit(slot, attack.Command, attack.Argument, (ushort)(1 << target)));
            }
        }
    }

    private static void CheckBattleArchiveReaders(Ff7Session original, Ff7Session cold)
    {
        using LgpArchive models = original.ForkBattleArchive();
        using LgpArchive magic = original.ForkBattleMagicArchive();
        using LgpArchive second = original.ForkBattleMagicArchive();
        using LgpArchive coldMagic = cold.ForkBattleMagicArchive();
        Equal(OperatingSystem.IsWindows(), ReferenceEquals(magic.Entries, second.Entries));
        Equal(false, ReferenceEquals(magic.Entries, coldMagic.Entries));
        LgpEntry model = models.Entries.First(entry => entry.Length is > 0 and < 1024);
        LgpEntry texture = magic.Entries.First(entry => entry.Length is > 0 and < 1024);
        byte[] expectedModel = models.ReadEntry(model);
        byte[] expectedTexture = magic.ReadEntry(texture);
        Equal(true, coldMagic.ReadEntry(coldMagic.Entries[texture.Index]).SequenceEqual(expectedTexture));
        Parallel.Invoke(original.Dispose, () =>
        {
            Equal(true, models.ReadEntry(model).SequenceEqual(expectedModel));
            Equal(true, magic.ReadEntry(texture).SequenceEqual(expectedTexture));
        });
        Equal(true, models.ReadEntry(model).SequenceEqual(expectedModel));
        Equal(true, magic.ReadEntry(texture).SequenceEqual(expectedTexture));
        try
        {
            using LgpArchive unexpectedlyOpened = original.ForkBattleArchive();
            throw new InvalidOperationException("The released session reopened an archive owner.");
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public static void RunTurnAdvanceContinuation()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed explicit turn continuation: MEMORIA_FF7_GAME_DIR is unset.");
            return;
        }

        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session entry = Ff7Session.NewGame(installation);
        entry.SetFullCombatEnabled(true);
        entry.Host.StartEncounter(new(entry.Progress.NextEncounterRequestId, 0, 7, 0, new FieldBattleCommand(300)), 0);
        Ff7SessionSave opening = entry.Capture();
        Ff7BattleSnapshot initial = opening.Battle!;
        Ff7BattleActorState[] actors = initial.Actors.Select(actor => actor.Actor.Slot == 0
            ? actor with { Gauge = ushort.MaxValue, AwaitingTurn = true }
            : actor with { Gauge = ushort.MaxValue - 1 }).ToArray();
        Ff7SessionSave diagnostic = opening with { Battle = initial with { Intro = null, Tick = 4, Actors = actors } };
        using Ff7Session live = Restore(JsonSerializer.Serialize(diagnostic));
        Ff7BattleSession battle = live.Battle!;
        Equal(new Ff7BattleTurnAdvanceResult(Ff7BattleTurnAdvanceBoundary.QueuedExecution, 1), battle.AdvanceTurn());
        string queued = JsonSerializer.Serialize(live.Capture());
        using Ff7Session cold = Restore(queued);
        Equal(new Ff7BattleTurnAdvanceResult(Ff7BattleTurnAdvanceBoundary.QueuedExecution), cold.Battle!.AdvanceTurn());
        Equal(queued, JsonSerializer.Serialize(cold.Capture()));
        live.AdvanceTick(advanceClock: false, turnBasedBattle: true);
        cold.AdvanceTick(advanceClock: false, turnBasedBattle: true);
        Ff7SessionSave continued = live.Capture();
        Equal(JsonSerializer.Serialize(continued), JsonSerializer.Serialize(cold.Capture()));
        Equal(opening.Vm.Tick, continued.Vm.Tick);
        Equal(JsonSerializer.Serialize(opening.Progress), JsonSerializer.Serialize(continued.Progress));
        Equal(true, continued.Battle!.Queue.Slots.Any(slot => slot?.Command is { ActorSlot: >= 4, Callback: 1 }));

        Ff7Session Restore(string save) => Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(save)!);
    }

    private static void CheckBattlePresentationGlobals(Ff7Installation installation, Ff7Session source)
    {
        Ff7SessionSave initial = source.Capture();
        Ff7CharacterState[] characters = initial.Progress.Characters.Select(character => character with { NativeRecord = character.NativeRecord.ToArray() }).ToArray();
        characters.Single(character => character.Id == 1).NativeRecord[15] = byte.MaxValue;
        Ff7SessionSave prepared = initial with { Progress = initial.Progress with { Party = [1, 0, 255], Characters = characters }, BattleBigShotChargeRotation = 14080, BattleBigShotCounterRotation = -9856 };
        using Ff7Session session = Ff7Session.Restore(installation, JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(prepared))!);
        int entity = session.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
        long requestId = checked(session.Progress.NextEncounterRequestId + 1);
        session.Host.StartEncounter(new(requestId, entity, 7, 0, new FieldBattleCommand(301)), 0);
        Ff7BattleSession battle = session.Battle ?? throw new InvalidOperationException("The presentation carry fixture did not start its original encounter.");
        Equal((short)14080, battle.BigShotChargeRotation);
        Equal((short)-9856, battle.BigShotCounterRotation);
        bool cast = false;
        for (int tick = 0; tick < 6000 && !battle.ResultReady; tick++)
        {
            if (battle.ReadyPlayer is int slot)
            {
                Ff7BattleCommandOption? command = battle.Commands(slot).FirstOrDefault(option => (option.ValidTargets & 0x3F0) != 0 && option.Command is Ff7BattleCommand.Limit or Ff7BattleCommand.Attack);
                if (command is not null)
                {
                    int target = battle.Actors.First(actor => actor.Actor.Slot >= 4 && (command.ValidTargets & (1 << actor.Actor.Slot)) != 0).Actor.Slot;
                    cast |= command is { Command: Ff7BattleCommand.Limit, Argument: 0x87 };
                    Equal(true, battle.Submit(slot, command.Command, command.Argument, (ushort)(1 << target)));
                }
            }
            session.AdvanceTick();
        }
        Equal(true, cast);
        Equal(Ff7BattleOutcome.Victory, battle.Outcome);
        Equal((short)28160, battle.BigShotChargeRotation);
        Equal((short)-19712, battle.BigShotCounterRotation);
        Equal(true, session.ConfirmBattleVictory());
        session.AdvanceTick();
        Ff7SessionSave saved = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(session.Capture()))!;
        Equal((short)28160, saved.BattleBigShotChargeRotation);
        Equal((short)-19712, saved.BattleBigShotCounterRotation);
        using Ff7Session cold = Ff7Session.Restore(installation, saved);
        int restoredEntity = cold.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
        cold.Host.StartEncounter(new(checked(requestId + 1), restoredEntity, 7, 0, new FieldBattleCommand(301)), 0);
        Equal((short)28160, cold.Battle!.BigShotChargeRotation);
        Equal((short)-19712, cold.Battle.BigShotCounterRotation);
        Console.WriteLine("Big Shot original charge angles survived result confirmation, a field save and the next encounter.");
    }

    private static void CheckEncounterEscape(Ff7Session session)
    {
        long request = session.Progress.NextEncounterRequestId;
        int entity = session.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
        session.Host.StartEncounter(new(request, entity, 7, 0, new FieldBattleCommand(301)), 0);
        Ff7BattleSession encounter = session.Battle ?? throw new InvalidOperationException("The field encounter did not start a native battle.");
        float startingZ = encounter.VisualPlacement(0).Position.Z;
        for (int tick = 0; tick < 6000 && !encounter.ResultReady; tick++)
        {
            session.AdvanceTick(advanceClock: false, escapeBattleHeld: true);
        }
        Equal(Ff7BattleOutcome.Escaped, encounter.Outcome);
        Equal(3200f, encounter.VisualPlacement(0).Position.Z - startingZ);
        Equal(true, session.ConfirmBattleEscape());
        Equal(false, session.ConfirmBattleEscape());
        Equal(8, session.Host.Process.BattleResult);
        Equal((ushort)1, session.Progress.BattleEscapes);
        Equal(1, session.Progress.CompletedBattles.Length);
        session.AdvanceTick();
        Equal<FieldHostRequest?>(null, session.Host.Process.EncounterRequest);
        Console.WriteLine("The original formation 301 field owner consumed one flee result without awarding victory rewards.");
    }

    private static void CheckMateriaEquipment(Ff7Installation installation, Ff7Session session)
    {
        int entity = session.Host.Process.Actors.Single(actor => actor.PlayerControlled).Entity;
        long request = session.Progress.NextEncounterRequestId + 100;
        session.Host.Execute(new(request, entity, 7, 0, new FieldMateriaCommand(0x35)));
        session.Host.Execute(new(request + 1, entity, 7, 0, new FieldMateriaCommand(0x17)));
        Ff7MateriaState[] stock = Ff7NativeMateriaInventory.Normalize(session.Progress.Materia);
        Equal(true, session.EquipMateria(0, 0, stock.First(materia => materia.MateriaId == 0x35).NativeSlot));
        Equal(true, session.EquipMateria(0, 1, stock.First(materia => materia.MateriaId == 0x17).NativeSlot));
        IReadOnlyList<Ff7EquippedMateriaSlot> slots = session.EquippedMateria(0);
        Equal(true, slots.Any(slot => slot is { Slot: 0, Linked: true, MateriaId: 0x35 }));
        Equal(true, slots.Any(slot => slot is { Slot: 1, Linked: true, MateriaId: 0x17 }));
        Ff7SessionSave save = JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(session.Capture()))!;
        using Ff7Session cold = Ff7Session.Restore(installation, save);
        Equal(true, slots.SequenceEqual(cold.EquippedMateria(0)));
        Equal(true, session.Progress.Materia.SequenceEqual(cold.Progress.Materia));
    }

    private static void RunFirstEnemyAction(Ff7Installation installation, Ff7Progress progress, FieldBattleCommand request)
    {
        IReadOnlyList<KernelSection> kernel = KernelArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.Kernel).Path));
        SceneFormation source = SceneArchive.Read(File.ReadAllBytes(installation.GetRequired(Ff7ResourceRole.BattleScenes).Path)).Single(formation => formation.FormationId == request.Formation);
        SceneBattleData formation = SceneBattleData.Read(source);
        Ff7PcExecutableData executable = Ff7PcExecutableData.Load(installation);
        Ff7CharacterState cloud = progress.Characters.Single(character => character.Id == progress.Party[0]);
        Ff7BattlePlayerStats stats = Ff7NativeBattlePlayerStats.Create(cloud, kernel, executable.NativeMateriaStatModifiers);
        Ff7Progress party = Ff7NativePartyRecovery.Publish(progress, Ff7MateriaResources.LoadRecords(installation), executable.NativeMateriaStatModifiers).Progress;
        ReadOnlySpan<byte> record = party.Characters.Single(character => character.Id == cloud.Id).NativeRecord;
        Ff7BattleAiActor player = new(0, stats.Actor.Statuses, stats.Actor.BackRow ? 0x48u : 8u, (ushort)cloud.MagicPoints, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(record[58..]), (uint)cloud.HitPoints, System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(record[56..]), stats.Actor.Defense, stats.Actor.MagicDefense);
        Ff7BattleAiActor[] actors = [player, .. Ff7NativeEnemyInitialization.Create(formation).Select(enemy => new Ff7BattleAiActor(enemy.ActorSlot, enemy.Statuses, enemy.Conditions, enemy.MagicPoints, enemy.MaxMagicPoints, enemy.HitPoints, enemy.MaxHitPoints, enemy.Defense, enemy.MagicDefense))];
        const ushort mask = 0x31;
        ReadOnlySpan<byte> battleKernel = kernel.Single(section => section.Type == 2).Data.Span;
        Ff7BattleRng random = new(battleKernel, Ff7BattleRng.BeginBattle(progress.BattleRng?.CrtSeed ?? 1));
        ushort[] gauges = Ff7NativeAtb.Initialize(mask, source.Layout, false, random);
        int denominator = Ff7NativeAtb.SpeedDenominator([cloud.NativeRecord[6]]);
        ushort[] increments = new ushort[Ff7NativeAtb.SlotCount];
        increments[0] = Ff7NativeAtb.Increment(0, stats.Actor.Dexterity, stats.Actor.DexterityModifier, stats.Actor.Statuses, denominator, 128);
        foreach (SceneBattleEnemy candidate in formation.Enemies)
        {
            increments[candidate.FormationSlot + 4] = Ff7NativeAtb.Increment(candidate.FormationSlot + 4, candidate.Speed, 0, 0, denominator, 128);
        }
        int firstEnemy = -1;
        for (int tick = 0; tick < 1000 && firstEnemy < 0; tick++)
        {
            foreach (Ff7BattleAiActor actor in actors)
            {
                if (Ff7NativeAtb.Advance(ref gauges[actor.Slot], increments[actor.Slot], false, false) && actor.Slot >= 4)
                {
                    firstEnemy = actor.Slot;
                    break;
                }
            }
        }
        Equal(4, firstEnemy);
        SceneBattleEnemy enemy = formation.Enemies.Single(candidate => candidate.FormationSlot + 4 == firstEnemy);
        Ff7BattleAiCommand action = Ff7BattleAi.Run(enemy.Scripts![1].Span, new(firstEnemy, actors, mask, 0), [], formation, random).Commands.Single();
        Equal((ushort)272, action.AttackId);
        Equal((ushort)1, action.TargetMask);
        Ff7BattleAttack attack = formation.Attacks.Single(candidate => candidate.Slot == action.SceneAttackSlot).Data;
        Ff7BattleDamageResult damage = Ff7NativeBattleDamage.Resolve(Ff7NativeBattleDamage.FromEnemy(enemy), stats.Actor, Ff7BattleDamageAction.FromAttack(attack), random);

        Equal(new Ff7BattleDamageResult(false, false, 4), damage);
        Ff7BattleRngState afterHit = random.Capture();
        Equal(5, afterHit.Stream);
        Equal(6u, afterHit.WordCounter);
        Equal(true, afterHit.Indices.SequenceEqual(new byte[] { 44, 22, 12, 9, 4, 3, 0, 0 }));

        int animation = enemy.Attacks.Single(candidate => candidate.AttackId == action.AttackId).ActionAnimation;
        using LgpArchive models = LgpArchive.Open(installation.GetRequired(Ff7ResourceRole.BattleArchive).Path);
        byte[] ReadModel(string name) => models.ReadEntry(models.Find(name).Single());
        BattleModelData model = BattleModelData.Read(ReadModel("aqaa"), ReadModel("aqda"));
        BattleActionBank bank = BattleActionBank.Read(ReadModel("aqab"));
        BattleActionInstruction trigger = BattleActionInstructions.ReadUntilIdle(bank.Scripts[animation], model.BodyClips.Count).Single(instruction => instruction.Opcode == 0xF7);
        Ff7BattleTargetCallbacks reaction = Ff7BattleTargetCallbacks.Schedule(action.TargetMask, trigger.Operands.Span[0]);
        for (int callback = 0; callback < reaction.Delay; callback++)
        {
            reaction = reaction.Advance(false, out int? premature);
            Equal<int?>(null, premature);
        }
        Ff7BattleTargetCallbacks restored = JsonSerializer.Deserialize<Ff7BattleTargetCallbacks>(JsonSerializer.Serialize(reaction))!;
        Ff7BattleTargetCallbacks completed = reaction.Advance(false, out int? target);
        Equal<int?>(0, target);
        Equal(completed, restored.Advance(false, out int? coldTarget));
        Equal(target, coldTarget);
        Equal((ushort)0, completed.RemainingTargets);
        Console.WriteLine($"Native request 300 first enemy action: slot {firstEnemy}, attack {action.AttackId}, HP delta {-damage.Damage}, reaction delay {reaction.Delay}.");
    }

    private static void Step(Ff7Session session, int tick)
    {
        if (session.Host.Process.Movie is { Playing: true } movie)
        {
            session.Host.PublishMovieFrame(Math.Min(movie.Frame + (tick % 2), 1799), movie.Frame >= 1799);
        }
        if (tick % 30 == 0)
        {
            foreach (Ff7Dialogue dialogue in session.Host.Process.Dialogues.Where(dialogue => !dialogue.Completed))
            {
                session.Host.CompleteDialogue(dialogue.RequestId, dialogue.FirstChoice ?? 0);
            }
        }
        if (tick >= 4110 && !session.Host.Process.PlayerLocked)
        {
            session.MovePlayer(0, -1, true);
        }
        session.AdvanceTick();
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"Expected {expected}, got {actual}.");
        }
    }
}
