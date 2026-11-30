namespace Memoria.FF7.Events;

/// <summary>The native script facts needed to observe progress without copying variables or saved call frames.</summary>
public readonly record struct FieldExecutionProgress(FieldEntityProgress[] Entities, FieldHostRequest[] PendingRequests)
{
    public static FieldExecutionProgress FromSnapshot(FieldVmSnapshot snapshot)
    {
        return new(snapshot.Entities.Select(entity => new FieldEntityProgress(entity.ProgramCounter, entity.Priority, entity.WaitCounter)).ToArray(), snapshot.PendingRequests ?? []);
    }
}

public readonly record struct FieldEntityProgress(int ProgramCounter, int Priority, ushort WaitCounter);

public sealed partial class FieldMachine
{
    /// <summary>Updates the caller-owned observation buffers and reports whether a progress fact changed.</summary>
    public bool RefreshExecutionProgress(ref FieldExecutionProgress observation)
    {
        bool changed = observation.Entities?.Length != entities.Length;
        FieldEntityProgress[] progress = changed ? new FieldEntityProgress[entities.Length] : observation.Entities!;
        for (int index = 0; index < entities.Length; index++)
        {
            Entity entity = entities[index];
            FieldEntityProgress current = new(entity.Pc, entity.Priority, entity.Wait);
            changed |= progress[index] != current;
            progress[index] = current;
        }

        FieldHostRequest[] requests = observation.PendingRequests;
        if (!SameProgressRequests(requests))
        {
            requests = pendingRequests.Values.OrderBy(request => request.Id).ToArray();
            changed = true;
        }
        observation = new(progress, requests);
        return changed;
    }

    private bool SameProgressRequests(FieldHostRequest[]? observed)
    {
        if (observed is null || observed.Length != pendingRequests.Count)
        {
            return false;
        }
        foreach (FieldHostRequest request in observed)
        {
            if (!pendingRequests.TryGetValue((request.Entity, request.Priority, request.ProgramCounter), out FieldHostRequest? current) || !ReferenceEquals(current, request))
            {
                return false;
            }
        }
        return true;
    }
}
