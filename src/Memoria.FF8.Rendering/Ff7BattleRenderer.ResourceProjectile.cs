using System.Globalization;
using System.Numerics;
using Memoria.FF7.Formats;
using Memoria.FF7.Resources;

namespace Memoria.FF8.Rendering;

public sealed partial class Ff7BattleRenderer
{
    private readonly Dictionary<string, Ff7BattleEffectModel> resourceProjectileModels = [];

    private void DrawResourceProjectile(ITriangleRenderer renderer, Ff7BattlePrimaryResourceProjectileDraw projectile, CameraView view)
    {
        (string directory, string descriptor) = ResourceProjectileModel(projectile.WeaponSelector);
        if (!resourceProjectileModels.TryGetValue(descriptor, out Ff7BattleEffectModel? model))
        {
            resourceProjectileModels.Add(descriptor, model = Ff7BattleEffectModel.Read(MagicArchive(), directory, descriptor, vertexScale: 25));
        }

        const float radiansPerWord = MathF.Tau / 4096;
        Matrix4x4 transform = Matrix4x4.CreateScale(projectile.WeaponSelector is null ? 2 : 1) * Matrix4x4.CreateRotationX(projectile.Pitch * radiansPerWord) * Matrix4x4.CreateRotationY(projectile.Yaw * radiansPerWord) * Matrix4x4.CreateTranslation(projectile.Position.Position);
        DrawModel(renderer, model.Mesh, model.Textures, transform, view, BeginEffectMaterial(cull: false));
    }

    private static (string Directory, string Descriptor) ResourceProjectileModel(byte? selector)
    {
        if (selector is null)
        {
            return ("ff7/data/battle/item/wp_yu", "zeni.rsd");
        }

        // TODO(TD-042): Resolve the remaining original Throw selectors to their individual projectile model families.
        int blade = selector is >= 2 and <= 14 ? selector.Value : 1;
        return ("ff7/data/battle/item/wp_cu", "h_sword" + blade.ToString("00", CultureInfo.InvariantCulture) + ".rsd");
    }
}
