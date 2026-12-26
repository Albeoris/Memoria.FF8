namespace Memoria.FF9.Events;

public enum EventObjectKind
{
    Thread,
    Region,
    Actor,
    Sequence
}

public enum HostActionPhase
{
    None,
    Waiting,
    Returning
}

/// <summary>One live script instance, including its private variables and interrupt stack.</summary>
public sealed class EventObject
{
    internal EventObject(EventScript script, int id, EventObjectKind kind)
    {
        Script = script;
        Id = id;
        Kind = kind;
        Locals = new byte[script.LocalSize];
        Current = new EventFrame(0, 0, script.Functions.GetValueOrDefault(0, -1), null);
    }

    public int Id { get; }

    public int ScriptId => Script.Id;

    public EventObjectKind Kind { get; }

    public int BattleSlot { get; internal set; } = -1;

    public int ActorMask => BattleSlot < 0 ? 0 : 1 << BattleSlot;

    public bool PendingTurn { get; internal set; }

    public HostActionPhase HostAction { get; internal set; }

    public int Level => HostAction != HostActionPhase.None ? 0 : Current.Level;

    /// <summary>Temporarily give priority zero to a host operation without consuming any script instructions.</summary>
    public void BeginHostAction()
    {
        if (Level == 0 || Kind != EventObjectKind.Actor || BattleSlot >= 0)
        {
            throw new InvalidOperationException("The actor cannot be interrupted by a field action.");
        }
        HostAction = HostActionPhase.Waiting;
    }

    public int Tag => Current.Tag;

    public int ProgramCounter => Current.Pc;

    public int? SenderId => Current.SenderId;

    public int? WaitingFor => Current.WaitingFor;

    public int WaitFrames => Current.Delay;

    public bool HasTag(int tag) => Script.Functions.ContainsKey(tag);

    internal EventScript Script { get; }

    internal byte[] Locals { get; }

    internal EventFrame Current { get; set; }

    internal Stack<EventFrame> Suspended { get; } = new();

    internal byte Next()
    {
        if ((uint)Current.Pc >= Script.Bytes.Length)
        {
            throw new InvalidDataException($"Read outside script {ScriptId} at offset {Current.Pc}.");
        }

        return Script.Bytes[Current.Pc++];
    }

    internal int Word() => Next() | (Next() << 8);

    internal void Jump(int address)
    {
        if (!Script.IsCodeOffset(address))
        {
            throw new InvalidDataException($"Branch outside script {ScriptId} to offset {address}.");
        }

        Current.Pc = address;
    }
}

internal sealed class EventFrame(int tag, int level, int pc, int? senderId)
{
    internal int Tag { get; } = tag;
    internal int Level { get; } = level;
    internal int Pc { get; set; } = pc;
    internal int? SenderId { get; } = senderId;
    internal int? WaitingFor { get; set; }
    internal int Delay { get; set; }
    internal int? Value { get; set; }
    internal bool WakeSender { get; set; }

    internal int Consume()
    {
        int result = Value ?? throw new InvalidDataException("Branch requires an expression result.");
        Value = null;
        return result;
    }
}
