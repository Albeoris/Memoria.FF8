namespace Memoria.FF9.Events;

public enum EventResult
{
    Continue,
    Yield,
    Retry,
    Stop
}

/// <summary>Domain services invoked from an event script. Unsupported commands must report a failure.</summary>
public interface IEventHost
{
    EventResult Execute(EventObject actor, int opcode, EventArguments args);

    int Evaluate(EventObject actor, int operation, int[] operands);

    int ReadSystem(int index);

    bool IsWaiting(EventObject thread) => false;

    int ReadObject(int id, int property);

    void WriteObject(int id, int property, int value)
    {
        throw new NotSupportedException($"Cannot set object {id} property {property}.");
    }

    void OnCreated(EventObject actor)
    {
    }

    void OnDeleted(EventObject actor)
    {
    }
}

/// <summary>
/// A command with operands starts with one mask byte. Set bits, least significant first,
/// substitute inline expressions for immediate values. Raw reads do not shift the mask.
/// </summary>
public sealed class EventArguments
{
    private readonly EventMachine _machine;
    private readonly EventObject _thread;
    private int _mask = -1;

    internal EventArguments(EventMachine machine, EventObject thread)
    {
        _machine = machine;
        _thread = thread;
    }

    public int Byte() => IsExpression() ? _machine.Evaluate(_thread) : _thread.Next();

    public int Int16() => IsExpression() ? _machine.Evaluate(_thread) : (short)_thread.Word();

    public int UInt16() => IsExpression() ? _machine.Evaluate(_thread) : _thread.Word();

    public int Int24() => IsExpression() ? _machine.Evaluate(_thread) : _thread.Word() | ((sbyte)_thread.Next() << 16);

    public int UInt24() => IsExpression() ? _machine.Evaluate(_thread) : _thread.Word() | (_thread.Next() << 16);

    public int ObjectId() => _machine.Resolve(_thread, Byte());

    public int RawByte()
    {
        ReadMask();
        return _thread.Next();
    }

    public int RawUInt16()
    {
        ReadMask();
        return _thread.Word();
    }

    public int RawInt16() => (short)RawUInt16();

    private bool IsExpression()
    {
        ReadMask();
        bool expression = (_mask & 1) != 0;
        _mask >>= 1;
        return expression;
    }

    private void ReadMask()
    {
        if (_mask < 0)
        {
            _mask = _thread.Next();
        }
    }
}
