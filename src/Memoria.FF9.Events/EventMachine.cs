namespace Memoria.FF9.Events;

/// <summary>Cooperative event scheduler. One tick runs each live entry until it yields or returns.</summary>
public sealed partial class EventMachine
{
    private const int SequenceOffset = 64;
    private readonly EventProgram _program;
    private readonly IEventHost _host;
    private readonly List<EventObject> _objects = [];
    private readonly ushort[] _systemList = new ushort[8];

    public EventMachine(EventProgram program, IEventHost host, byte[] globals, IBattleEventHost? battle = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(globals);
        if (globals.Length != 2048)
        {
            throw new ArgumentException("Expected 2048 bytes of event memory.", nameof(globals));
        }

        _program = program;
        _host = host;
        _battle = battle;
        Globals = globals;
        Objects = _objects.AsReadOnly();
        if (program.Count >= 9)
        {
            // The final nine slots are reserved for playable characters, starting with the protagonist.
            PartyIds[0] = program.Count - 9;
        }

        _objects.Add(new EventObject(program[0], 0, EventObjectKind.Thread));
    }

    public IReadOnlyList<EventObject> Objects { get; }

    public byte[] Globals { get; }

    internal const int MapVariableCount = 80;
    public byte[] MapVariables { get; } = new byte[MapVariableCount];

    public int[] PartyIds { get; } = [-1, -1, -1, -1];

    public void BindParty(ReadOnlySpan<int> slots)
    {
        ReadOnlySpan<int> priority = [0, 6, 3, 1, 4, 5, 7, 2, 8];
        if (slots.Length > PartyIds.Length || slots.ContainsAnyExceptInRange(-1, priority.Length - 1))
        {
            throw new ArgumentException("Invalid party size or roster slot.", nameof(slots));
        }
        Array.Fill(PartyIds, -1);
        if (_program.Count < priority.Length)
        {
            return;
        }
        int position = 0;
        foreach (int slot in priority)
        {
            if (slots.Contains(slot))
            {
                PartyIds[position++] = _program.Count - priority.Length + slot;
            }
        }
    }

    public int ControlId { get; set; }

    public EventObject? Find(int id) => _objects.Find(actor => actor.Id == id);

    public bool Request(int id, int tag, int level = 1)
    {
        return Find(id) is EventObject actor && Call(actor, tag, level, null, false);
    }

    internal int Resolve(EventObject thread, int id)
    {
        return id switch
        {
            250 => ControlId,
            >= 251 and <= 254 => PartyIds[id - 251],
            255 => ActorFor(thread).Id,
            _ => id
        };
    }

    private EventObject ActorFor(EventObject thread)
    {
        if (thread.Kind != EventObjectKind.Sequence)
        {
            return thread;
        }

        return Find(thread.Id - SequenceOffset) ?? throw new InvalidDataException($"Missing owner of event sequence {thread.Id}.");
    }

    private void Spawn(int scriptId, int id, EventObjectKind kind)
    {
        if (id == 0)
        {
            id = scriptId;
        }

        if (id is < 0 or > 255)
        {
            throw new InvalidDataException($"Invalid event object identifier {id}.");
        }

        EventObject actor = new(_program[scriptId], id, kind);
        if (!actor.HasTag(0))
        {
            throw new InvalidDataException($"Script {scriptId} has no initializer.");
        }

        if (_battle != null && kind == EventObjectKind.Actor)
        {
            int slot = Find(id)?.BattleSlot ?? 4;
            while (slot < 8 && _objects.Any(existing => existing.Id != id && existing.BattleSlot == slot))
            {
                slot++;
            }

            if (slot is < 4 or > 7)
            {
                throw new InvalidDataException("A battle formation can have at most four enemies.");
            }

            actor.BattleSlot = slot;
        }

        Delete(id);
        _objects.Add(actor);
        _host.OnCreated(actor);
    }

    private void Delete(int id)
    {
        if (Find(id) is not EventObject actor)
        {
            return;
        }

        _objects.Remove(actor);
        if (ControlId == id)
        {
            ControlId = 0;
        }

        _host.OnDeleted(actor);
    }

    public void Tick()
    {
        // Newly appended entries are not initialized until the next tick.
        foreach (EventObject thread in _objects.ToArray())
        {
            if (!_objects.Contains(thread))
            {
                continue;
            }
            if (thread.HostAction != HostActionPhase.None)
            {
                // A completed wait yields once. The return also takes its own
                // tick, leaving the suspended script and its delay untouched.
                if (thread.HostAction == HostActionPhase.Returning)
                {
                    thread.HostAction = HostActionPhase.None;
                }
                else if (!_host.IsWaiting(thread))
                {
                    thread.HostAction = HostActionPhase.Returning;
                }
                continue;
            }
            if (thread.ProgramCounter < 0 || thread.WaitingFor.HasValue)
            {
                continue;
            }

            if (_battle != null && thread.BattleSlot >= 4 && thread.Tag != 0 && (_battle.ActiveMask & thread.ActorMask) == 0)
            {
                continue;
            }

            if (thread.WaitFrames > 0)
            {
                thread.Current.Delay--;
                continue;
            }

            if (_host.IsWaiting(thread))
            {
                continue;
            }

            if (_battle != null)
            {
                _systemList[1] = (ushort)thread.ActorMask;
            }

            if (Run(thread) == EventResult.Stop)
            {
                return;
            }
        }

        if (_battle != null)
        {
            foreach (EventObject actor in _objects)
            {
                if (actor.PendingTurn && Call(actor, 5, 3, null, false))
                {
                    actor.PendingTurn = false;
                }
            }
        }
    }

    private EventResult Run(EventObject thread)
    {
        const int instructionLimit = 65536;
        for (int i = 0; i < instructionLimit; i++)
        {
            EventFrame frame = thread.Current;
            int start = frame.Pc;
            int opcode = thread.Next();
            while ((opcode & 255) == 255)
            {
                opcode += 1 + thread.Next();
            }

            EventResult result;
            try
            {
                result = Execute(thread, opcode);
            }
            catch (Exception error) when (error is InvalidDataException or NotSupportedException)
            {
                frame.Pc = start;
                string message = $"Event {thread.Id} (script {thread.ScriptId}, tag {frame.Tag}, PC {start}, opcode 0x{opcode:X2}): {error.Message}";
                if (error is NotSupportedException)
                {
                    throw new NotSupportedException(message, error);
                }

                throw new InvalidDataException(message, error);
            }

            if (result == EventResult.Retry)
            {
                frame.Pc = start;
            }

            if (result != EventResult.Continue || !_objects.Contains(thread))
            {
                return result;
            }
        }

        throw new InvalidDataException($"Event {thread.Id} exceeded the instruction limit without yielding at PC {thread.ProgramCounter}.");
    }

    private EventResult Execute(EventObject thread, int opcode)
    {
        switch (opcode)
        {
            case 0:
                return EventResult.Yield;
            case 1:
            case 2:
            case 3:
            {
                int displacement = thread.Word();
                if (opcode == 1 || (thread.Current.Consume() == 0) == (opcode == 2))
                {
                    thread.Jump(thread.ProgramCounter + (opcode == 2 ? displacement : (short)displacement));
                }

                break;
            }
            case 4:
                Return(thread);
                return EventResult.Yield;
            case 5:
                if (thread.Script.MapUpdates is { } updates && updates.TryGetValue(thread.ProgramCounter, out MapVariableUpdate? update))
                {
                    Operand variable = new(update.Address, MapVariables, update.Format);
                    Write(variable, update.Apply(Read(variable)));
                }
                thread.Current.Value = Evaluate(thread, thread.ProgramCounter == thread.Script.SuppressedStore);
                break;
            case 6:
            case 11:
            case 13:
                Switch(thread, opcode);
                break;
            case 7:
            case 8:
            case 9:
            {
                int script = thread.Next();
                int id = thread.Next();
                if (opcode == 9 && script is >= 251 and <= 254)
                {
                    script = Resolve(thread, script);
                    if (script < 0)
                    {
                        break;
                    }
                }

                Spawn(script, id, (EventObjectKind)(opcode - 7));
                break;
            }
            case 0x10:
            case 0x12:
            case 0x14:
            case 0x16:
            case 0x18:
            case 0x1A:
                return Dispatch(thread, opcode);
            case 0x1C:
            {
                int id = new EventArguments(this, thread).RawByte();
                Delete(id == 255 ? thread.Id : Resolve(thread, id));
                break;
            }
            case 0x22:
            {
                int duration = new EventArguments(this, thread).Byte();
                if (duration != 0)
                {
                    thread.Current.Delay = Math.Clamp(duration, 1, 254) - 1;
                    return EventResult.Yield;
                }

                break;
            }
            case 0x43:
                Spawn(new EventArguments(this, thread).Byte(), thread.Id + SequenceOffset, EventObjectKind.Sequence);
                break;
            case 0x44:
                return Find(thread.Id + SequenceOffset) == null ? EventResult.Continue : EventResult.Retry;
            case 0x45:
                Delete(thread.Id + SequenceOffset);
                break;
            case 0x97:
            {
                if (Find(new EventArguments(this, thread).ObjectId()) is EventObject target)
                {
                    target.Suspended.Clear();
                    StartMain(target);
                    if (target == thread)
                    {
                        return EventResult.Yield;
                    }
                }

                break;
            }
            default:
                return _host.Execute(ActorFor(thread), opcode, new EventArguments(this, thread));
        }

        return EventResult.Continue;
    }

    private static void Switch(EventObject thread, int opcode)
    {
        int value = thread.Current.Consume();
        int count = opcode == 13 ? thread.Word() : thread.Next();
        int origin = thread.ProgramCounter - 1;
        if (opcode == 6)
        {
            // Sparse switch entries are (key, displacement) relative to the first pair.
            int offset = thread.Word();
            origin = thread.ProgramCounter;
            for (int i = 0; i < count; i++)
            {
                int key = thread.Word();
                int target = thread.Word();
                if (key == (ushort)value)
                {
                    offset = target;
                    break;
                }
            }

            thread.Jump(origin + offset);
            return;
        }

        int index = value - (short)thread.Word();
        int fallback = thread.Word();
        if ((uint)index >= count)
        {
            thread.Jump(origin + fallback);
            return;
        }

        thread.Jump(thread.ProgramCounter + 2 * index);
        thread.Jump(origin + thread.Word());
    }

    private EventResult Dispatch(EventObject sender, int opcode)
    {
        EventArguments args = new(this, sender);
        int level = args.Byte();
        int target = opcode < 0x16 ? args.ObjectId() : sender.SenderId ?? -1;
        int tag = args.RawByte();
        bool asynchronous = opcode is 0x10 or 0x16;
        bool synchronous = opcode is 0x14 or 0x1A;
        if (Find(target) is not EventObject actor || level >= actor.Level)
        {
            return asynchronous ? EventResult.Continue : EventResult.Retry;
        }

        Call(actor, tag, level, sender, synchronous);
        return synchronous ? EventResult.Yield : EventResult.Continue;
    }

    private static bool Call(EventObject actor, int tag, int level, EventObject? sender, bool synchronous)
    {
        if (level < 0 || level >= actor.Level || !actor.Script.Functions.TryGetValue(tag, out int pc))
        {
            return false;
        }

        if (synchronous && sender != null && sender != actor)
        {
            sender.Current.WaitingFor = actor.Id;
        }

        actor.Suspended.Push(actor.Current);
        actor.Current = new EventFrame(tag, level, pc, sender?.Id)
        {
            WakeSender = synchronous && sender != actor
        };
        return true;
    }

    private void Return(EventObject actor)
    {
        EventFrame returned = actor.Current;
        if (actor.Suspended.TryPop(out EventFrame? previous))
        {
            actor.Current = previous;
            if (returned.WakeSender && returned.SenderId is int senderId && Find(senderId) is EventObject sender)
            {
                // A higher-priority request may have interrupted the waiting function.
                EventFrame? waiting = sender.WaitingFor == actor.Id ? sender.Current : sender.Suspended.FirstOrDefault(frame => frame.WaitingFor == actor.Id);
                if (waiting != null)
                {
                    waiting.WaitingFor = null;
                }
            }
        }
        else if (returned.Tag == 0)
        {
            StartMain(actor);
        }
        else
        {
            returned.Pc = -1;
        }
    }

    private static void StartMain(EventObject actor)
    {
        actor.Current = new EventFrame(1, 7, actor.Script.Functions.GetValueOrDefault(1, -1), null);
    }
}
