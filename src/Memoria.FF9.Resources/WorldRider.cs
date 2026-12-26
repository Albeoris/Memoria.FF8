using System.Numerics;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public sealed record WorldFlightCycle(int Target, IReadOnlyDictionary<int, int> Durations, int Default, int? Previous)
{
    internal int Length(int animation, int current)
    {
        if (Durations.TryGetValue(animation, out int frames))
        {
            return frames;
        }
        return !Previous.HasValue || Previous == current ? Default : current;
    }
}

public sealed record WorldRider(WorldFlightCycle BirdCycle, WorldFlightCycle RiderCycle, int ScriptId, int Control, int Mount, int Animation, IReadOnlyList<Vector3> Offsets, Vector3 OtherAnimation)
{
    public int FrameCount(int scriptId, int id, int animation, int current)
    {
        if (scriptId == BirdCycle.Target)
        {
            current = BirdCycle.Length(animation, current);
        }
        return id == RiderCycle.Target ? RiderCycle.Length(animation, current) : current;
    }

    public Vector3? Offset(int scriptId, int control, int mount, int animation, int frame)
    {
        if (scriptId != ScriptId || control != Control || mount != Mount)
        {
            return Vector3.Zero;
        }
        if (animation != Animation)
        {
            return OtherAnimation;
        }
        // Later frames copy only the rotation, leaving the last world position in place.
        return (uint)frame < Offsets.Count ? Offsets[frame] : null;
    }
}

internal sealed partial class WorldLiteralReader
{
    internal WorldRider Rider()
    {
        TypeDefinition actor = Type("WMActor");
        TypeDefinition ui = Type("WMUIData");
        int getter = MetadataTokens.GetToken(MethodHandle(actor, "get_pos"));
        code = Method(actor, "LateUpdateFunction");
        cursor = 0;
        Find(Callvirt, MetadataTokens.GetToken(MethodHandle(Type("Obj"), "get_sid")));
        int script = Integer();
        int end = Destination(Bne_un);
        int control = Condition("get_ControlNo");
        int mount = Condition("get_StatusNo");
        Expect(Ldloc_0);
        Expect(Ldfld);
        EntityHandle animation = MetadataTokens.EntityHandle(Word());
        int clip = Integer();
        int fallback = Destination(Bne_un);
        if (fallback >= end || animation.Kind != HandleKind.FieldDefinition || !metadata.StringComparer.Equals(metadata.GetFieldDefinition((FieldDefinitionHandle)animation).Name, "anim"))
        {
            throw Invalid();
        }

        // The player stores an independent translation for each local animation frame.
        List<Vector3> offsets = [];
        while (cursor < fallback)
        {
            Find(Callvirt, getter);
            if (cursor > fallback)
            {
                break;
            }
            offsets.Add(Vector());
        }
        cursor = fallback;
        Find(Callvirt, getter);
        Vector3 other = Vector();
        if (offsets.Count == 0 || cursor >= end)
        {
            throw Invalid();
        }

        // Animation lengths are conditioned on script and object identifiers respectively.
        code = Method(Type("EventEngine"), "ProcessAnime");
        cursor = 0;
        WorldFlightCycle bird = Cycle("get_sid");
        WorldFlightCycle rider = Cycle("get_uid");
        return new WorldRider(bird, rider, script, control, mount, clip, offsets, other);

        WorldFlightCycle Cycle(string selector)
        {
            Find(Callvirt, MetadataTokens.GetToken(MethodHandle(Type("Obj"), selector)));
            int target = Integer();
            end = Destination(Bne_un);
            if (Condition("get_ControlNo") != control || Condition("get_StatusNo") != mount)
            {
                throw Invalid();
            }
            Dictionary<int, int> clips = [];
            while (cursor < end)
            {
                Expect(Ldarg_1);
                int? previous = null;
                if (Next(Ldfld))
                {
                    Take(1);
                    EntityHandle field = MetadataTokens.EntityHandle(Word());
                    if (field.Kind != HandleKind.FieldDefinition)
                    {
                        throw Invalid();
                    }
                    int value = Integer();
                    int next = Destination(Bne_un);
                    Expect(Ldarg_1);
                    if (field == animation)
                    {
                        if (!clips.TryAdd(value, Length()) || Destination(Br) != end || next != cursor)
                        {
                            throw Invalid();
                        }
                        continue;
                    }
                    if (!metadata.StringComparer.Equals(metadata.GetFieldDefinition((FieldDefinitionHandle)field).Name, "frameN") || next != end)
                    {
                        throw Invalid();
                    }
                    previous = value;
                }
                int frames = Length();
                return end == cursor && clips.Count != 0 ? new WorldFlightCycle(target, clips, frames, previous) : throw Invalid();
            }
            throw Invalid();
        }

        int Length()
        {
            int length = Integer();
            CheckField("frameN");
            return length is > 0 and <= 255 ? length : throw Invalid();
        }

        Vector3 Vector()
        {
            Vector3 result = new(Float(), Float(), Float());
            Expect(Newobj);
            Take(4);
            return result;
        }

        int Destination(ILOpCode op)
        {
            Expect(op);
            int length = Word();
            return length > 0 && length <= code.Length - cursor ? cursor + length : throw Invalid();
        }

        int Condition(string name)
        {
            Expect(Call);
            if (Word() != MetadataTokens.GetToken(MethodHandle(ui, name)))
            {
                throw Invalid();
            }
            int value = Integer();
            return Destination(Bne_un) == end ? value : throw Invalid();
        }
    }
}
