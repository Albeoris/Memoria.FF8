using System.Globalization;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public readonly record struct Ff7BattleProjectileBlend(IReadOnlyList<Ff7BattlePrimaryDraw> Previous, float Fraction)
{
    public Matrix4x4 WorldTransform(Ff7BattlePrimaryResourceProjectileDraw current)
    {
        // The spear and its attached ribbon geometry must stay on the same display sample.
        if (current.Frame == 0 || current.WeaponSelector == 85 || Fraction >= 1)
        {
            return current.WorldTransform();
        }

        for (int i = 0; i < Previous.Count; i++)
        {
            if (Previous[i] is not Ff7BattlePrimaryResourceProjectileDraw before || before.Slot != current.Slot || before.Owner != current.Owner ||
                before.WeaponSelector != current.WeaponSelector || before.Part != current.Part || before.Frame + 1 != current.Frame)
            {
                continue;
            }

            // A wrapped signed coordinate is a discontinuity, not a flight across the whole arena.
            Vector3 delta = Vector3.Abs(current.Position.Position - before.Position.Position);
            if (delta.X > short.MaxValue || delta.Y > short.MaxValue || delta.Z > short.MaxValue)
            {
                break;
            }
            if (Fraction == 0)
            {
                return before.WorldTransform();
            }

            // Coins reuse a scaled basis throughout the flight. Preserve it exactly.
            Matrix4x4 result = before.Basis == current.Basis ? current.Basis.Matrix : BattleRigidPose.BlendRotation(before.Basis.Matrix, current.Basis.Matrix, Fraction);
            result.Translation = Vector3.Lerp(before.Position.Position, current.Position.Position, Fraction);
            return result;
        }
        return current.WorldTransform();
    }
}

public sealed partial class Ff7BattleRenderer
{
    private readonly Dictionary<(string Prefix, int Number), Ff7BattleEffectModel> resourceProjectileModels = [];

    private void DrawResourceProjectile(ITriangleRenderer renderer, Ff7BattlePrimaryResourceProjectileDraw projectile, CameraView view, Ff7BattleProjectileBlend? blend)
    {
        (string directory, string prefix, int number) = ResourceProjectileModel(projectile.WeaponSelector);
        if (!resourceProjectileModels.TryGetValue((prefix, number), out Ff7BattleEffectModel? model))
        {
            string descriptor = number == 0 ? prefix + ".rsd" : prefix + number.ToString("00", CultureInfo.InvariantCulture) + ".rsd";
            model = Ff7BattleEffectModel.Read(MagicArchive(), "ff7/data/battle/item/" + directory, descriptor, vertexScale: 25);
            resourceProjectileModels.Add((prefix, number), model);
        }

        Matrix4x4 transform = blend?.WorldTransform(projectile) ?? projectile.WorldTransform();
        ModelColorBlend? tint = projectile.Fade < 0 ? null : new(0, 0, 0, Ff7BattleStageFade.Alpha((short)projectile.Fade));
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: false), colorBlend: tint, effectBlendMode: projectile.Additive ? 1 : null);
    }

    private static (string Directory, string Prefix, int Number) ResourceProjectileModel(byte? selector) => selector switch
    {
        null => ("wp_yu", "zeni", 0),
        <= 1 or >= 48 and <= 61 => ("wp_cu", "h_sword", 1),
        <= 31 => ("wp_cu", "h_sword", Math.Min(15, (int)selector.Value)),
        32 or 34 => ("wp_ba", "brhand", 1),
        33 => ("wp_ba", "brhand", 2),
        <= 47 => ("wp_ba", "brhand", selector.Value - 32),
        <= 72 => ("wp_ea", "rod", selector.Value - 61),
        <= 86 => ("wp_si", "weapon", selector.Value - 72),
        <= 100 => ("wp_yu", "shuriken", selector.Value - 86),
        <= 113 => ("wp_ke", "mega", selector.Value - 100),
        <= 126 => ("wp_bi", "vin_gun", selector.Value - 113),
        _ => throw new InvalidDataException("Invalid FFVII projectile model selector.")
    };
}
