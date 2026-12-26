namespace Memoria.FF9.Events;

public sealed record EventSnapshot(string ProgramHash, byte[] Globals, byte[] MapVariables, ushort[] SystemList, int[] PartyIds, int ControlId, EventObjectSnapshot[] Objects);

public sealed record EventObjectSnapshot(int Id, int ScriptId, EventObjectKind Kind, byte[] Locals, EventFrameSnapshot Current, EventFrameSnapshot[] Suspended, int BattleSlot = -1, bool PendingTurn = false, HostActionPhase HostAction = HostActionPhase.None);

public sealed record EventFrameSnapshot(int Tag, int Level, int ProgramCounter, int? SenderId, int? WaitingFor, int Delay, int? Value, bool WakeSender);

public sealed partial class EventMachine
{
    /// <summary>Capture all VM state between ticks, without embedding any event resource bytes.</summary>
    public EventSnapshot Capture()
    {
        EventObjectSnapshot[] actors = _objects.Select(actor => new EventObjectSnapshot(actor.Id, actor.ScriptId, actor.Kind, [.. actor.Locals], CaptureFrame(actor.Current), actor.Suspended.Select(CaptureFrame).ToArray(), actor.BattleSlot, actor.PendingTurn, actor.HostAction)).ToArray();
        return new EventSnapshot(_program.Fingerprint, [.. Globals], [.. MapVariables], [.. _systemList], [.. PartyIds], ControlId, actors);
    }

    /// <summary>Restore into the selected event resource without running initializers or emitting host callbacks.</summary>
    public void Restore(EventSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.ProgramHash != _program.Fingerprint)
        {
            throw new InvalidDataException("This event snapshot belongs to a different script resource.");
        }

        if (snapshot.Globals?.Length != Globals.Length || snapshot.MapVariables?.Length != MapVariables.Length || snapshot.SystemList?.Length != _systemList.Length || snapshot.PartyIds?.Length != PartyIds.Length || snapshot.Objects == null)
        {
            throw new InvalidDataException("Incomplete event snapshot.");
        }

        if (snapshot.ControlId is < 0 or > 255 || snapshot.PartyIds.Any(id => id < -1 || id >= _program.Count))
        {
            throw new InvalidDataException("Invalid event party or control identifier.");
        }

        List<EventObject> restored = [];
        HashSet<int> ids = [];
        foreach (EventObjectSnapshot state in snapshot.Objects)
        {
            if (state == null || state.Id is < 0 or > 255 || !ids.Add(state.Id) || !Enum.IsDefined(state.Kind) || state.Suspended == null)
            {
                throw new InvalidDataException("Invalid event object in snapshot.");
            }

            EventObject actor = new(_program[state.ScriptId], state.Id, state.Kind);
            if (state.Locals?.Length != actor.Locals.Length || !actor.HasTag(0))
            {
                throw new InvalidDataException($"Invalid script state for event object {state.Id}.");
            }

            if (state.BattleSlot != -1)
            {
                if (_battle == null || state.BattleSlot is < 0 or > 7 || restored.Any(candidate => candidate.BattleSlot == state.BattleSlot) || actor.Kind != EventObjectKind.Actor)
                {
                    throw new InvalidDataException($"Invalid battle slot for event object {state.Id}.");
                }

                actor.BattleSlot = state.BattleSlot;
                actor.PendingTurn = state.PendingTurn;
            }
            else if (state.PendingTurn || _battle != null && actor.Kind == EventObjectKind.Actor)
            {
                throw new InvalidDataException($"Missing battle slot for event object {state.Id}.");
            }

            state.Locals.CopyTo(actor.Locals, 0);
            actor.Current = RestoreFrame(actor, state.Current);
            int level = actor.Level;
            foreach (EventFrameSnapshot saved in state.Suspended)
            {
                if (saved == null || saved.Level <= level)
                {
                    throw new InvalidDataException($"Invalid call priority for event object {state.Id}.");
                }

                level = saved.Level;
            }

            foreach (EventFrameSnapshot saved in state.Suspended.Reverse())
            {
                actor.Suspended.Push(RestoreFrame(actor, saved));
            }

            if (state.HostAction != HostActionPhase.None)
            {
                if (!Enum.IsDefined(state.HostAction) || actor.Level == 0 || actor.Kind != EventObjectKind.Actor || _battle != null)
                {
                    throw new InvalidDataException($"Invalid suspended host action for event object {actor.Id}.");
                }
                actor.HostAction = state.HostAction;
            }
            restored.Add(actor);
        }

        snapshot.Globals.CopyTo(Globals, 0);
        snapshot.MapVariables.CopyTo(MapVariables, 0);
        snapshot.SystemList.CopyTo(_systemList, 0);
        snapshot.PartyIds.CopyTo(PartyIds, 0);
        ControlId = snapshot.ControlId;
        _objects.Clear();
        _objects.AddRange(restored);
    }

    private static EventFrameSnapshot CaptureFrame(EventFrame frame)
    {
        return new EventFrameSnapshot(frame.Tag, frame.Level, frame.Pc, frame.SenderId, frame.WaitingFor, frame.Delay, frame.Value, frame.WakeSender);
    }

    private static EventFrame RestoreFrame(EventObject actor, EventFrameSnapshot state)
    {
        if (state == null || state.Level is < 0 or > 7 || state.Delay is < 0 or > 253 || state.SenderId is < 0 or > 255 || state.WaitingFor is < 0 or > 255 || state.WakeSender && !state.SenderId.HasValue)
        {
            throw new InvalidDataException($"Invalid call frame for event object {actor.Id}.");
        }

        bool idle = state.ProgramCounter == -1 && state.Tag == 1 && state.Level == 7;
        if (!idle && (!actor.HasTag(state.Tag) || !actor.Script.IsCodeOffset(state.ProgramCounter)))
        {
            throw new InvalidDataException($"Invalid program counter for event object {actor.Id}.");
        }

        return new EventFrame(state.Tag, state.Level, state.ProgramCounter, state.SenderId)
        {
            WaitingFor = state.WaitingFor,
            Delay = state.Delay,
            Value = state.Value,
            WakeSender = state.WakeSender
        };
    }
}
