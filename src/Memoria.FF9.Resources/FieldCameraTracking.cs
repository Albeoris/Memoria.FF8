using System.Buffers.Binary;
using System.Numerics;
using System.Reflection.Metadata;
using static System.Reflection.Metadata.ILOpCode;

namespace Memoria.FF9.Resources;

public readonly record struct FieldCameraTarget(int? Actor, Vector2? Offset = null);

internal sealed record FieldCameraTracking(int FollowField, int FollowActor, int DetachedField, int Address, int Value, Vector2 Offset, int ReturnActor, int ReleaseField, int FromActor, int ToActor);

public sealed partial record FieldResources
{
    /// <summary>Resolves scene camera ownership independently of event control.</summary>
    public FieldCameraTarget CameraTarget(int? player, ReadOnlySpan<byte> map, bool release)
    {
        if (Visuals?.Actors.Tracking is not { } config)
        {
            return new FieldCameraTarget(player);
        }
        if (release && Id == config.ReleaseField && player == config.FromActor)
        {
            return new FieldCameraTarget(config.ToActor);
        }
        if (Id == config.DetachedField)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(map[config.Address..]) == config.Value)
            {
                return release ? new FieldCameraTarget(config.ReturnActor) : new FieldCameraTarget(null, config.Offset);
            }
            if (release && !player.HasValue)
            {
                return new FieldCameraTarget(config.ReturnActor);
            }
        }
        if (!player.HasValue && Id == config.FollowField)
        {
            return new FieldCameraTarget(config.FollowActor);
        }
        return new FieldCameraTarget(player);
    }
}

internal sealed partial class PartyTableReader
{
    private FieldCameraTracking ReadCameraTracking()
    {
        Open("FieldMap", "EBG_sceneService3DScroll");
        index = 0x7e;
        (int follow, int actor) = WhenUnbound();
        int detached = FieldMapNumber();
        int end = BranchTarget(Bne_un);
        Method(Call, "get_Instance");
        Field(Ldfld, "eBin");
        int variable = Number();
        Method(Callvirt, "getVarManually");
        Expect(Stloc_s);
        byte local = Take(1)[0];
        Expect(Ldloc_s);
        ExpectLocal(local);
        int value = Number();
        if (BranchTarget(Bne_un) != end || (variable & 0xff) != 0xd9 || (uint)variable > ushort.MaxValue)
        {
            throw Invalid();
        }
        Expect(Ldarg_0, Ldnull);
        Field(Stfld, "playerController");
        Vector2 offset = new(Axis("x"), -Axis("y"));
        if (index != end)
        {
            throw Invalid();
        }

        Open("FieldMap", "EBG_scene2DScrollRelease");
        index = 0x7c;
        (int restore, int fallback) = WhenUnbound(resetOffset: true);
        Expect(Ldarg_0);
        Field(Ldfld, "playerController");
        Expect(Ldnull);
        Method(Call, "op_Inequality");
        Branch(Brfalse);
        int release = FieldMapNumber();
        int normal = BranchTarget(Bne_un);
        Expect(Ldarg_0);
        Field(Ldfld, "playerController");
        int from = Actor();
        Method(Call, "op_Equality");
        if (BranchTarget(Brfalse) != normal || detached != restore)
        {
            throw Invalid();
        }
        Expect(Ldarg_0);
        int to = Actor();
        Field(Stfld, "playerController");
        if (index != normal)
        {
            throw Invalid();
        }
        return new FieldCameraTracking(follow, actor, detached, variable >> 8, value, offset, fallback, release, from, to);

        (int Field, int Id) WhenUnbound(bool resetOffset = false)
        {
            int field = FieldMapNumber();
            int skip = BranchTarget(Bne_un);
            Expect(Ldarg_0);
            Field(Ldfld, "playerController");
            Expect(Ldnull);
            Method(Call, "op_Equality");
            if (BranchTarget(Brfalse) != skip)
            {
                throw Invalid();
            }
            Expect(Ldarg_0);
            int id = Actor();
            Field(Stfld, "playerController");
            if (resetOffset)
            {
                Expect(Ldarg_0);
                Method(Call, "get_zero");
                Field(Stfld, "extraOffset");
            }
            if (index != skip)
            {
                throw Invalid();
            }
            return (field, id);
        }

        int Actor()
        {
            Method(Call, "get_Instance");
            int id = Number();
            Method(Callvirt, "GetObjUID");
            EntityHandle type = Token(Castclass);
            if (type.Kind != HandleKind.TypeDefinition || !metadata.StringComparer.Equals(metadata.GetTypeDefinition((TypeDefinitionHandle)type).Name, "Actor") || (uint)id >= 250)
            {
                throw Invalid();
            }
            Field(Ldfld, "fieldMapActorController");
            return id;
        }

        float Axis(string name)
        {
            Expect(Ldarg_0);
            Field(Ldflda, "extraOffset");
            float coordinate = FloatValue();
            EntityHandle member = Token(Stfld);
            if (member.Kind != HandleKind.MemberReference || !metadata.StringComparer.Equals(metadata.GetMemberReference((MemberReferenceHandle)member).Name, name))
            {
                throw Invalid();
            }
            return coordinate;
        }
    }
}
