using Albeoris.Games.FF8.Imaging;
using Memoria.FF8.Assets;
using Memoria.FF8.Rendering;

namespace Memoria.FF8;

internal sealed partial class Ff7ModelAppearance
{
    private int? eyeHeadBone;

    internal static PixelImage? EyeMaterial(FieldModel target, byte mode)
    {
        return mode switch
        {
            0 => null,
            1 or 2 => FieldEyeMaterial.Resolve(target, mode == 2),
            _ => throw new InvalidDataException("FFVII eye material mode must be unselected, open or closed.")
        };
    }

    private (PixelImage? Base, PixelImage? Wink) ResolveEyeMaterials(Ff7ActorVisual actor, FieldModel target)
    {
        if (actor.NativeEyeLeft == actor.NativeEyeRight)
        {
            return (EyeMaterial(target, actor.NativeEyeLeft), null);
        }
        if (eyeHeadBone is null || actor.NativeEyeLeft is not (1 or 2) || actor.NativeEyeRight is not (1 or 2))
        {
            throw new NotSupportedException("Independent field eye materials require admitted left and right eye modes and a donor head attachment.");
        }
        return (EyeMaterial(target, 1), EyeMaterial(target, 2));
    }

    private static bool UsesWinkingEye(FieldModel target, ModelFace face, int head, bool closeLeft)
    {
        float side = 0;
        int corners = face.Quad ? 4 : 3;
        for (int corner = 0; corner < corners; corner++)
        {
            ModelVertex vertex = target.Vertices[face.Vertices[corner]];
            if (vertex.Bone != head)
            {
                return false;
            }
            side += vertex.Position.Y;
        }
        // The stock eye faces are separated by the head joint's local sagittal plane, including models that share their UVs.
        return (side < 0) == closeLeft;
    }
}
