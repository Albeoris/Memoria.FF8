using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private const string DragonFangDirectory = "ff7/data/battle/special/s_bless/";
    private const string DarkBreathDirectory = "ff7/data/battle/special/saikyo/";
    private Ff7BattleEffectModel?[]? darkBreathModels;
    private Ff7BattleBillboardRenderer?[]? darkBreathSprites;
    private Ff7BattleEffectModel?[]? dragonFangModels;
    private Ff7BattleBillboardRenderer?[]? dragonFangSprites;

    private void DrawDragonFangMesh(ITriangleRenderer renderer, Ff7BattlePrimaryDragonFangMeshDraw draw, CameraView view)
    {
        Ff7BattleEffectModel?[] models = draw.DarkBreath
            ? darkBreathModels ??= new Ff7BattleEffectModel?[15]
            : dragonFangModels ??= new Ff7BattleEffectModel?[17];
        Ff7BattleEffectModel model = models[draw.Model] ??= LoadDragonFangModel(draw.Model, draw.DarkBreath);
        Matrix4x4 transform = Matrix4x4.CreateScale(draw.Scale / 4096f) * BattleRigidPose.Rotation(new(0, (short)draw.Yaw, (short)draw.Roll)) * Matrix4x4.CreateTranslation(draw.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(), colorBlend: new(0, 0, 0, draw.Weight), effectBlendMode: draw.Model is >= 11 and <= 14 ? 4 : 1);
    }

    private Ff7BattleEffectModel LoadDragonFangModel(int model, bool darkBreath)
    {
        string descriptor = model switch
        {
            0 => "wa.rsd",
            1 => "kage.rsd",
            2 => "netu1.rsd",
            >= 3 and <= 10 => $"uchi{model - 2}.rsd",
            >= 11 and <= 14 => $"iwa{model - 10}.rsd",
            15 => "domu.rsd",
            16 => "dosoto.rsd",
            _ => throw new InvalidDataException("Unknown FFVII Dragon Fang model.")
        };
        return Ff7BattleEffectModel.Read(MagicArchive(), darkBreath ? DarkBreathDirectory : DragonFangDirectory, descriptor, vertexScale: 25);
    }

    private void DrawDragonFangSprite(ITriangleRenderer renderer, Ff7BattlePrimaryDragonFangSpriteDraw draw, CameraView view)
    {
        DrawDragonFangSprite(renderer, draw.Sprite, draw.Position, draw.Frame, draw.Scale, (short)draw.Roll, draw.Brightness, view, draw.DarkBreath);
    }

    private void DrawDragonFangSprite(ITriangleRenderer renderer, int resource, Ff7BattleBraverPoint position, int frame, int scale, short roll, byte brightness, CameraView view, bool darkBreath = false)
    {
        Ff7BattleBillboardRenderer sprite;
        if (darkBreath)
        {
            darkBreathSprites ??= new Ff7BattleBillboardRenderer?[10];
            sprite = darkBreathSprites[resource - 15] ??= LoadDarkBreathSprite(resource);
        }
        else
        {
            dragonFangSprites ??= new Ff7BattleBillboardRenderer?[8];
            sprite = dragonFangSprites[resource - 17] ??= LoadDragonFangSprite(resource);
        }
        DrawBlastSprite(renderer, view, sprite, position, frame, scale, brightness, roll, 1);
    }

    private Ff7BattleBillboardRenderer LoadDarkBreathSprite(int sprite)
    {
        (string path, int frames) = sprite switch
        {
            15 => ("hikari1.s", 1),
            16 => ("hahen1.s", 7),
            17 => ("kemu1.s", 16),
            >= 18 and <= 24 => ($"onpa{sprite - 17}.s", 1),
            _ => throw new InvalidDataException("Unknown FFVII Dark Dragon Breath sprite.")
        };
        string texture = DarkBreathDirectory + (sprite < 18 ? "breath03.tex" : "breath02.tex");
        return LoadBillboard(DarkBreathDirectory + path, [texture], frames, _ => 0, sprite == 16 ? TriangleBlend.Replace : TriangleBlend.Add);
    }

    private Ff7BattleBillboardRenderer LoadDragonFangSprite(int sprite)
    {
        (string path, int frames) = sprite switch
        {
            17 => (DragonFangDirectory + "hahen1.s", 7),
            18 => (DragonFangDirectory + "kemu1.s", 16),
            19 => (DragonFangDirectory + "hikari1.s", 1),
            20 => (DragonFangDirectory + "hikari2.s", 1),
            21 => (DragonFangDirectory + "elec1.s", 16),
            22 => (DragonFangDirectory + "elec2.s", 16),
            23 => ("elec3.s", 14),
            24 => ("elec4.s", 14),
            _ => throw new InvalidDataException("Unknown FFVII Dragon Fang sprite.")
        };
        string texture = DragonFangDirectory + (sprite < 20 ? "breath03.tex" : "breath02.tex");
        return LoadBillboard(path, [texture], frames, _ => 0, sprite is 18 or 19 or 23 or 24 ? TriangleBlend.Add : TriangleBlend.Replace);
    }
}
