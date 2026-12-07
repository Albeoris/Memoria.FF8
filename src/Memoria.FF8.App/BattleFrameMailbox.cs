using System.Diagnostics.CodeAnalysis;

namespace Memoria.FF8;

internal sealed class BattleFrameMailbox<TReceipt> where TReceipt : class
{
    internal const int Capacity = 5;
    private readonly object gate = new();
    private readonly Slot[] slots;
    private long retiredThrough = -1;
    private bool closed;
    private int generation;

    internal BattleFrameMailbox(bool supportsNativePointAlternatePalette)
    {
        slots = new Slot[Capacity];
        for (int index = 0; index < slots.Length; index++)
        {
            slots[index] = new(this, supportsNativePointAlternatePalette);
        }
    }

    internal int Generation => Volatile.Read(ref generation);

    internal bool TryBegin(long number, int expectedGeneration, [NotNullWhen(true)] out Slot? writer)
    {
        lock (gate)
        {
            writer = null;
            if (closed || expectedGeneration != generation || number <= retiredThrough)
            {
                return false;
            }
            foreach (Slot slot in slots)
            {
                if (slot.State == SlotState.Free)
                {
                    slot.Number = number;
                    slot.Generation = generation;
                    slot.State = SlotState.Writing;
                    writer = slot;
                    return true;
                }
            }
            return false;
        }
    }

    internal bool Publish(Slot writer, TReceipt receipt)
    {
        lock (gate)
        {
            RequireState(writer, SlotState.Writing);
            if (closed || writer.Generation != generation || writer.Number <= retiredThrough)
            {
                Release(writer);
                return false;
            }
            if (!writer.Frame.IsComplete)
            {
                throw new InvalidOperationException("A battle frame must be complete before publication.");
            }
            writer.Receipt = receipt;
            writer.State = SlotState.Ready;
            return true;
        }
    }

    internal Slot? TryTake(long number, int expectedGeneration)
    {
        lock (gate)
        {
            if (closed || expectedGeneration != generation || number <= retiredThrough)
            {
                return null;
            }
            Slot? newest = null;
            foreach (Slot slot in slots)
            {
                if (slot.State != SlotState.Ready || slot.Number > number)
                {
                    continue;
                }
                if (slot.Number < number - 1 || newest is not null && slot.Number <= newest.Number)
                {
                    Release(slot);
                }
                else
                {
                    if (newest is not null)
                    {
                        Release(newest);
                    }
                    newest = slot;
                }
            }
            retiredThrough = newest?.Number ?? Math.Max(retiredThrough, number - 2);
            if (newest is not null)
            {
                newest.State = SlotState.Reading;
            }
            return newest;
        }
    }

    internal void Discard(Slot writer)
    {
        lock (gate)
        {
            RequireState(writer, SlotState.Writing);
            Release(writer);
        }
    }

    internal void Return(Slot reader)
    {
        lock (gate)
        {
            RequireState(reader, SlotState.Reading);
            Release(reader);
        }
    }

    internal void Close()
    {
        lock (gate)
        {
            closed = true;
            DiscardReady();
        }
    }

    internal void Invalidate()
    {
        lock (gate)
        {
            Volatile.Write(ref generation, generation + 1);
            retiredThrough = -1;
            DiscardReady();
        }
    }

    private void DiscardReady()
    {
        foreach (Slot slot in slots)
        {
            if (slot.State == SlotState.Ready)
            {
                Release(slot);
            }
        }
    }

    private void RequireState(Slot slot, SlotState expected)
    {
        if (slot.State != expected || !ReferenceEquals(slot.Owner, this))
        {
            throw new InvalidOperationException("The battle frame slot is not owned by that part of the handoff.");
        }
    }

    private static void Release(Slot slot)
    {
        slot.Frame.Reset();
        slot.Receipt = null;
        slot.State = SlotState.Free;
    }

    internal enum SlotState { Free, Writing, Ready, Reading }

    internal sealed class Slot(BattleFrameMailbox<TReceipt> owner, bool supportsNativePointAlternatePalette)
    {
        private BattleFrameRecorder? frame;
        internal BattleFrameMailbox<TReceipt> Owner { get; } = owner;
        internal BattleFrameRecorder Frame => frame ??= new(supportsNativePointAlternatePalette);
        internal TReceipt? Receipt { get; set; }
        internal long Number { get; set; }
        internal int Generation { get; set; }
        internal SlotState State { get; set; }
    }
}
