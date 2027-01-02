using System.Buffers.Binary;
using System.Numerics;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

/// <summary>Character visibility, shader and ordering rules read from the selected field player.</summary>
public sealed partial class FieldActorDisplay
{
    internal float MinimumDepth { get; init; }
    internal FieldCameraTracking? Tracking { get; set; }
    internal (int Field, int Address, int Value, Vector3 Offset) Attachment { get; set; }
    internal float MaximumDepth { get; init; }
    internal HashSet<int> KeepVisibility { get; } = [];
    internal Dictionary<int, int> AlwaysVisibleScripts { get; } = [];
    internal Dictionary<(int Field, int Object), float> DepthOffsets { get; } = [];
    internal Dictionary<(int Field, int Script), int> InitialQueues { get; } = [];
    internal Dictionary<(int Field, int Object, Vector3 Position), int> PositionQueues { get; } = [];
    internal int AdditiveModel { get; set; }
    internal float ShadowHeight { get; set; }
    internal Dictionary<(int Field, int Object), Vector3> ShadowOffsets { get; } = [];
    internal HashSet<(int Field, int Object)> ShadowAtOrigin { get; } = [];
    internal (int Field, int Object) ScaledShadow { get; set; }
    public IEnumerable<int> Queues => InitialQueues.Values.Concat(PositionQueues.Values).Distinct();

    public bool InFront(int field, int script, float depth, bool previous)
    {
        if (depth >= MinimumDepth && depth <= MaximumDepth)
        {
            return true;
        }
        if (AlwaysVisibleScripts.TryGetValue(field, out int visible))
        {
            return visible == script;
        }
        return previous && KeepVisibility.Contains(field);
    }

    public int InitialBlend(int model) => model == AdditiveModel ? 1 : -1;
    public float DepthOffset(int field, int id) => DepthOffsets.GetValueOrDefault((field, id));

    public FieldShadowDisplay Shadow(int field, int id)
    {
        var key = (field, id);
        Vector3 offset = ShadowOffsets.GetValueOrDefault(key) - Vector3.UnitY * ShadowHeight;
        return new FieldShadowDisplay(offset, ShadowAtOrigin.Contains(key), ScaledShadow == key);
    }

    public Vector3 AttachmentOffset(int field, ReadOnlySpan<byte> globals, Vector3 inherited)
    {
        return field == Attachment.Field && BinaryPrimitives.ReadInt16LittleEndian(globals[Attachment.Address..]) == Attachment.Value ? Attachment.Offset : inherited;
    }

    public int? InitialQueue(int field, int script)
    {
        return InitialQueues.TryGetValue((field, script), out int queue) ? queue : null;
    }

    public int? PositionQueue(int field, int id, Vector3 position)
    {
        return PositionQueues.TryGetValue((field, id, position), out int queue) ? queue : null;
    }
}

public sealed partial class Ff9Resources
{
    public FieldActorDisplay FieldActors => FieldVisuals.Actors;
}

internal sealed partial class PartyTableReader
{
    private int FieldMapNumber()
    {
        Method(Call, "get_Common", "FF9StateSystem");
        ExpectField(Ldfld, "CommonState", "FF9");
        ExpectField(Ldfld, "FF9StateGlobal", "fldMapNo");
        return Number();
    }

    private FieldActorDisplay ReadActorDisplay()
    {
        Open("FieldMapActor", "HonoLateUpdate");
        int skip = FieldMapNumber();
        Branch(Bne_un);
        Expect(Ret);
        index = 0x161;
        Expect(Ldloc_s);
        ExpectLocal(9);
        float minimum = FloatValue();
        int outside = BranchTarget(Blt);
        Expect(Ldloc_s);
        ExpectLocal(9);
        float maximum = FloatValue();
        int visible = BranchTarget(Ble_un);
        if (index != outside || minimum >= maximum)
        {
            throw Invalid();
        }

        FieldActorDisplay profile = new() { MinimumDepth = minimum, MaximumDepth = maximum };
        profile.KeepVisibility.Add(skip);
        while (index < 0x215)
        {
            int field = FieldMapNumber();
            int next = BranchTarget(Bne_un);
            Expect(Ldarg_0);
            Token(Call);
            Expect(Stloc_s);
            byte local = Take(1)[0];
            Expect(Ldloc_s);
            ExpectLocal(local);
            Field(Ldfld, "originalActor");
            Method(Callvirt, "get_sid");
            int script = Number();
            Branch(Bne_un);
            Expect(Ldloc_s);
            ExpectLocal(10);
            Expect(Ldc_i4_1);
            Field(Stfld, "frontCamera");
            profile.AlwaysVisibleScripts.Add(field, script);
            index = next;
        }
        profile.KeepVisibility.Add(FieldMapNumber());
        Branch(Beq);
        profile.KeepVisibility.Add(FieldMapNumber());
        index = BranchTarget(Bne_un);
        Expect(Ldloc_s);
        ExpectLocal(10);
        Expect(Ldc_i4_0);
        Field(Stfld, "frontCamera");
        Expect(Ret);
        if (index != visible)
        {
            throw Invalid();
        }

        index = 0x2e8;
        while (index < 0x369)
        {
            int field = FieldMapNumber();
            int next = BranchTarget(Bne_un);
            Expect(Ldarg_0);
            Field(Ldfld, "actor");
            Method(Callvirt, "get_uid");
            int id = Number();
            if (BranchTarget(Bne_un) != next)
            {
                throw Invalid();
            }
            Expect(Ldloc_s);
            ExpectLocal(14);
            Method(Callvirt, "get_material");
            if (Text() != "_CharZ")
            {
                throw Invalid();
            }
            profile.DepthOffsets.Add((field, id), FloatValue());
            Method(Callvirt, "SetFloat");
            if (index != next)
            {
                throw Invalid();
            }
        }
        ReadShadowRules(profile);
        ReadRiderRules(profile);
        ReadModelShifts(profile);
        profile.Tracking = ReadCameraTracking();
        profile.Attachment = ReadAttachmentOffset();
        ReadTurnShifts(profile);
        ReadActorQueues(profile);
        return profile;
    }

    private (int Field, int Address, int Value, Vector3 Offset) ReadAttachmentOffset()
    {
        Open("EBin", afterField: "SC_COUNTER_SVR");
        int variable = Number();
        ExpectField(Stsfld, "EBin", "MAP_INDEX_SVR");
        if ((variable & 255) != 0xd8 || (uint)variable > ushort.MaxValue)
        {
            throw Invalid();
        }

        Open("FieldMapActor", "GeoAttach");
        index = 0x12f;
        int field = FieldMapNumber();
        int other = BranchTarget(Bne_un);
        Method(Call, "get_Instance");
        Field(Ldfld, "eBin");
        ExpectField(Ldsfld, "EBin", "MAP_INDEX_SVR");
        Method(Callvirt, "getVarManually");
        int value = Number();
        Expect(Ceq, Br_s);
        if (Take(1)[0] != 1 || index != other)
        {
            throw Invalid();
        }
        Expect(Ldc_i4_0, Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldarg_0);
        Field(Ldfld, "_geoAttachData");
        Expect(Ldarg_1);
        Field(Ldfld, "_geoAttachData");
        Field(Ldfld, "attachOffset");
        Field(Stfld, "attachOffset");
        Expect(Ldloc_s);
        ExpectLocal(local);
        int useParent = BranchTarget(Brfalse);
        Expect(Ldarg_0);
        Field(Ldfld, "_geoAttachData");
        Vector3 offset = new(FloatValue(), FloatValue(), FloatValue());
        Method(Newobj, ".ctor");
        Field(Stfld, "attachOffset");
        if (index != useParent)
        {
            throw Invalid();
        }
        return (field, variable >> 8, value, offset);
    }

    private void ReadActorQueues(FieldActorDisplay profile)
    {
        Open("FieldMap", "AddFieldChar");
        index = 0x21f;
        Expect(Ldloc_s);
        ExpectLocal(19);
        Field(Ldfld, "actorOfObj");
        Field(Ldfld, "model");
        profile.AdditiveModel = Number();
        int normal = BranchTarget(Bne_un);
        index = 0x266;
        if (Text() != "PSX/Actor_Abr_1" || index >= normal)
        {
            throw Invalid();
        }
        index = 0x393;
        int initial = FieldMapNumber();
        int defaultQueue = BranchTarget(Bne_un);
        Expect(Ldloc_2);
        Field(Ldfld, "originalActor");
        Method(Callvirt, "get_sid");
        int script = Number();
        if (BranchTarget(Bne_un) != defaultQueue)
        {
            throw Invalid();
        }
        Expect(Ldloc_1);
        profile.InitialQueues.Add((initial, script), Number());
        Method(Callvirt, "SetRenderQueue");

        Open("EventEngine", "DoEventCode");
        index = 0x46ad;
        int field = FieldMapNumber();
        int end = BranchTarget(Bne_un);
        int matched = -1;
        Dictionary<int, Vector3> positions = [];
        while (index < end)
        {
            Expect(Ldloc_s);
            ExpectLocal(8);
            Method(Callvirt, "get_uid");
            int id = Number();
            int next = BranchTarget(Bne_un);
            Expect(Ldloc_0);
            int x = Number();
            if (BranchTarget(Bne_un) != next)
            {
                throw Invalid();
            }
            Expect(Ldloc_1);
            int y = Number();
            if (BranchTarget(Bne_un) != next)
            {
                throw Invalid();
            }
            Expect(Ldloc_2);
            int z = Number();
            positions.Add(id, new Vector3(x, -y, z));
            if (next == end)
            {
                if (BranchTarget(Bne_un) != end || index != matched)
                {
                    throw Invalid();
                }
                break;
            }
            int target = BranchTarget(Beq);
            if (index != next || matched != -1 && target != matched)
            {
                throw Invalid();
            }
            matched = target;
        }

        Expect(Ldloc_s);
        ExpectLocal(7);
        Token(Callvirt);
        Expect(Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(local);
        int queue = Number();
        Method(Callvirt, "SetRenderQueue");
        if (index != end)
        {
            throw Invalid();
        }
        foreach ((int id, Vector3 position) in positions)
        {
            profile.PositionQueues.Add((field, id, position), queue);
        }
    }
}
