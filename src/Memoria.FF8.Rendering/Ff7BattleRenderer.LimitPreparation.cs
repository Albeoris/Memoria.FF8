using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private static PcTexture ReadMagicTexture(LgpArchive archive, string name)
    {
        return archive.BindTexture(PcTexture.Read(Read(archive, name)), name);
    }

    private const string CastingFolder = "ff7/data/battle/magic/limit";
    private readonly Ff7BattleEffectModel?[] castingMeshes = new Ff7BattleEffectModel?[3];
    private readonly Ff7BattleBillboardRenderer?[] summonSparks = new Ff7BattleBillboardRenderer?[15];
    private IReadOnlyList<IReadOnlyList<BattleBillboardQuad>>? summonSparkFrames;

    private void DrawLimitPreparation(ITriangleRenderer renderer, Ff7BattleLimitPreparationDraw draw, CameraView view)
    {
        int resource = draw.Kind switch
        {
            Ff7BattleCastingKind.Limit => 0,
            Ff7BattleCastingKind.Magic or Ff7BattleCastingKind.Summon => 1,
            Ff7BattleCastingKind.EnemySkill => 2,
            _ => throw new InvalidDataException("Unknown FFVII casting mesh.")
        };
        Ff7BattleEffectModel model = castingMeshes[resource] ??= Ff7BattleEffectModel.Read(MagicArchive(), CastingFolder, $"jo_p0{resource + 1}.rsd", vertexScale: 25);
        float transverse = draw.TransverseScale / 4096f;
        float vertical = draw.VerticalScale / 4096f;
        byte weight = Ff7BattleSearchScopeEffect.Alpha((short)draw.Transparency);
        ushort? uvOffset = draw.Kind == Ff7BattleCastingKind.EnemySkill ? (ushort)0x80 : null;
        Matrix4x4 translation = Matrix4x4.CreateTranslation(draw.Position.X, 0, draw.Position.Z);
        ReadOnlySpan<int> flags = [0, 1, 5, 4];
        Ff7ModelMaterialState material = BeginEffectMaterial();
        foreach (int flag in flags)
        {
            float x = (flag & 1) != 0 ? -transverse : transverse;
            float z = (flag & 4) != 0 ? -transverse : transverse;
            Matrix4x4 transform = Matrix4x4.CreateScale(x, vertical, z) * translation;
            DrawModel(renderer, model.Mesh, model.Textures, transform, view, material, colorBlend: new ModelColorBlend(0, 0, 0, weight), nativeUvOffset: uvOffset, effectBlendMode: 1);
        }
    }

    private void DrawSummonSpark(ITriangleRenderer renderer, Ff7BattleSummonSpark spark, CameraView view)
    {
        PcTexture texture = cureTexture ?? throw new InvalidOperationException("FFVII summon casting requires the original shared effect texture.");
        summonSparkFrames ??= BattleBillboard.Read(Ff7BattleEffectModel.ReadMember(MagicArchive(), CastingFolder, "summon.s"));
        Ff7BattleBillboardRenderer sprite = summonSparks[spark.Palette] ??= new(summonSparkFrames, [texture], _ => 0, TriangleBlend.Add, paletteOverride: spark.Palette);
        Vector3 point = view.Transform(spark.Position.Position);
        Vector3 delta = spark.CameraOffset((int)point.Z);
        Vector3 anchor = OffsetTowardCamera(point, -(int)delta.Z) + new Vector3(delta.X, delta.Y, 0);
        sprite.Draw(renderer, 0, anchor, view.Width, view.Height, view.Focal, spark.Scale / 4096f);
    }
}
