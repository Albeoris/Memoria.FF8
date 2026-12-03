namespace Memoria.FF8.Events;

/// <summary>The current field's compact actor bindings, independent of save party identities and BYTE194..196.</summary>
public static class NativeFieldPartyBinding
{
    public static bool TryGetObjectId(SceneEventState scene, int slot, out int objectId)
    {
        ArgumentNullException.ThrowIfNull(scene);
        objectId = -1;
        if ((uint)slot >= 3 || scene.NativeActorLayoutVersion != 1 || scene.NativeActorObjectIds.Count is < 1 or > 255 || scene.FieldPartyNativeActorIds.Count != 3)
        {
            return false;
        }
        // Object IDs are not compact indices. Sort a copy so all nonnegative
        // IDs remain valid and the scene retains its original native order.
        Span<int> objects = stackalloc int[scene.NativeActorObjectIds.Count];
        for (int index = 0; index < objects.Length; index++)
        {
            int id = scene.NativeActorObjectIds[index];
            if (id < 0)
            {
                return false;
            }
            objects[index] = id;
        }
        objects.Sort();
        for (int index = 1; index < objects.Length; index++)
        {
            if (objects[index] == objects[index - 1])
            {
                return false;
            }
        }

        for (int index = 0; index < scene.FieldPartyNativeActorIds.Count; index++)
        {
            int nativeActor = scene.FieldPartyNativeActorIds[index];
            if (nativeActor == 255)
            {
                continue;
            }
            if ((uint)nativeActor >= (uint)objects.Length)
            {
                return false;
            }
            for (int earlier = 0; earlier < index; earlier++)
            {
                if (nativeActor == scene.FieldPartyNativeActorIds[earlier])
                {
                    return false;
                }
            }
        }
        int selected = scene.FieldPartyNativeActorIds[slot];
        if (selected == 255)
        {
            return false;
        }
        objectId = scene.NativeActorObjectIds[selected];
        return true;
    }

    public static ActorState? ResolveActor(SceneEventState scene, IReadOnlyList<ActorState> actors, int slot)
    {
        ArgumentNullException.ThrowIfNull(actors);
        if (!TryGetObjectId(scene, slot, out int objectId))
        {
            return null;
        }
        ActorState? result = null;
        for (int index = 0; index < actors.Count; index++)
        {
            ActorState actor = actors[index];
            if (actor.ObjectId != objectId)
            {
                continue;
            }
            if (result is not null)
            {
                return null;
            }
            result = actor;
        }
        return result;
    }
}
