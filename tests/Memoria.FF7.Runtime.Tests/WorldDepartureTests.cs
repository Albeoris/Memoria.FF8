using System.Text.Json;
using Memoria.FF7.Events;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;
using Memoria.FF7.Runtime;

internal static class WorldDepartureTests
{
    public static void Run()
    {
        string? root = Environment.GetEnvironmentVariable("MEMORIA_FF7_GAME_DIR");
        if (string.IsNullOrWhiteSpace(root))
        {
            Console.WriteLine("SKIP installed world departure: MEMORIA_FF7_GAME_DIR is not configured.");
            return;
        }
        Ff7Installation installation = Ff7Installation.Discover(root);
        using Ff7Session session = Ff7Session.NewGame(installation);
        session.Machine.Variables.WriteWord(FieldBank.Persistent0Word, 0, 152);
        session.Machine.Variables.WriteByte(FieldBank.Persistent4Byte, 250, 83);
        Check(session.Host.RequestGateway(new(1, 0, 0, 0, 0)), "Field must accept the bounded world entry request.");
        session.AdvanceTick();
        Ff7WorldRuntime world = session.World ?? throw new InvalidOperationException("Field did not enter World.");
        session.ReadGuestRosterLevel = character => character == 0 ? 123 : null;
        Check(world.ReadEncounterCloudLevel?.Invoke() == 123, "The world formation selector must see the current guest level in Cloud's story slot.");
        session.ReadGuestRosterLevel = null;
        for (int tick = 0; tick < 700; tick++)
        {
            if (world.Process.Dialogue is { Completed: false, AwaitingInput: true } dialogue)
            {
                world.CompleteDialogue(dialogue.RequestId, dialogue.Selected);
            }
            session.AdvanceTick();
            if (world.Process.MainState == 1 && world.Process.FadeRate == 0 && world.Process.FadeDisplayedAlpha == 0 && world.MovementEnabled)
            {
                break;
            }
        }
        Ff7WorldProcess ready = world.Process;
        Check(ready is { MainState: 1, FadeRate: 0, FadeDisplayedAlpha: 0, MovementEnabled: true }, "The original world must finish its field-entry tutorial and fade.");
        PcWorldEvents events = world.Resources.ReadEvents();
        Ff7SessionSave overworld = Cold(session.Capture());
        PcWorldFunction gateway = events.Functions.Single(function => function.Header == 0xA0E4);
        PcWorldFieldEntry entry = world.Resources.ReadFieldTable().Select(0x100);
        Check(entry.Field > 64, "The first original field-table row must describe a field destination.");
        world.Machine.StartMesh(gateway.Mesh % 36, gateway.Mesh / 36, gateway.Event);
        session.AdvanceTick();
        Check(world.Process.FieldDeparture is { Selector: 0x100, Operation: WorldOperation.FieldTransition } && world.Process is { MainState: 2, FadeRate: 16, MovementEnabled: false }, "World opcode 318 must own the table selector and start the original fade.");
        Ff7SessionSave departing = Cold(session.Capture());
        using Ff7Session restored = Ff7Session.Restore(installation, departing);
        using Ff7Session retry = Ff7Session.Restore(installation, departing);
        int oldField = session.MapId;
        long generation = session.FieldGeneration;
        int failures = 0;
        List<FieldAudioCommand> audio = [];
        retry.Host.AudioRequested = audio.Add;
        retry.ValidateFieldDestination = _ =>
        {
            failures++;
            throw new InvalidDataException("Injected destination preparation failure.");
        };
        for (int tick = 0; tick < 64 && session.World is not null; tick++)
        {
            session.AdvanceTick();
            restored.AdvanceTick();
            try
            {
                retry.AdvanceTick();
            }
            catch (InvalidDataException error) when (error.Message == "Injected destination preparation failure.")
            {
                Check(retry.MapId == oldField && retry.FieldGeneration == generation && retry.World is { ReadyFieldDeparture: not null } && !audio.Any(command => command.Operation == 0xF1), "A failed destination must leave the source owner usable and avoid publishing deferred audio.");
                string retained = JsonSerializer.Serialize(retry.Capture());
                try
                {
                    retry.AdvanceTick();
                }
                catch (InvalidDataException repeat) when (repeat.Message == error.Message)
                {
                    Check(JsonSerializer.Serialize(retry.Capture()) == retained, "Retry failure must leave the source tick, request and progress unchanged.");
                }
                retry.ValidateFieldDestination = null;
                retry.AdvanceTick();
            }
        }
        Check(failures == 2 && session.World is null && restored.World is null && retry.World is null && session.FieldGeneration == generation + 1, "Departure must adopt the field exactly once after retry.");
        CheckThrows<ObjectDisposedException>(() => world.Resources.ReadEvents(), "The adopted field must retire the source world archive.");
        Check(JsonSerializer.Serialize(session.Capture()) == JsonSerializer.Serialize(restored.Capture()) && JsonSerializer.Serialize(session.Capture()) == JsonSerializer.Serialize(retry.Capture()), "Cold and retried world handoffs must publish the same field continuation.");
        Ff7Actor player = session.Host.Process.Actors.Single(actor => actor.PlayerControlled);
        Check(session.MapId == entry.Field && session.Progress.Party.SequenceEqual(departing.Progress.Party) && session.Machine.Variables.ReadByte(FieldBank.Persistent4Byte, 250) == 83 && player.Direction == entry.Direction, "The native table arrival must preserve party, persistent variables and direction.");
        if (!session.Host.Process.PlayerLocked)
        {
            Check(player.X4096 == entry.X * 4096 && player.Y4096 == entry.Y * 4096 && player.Triangle == entry.Triangle, "The unlocked arrival must place the actor at the native X/Y and triangle.");
        }
        Check(audio.Count(command => command.Operation == 0xF1) == 1, "The departure must retire world sound exactly once.");
        CheckCandidatePartyOwners(installation, departing);
        CheckFieldTickRequestProjection(session.Machine);
        CheckRejectedGateway(session, new(entry.Field, entry.X, entry.Y, entry.Triangle, entry.Direction));

        CheckReload(installation, overworld, events, 0x179D, 0x2D);
        CheckReload(installation, overworld, events, 0x2297, 0x33);
        Check(events.Functions.Any(function => function.Header == 0x531D && function.Offset == 0x22A4), "The original model 19 event must own the third reload.");
        CheckReload(installation, overworld, events, 0x231B, 0x33, 19);
        Console.WriteLine("PASS installed FFVII field departure and immediate world reloads");
    }

    private static void CheckReload(Ff7Installation installation, Ff7SessionSave overworld, PcWorldEvents events, int pc, ushort selector, int model = -1)
    {
        Ff7WorldProcess world = overworld.World!;
        Check(events.Code.Skip(pc).Take(4).SequenceEqual(new ushort[] { 0x100, 0x110, selector, 0x33D }), "The bounded continuation must execute the shipped immediate reload opcode and operand.");
        WorldSnapshot vm = world.Vm;
        if (model == -1)
        {
            vm = vm with { System = vm.System with { ProgramCounter = pc, Priority = 3 } };
        }
        else
        {
            Check(!vm.Models.Any(entity => entity.Model == model), "The bounded model fixture requires an unused original model slot.");
            WorldEntitySnapshot executing = new(model, pc, 0, 3, false, 0, []);
            vm = vm with { Models = [executing, .. vm.Models] };
            world = world with { Entities = [.. world.Entities, new(model, Flags: 8)], ControlLock = 3, MovementEnabled = false, EncounterRate = 0 };
        }
        Ff7SessionSave pending = overworld with { World = world with { Vm = vm } };
        using Ff7Session direct = Ff7Session.Restore(installation, pending);
        Ff7WorldRuntime outgoing = direct.World!;
        outgoing.Advance();
        Ff7WorldProcess boundary = outgoing.Process;
        Check(boundary is { MainState: 8, Vm.Unloading: true, FieldDeparture: { Operation: WorldOperation.FieldTransitionSelector } } && boundary.FieldDeparture.Selector == selector && boundary.FieldDeparture.ExecutingModel == model && boundary.FieldDeparture.ProgramCounter == pc + 3, "The shipped opcode must own the original selector and drain the immediate reload boundary.");
        using Ff7Session restored = Ff7Session.Restore(installation, Cold(direct.Capture()));
        List<FieldAudioCommand> audio = [];
        direct.Host.AudioRequested = audio.Add;
        direct.AdvanceTick();
        restored.AdvanceTick();
        Ff7WorldRuntime replacement = direct.World!;
        Check(replacement != outgoing && replacement.Process is { WorldId: 0, Initialized: false, Tick: 0, Vm.Unloading: false } && replacement.Process.EntrySelector == selector, "The immediate reload must replace the world and start its VM with the original selector.");
        CheckThrows<ObjectDisposedException>(() => outgoing.Resources.ReadEvents(), "The reloaded world must retire the source archive.");
        Check(direct.FieldGeneration == overworld.FieldGeneration && direct.Capture().FieldName == overworld.FieldName && direct.Progress.Party.SequenceEqual(overworld.Progress.Party) && replacement.ReadPersistentByte(4 * 256 + 250) == 83, "The reload must retain the suspended field, party and persistent variables.");
        Check((replacement.ReadPersistentByte(31) & 3) == 3 && audio.Count(command => command.Operation == 0xF1) == 1, "The completed reload must publish the exit flags and retire source sound once before World initialization.");
        direct.AdvanceTick();
        restored.AdvanceTick();
        Check(direct.World == replacement && replacement.Process.Initialized && replacement.ReadSpecial(6, -1) == selector, "The reloaded VM must initialize and expose the original selector.");
        Check((replacement.ReadPersistentByte(31) & 3) == 0, "Overworld initialization must release the native world-exit menu bits.");
        Check(JsonSerializer.Serialize(direct.Capture()) == JsonSerializer.Serialize(restored.Capture()), "Cold restore at the unload boundary must publish the same world continuation.");
    }

    private static void CheckFieldTickRequestProjection(FieldMachine machine)
    {
        HashSet<long> ids = [];
        machine.CopyPendingRequestIds(ids);
        Check(ids.SetEquals(machine.Capture().PendingRequests!.Select(request => request.Id)), "The field update must retire the same request IDs as a full VM snapshot.");
        const int samples = 256;
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < samples; index++)
        {
            _ = machine.Capture().PendingRequests!.Select(request => request.Id).ToHashSet();
        }
        long previous = (GC.GetAllocatedBytesForCurrentThread() - start) / samples;
        start = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < samples; index++)
        {
            machine.ValidateExecutionPosition();
            machine.CopyPendingRequestIds(ids);
        }
        long current = (GC.GetAllocatedBytesForCurrentThread() - start) / samples;
        Check(current < previous, "Field request retirement must avoid allocating a second save-shaped VM.");
        Console.WriteLine($"Field VM validation and pending request IDs: {previous} -> {current} B per sample.");
    }

    private static void CheckRejectedGateway(Ff7Session session, FieldTransitionCommand destination)
    {
        TestGuest added = new(1);
        session.BeginGuestFieldEntry = () => new TestEntry(added);
        Check(session.Host.RequestGateway(destination), "The current field must admit an ordinary gateway.");
        Ff7SessionSave pending = session.Capture();
        int notifications = 0;
        session.PartyChanged += _ => notifications++;
        bool reject = true;
        session.ValidateFieldDestination = _ =>
        {
            session.Machine.Variables.WriteByte(FieldBank.Persistent4Byte, 250, 96);
            session.Host.ExternalCommand!(new FieldPartyCommand(FieldPartyOperation.Replace, 0));
            Ff7CharacterState dormant = session.Progress.Characters.Single(character => character.Id == 1);
            session.Host.ExternalCommand!(new FieldPartyRecovery(AllCharacters: true));
            Check(ReferenceEquals(dormant, session.Progress.Characters.Single(character => character.Id == 1)), "Roster recovery must preserve a mapped reserve record during field initialization.");
            session.Host.ExternalCommand!(new FieldPartyCommand(FieldPartyOperation.Replace, 1));
            session.Host.ExternalCommand!(new FieldHitPointCommand(1, 7, Subtract: true));
            Check(session.GuestFieldVitals?.Read().Hp == 93 && added.Hp == 50, "Gateway initialization must see the staged reserve recovery when its guest joins the party.");
            if (reject)
            {
                throw new IOException("Rejected ordinary gateway.");
            }
        };
        CheckThrows<IOException>(() => session.AdvanceTick(), "The gateway must surface destination rejection.");
        Check(JsonSerializer.Serialize(session.Capture()) == JsonSerializer.Serialize(pending) && added.Edits == 0 && notifications == 0, "A failed gateway must retain the complete source including its script variables and pending transition.");
        reject = false;
        session.AdvanceTick();
        Check(session.FieldGeneration == pending.FieldGeneration + 1 && added.Hp == 93 && added.Edits == 2 && notifications > 0 && session.Machine.Variables.ReadByte(FieldBank.Persistent4Byte, 250) == 96, "The retried gateway must publish the destination and its two guest edits once.");
    }

    private static void CheckCandidatePartyOwners(Ff7Installation installation, Ff7SessionSave departing)
    {
        using Ff7Session session = Ff7Session.Restore(installation, departing);
        TestGuest previous = new(0);
        TestGuest added = new(1);
        session.GuestFieldVitals = previous;
        session.BeginGuestFieldEntry = () => new TestEntry(added);
        bool reject = true;
        int departures = 0;
        int observedHp = -1;
        session.WorldFieldDeparting += (_, _) => departures++;
        session.PartyChanged += _ => observedHp = added.Hp;
        session.ValidateFieldDestination = _ =>
        {
            Func<FieldCommand, FieldHostReply> execute = session.Host.ExternalCommand!;
            int hp = session.Progress.Characters.Single(character => character.Id == 1).HitPoints;
            execute(new FieldPartyCommand(FieldPartyOperation.Replace, 1));
            execute(new FieldHitPointCommand(1, 7, Subtract: true));
            Check(session.GuestFieldVitals?.Read().Hp == 43 && added.Hp == 50, "Later script commands must read the staged HP before publication.");
            execute(new FieldPartyRecovery());
            execute(new FieldHitPointCommand(1, 4, Subtract: true));
            Check(session.Progress.Characters.Single(character => character.Id == 1).HitPoints == hp, "Candidate scripts must preserve the replaced native row.");
            Check(added.Edits == 0 && observedHp == -1, "Candidate edits and party events must wait for acceptance.");
            if (reject)
            {
                throw new IOException("Reject the prepared field.");
            }
        };
        for (int tick = 0; tick < 65 && session.World is not null; tick++)
        {
            try
            {
                session.AdvanceTick();
            }
            catch (IOException) when (reject)
            {
                Check(session.World is not null && previous.Edits == 0 && added.Edits == 0 && departures == 0 && observedHp == -1, "A rejected entry must publish neither guest edits nor departure or party notifications.");
                reject = false;
            }
        }
        Check(!reject && session.World is null && previous.Edits == 0 && added.Edits == 3 && added.Hp == 96 && observedHp == 96 && departures == 1, "The admitted party must receive its ordered HP edits once, before external observation.");
    }

    private sealed class TestGuest(int character) : IFf7GuestFieldVitals
    {
        public int Hp { get; private set; } = 50;
        public int Edits { get; private set; }

        public Ff7GuestFieldVitalsView Read() => new(character, "Guest", 1, (ushort)Hp, 100);

        public void Recover(bool clearStatuses)
        {
            Hp = 100;
            Edits++;
        }

        public void AddHitPoints(short amount)
        {
            Hp += amount;
            Edits++;
        }

        public void SubtractHitPoints(short amount) => AddHitPoints((short)-amount);

        public void Adopt(TestGuest candidate)
        {
            Hp = candidate.Hp;
            Edits = candidate.Edits;
        }
    }

    private sealed class TestEntry(TestGuest owner) : IFf7GuestFieldEntry
    {
        private readonly TestGuest candidate = new(1);

        public IFf7GuestFieldVitals? ForParty(IReadOnlyList<int> party) => party.Contains(1) ? candidate : null;
        public void Commit() => owner.Adopt(candidate);
    }

    private static Ff7SessionSave Cold(Ff7SessionSave save) => JsonSerializer.Deserialize<Ff7SessionSave>(JsonSerializer.Serialize(save))!;

    private static void CheckThrows<T>(Action action, string message) where T : Exception
    {
        try
        {
            action();
        }
        catch (T)
        {
            return;
        }
        throw new InvalidOperationException(message);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
